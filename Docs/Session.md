# LetsControl, The Session

How a session runs from code to end: the code, the relay protocol, the handshake, the sealed messages, WebRTC, the page's API, the helper's input, the states and every limit. Read before touching `Session`, `Input`, `Session.js` or the relay. Part of `CLAUDE.md`, its rules bind the same way.

## The Code

- Nine digits read aloud in threes, `482 913 275` (`SessionCode.Format`): the first three are the relay's room (100 to 999, picked at random by the relay), the last six the secret the relay never sees, from `RandomNumberGenerator.GetInt32` (`SessionCode.Create`).
- Parsing keeps digits only, so `482-913-275` and `482 913 275` read the same (`SessionCode.Digits`), and the field takes 20 characters so a code pasted with spaces or a word around it still fits; a code needs at least nine digits, and anything before the last six is the room (`RoomOf`), so a four digit room would still work if the relay ever grows one.
- A code works once: the relay allows one join per room ever, and a wrong code burns it on both sides. The sharer then gets a new one with the warning `Someone entered a wrong code, so you have a new one`; the helper's field clears once a code was used (`Controlling.ConnectAsync` returns whether the join went through). A join that never finishes the handshake counts the same: after 30 s the sharer gets a new code and the same warning, never the offline panel.
- A code waits 30 minutes for its helper; the relay then closes the room with `Expired` and the app shows a fresh one.

## The Relay Protocol

- Every connection carries the header `LetsControl-Version: 1.0.0` (`AppInfo.Version`, three parts). With `Update:Latest` set the relay refuses any older version with 426 (`OutdatedException`, `Peer.Outdated`), and both pages show the update panel until LetsControl is closed; v1.0, which sends no header, reads that as `Could not reach the server`.
- The sharer opens `wss://<relay>/host` and gets a text message `{"room":"482","ice":[...]}`; the helper opens `/join/482` and gets `{"ice":[...],"peer":true}`, and only then the sharer gets `{"peer":true}`. A room that does not exist or was joined before answers 404, which the helper shows as `Nobody is waiting with this code, ask them to read it again`. The room's number is free again the moment it pairs.
- After pairing both apps send only binary messages, sealed (below), which the relay passes to the other side unread. Text after pairing, anything before it, a message over 64 KB or more than 256 KB in all on one connection ends the link.
- Either side leaving ends both: the relay closes the other with `Ended` (`RelayClosedException.PartnerLeft`).
- The relay link stays open for the whole session, carrying late ICE candidates and a resume request, and closes when the session ends. A relay closing during a live session is ignored, so sessions survive relay restarts; before a session is live it means the other side left. During a session an `Ended` close is remembered: the other app's link closed first, so when the picture then fails the session ends at once instead of resuming. It is forgotten once a resume moved to a new link: the other side closing its old link after its own resume is not it leaving, and remembering it ended a second network drop at once.
- `/resume/{id}` (below) pairs the first two arrivals with the same 64 character lower case hex id, waits a minute for the second, tells both `{"peer":true}` and then forwards like a room.
- `Peer` limits: 15 s to connect, 30 s for the handshake (`TimeoutException` past it), keep alive every 20 s, 64 KB per message. `wss://` is required unless the relay is this PC or a private LAN address (10/8, 172.16/12, 192.168/16), else `InsecureServerException`. `Peer.IsNetworkFailure` is the one list of what counts as the relay or the internet failing, for both sides.
- Closing a link sends the WebSocket close, then waits up to 2 s for the relay to close its end (`Peer.DrainAsync`) before letting go of the socket: .NET resets a socket disposed while a read is pending, and a reset throws away what was still waiting to leave the PC. On 28 November 2026 a Deny sent just before the close was lost that way once in a scenario run through Azure, and the helper read `They closed LetsControl before answering`.

## The Handshake

- J-PAKE (RFC 8236) from BouncyCastle 2.7.0 (`JPakeParticipant`, `NIST_3072`, SHA-256), participant ids `sharer` and `helper`, all three rounds over the relay (`SecureChannel.AgreeAsync`). Round 3, the key confirmation, is the only step that tells a wrong code apart; any failure in any round becomes `WrongCodeException`.
- Each round's payload is a JSON array: the participant id, then each `BigInteger` as base64 of its signed bytes (`ToByteArray()`), since a MAC tag is negative about half the time and an unsigned encoding would fail key confirmation at random.
- The keying material goes through `HKDF-SHA256(unsigned 384 bytes, 96 bytes, no salt, info "LetsControl v1")`: bytes 0 to 32 seal sharer to helper, 32 to 64 helper to sharer, so a nonce never repeats under one key, and 64 to 96 are the resume secret. HKDF's output is a prefix of a longer one, so the two keys are the same as before the resume secret came.
- Sealed messages are `AesGcm` with 16 byte tags and a counter nonce (4 zero bytes then the 8 byte big endian counter). `Open` takes only the exact next counter, so a replayed, dropped, reordered or changed message fails. Sealing happens inside the send lock, so nonces leave in order.
- The math runs on a pool thread (`Peer.VerifyAsync`) so the window never waits on it; the whole handshake and the dialog took 0.36 to 0.42 s on the gaming PC on 26 November 2026, 1.2 s on the work laptop through Azure on 27 November. The Debug self test pairs two in-memory sides (same code talks both ways, a replay is refused, a resume talks under new keys, a wrong code fails on both); it runs from `App`, never a static constructor, whose two sides would deadlock waiting for it (found in round 1).

## Resuming After A Network Change

- The resume id is `HKDF-SHA256(resume secret, 32 bytes, info "LetsControl v1 Resume Id")` in lower case hex (`SecureChannel.ResumeId`): only the two apps know it, the relay learns nothing from it.
- A side whose picture fails (`failed`) or that is asked to (`resume`, below) first asks the other side over the old link, if it still works, then opens `/resume/{id}` (`Peer.ResumeAsync`), sends 32 random bytes and reads the other's 32, and both seal from then on with `HKDF-SHA256(resume secret, 64 bytes, salt sharer's bytes then helper's, info "LetsControl v1 Resume")`, counters at zero. The sharer's page then restarts ICE (`restartIce`, a new offer over the new link) and the helper's answers it.
- The session stays if the picture flows again within 30 s of the failure, however it came back (`letsControl.connected`), else it ends as `lost`. Retries every 2 s while the relay is unreachable. Anything unexpected during a resume ends the session as `lost` rather than leaving it hanging, and a resume that finishes after its session ended only closes its link.
- Measured on 28 November 2026 across two networks (this PC and an Azure VM, route `srflx`): the VM's network adapter off for 20 s during a session; the helper retried every 2 s while offline, and both sides logged `Resumed The Session` 5 s after the sharer noticed, the picture flowing again with a 7 ms round trip.
- While the picture's link is `disconnected` or `failed` the sharer's bar turns its dot amber (`Sharing.Reconnecting`, logged `Lost The Picture's Link, Reconnecting`); once it is `connected` again the sharer tells the helper's page control and pause again (`setControl`, `setNotice`, logged `Got The Picture's Link Back`), since a message sent while the link was down may wait on SCTP's backoff long after the picture returned.
- An app that crashed or was closed without a goodbye closes its relay link first: the relay's `Ended` reaches the other side before its picture fails, so it ends about 16 s after the other went silent without a resume.

## Sealed Messages

Every message after the handshake is JSON, sealed:

| Kind | From | Fields | Meaning |
|---|---|---|---|
| `answer` | Sharer | `allowed`, `control` | The sharer's answer: `allowed` false is Deny, else `control` says Allow Control or View Only |
| `signal` | Both | `data` | WebRTC's own JSON from the page (`{description}` or `{candidate}`), forwarded as is |
| `resume` | Both | | The picture failed here, come back through `/resume` too |
| `bye` | Both | `reason` optional (`unanswered`) | The session ends, sent with the data channel's own `bye`, so it arrives while the picture's link is down |

## The Page

`wwwroot/JS/Session.js` holds one peer connection at a time, its channels, the helper's input and the status (`window.letsControl`); `wwwroot/JS/Picture.js` sends and shows the picture (`window.letsControlPicture`).

| Call | Side | What |
|---|---|---|
| `share(dotnet, ice, width, height)` | Sharer | The app already chose and captures the monitor; the page opens the peer connection, the `picture` channel at that size, a sendonly audio track for sound, the data channels `input` and `pointer`, and the offer; `true`, or `false` when no encoder takes the size |
| Messages `frame:slot:rate`, `still` | Sharer | Posted by the app (`PostWebMessageAsString`), not a script call: this shared buffer slot holds a frame at that frame rate, encoded unless paused or the line is full, then the slot is freed; `still` once nothing changed for 150 ms, which sharpens the last frame |
| `setPaused(paused)` | Sharer | Paused here first, so no frame, sharpening frame, cursor or sound is sent; the app stops capturing too; then the `status` message |
| `setSound(on)` | Sharer | Share Sound on or off, said in the `status` message; the sound itself arrives as `sound:rate:base64` messages of 32 bit stereo samples, written into the audio track |
| Messages `cursor:` and `shape:` | Sharer | The app's cursor position and each new cursor shape, forwarded to the helper (below) |
| `setNotice(notice)` | Sharer | `locked`, `prompt`, `asking`, `mouse` or nothing, in the `status` message |
| `restart()` | Sharer | `restartIce` and a new offer, after a resume |
| `connected()` | Both | Whether `connectionState` is `connected` |
| `view(dotnet, ice, allowed)` | Helper | Answers the offer, shows the `picture` channel's frames in `#remote-screen`, attaches input |
| `signal(json)` | Both | Applies a description or candidate, in order, through a promise queue: an answer never before its offer |
| `setControl(allowed)` | Sharer | Tells the helper whether its input counts now |
| `typeText(text)`, `key(code, down)`, `ask()` | Helper | Type Text, a key the app caught before Windows (`KeyboardCapture`), and Ask for Control, below; Ask gives the keyboard back to the picture |
| `muteSound(on)`, `focus()` | Helper | Mutes their sound here; puts the keyboard back on the picture after a title button or Type Text |
| `picture()` | Helper | The picture's size, the frames decoded since the last call and whether the sharer's link is slow, for the picture chips |
| `actualSize(on)` | Helper | One of their pixels per screen pixel (`data-actual`, the video sized to `videoWidth / devicePixelRatio`), or fitted; the keyboard goes back to the picture |
| `stop(reason)` | Both | Sends `bye` (with `unanswered` after the 30 minute check) on the data channel, then ends |
| `stats()` | Both | Codec, encoder, size, frame rate, frames, bytes, quantizer, bitrate target, carried rate, time in line, skipped frames, sound bytes, round trip, route, local address; for tests |
| `fullScreen()` | Helper | Full screen on the remote box, then `navigator.keyboard.lock()` and `Hold Esc to Leave Full Screen` over it for 3 s |

- The screen: the app's own Screen select (LetsClip's monitor select, `ScreenSelect`) names it, remembered in `settings.json` (`Screen`, the monitor's `\\.\DISPLAYx`), else the main monitor; the page never captures anything, and WebView2 refuses every capture it asks for (`ScreenCaptureStarting` cancelled). Until 29 November 2026 Chromium's picker named it and its track was stopped at once; the picker made its own graphics device, 0.3 s on a fresh driver and 5.3 s after a day of tests, and needed its notice hidden (round 11).
- Messages: the app posts frames, cursor, shapes and sound to the page with `PostWebMessageAsString`, and the page posts the helper's input to the app with `chrome.webview.postMessage("input:...")`, read in `MainWindow` (`WebMessageReceived`): one plain message each, where a script call or a Blazor interop call encoded twice and waited for a result. Blazor's own messages start `__bwv:` and both sides ignore everything else.
- Sound: Opus in stereo at 128 kbps (`stereo=1;sprop-stereo=1;maxaveragebitrate=128000` added to the Opus line of every offer and answer), played on the helper's side through an `Audio` element; WebView2 starts with `--autoplay-policy=no-user-gesture-required` so it plays without a click.
- Local addresses: WebView2 starts with `--disable-features=WebRtcHideLocalIpsWithMdns`, so host candidates carry the real address instead of an mDNS name that office Wi-Fi often cannot resolve. Candidates travel sealed and only after the yes, so the relay never sees them; the helper sees the screen anyway. Measured on 27 November 2026: route `host` with the laptop's own `192.168.0.186`.
- Connection states: `disconnected` makes the sharer let go of everything the helper held (`OnDropped`) and shows the helper `Waiting for Their Screen`; `failed` starts a resume (`OnFailed`); `closed` ends as `lost`. End reasons: `stopped` (this side), `bye` (the other side), `unanswered` (the sharer's 30 minute check), `lost` (no resume brought it back), `closed` (a data channel closed), `capture` (the app could not capture the screen, or no encoder works any more: `Could not capture your screen, try again`).

## The Picture

The app captures the shared monitor itself, the GPU encodes it, and it travels in order over a data channel on the same peer connection, since 28 November 2026, the owner's word: `Implement the new one entirely ... Consistency and stability is the most important here. I care most about source resolution consistency, bitrate consistency but also FPS, like 100 or 120 FPS, stable ... also delay, should be the minumum possible`, then `100 is also fine, as long as it makes sense and is the most stable, I don't like FPS drops for any reason`; on 29 November 2026 the monitor's own rate up to 100 replaced the fixed 100, and 120 was measured and refused (round 11). Classic Sharing, the way before it, was removed the same day (`Remove the fallback thing, just keep the now, new, default one`); its record is `Docs/Classic.md`.

- **The monitor's own rate up to 100 frames a second, always the screen's own size** (`PictureRate`): every refresh up to 100 Hz (60, 75, 90, 100); above it an even share when that keeps 90 or more (90 on 180 and 360 Hz), else 100 (120, 144, 165 and 240 Hz). 120 a second, which divides a 240 Hz monitor evenly, was tried on 29 November 2026 and measured worse: the game stage gave 62 to 91 fps a second at 43 to 67 ms and scrolling text 71 to 105, where 100 gives 98 to 100 at 34 to 35 ms on both, since the GPU's AV1 encoder at 1440 x 2560 keeps up with about 100. A screen that does not change sends nothing new, and the picture chip says `Still`.
- **Capture** (`Services/Picture/ScreenCapture`): Windows Graphics Capture of the chosen monitor, the pointer left out (it travels apart, below), no yellow border, windows kept out of captures (the bar, the frame, the question card) left out. Windows is asked for every refresh (`MinUpdateInterval` 1 ms) because it rounds a longer interval up to whole refreshes: asking for 8.3 ms on a 240 Hz monitor gave 94 a second. The app keeps the even pace itself: a frame counts once its time has come, a quarter frame early at most, and a whole frame behind restarts the pace. The capture item is held for the capture's life, since Windows stops a capture whose item was collected, silently. It starts as soon as the sharer said yes, while the connection is made, and frames are dropped until the channel is open. The graphics device, the converter and the shared buffers last for the window's life: Pause, Resume and another screen only close and open the capture session; a lost GPU (removed, hung or reset) restarts the whole capture on a new device instead of falling back to the CPU. Without a GPU (a virtual machine, a remote session) Windows' software renderer captures instead (`WARP`, 99 fps at 2.3 cores).
- **Conversion** (`GpuConverter`): the GPU's video processor turns each frame into NV12, BT.709 limited range, and one plain copy brings it back, 0.07 cores at 100 a second. Where the GPU cannot, the CPU does (`Nv12`, 8 ms a frame at 1440 x 2560 in Release, 20 ms in Debug). Fed RGB, Chromium's own conversion for GPU encoders came out at 23 dB; fed our NV12 the GPU's AV1 measures 53 dB at 30 Mbps on dense text.
- **Into the page** (`Desktop/Interop/PictureFeed`): three WebView2 shared buffers per size (`PostSharedBufferToScript`), each a busy byte then the picture; the capture fills a free one and posts `frame:slot:rate`, the page copies it into a `VideoFrame` and frees the slot. A slot the page never freed counts as free after half a second, so a lost message never stalls the picture. The page releases each buffer it replaces and all of them when the session ends (`releaseBuffer`). A buffer's address is read on the UI thread when it is made, since a shared buffer refuses any other thread. The feed runs while the session starts or is live and rests while paused (`MainWindow.ShowSharing`).
- **Encoding** (`Picture.js`): WebCodecs, the first of AV1 on the GPU, H.264 on the GPU and AV1 in software that `isConfigSupported` accepts at the screen's size; `latencyMode: "realtime"`, `bitrateMode: "quantizer"`, a quantizer chosen per frame, `contentHint: "text"` (screen content tools: half the bitrate and half the CPU for software AV1 at the same sharpness, no change on the GPU). H.264 on the GPU is accepted only with a frame rate of 60 or less, so it is told 60 and encodes 100 (98 to 100 fps, 33 ms). AV1 in software keeps an even 60 and never lets a frame wait for it, and a frame that takes it longer than one and a half frames makes the quality coarser, so a busy CPU costs detail, not delay (a game: 60 fps every second at 33 to 38 ms, 4.3 cores; text 60 fps, 28 ms, 2.2 cores). An encoder that fails gives way to the next one that fits, with a whole frame next, and the first one is tried again 10 s later, then 20, 40 and so on, so a passing GPU hiccup does not leave the session on a slower encoder; the last one failing twice ends the session as `capture`. No encoder at all at the screen's size says `This PC cannot send its screen, update its graphics driver`. Changing an encoder's bitrate mid stream would force a whole frame (1.3 MB at 1440 x 2560) every time, so the bitrate is steered through the quantizer instead.
- **Steady bitrate**: a target bitrate, 20 Mbps to start, 2 at least, 100 at most. Each frame's size against its share of the target (target over frames a second) moves the quantizer, finer when frames come out small, coarser when they come out big, between AV1 10 and 56 (H.264 14 and 48).
- **A still screen turns sharp**: 150 ms after the last change (the app's own timer posts `still`, up to three times, since a minimised page's timers wait a second), with the line empty and the link not full, the last frame is encoded once more at the sharpest step (AV1 6, H.264 10), or 12 steps finer than the current one on a link under 20 Mbps, so text that arrived coarse during a scroll or on a slow link settles sharp; it steers nothing and is skipped while paused.
- **The cursor travels apart** (`Desktop/Interop/CursorFeed`): every 4 ms the app reads the cursor (`GetCursorInfo`) and posts its position as a share of the screen when it changed, and each new shape once as a PNG with its hotspot, drawn on black and on white so its transparency is exact (inverting pixels, like the text cursor, show black). The page sends positions on `pointer` (numbered, a late one dropped) and each shape on `input` before its first use. The helper's page draws it over the picture at the picture's scale (`.remote-cursor`); in control their own pointer wears the same shape (CSS `cursor`) and the drawn one hides while they move it, so it never lags behind their hand. A moving cursor no longer costs a frame; the capture leaves it out. Paused, nothing is read or sent.
- **The link**: every quarter second the time the line in front of the channel represents (bytes waiting over the rate the link carried) is compared with fixed limits: over 20 ms on average, or any frame skipped for it, means the link is full, and the target becomes nine tenths of what it carried; under 8 ms lets the target climb by 15%, never past one and a half times what the link carried. A frozen link carries nothing, so its old rate is kept for when it comes back. Limits that follow the target or the frame size were tried first and fed back into themselves: the target collapsed to 2 Mbps and stayed there after a freeze, or settled at 20 to 40 Mbps on a fast link.
- **Nothing queues**: a frame is skipped when the line holds more than 50 ms, or the encoder is still busy (with one frame on the GPU, with any in software), so the delay never grows with a slow link: the quality gives first, then the frame rate.
- **Where the delay goes**, measured with a time stamp at every step: the screen to the app under 1 ms, conversion 1 ms, into the page under 1 ms, the GPU's encoder 13 to 17 ms (a fixed 13 ms whatever the frame rate, the frame moving into Chromium's GPU process included), the channel 1 to 2 ms, decoding under 1 ms: 17 to 18 ms from the screen presenting a frame to the helper decoding it, the rest of the 34 ms is each monitor's refresh. WebView2's own texture path into a page, which would save the move, exists only in prerelease builds (`TextureStream`).
- **Input under a full picture**: the helper's pointer reaches the sharer's cursor in 6 ms (median, 8 ms at the 95th) while a game sends 58 Mbps, 3 ms on a still screen, Classic Sharing 7; the channels are separate SCTP streams, so input never waits behind picture data. Data channel priorities (`RTCDataChannelInit.priority`) are not supported by this WebView2.
- **Sound** (`Services/Sound/SoundCapture`, round 11): Share Sound, off at the start of every session, reads what plays on the sharer's default speakers (WASAPI loopback, 48 kHz floats, the first two channels) every 10 ms and posts it to the page, which writes it into the audio track: Opus, stereo, 128 kbps, through WebRTC's own jitter buffer. It stops while paused and whenever the switch is off. The helper sees Mute Their Sound while it is shared. Measured: 16 KB a second on the helper's side.
- **Slow**: more than 10 frames skipped in a second, or the target under 5 Mbps, counts as slow; three slow seconds show `Slow Network` to the helper, three fine ones clear it.
- **The helper** (`Picture.js`): a header then 64 KB pieces make a frame; `VideoDecoder` with `optimizeForLatency` (without it dav1d holds 50 ms of frames) writes each frame into a `MediaStreamTrackGenerator` the same `<video>` shows, the newest only, so input, sizes, chips and the pause blur work unchanged. A decoder error drops it and asks for a whole frame (`refresh`); a decoder more than three frames behind skips to the next whole frame the same way, so a slow PC on the helper's side never builds delay. The sharer answers `refresh` once a second at most, so the helper asks again each second for as long as it waits; a first version asked once, and a refused ask left a helper whose window had been minimised waiting for good (caught by the edge pass).
- **When things break**: a frozen or changed network resumes as before (`Resuming After A Network Change`) and the picture goes on from where it was; thirty frames in a row failing to read, or the monitor unplugged, restart the capture, three times a minute at most, then the session ends with `Could not capture your screen, try again` (`Sharing.CaptureLostAsync`).
- **Measured on 28 November 2026**, both copies on this PC sharing the 1440 x 2560 portrait monitor (240 Hz), each run 10 s after 3 s of warm up on a stage drawing a time code the helper reads off every frame (`Docs/Verify.md`); a 15 Mbps link made by draining the `picture` channel at that rate (Classic Sharing's encoder capped to the same), a freeze by suspending the sharer's network service for 1.5 s:

| Scenario | The picture | Classic Sharing, before its removal |
|---|---|---|
| Video, fast link | 97 to 100 fps each second, 38 ms, 29 to 37 Mbps, 1.2 cores | 59 to 60 fps, 58 ms, 1.9 cores |
| Game (fast pan, zoom, spinning shapes), fast link | 99 to 100 fps, 34 ms, 53 to 63 Mbps, 1.2 cores | 49 to 54 fps, 91 to 108 ms, 3.3 cores |
| Scrolling text, fast link | 99 to 100 fps, 37 ms, 15 Mbps | 57 to 60 fps, 87 to 103 ms |
| Still page with typing | 33 ms, 0.1 Mbps | 62 ms |
| Scrolling text, 15 Mbps | 96 to 100 fps, 34 to 46 ms | 59 to 60 fps, 83 to 91 ms |
| Video, 15 Mbps | 83 to 100 fps, 38 to 43 ms | 57 to 60 fps, 66 to 70 ms |
| Game, 15 Mbps | 74 to 85 fps, 51 to 71 ms, the coarsest step | 51 to 56 fps, 87 to 91 ms |
| 1.5 s network freeze | 0 for the freeze, 99 to 100 fps the second after | the same dip, then 60 |

- **Ten minutes of a game**: 96 to 101 fps every one of the 600 seconds, 33 to 35 ms throughout, 51 to 68 Mbps, the sharer's memory 706 MB then 643 and the helper's 572 then 594 over four minutes: nothing builds up, nothing slows down while the sharer's window sits minimised.
- **A real resolution change** (edge case 44, 1440 x 2560 to 1080 x 1920 and back): new slots at the new size, the picture and clicks follow.
- **Not measured yet**: real packet loss and jitter (Windows drops no packets on purpose without a third party driver such as WinDivert's, which this PC does not install unattended; the picture's channel is reliable, so a lost packet costs a retransmit of about one round trip rather than a broken frame), Intel and NVIDIA GPUs, a 4K screen, the laptop, and a Release build in daily use. On a still page the picture reads 32.5 dB of brightness against Classic Sharing's 33.7: the GPU samples colour more coarsely, a faint fringe on coloured text.
- **Why this way**, the other ways measured the same day (the owner: `I mean WHOLE different ways of screensharing, like whatever it can be`): Classic Sharing tops out at 60 frames a second and its encoder's finest step; the GPU's encoders through WebRTC are not offered; lossless tiles like VNC need 120 to 450 Mbps for scrolling text and 950 to 1800 for video; Windows' own RDP sharing engine (Remote Assistance's `RDPSession`) is pixel perfect while still but 21 to 22 frames a second in motion and has no way through NAT; AV1 4:4:4 in software is truer in colour, which the owner does not mind. The picture's colour is half resolution like Classic Sharing's.

## The Helper's Input

- Sent only while control is allowed and not paused, and the sharer checks again (`Sharing.OnInput` injects only while live, allowed, not paused and not in the second after the sharer's own mouse moved, whatever the helper's page claims). Held back by the sharer's own mouse, the helper sees `Waiting for Their Mouse` until it rests. A click, wheel, key or typed text aimed at LetsControl's own window (the restored main window, its pages) is refused (`InputInjector.ReachesThisApp`), so a helper in control can never press the Screen select, Allow Control or the like; the bar, frame and dot are tool windows that handle the helper's clicks themselves.
- The sharer's page passes input on at a limit: moves and points 500 a second at most, everything else 200, and `refresh` once a second; a modified helper app flooding the channels never slows the sharer's window or bar. Counted, never timed: the sharer's window is minimised during a session, and Chromium delays a hidden page's timers to a second, which made a first try that held moves back 4 ms lag a second behind (round 11's edge pass caught it).
- Two data channels: `input`, reliable and ordered, for clicks, keys, text and everything else, and `pointer`, unordered with no retransmits (`maxRetransmits: 0`), for moves and the watching dot, so a lost packet never holds the pointer back. Every pointer message is numbered (`n`); the sharer's page drops a move or point older than the newest move, point or click it applied, so a late move never undoes a newer one or a click.
- Messages, positions as shares 0 to 1 of the picture, the letterbox bars counting as edges:

| Kind | Fields |
|---|---|
| `move` | `x`, `y`, `n`; one per animation frame at most, on `pointer` |
| `point` | `x`, `y`, `n`, or `hidden`; the same while only watching, shown as a dot on the sharer's screen |
| `down`, `up` | `button` (0 left, 1 middle, 2 right, 3 back, 4 forward), `x`, `y`, `n` |
| `wheel` | `deltaX`, `deltaY` in Windows units (lines times 40, pixels times 1.2, vertical negated); at most 10 notches a message; while only watching the wheel scrolls Actual Size on the helper's side instead |
| `key` | `code` (`KeyboardEvent.code`), `down` |
| `text` | `text`, typed as characters, 2000 at most |
| `ask` | Asks for control while only watching |
| `control` | `allowed`, sharer to helper |
| `status` | `paused`, `notice` (`locked`, `prompt`, `asking`, `mouse` or nothing), `slow`, `sound`, sharer to helper |
| `cursor` | `x`, `y`, `shape`, `shown`, `n`, sharer to helper, on `pointer` |
| `shape` | `id`, `url` (a PNG data URL), `x`, `y` (the hotspot), `width`, `height`, sharer to helper |
| `bye` | `reason` optional, either way |
| `refresh` | Helper to sharer: send a whole frame, the decoder lost its place |

- Keys go by set 1 scan code, so the sharer's own keyboard layout applies, like RDP: 104 codes, extended ones as `0xE0xx`; Pause and Num Lock share a scan code and go by virtual key. Held keys and buttons are remembered and released when control is taken back, the sharer pauses or moves their own mouse, the link drops or the session ends (`InputInjector.ReleaseAll`); leaving the helper's window releases everything it held. Every key goes to their PC while the helper is in control and their picture has the keyboard in the helper's window in front: the helper's app hooks the keyboard (`KeyboardCapture`, `WH_KEYBOARD_LL`, installed only while `Controlling.KeysCaptured`, which is false while paused or reconnecting, and installed afresh each time it is set, since Windows drops a hook that once answered too slowly) and sends each key, the Windows keys, Alt+Tab, Alt+Esc, Ctrl+Esc and Alt+F4 included, straight to the page (`letsControl.key`), so Windows never acts on them; the page keeps one list of held keys for both paths. Escape in Full Screen still reaches Chromium, which leaves full screen when it is held. Ctrl+Alt+Del and Win+L stay the helper's own, as Windows keeps them from every app. A key carrying LetsControl's marker passes untouched, so a copy sharing and helping on one PC never catches its own injected keys. The hook goes the moment the picture loses focus, control is taken back, the window goes behind another or the session ends; it never logs a key. The owner's word of 28 November 2026: `I definitely do not like that I have to press a button "Alt+Tab" and whatever others separately in my app instead of the screenshare taking all control`, so the Keys menu (Windows Key, Alt+Tab, Alt+F4) went. Alt+F4 in the helper's window while only watching is swallowed too (`MainWindow`), so it never closes their own LetsControl.
- Type Text types each character with `KEYEVENTF_UNICODE` (Enter for a new line, Tab for a tab, returns dropped), after letting go of every held key, so it reads the same on any keyboard layout. The sharer logs how many characters, never which.
- Every input LetsControl sends carries `InputInjector.Marker` (`0x4C435254`) in `dwExtraInfo`. The bar reads raw mouse input (`RegisterRawInputDevices`, `RIDEV_INPUTSINK`): a move or click without the marker is the sharer's own, and holds the helper's input back for a second (`Sharing.OnSharerInput`). Raw keyboard input is not read, which security tools would take for a keylogger.
- A share becomes a pixel of the shared monitor (`InputInjector.PixelOf`), then 0 to 65535 over the whole virtual desktop (`MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`), aimed at the pixel's middle so either rounding Windows uses lands on it; the self test checks every pixel at 1366, 1920, 3840 and 5760. Measured on 26 November 2026 within 2 px on the 2560 x 1440 monitor and on the rotated 1440 x 2560 one at (2560, -510), on 27 November within 1 px on the work laptop's 1920 x 1080 screen at 125%.
- Which monitor: the one chosen in the app, found among `EnumDisplayMonitors` by its `\\.\DISPLAYx` name (`ScreenMap.Named`), else the main one; each monitor's own name and refresh rate come from Windows' display configuration (`QueryDisplayConfig`, `DisplayConfigGetDeviceInfo`), like LetsClip's. The process is per monitor aware, so every size is in real pixels. When Windows changes a size, scale or layout (`SystemEvents.DisplaySettingsChanged`), the sharer measures the screen again half a second later (`Sharing.Remap`) and the capture, bar and frame follow.
- Windows quietly refuses input into apps running as administrator and the secure desktop (UAC); LetsControl has no service to get around that, by design. Each second the sharer checks the input desktop (`InputDesktop.IsDefault`) and listens for the lock screen (`SystemEvents.SessionSwitch`), and tells the helper why the picture stopped.

## States And Limits

| Sharer (`ShareState`) | Meaning |
|---|---|
| `Off` | Allow Control is not open |
| `Connecting` | Reaching the relay for a code |
| `Offline` | The relay could not be reached: retried every 10 s or on Try Again |
| `Outdated` | The relay refused this version: the update panel, until LetsControl closes |
| `Waiting` | The code is shown |
| `Asking` | The consent dialog is up, 2 minutes at most (unanswered says Deny), the window brought to the front |
| `Starting` | Capturing and connecting, 30 s at most |
| `Live` | Sharing: the window minimises, the bar and frame show, the taskbar button is red |

| Helper (`ControlState`) | Meaning |
|---|---|
| `Off` | The code field |
| `Connecting` | Joining and checking the code |
| `Waiting` | Waiting for the answer, as long as it takes, Cancel available |
| `Starting` | Waiting for the sharer's offer, then connecting, 30 s at most |
| `Live` | Their screen fills the page |

- Every 30 minutes of a live session the bar's second button becomes a lit Keep Sharing (its automation status `Sharing stops in a minute`), and the helper sees `Waiting for Them to Keep Sharing`; unanswered, sharing stops on both sides with `Sharing stopped, nobody said to keep going`.
- Paused (the bar's Pause or the Pause Sharing switch): no frame leaves, the helper's input is dropped, their dot hides, and the helper sees their last picture blurred under `Paused`. Only the sharer resumes it.
- Asking for control lights the bar's Allow Control up (its automation status `They are asking for control`) for a minute or until control is given; the helper's button waits 10 s before it can ask again.
- Closing the window during a session says goodbye first, waiting 2 s at most.
- The helper's own stop says nothing: Disconnect, the window closed or the page gone, at any moment. The sharer's Stop Sharing does say `You stopped sharing`, since its window comes forward after it.
- A session ended on purpose and one whose connection failed read differently: the page's `bye` and a closed channel are the other side leaving, `lost` is the connection failing and not coming back within 30 s, or the other app gone (about 16 s after it went silent).
- The page gone ends the session quietly on its side: a WebView2 renderer crash reloads the page, and a crash of the whole WebView2 browser replaces it with a new one on Allow Control (`MainWindow.ReplacePageAsync`). Each side says goodbye over the relay before its page's run stops (`Sharing.LeaveAsync`, `Controlling.StopAsync`), since stopping cancels the relay link's pending receive, which closes it; the other side reads `They stopped sharing` or `They disconnected` within about 4 s, and the side whose page died says nothing.
- Measured on 26 November 2026 on the gaming PC: the consent dialog 0.36 to 0.42 s after Connect, the picture about 1.0 to 1.1 s after the answer, on one PC and across two networks alike; on 27 November on the work laptop through Azure 1.2 s and 1.4 s.

## What People Are Told

Every snackbar, by side and moment; all but the two from Copy Code are also logged as `Said "..."`:

| Side | When | Says |
|---|---|---|
| Sharer | A wrong code was entered, or a join never proved one | `Someone entered a wrong code, so you have a new one` (warning) |
| Sharer | The helper left while the dialog was up | `They left before you answered` |
| Sharer | The page could not offer | `Could not share your screen, try again` (error) |
| Sharer | No encoder takes the screen's size | `This PC cannot send its screen, update its graphics driver` (error) |
| Sharer | The helper left while connecting | `They left before the session started` (warning) |
| Both | No connection within 30 s | `Could not connect, check the internet on both PCs` (warning) |
| Sharer | The session ended by Stop Sharing | `You stopped sharing` |
| Both | Nobody answered the 30 minute check | `Sharing stopped, nobody said to keep going` |
| Sharer | The helper disconnected or closed LetsControl | `They disconnected` |
| Both | The connection failed and did not come back | `Lost the connection, check the internet on both PCs` (warning) |
| Sharer | The code was copied | `Copied, paste it anywhere with Ctrl+V` (success), or `The clipboard is busy, try again` (warning) |
| Helper | Connect or Enter with fewer than 9 digits | `Enter all 9 digits of their code` (warning) |
| Helper | No such room | `Nobody is waiting with this code, ask them to read it again` (warning) |
| Helper | More than 10 joins a minute from this address | `Too many tries, wait a minute and try again` (warning) |
| Helper | The code was wrong | `Wrong code, ask them for the new one on their screen` (warning) |
| Helper | The sharer never finished the handshake | `Could not connect, check the internet on both PCs` (warning) |
| Helper | The sharer said Deny or never answered | `They chose not to share their screen` |
| Helper | The sharer closed LetsControl while asked | `They closed LetsControl before answering` |
| Helper | The sharer stopped while connecting | `They stopped before the session started` (warning) |
| Helper | The relay could not be reached | `Could not reach the server, check your internet` (error) |
| Helper | Anything unexpected | `Could not show their screen, try again` (error) |
| Helper | Control given or taken back | `They gave you control`, `They took back control` |
| Helper | The sharer stopped or closed LetsControl | `They stopped sharing` |

Over the helper's picture, a glass chip (`data-notice`): `Waiting for Their Screen` (the link dropped), `Paused`, `Waiting for Them to Unlock`, `Waiting for a Windows Prompt`, `Waiting for Them to Keep Sharing`, `Waiting for Their Mouse`, in that order of precedence. Entering full screen shows `Hold Esc to Leave Full Screen` at the top for 3 s (`data-hint`).
