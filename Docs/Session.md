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

## WebRTC In The Page

`wwwroot/JS/Session.js`, one peer connection at a time, `window.letsControl`:

| Call | Side | What |
|---|---|---|
| `share(dotnet, ice)` | Sharer | `getDisplayMedia` (below), the track to a `sendonly` transceiver, the data channels `input` and `pointer`, the offer; returns `{ id, width, height }` or `null` |
| `switchScreen()` | Sharer | Chromium's picker again; a whole screen picked replaces the track (`replaceTrack`, no renegotiation), the old screen stays until then |
| `size()` | Sharer | The shared screen's size now, for `RemapAsync` after Windows changed it |
| `setPaused(paused)` | Sharer | `replaceTrack(null)` before saying so, so no frame leaves once paused; then the `status` message |
| `setNotice(notice)` | Sharer | `locked`, `prompt`, `asking` or nothing, in the `status` message |
| `restart()` | Sharer | `restartIce` and a new offer, after a resume |
| `connected()` | Both | Whether `connectionState` is `connected` |
| `view(dotnet, ice, allowed)` | Helper | Answers the offer, shows the track in `#remote-screen`, attaches input |
| `signal(json)` | Both | Applies a description or candidate, in order, through a promise queue: an answer never before its offer |
| `setControl(allowed)` | Sharer | Tells the helper whether its input counts now |
| `typeText(text)`, `key(code, down)`, `ask()` | Helper | Type Text, a key the app caught before Windows (`KeyboardCapture`), and Ask for Control, below |
| `picture()` | Helper | The picture's size and the frames decoded since the last call, for the picture chip |
| `actualSize(on)` | Helper | One of their pixels per screen pixel (`data-actual`, the video sized to `videoWidth / devicePixelRatio`), or fitted |
| `stop(reason)` | Both | Sends `bye` (with `unanswered` after the 30 minute check) on the data channel, then ends |
| `stats()` | Both | Codec, encoder, decoder, hardware, size, fps, frames, bytes, quality limitation, round trip, route, local address |
| `fullScreen()` | Helper | Full screen on the remote box, then `navigator.keyboard.lock()` |

- Capture: `getDisplayMedia({ video: { displaySurface: "monitor", frameRate: 120 }, audio: false, selfBrowserSurface: "exclude", surfaceSwitching: "exclude", monitorTypeSurfaces: "include" })`. A window or tab picked is refused and asked again, three times at most, with `Pick a whole screen so they can help you`. `contentHint = "detail"` turns on screen content coding. The helper leaving while the picker is open is noticed after the pick: nothing is offered and the capture stops (`stopping`), and `ScreenCaptureStarting` refuses a capture asked once they left (`MayCapture`); it fires as the picker opens, so a leave during the pick is the page's to catch (measured on 28 November 2026).
- The frame rate, measured on 26 November 2026 on a 2560 x 1440 240 Hz monitor across two networks: WebView2 never captures more than 60 a second, whatever the monitor or the capture path (Windows Graphics Capture and DXGI alike). Asking for exactly 60 paces the capture at 60 and misses frames (57.4 average); asking for 120 lets it run at its ceiling, a steady 59.9 to 60.0. The sender's `maxFramerate` is 120 for the same reason: Chromium's limiter drops frames whenever its running estimate passes the cap, so a cap of 60 gave 57.4 and 61 gave 58.3. Asking nothing gives Chromium's default 30.
- Sending: codec order AV1, VP9, H.264, VP8 on both sides (the helper's answer decides, so it sets the same order), `degradationPreference = "maintain-resolution"` (text stays sharp, a busy link lowers the frame rate instead), `maxBitrate` 30 Mbps, and the sharer adds `x-google-start-bitrate=10000` and `x-google-max-bitrate=30000` to the helper's answer before applying it (`quickStart`), so the encoder starts at 10 Mbps instead of a few hundred kilobits and climbs from there (Picture Fidelity, below).
- Local addresses: WebView2 starts with `--disable-features=WebRtcHideLocalIpsWithMdns`, so host candidates carry the real address instead of an mDNS name that office Wi-Fi often cannot resolve. Candidates travel sealed and only after the yes, so the relay never sees them; the helper sees the screen anyway. Measured on 27 November 2026: route `host` with the laptop's own `192.168.0.186`.
- The size returned is the first captured frame's (`ImageCapture.grabFrame`, a second at most, else the track's settings): `getSettings` sometimes reported 2560 x 2560, every screen's largest sides, which pointed input at the wrong monitor before 26 November 2026.
- Measured at 2560 x 1440 with motion, across two networks: AV1 (libaom, software) 60 fps, 2.3 Mbps, about half of one core of the 7800X3D; VP9 57 fps at 3.1 Mbps and 56%; H.264 on the RX 9070 XT (`AMDh264Encoder`) 57 fps at 9.8 Mbps and 73%, so AV1 stays first. A still desktop sends only a few frames a second: frames come only when the screen changes.
- Connection states: `disconnected` makes the sharer let go of everything the helper held (`OnDropped`) and shows the helper `Waiting for Their Screen`; `failed` starts a resume (`OnFailed`); `closed` ends as `lost`. End reasons: `stopped` (this side), `bye` (the other side), `unanswered` (the sharer's 30 minute check), `lost` (no resume brought it back), `closed` (the data channel closed).

## Picture Fidelity

Measured on 28 November 2026 on the gaming PC, sharing the 1440 x 2560 portrait monitor at 125% with both copies on it, the helper's window kept out of captures (`LETSCONTROL_HIDE_WINDOW`): a test window of small coloured text and thin lines, still or scrolling every frame, the real screen grabbed with `CopyFromScreen` and the helper's decoded frame read from its `<video>` through a canvas, compared pixel for pixel in brightness (Y) and colour (Cb, Cr). The owner's question: `it acts like it's showing full resolution and 60 FPS all the time, but it really isn't, right? ... is there no way to cleanly, consistently send the source resolution and 60 FPS stable?`

- **Resolution**: always the screen's own, never scaled on the way (1440 x 2560 and 2560 x 1440 decoded, `maintain-resolution`). A picture fitted into a smaller window is scaled down on the helper's side only; Actual Size and Full Screen on a monitor of the same size show it one to one.
- **Frame rate**: with the screen changing every frame, 59.3 captured, 59.1 encoded and 59.3 shown, nothing discarded, for 30 s; WebView2 captures at most 60. A still screen sends only what changes (about 40 kbps), so a low count then loses nothing; the picture chip says `Still`.
- **Where detail goes**: Chromium's screen capture hands WebRTC I420 frames (half resolution colour, limited range, BT.601), read with `MediaStreamTrackProcessor`. The captured frame itself already measures Y 44.2 dB and colour 27.5 dB against the real screen: ClearType's coloured fringes are averaged away before any encoder sees them. The encoder then costs about 3 dB of brightness (Y 41.1 dB on dense small text), which looks identical at three times zoom. Neither a higher bitrate nor a 10 Mbps start changes a still picture's 41.1 dB: the encoder is at its finest step.
- **Codecs on the still pattern**: AV1 (libaom) 41.1 dB from the first second, then about 40 kbps; VP9 starts at 34 dB and takes about 12 s to reach 41, falling to 3 fps; H.264 on the RX 9070 XT (`AMDh264Encoder`) 42.0 dB but keeps sending 5 Mbps on a still screen. AV1 stays first. WebView2 158 sends only AV1 profile 0, VP9 profiles 0 and 2 and H.264 up to High: every one 4:2:0; AV1 profile 1, VP9 profiles 1 and 3 and H.264 High 4:4:4 are receive only. Hardware AV1 exists for WebCodecs on the RX 9070 XT but WebRTC keeps libaom whatever feature switch was tried, and H.265 is not offered for WebRTC.
- **Motion was the blur**: text scrolling every frame needs more than the old 8 Mbps cap, and at the cap AV1's quantiser sat at 80 to 100 of 255; with a 30 Mbps cap it fell slowly to 74 as the estimate climbed, and with the 10 Mbps start it is 40 within 6 s, at 15 to 18 Mbps, still 58.6 to 59 fps, about 1.2 cores of the 7800X3D for LetsControl and its WebView2. A slower link still decides: congestion control lowers the rate, and `maintain-resolution` keeps text sharp by lowering the frame rate first.
- **Not done, on purpose**: re-sending still frames to show a constant 60 only spends CPU and changes nothing on screen; a full colour picture would need LetsControl's own capture, encoder and transport in place of WebRTC (congestion control, loss recovery, NAT traversal), a rewrite traded against stability.

## The Helper's Input

- Sent only while control is allowed and not paused, and the sharer checks again (`Sharing.OnInput` injects only while live, allowed, not paused and not in the second after the sharer's own mouse moved, whatever the helper's page claims).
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
| `status` | `paused`, `notice` (`locked`, `prompt`, `asking` or nothing), sharer to helper |
| `bye` | `reason` optional, either way |

- Keys go by set 1 scan code, so the sharer's own keyboard layout applies, like RDP: 104 codes, extended ones as `0xE0xx`; Pause and Num Lock share a scan code and go by virtual key. Held keys and buttons are remembered and released when control is taken back, the sharer pauses or moves their own mouse, the link drops or the session ends (`InputInjector.ReleaseAll`); leaving the helper's window releases everything it held. Every key goes to their PC while the helper is in control and their picture has the keyboard in the helper's window in front: the helper's app hooks the keyboard (`KeyboardCapture`, `WH_KEYBOARD_LL`, installed only while `Controlling.KeysCaptured`) and sends each key, the Windows keys, Alt+Tab, Alt+Esc, Ctrl+Esc and Alt+F4 included, straight to the page (`letsControl.key`), so Windows never acts on them; the page keeps one list of held keys for both paths. Escape in Full Screen still reaches Chromium, which leaves full screen when it is held. Ctrl+Alt+Del and Win+L stay the helper's own, as Windows keeps them from every app. A key carrying LetsControl's marker passes untouched, so a copy sharing and helping on one PC never catches its own injected keys. The hook goes the moment the picture loses focus, control is taken back, the window goes behind another or the session ends; it never logs a key. The owner's word of 28 November 2026: `I definitely do not like that I have to press a button "Alt+Tab" and whatever others separately in my app instead of the screenshare taking all control`, so the Keys menu (Windows Key, Alt+Tab, Alt+F4) went. Alt+F4 in the helper's window while only watching is swallowed too (`MainWindow`), so it never closes their own LetsControl.
- Type Text types each character with `KEYEVENTF_UNICODE` (Enter for a new line, Tab for a tab, returns dropped), after letting go of every held key, so it reads the same on any keyboard layout. The sharer logs how many characters, never which.
- Every input LetsControl sends carries `InputInjector.Marker` (`0x4C435254`) in `dwExtraInfo`. The bar reads raw mouse input (`RegisterRawInputDevices`, `RIDEV_INPUTSINK`): a move or click without the marker is the sharer's own, and holds the helper's input back for a second (`Sharing.OnSharerInput`). Raw keyboard input is not read, which security tools would take for a keylogger.
- A share becomes a pixel of the shared monitor (`InputInjector.PixelOf`), then 0 to 65535 over the whole virtual desktop (`MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`), aimed at the pixel's middle so either rounding Windows uses lands on it; the self test checks every pixel at 1366, 1920, 3840 and 5760. Measured on 26 November 2026 within 2 px on the 2560 x 1440 monitor and on the rotated 1440 x 2560 one at (2560, -510), on 27 November within 1 px on the work laptop's 1920 x 1080 screen at 125%.
- Which monitor: Chromium names the captured monitor `screen:N:0`, N its `EnumDisplayDevices` index; `ScreenMap.Find` turns N into `\\.\DISPLAYx`, finds it among `EnumDisplayMonitors` and checks the size (rotation allowed). The named device wins unless another monitor has the size and it does not; when no monitor has the size (a bogus size), the name wins; else the one monitor of that size, else the main one. The process is per monitor aware: unaware, a 125% screen reports a scaled size and the size check would pick another monitor of the same pixels. When Windows changes a size, scale or layout (`SystemEvents.DisplaySettingsChanged`), the sharer measures the screen again half a second later (`RemapAsync`) and the bar and frame follow.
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
| `Starting` | Capturing and connecting, 30 s at most; the only state in which a capture is allowed (`MayCapture`), besides Switch Screen's picker |
| `Live` | Sharing: the window minimises, the bar and frame show, Chromium's own notice is hidden, the taskbar button is red |

| Helper (`ControlState`) | Meaning |
|---|---|
| `Off` | The code field |
| `Connecting` | Joining and checking the code |
| `Waiting` | Waiting for the answer, as long as it takes, Cancel available |
| `Starting` | Waiting for the sharer's offer as long as it takes (with several monitors they pick one in Chromium's picker first), then connecting, 30 s at most; Disconnect available throughout |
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
| Sharer | A window or tab was picked | `Pick a whole screen so they can help you` (warning) |
| Sharer | The page could not capture or offer, or switch screens | `Could not share your screen, try again` (error) |
| Sharer | The picker was cancelled | `Nothing was shared` |
| Sharer | The helper left while connecting | `They left before the session started` (warning) |
| Both | No connection within 30 s | `Could not connect, check the internet on both PCs` (warning) |
| Sharer | The session ended by Stop Sharing | `You stopped sharing` |
| Both | Nobody answered the 30 minute check | `Sharing stopped, nobody said to keep going` |
| Sharer | The helper disconnected or closed LetsControl | `They disconnected` |
| Both | The connection failed and did not come back | `Lost the connection, check the internet on both PCs` (warning) |
| Sharer | The code was copied | `Copied, paste it anywhere with Ctrl+V` (success), or `The clipboard is busy, try again` (warning) |
| Helper | Fewer than 9 digits | `Enter all 9 digits of their code` (warning) |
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

Over the helper's picture, a glass chip (`data-notice`): `Waiting for Their Screen` (the link dropped), `Paused`, `Waiting for Them to Unlock`, `Waiting for a Windows Prompt`, `Waiting for Them to Keep Sharing`, in that order of precedence.
