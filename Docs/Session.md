# LetsControl, The Session

How a session runs from code to end: the code, the relay protocol, the handshake, the sealed messages, WebRTC, the page's API, the helper's input, the states and every limit. Read before touching `Session`, `Input`, `Session.js` or the relay. Part of `CLAUDE.md`, its rules bind the same way.

## The Code

- Nine digits read aloud in threes, `482 913 275` (`SessionCode.Format`): the first three are the relay's room (100 to 999, picked at random by the relay), the last six the secret the relay never sees, from `RandomNumberGenerator.GetInt32` (`SessionCode.Create`).
- Parsing keeps digits only, so `482-913-275` and `482 913 275` read the same (`SessionCode.Digits`), and the field takes 20 characters so a code pasted with spaces or a word around it still fits; a code needs at least nine digits, and anything before the last six is the room (`RoomOf`), so a four digit room would still work if the relay ever grows one.
- A code works once: the relay allows one join per room ever, and a wrong code burns it on both sides. The sharer then gets a new one with the warning `Someone entered a wrong code, so you have a new one`; the helper's field clears once a code was used (`Controlling.ConnectAsync` returns whether the join went through).
- A code waits 30 minutes for its helper; the relay then closes the room with `Expired` and the app shows a fresh one.

## The Relay Protocol

- The sharer opens `wss://<relay>/host` and gets a text message `{"room":"482","ice":[...]}`; the helper opens `/join/482` and gets `{"ice":[...],"peer":true}`, and only then the sharer gets `{"peer":true}`. A room that does not exist or was joined before answers 404, which the helper shows as `Nobody is waiting with this code, ask them to read it again`.
- After pairing both apps send only binary messages, sealed (below), which the relay passes to the other side unread. Text after pairing, anything before it, or a message over 64 KB ends the link.
- Either side leaving ends both: the relay closes the other with `Ended`.
- The relay link stays open for the whole session, carrying late ICE candidates, and closes when the session ends. A relay closing during a live session is ignored, so sessions survive relay restarts; before a session is live it means the other side left. Until 26 November 2026 each side dropped the link the moment its own connection came up, and the other side, still connecting, could read that as `left` and end a session that was about to start.
- `Peer` limits: 15 s to connect, 30 s for the handshake, keep alive every 20 s, 64 KB per message. `wss://` is required unless the relay is this PC or a private LAN address (10/8, 172.16/12, 192.168/16), else `InsecureServerException`.

## The Handshake

- J-PAKE (RFC 8236) from BouncyCastle 2.7.0 (`JPakeParticipant`, `NIST_3072`, SHA-256), participant ids `sharer` and `helper`, all three rounds over the relay (`SecureChannel.AgreeAsync`). Round 3, the key confirmation, is the only step that tells a wrong code apart; any failure in any round becomes `WrongCodeException`.
- Each round's payload is a JSON array: the participant id, then each `BigInteger` as base64 of its signed bytes (`ToByteArray()`), since a MAC tag is negative about half the time and an unsigned encoding would fail key confirmation at random.
- The keying material goes through `HKDF-SHA256(unsigned 384 bytes, 64 bytes, no salt, info "LetsControl v1")`: bytes 0 to 32 seal sharer to helper, 32 to 64 helper to sharer, so a nonce never repeats under one key.
- Sealed messages are `AesGcm` with 16 byte tags and a counter nonce (4 zero bytes then the 8 byte big endian counter). `Open` takes only the exact next counter, so a replayed, dropped, reordered or changed message fails. Sealing happens inside the send lock, so nonces leave in order.
- The math runs on a pool thread (`Peer.VerifyAsync`) so the window never waits on it; the whole handshake and the dialog took 0.36 to 0.42 s on 26 November 2026. The Debug self test pairs two in-memory sides (same code talks both ways, a replay is refused, a wrong code fails on both); it runs from `App`, never a static constructor, whose two sides would deadlock waiting for it (found in round 1).

## Sealed Messages

Every message after the handshake is JSON, sealed:

| Kind | From | Fields | Meaning |
|---|---|---|---|
| `answer` | Sharer | `allowed`, `control` | The sharer's answer: `allowed` false is Deny, else `control` says Allow Control or View Only |
| `signal` | Both | `data` | WebRTC's own JSON from the page (`{description}` or `{candidate}`), forwarded as is |

## WebRTC In The Page

`wwwroot/JS/Session.js`, one peer connection at a time, `window.letsControl`:

| Call | Side | What |
|---|---|---|
| `share(dotnet, ice)` | Sharer | `getDisplayMedia` (below), the track to a `sendonly` transceiver, the data channel `input`, the offer; returns `{ id, width, height }` or `null` |
| `view(dotnet, ice, allowed)` | Helper | Answers the offer, shows the track in `#remote-screen`, attaches input |
| `signal(json)` | Both | Applies a description or candidate, in order, through a promise queue: an answer never before its offer |
| `setControl(allowed)` | Sharer | Tells the helper whether its input counts now |
| `stop()` | Both | Sends `bye` on the data channel, then ends |
| `stats()` | Both | Codec, encoder, decoder, hardware, size, fps, frames, bytes, quality limitation, round trip, route |
| `fullScreen()` | Helper | Full screen on the remote box, then `navigator.keyboard.lock()` |

- Capture: `getDisplayMedia({ video: { displaySurface: "monitor", frameRate: 120 }, audio: false, selfBrowserSurface: "exclude", surfaceSwitching: "exclude", monitorTypeSurfaces: "include" })`. A window or tab picked is refused and asked again, three times at most, with `Pick a whole screen so they can help you`. `contentHint = "detail"` turns on screen content coding.
- The frame rate, measured on 26 November 2026 on a 2560 x 1440 240 Hz monitor across two networks: WebView2 never captures more than 60 a second, whatever the monitor or the capture path (Windows Graphics Capture and DXGI alike). Asking for exactly 60 paces the capture at 60 and misses frames (57.4 average); asking for 120 lets it run at its ceiling, a steady 59.9 to 60.0. The sender's `maxFramerate` is 120 for the same reason: Chromium's limiter drops frames whenever its running estimate passes the cap, so a cap of 60 gave 57.4 and 61 gave 58.3. Asking nothing gives Chromium's default 30.
- Sending: codec order AV1, VP9, H.264, VP8 on both sides (the helper's answer decides, so it sets the same order), `degradationPreference = "maintain-resolution"` (text stays sharp, a busy link lowers the frame rate instead), `maxBitrate` 8 Mbps (without it Chromium caps one stream at 2.5 Mbps and text blurs).
- The size returned is the first captured frame's (`ImageCapture.grabFrame`, a second at most, else the track's settings): `getSettings` sometimes reported 2560 x 2560, every screen's largest sides, which pointed input at the wrong monitor before 26 November 2026.
- Measured at 2560 x 1440 with motion, across two networks: AV1 (libaom, software) 60 fps, 2.3 Mbps, about half of one core of the 7800X3D; VP9 57 fps at 3.1 Mbps and 56%; H.264 on the RX 9070 XT (`AMDh264Encoder`) 57 fps at 9.8 Mbps and 73%, so AV1 stays first. A still desktop sends only a few frames a second: frames come only when the screen changes.
- End reasons: `stopped` (this side), `bye` (the other side), `lost` (the connection failed or closed), `closed` (the data channel closed). `disconnected` sets `data-lost` on the remote box, which shows `Waiting for Their Screen` until the link heals or fails.

## The Helper's Input

- Sent only while control is allowed, and the sharer checks again (`Sharing.OnInput` injects only while live and allowed, whatever the helper's page claims).
- Messages on the data channel, positions as shares 0 to 1 of the picture, the letterbox bars counting as edges:

| Kind | Fields |
|---|---|
| `move` | `x`, `y`; one per animation frame at most |
| `down`, `up` | `button` (0 left, 1 middle, 2 right, 3 back, 4 forward), `x`, `y` |
| `wheel` | `deltaX`, `deltaY` in Windows units (lines times 40, pixels times 1.2, vertical negated); at most 10 notches a message |
| `key` | `code` (`KeyboardEvent.code`), `down` |
| `control` | `allowed`, sharer to helper |
| `bye` | Either way |

- Keys go by set 1 scan code, so the sharer's own keyboard layout applies, like RDP: 104 codes, extended ones as `0xE0xx`; Pause and Num Lock share a scan code and go by virtual key. Held keys and buttons are remembered and released when control is taken back or the session ends (`InputInjector.ReleaseAll`); leaving the helper's window releases everything it held.
- A share becomes a pixel of the shared monitor, then 0 to 65535 over the whole virtual desktop (`MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`), aimed at the pixel's middle so either rounding Windows uses lands on it; the self test checks every pixel at 1366, 1920, 3840 and 5760. Measured on 26 November 2026 within 2 px on the 2560 x 1440 monitor and on the rotated 1440 x 2560 one at (2560, -510).
- Which monitor: Chromium names the captured monitor `screen:N:0`, N its `EnumDisplayDevices` index; `ScreenMap.Find` turns N into `\\.\DISPLAYx`, finds it among `EnumDisplayMonitors` and checks the size (rotation allowed). The named device wins unless another monitor has the size and it does not; when no monitor has the size (a bogus size), the name wins; else the one monitor of that size, else the main one.
- Windows quietly refuses input into apps running as administrator and the secure desktop (UAC); LetsControl has no service to get around that, by design.

## States And Limits

| Sharer (`ShareState`) | Meaning |
|---|---|
| `Off` | Allow Control is not open |
| `Connecting` | Reaching the relay for a code |
| `Offline` | The relay could not be reached: retried every 10 s or on Try Again |
| `Waiting` | The code is shown |
| `Asking` | The consent dialog is up, 2 minutes at most (unanswered says Deny), the window brought to the front |
| `Starting` | Capturing and connecting, 30 s at most; the only state in which a capture is allowed (`MayCapture`) |
| `Live` | Sharing: the window minimises, the bar and frame show, Chromium's own notice is hidden |

| Helper (`ControlState`) | Meaning |
|---|---|
| `Off` | The code field |
| `Connecting` | Joining and checking the code |
| `Waiting` | Waiting for the answer, as long as it takes, Cancel available |
| `Starting` | Waiting for the sharer's offer as long as it takes (with several monitors they pick one in Chromium's picker first), then connecting, 30 s at most; Disconnect available throughout |
| `Live` | Their screen fills the page |

- Every 30 minutes of a live session the bar asks `Sharing stops in a minute` with Keep Sharing; unanswered, sharing stops (`Sharing stopped, nobody said to keep going`).
- Closing the window during a session says goodbye first, waiting 2 s at most.
- The helper's own stop says nothing: Disconnect, the window closed or the page gone, at any moment (before 26 November 2026 Disconnect said `You disconnected`, or `They stopped before the session started` while the picture connected). The sharer's Stop Sharing does say `You stopped sharing`, since its window comes forward after it.
- A session ended on purpose and one whose connection failed read differently: the page's `bye` and a closed channel are the other side leaving, `lost` is the connection failing (about 16 s after the other PC goes silent, when WebRTC's consent checks give up).
- The page gone ends the session quietly on its side: a WebView2 renderer crash reloads the page, and a crash of the whole WebView2 browser replaces it with a new one on Allow Control (`MainWindow.ReplacePageAsync`). The sharer's run sees its page close and tidies up without the 30 minute check's message, the helper's page stops its session as it goes, and the other side reads `Lost the connection, check the internet on both PCs` once its connection fails, about 16 s later.
- Measured on 26 November 2026: the consent dialog 0.36 to 0.42 s after Connect, the picture about 1.0 to 1.1 s after the answer, on one PC and across two networks alike.

## What People Are Told

Every snackbar, by side and moment; all but the two from Copy Code are also logged as `Said "..."`:

| Side | When | Says |
|---|---|---|
| Sharer | A wrong code was entered | `Someone entered a wrong code, so you have a new one` (warning) |
| Sharer | The helper left while the dialog was up | `They left before you answered` |
| Sharer | A window or tab was picked | `Pick a whole screen so they can help you` (warning) |
| Sharer | The page could not capture or offer | `Could not share your screen, try again` (error) |
| Sharer | The picker was cancelled | `Nothing was shared` |
| Sharer | The helper left while connecting | `They left before the session started` (warning) |
| Both | No connection within 30 s | `Could not connect, check the internet on both PCs` (warning) |
| Sharer | The session ended by Stop Sharing | `You stopped sharing` |
| Sharer | Nobody answered the 30 minute check | `Sharing stopped, nobody said to keep going` |
| Sharer | The helper disconnected or closed LetsControl | `They disconnected` |
| Both | The connection failed during a session | `Lost the connection, check the internet on both PCs` (warning) |
| Sharer | The code was copied | `Copied, paste it anywhere with Ctrl+V` (success), or `The clipboard is busy, try again` (warning) |
| Helper | Fewer than 9 digits | `Enter all 9 digits of their code` (warning) |
| Helper | No such room | `Nobody is waiting with this code, ask them to read it again` (warning) |
| Helper | More than 10 joins a minute from this address | `Too many tries, wait a minute and try again` (warning) |
| Helper | The code was wrong | `Wrong code, ask them for the new one on their screen` (warning) |
| Helper | The sharer said Deny or never answered | `They chose not to share their screen` |
| Helper | The sharer closed LetsControl while asked | `They closed LetsControl before answering` |
| Helper | The sharer stopped while connecting | `They stopped before the session started` (warning) |
| Helper | The relay could not be reached | `Could not reach the server, check your internet` (error) |
| Helper | Anything unexpected | `Could not show their screen, try again` (error) |
| Helper | Control given or taken back | `They gave you control`, `They took back control` |
| Helper | The sharer stopped or closed LetsControl | `They stopped sharing` |
