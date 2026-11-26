# LetsControl Design (Round 1, 26 November 2026)

The whole design as built in round 1, written for the next round. Paths below are where round 1 ran; on another PC read ROOT as the repository root and LETSCLIP as the owner's LetsClip checkout. The repository root was
`C:\Users\YusufTuncay\AppData\Local\Claude-Data\claude_pzs8sxrjxfjjc\scratch-workspaces\e9331499-5ccf-4376-af5a-d11474903b37\6df4ec00-23ba-4c51-9a94-87cf4bfdc65f\scratch-2026-11-26-5258dd`
(called ROOT below). The owner's reference app LetsClip is cloned read-only at
`C:\Users\YUSUFT~1\AppData\Local\Temp\claude\eab99e868aedacc0\d3a8cbdd-5168-4c72-9024-a0eedb1c0c75\scratchpad\repos\LetsClip`
(called LETSCLIP); its `CLAUDE.md` and `Docs/*.md` are the owner's standing rules and style.

## 1. What It Is And The Owner's Asks

- A remote support app "like TeamViewer, but very safe, still fast and simple to use". One person
  (the sharer) lets someone they trust (the helper) see and optionally control their Windows screen.
- Owner (GitHub `poolfullofmilk`, Windows 11, .NET 11, MudBlazor) picked the name LetsControl
  (over LetsHelp, LetsRemote, Backseat, Steer) on 26 November 2026: "It's basically a software
  that allows to take control of someone elses screen".
- Owner's rules this round: LetsClip is the reference for everything (stack, theme, components,
  rules, docs); "everything should be super super simple, yet super super consistent and stable";
  every repo is MIT licensed; the README gets a demo like LetsClip's, recorded, one file, left and
  right being two normal screens each with a border saying which one it is; docs as detailed and
  extensive as LetsClip's "so nothing is lost"; later rounds run on the owner's own PC with his
  GitHub and Azure (an existing B1 App Service plan of his site letswatch.one may host the relay).
- Organisation note (the owner works at Vlegel, an IT/OT integrator in Belgium): challenge
  complexity, deliver value, keep it simple. Alternatives that already exist were weighed: Windows
  Quick Assist, Intune Remote Help, Chrome Remote Desktop, self-hosted RustDesk. LetsControl's
  reasons to exist: no accounts, own relay, end-to-end encryption that the relay cannot break,
  the LetsClip look, and the smallest possible attack surface.

## 2. Architecture

Two projects in `LetsControl.slnx`, both `net11.0` (Desktop `net11.0-windows`, Windows 11 only,
`SupportedOSPlatform("windows10.0.22000")` like LetsClip):

| Project | What |
|---|---|
| `LetsControl.Relay` | ASP.NET Core minimal API, one file `Program.cs`. Pairs two apps by a 3 digit room over WebSockets and passes their sealed binary messages along. Never sees the code's secret digits. Hands out STUN/TURN servers with time limited TURN passwords (coturn `use-auth-secret`). |
| `LetsControl.Desktop` | WPF window hosting a `BlazorWebView` whose UI is MudBlazor, copied from LetsClip's shell. WebRTC runs inside the page (WebView2, Chromium 158): `getDisplayMedia` captures the sharer's screen, an `RTCPeerConnection` sends it, a data channel carries the helper's input. C# does the relay link, the code check (J-PAKE), sealing of signaling, consent, input injection (`SendInput`), monitor mapping and the on screen session bar. |

Why this shape (decided after research, see section 8): WebRTC in WebView2 gives screen capture,
hardware or software encoding, congestion control, NAT traversal and DTLS-SRTP encryption for
free; the only custom crypto is authenticating the WebRTC setup with the code. The SDP (which
holds the DTLS fingerprints) travels sealed with the key the code produced, so the relay cannot
swap fingerprints and cannot sit in the middle of the media either.

### Files

Desktop (`ROOT\LetsControl.Desktop`):
- `App.xaml(.cs)`: NLog to `Documents\LetsControl\Logs` (30 daily files), crash logging, single
  instance (`EventWaitHandle` "Show" signal, a second start shows the first window), WebView2
  runtime check, MudBlazor services (Rounded snackbar icons, bottom right, 90% opacity, 150 ms
  fades, tooltips 300 ms delay), singletons `Sharing` and `Controlling`, Debug only
  `SecureChannel.SelfTest()` on a pool thread. `ShutdownMode=OnMainWindowClose`: closing exits,
  there is no tray, no autostart, no background presence (safety).
- `MainWindow.xaml(.cs)`: 1280 x 820, min 960 x 600 (Chromium's picker is unusable under 600 px
  tall). Caption colour `#141414` (`WindowCaptionTheme`), remembered placement (`WindowPlacement`
  into `settings.json`). Builds the `BlazorWebView` with `PageWebView` (plain HWND WebView2).
  `BlazorWebViewInitializing` sets the user data folder `%LocalAppData%\LetsControl\WebView2`,
  browser arguments `--auto-select-desktop-capture-source="Entire screen"` (one monitor shares
  without a picker; several monitors get Chromium's own picker since no source is named that) and
  in Debug only `--remote-debugging-port=<LETSCONTROL_DEBUG_PORT>`, and `Language = "en-US"` (the
  picker names a lone monitor "Entire screen" in English only). Browser settings: accelerator
  keys, zoom, pinch zoom, context menus, status bar, autofill and password save all off; new
  windows refused; every `PermissionRequested` denied and logged; `ScreenCaptureStarting` cancelled
  unless `Sharing.MayCapture` (only between the sharer's yes and the session starting);
  `ContainsFullScreenElementChanged` makes the window borderless and maximised (LetsClip's
  player code). A crashed renderer reloads. Closing while a session is busy first calls both
  `StopAsync`s (goodbye reaches the other side at once), waits up to 2 s, then closes.
  `BrowserProcessId` is kept for hiding Chromium's own sharing notice.
- `SessionBar.xaml(.cs)`: two WPF windows while a session is live on the sharer: a click through
  red frame (`#F64E62`, 3 DIP) round the whole shared monitor (layered, `WS_EX_TRANSPARENT`) and a
  small bar at the top middle of that monitor: red dot, "They can see your screen" or "They can
  control your screen", a tonal blue button "Allow Control" or "Take Back Control", and a red
  "Stop Sharing". Every 30 minutes it asks "Keep sharing? It stops in a minute" with "Keep Sharing"
  (Chrome Remote Desktop does the same); unanswered, sharing stops. Both windows are
  `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, topmost, and `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`
  so the helper never sees them (Debug `LETSCONTROL_SHOW_BAR` keeps them in captures for tests).
  `HideBrowserNotice(pid)` hides Chromium's own "0.0.0.1 is sharing your screen." window (the
  page's origin is `https://0.0.0.1`), as its own Hide button would. `KeepOutOfCaptures(window)`
  serves the Debug `LETSCONTROL_HIDE_WINDOW` demo switch.
- `Session/SessionCode.cs`: code = relay room (3 digits, 100 to 999) + 6 secret digits from
  `RandomNumberGenerator.GetInt32`, shown `482 913 275`; parsing keeps digits only; at least 9.
- `Session/SecureChannel.cs`: `AgreeAsync(code, isSharer, send, receive)` runs J-PAKE (RFC 8236,
  BouncyCastle 2.7.0 `JPakeParticipant`, `NIST_3072`, SHA-256) with participant ids "sharer" and
  "helper", all three rounds; round 3 (key confirmation) is the only one that detects a wrong
  code. Payloads are JSON arrays of the participant id and base64 of `BigInteger.ToByteArray()`
  (signed, since a MacTag can be negative). Keying material goes through
  `HKDF-SHA256(AsUnsignedByteArray(384, km), 64 bytes, salt empty, info "LetsControl v1")`: bytes
  0..32 sharer to helper, 32..64 helper to sharer, each an `AesGcm` key with 16 byte tags and a
  counter nonce (4 zero bytes + 8 byte big endian counter); `Open` requires the exact next counter,
  so a replayed, dropped or reordered message fails. Any handshake failure becomes
  `WrongCodeException`. Debug self test pairs two in memory sides: same code talks both ways, a
  replay is refused, a wrong code fails on both sides. It is not in a static constructor: its two
  sides run on other threads, which would wait for that constructor while it waits for them (this
  deadlocked both apps once, found by the end to end test, fixed).
- `Session/Peer.cs`: the relay link (`ClientWebSocket`, 20 s keep alive, 15 s connect limit,
  30 s handshake limit, 64 KB message limit). `HostAsync` (relay `/host`, hello `{room, ice}`),
  `JoinAsync` (relay `/join/{room}`, 404 becomes `NoRoomException`, hello `{ice, peer}`),
  `WaitForHelperAsync` (`{peer:true}`), `VerifyAsync` (handshake on a pool thread), `SendAsync`
  (JSON, sealed inside a send lock so nonces leave in order), `ReceiveAsync`. Relay speaks text
  (JSON), peers only sealed binary. A relay close becomes `RelayClosedException(reason)`;
  "Expired" means the code timed out. TLS rule: `wss://` required unless the relay is this PC or
  a private LAN address (10/8, 172.16/12, 192.168/16) — `InsecureServerException`. Disposal is
  idempotent.
- `Session/Sharing.cs` (sharer, singleton): states Off, Connecting, Offline, Waiting, Asking,
  Starting, Live. `RunAsync(page, stop)` loops while the Allow Control page is open: connect to
  relay, show code, wait for a helper, verify (a wrong code: warning snackbar "Someone entered a
  wrong code, so you have a new one" and a new code), ask (consent dialog, 2 minute limit, the
  window comes to the front; a helper leaving meanwhile closes it), send `{t:"answer"}`, then
  `letsControl.share` in the page, map the captured monitor (`ScreenMap`), wait up to 30 s for
  connected, then Live: relay link disposed (the two PCs talk directly; sessions survive relay
  restarts), session bar shown, Chromium notice hidden, main window minimised. Ends on a stop
  from either side, a lost connection, or an unanswered 30 minute check. Offline: retry every
  10 s or on Try Again. `OnInput` (JSInvokable) injects only while Live and `ControlAllowed` —
  the sharer enforces, whatever the helper's page claims. `SetControlAsync` releases every held
  key and button when control is taken back. `StopAsync` sends goodbye first.
- `Session/Controlling.cs` (helper, singleton): states Off, Connecting, Waiting, Starting, Live.
  `ConnectAsync(page, typed)`: join, verify, wait for the answer (no limit, Cancel available),
  `letsControl.view`, forward signals, 30 s connect limit, Live (relay disposed), end messages:
  "You disconnected" / "They stopped sharing"; errors: "Enter all 9 digits of their code",
  "Nobody is waiting with this code, ask them to read it again", "Wrong code, ask them for the new
  one on their screen", "They chose not to share their screen", "They closed LetsControl before
  answering", "Could not reach the server, check your internet", "Could not connect, check the
  internet on both PCs". `OnControl` follows the sharer's grant or revoke with a snackbar.
- `Interop/InputInjector.cs`: `RemoteInput(T, X, Y, B, Dx, Dy, C, D)` from the page: `m` move,
  `d`/`u` button 0 to 4 (left, middle, right, back, forward), `w` wheel (120 per notch, clamped
  to 10 notches), `k` key by `KeyboardEvent.code`. Positions are shares 0..1 of the shared
  monitor, clamped, NaN to 0; mapped to a pixel of that monitor then to 0..65535 over the
  virtual desktop (`MOUSEEVENTF_ABSOLUTE | VIRTUALDESK`), aimed at the pixel's middle so either
  rounding Windows uses lands on it (self test checks every pixel at 1366, 1920, 3840 and 5760).
  Keys go by set 1 scan code (layout independent, like RDP); 104 codes, extended ones as 0xE0xx;
  Pause and Num Lock by virtual key. Held keys and buttons are tracked and released on
  `ReleaseAll` (control taken back, session end). Windows silently refuses input into elevated
  apps (UIPI) and the secure desktop (UAC).
- `Interop/ScreenMap.cs`: Chromium names a captured monitor `screen:N:0` where N is the
  `EnumDisplayDevices` index of an active display (research, Chromium source). `Find` resolves
  N to `\\.\DISPLAYx`, matches `MONITORINFOEX.szDevice` from `EnumDisplayMonitors` and checks the
  size (rotation allowed); else the one monitor of that size; else the main one (0,0). Pixels are
  physical (manifest PerMonitorV2). Self test covers the fallbacks.
- `Helpers/AppInfo.cs` (name, author "Poolfullofmilk", `DefaultServer = "ws://localhost:5080"`
  to be replaced by the real relay before publishing, folders, `LETSCONTROL_ROOT` sandbox moves
  every folder and the single instance name), `Helpers/UserSettings.cs` (`Server`, `Window`;
  atomic save through a temp file), `Helpers/Formatter.cs` (`FormatDuration`: 0s, 4m12s, 1h5s).
- `Components/`: `Layout/MainLayout` (app bar: title, More menu with Open Logs Folder and About,
  a status chip on the right "Sharing Your Screen" red with the LetsClip record pulse, or
  "Controlling Their Screen" / "Viewing Their Screen" light blue; navigation panel Allow Control
  (`ScreenShare`) and Take Control (`Mouse`), hidden while the helper's session runs, each link
  disabled while the other role is busy; snackbars for both services' `Said`),
  `Layout/SelfHealingBoundary` (from LetsClip, back to Allow Control), `Pages/AllowControl` (route
  `/`, the code at 40 px with a copy button, hint "Read it to the person who helps you, it works
  once", warning Notice "Banks, shops and the police never call to ask for your code"; Offline
  row with Try Again; Live panel "Sharing Your Screen" with an Allow Control switch, Sharing For
  (counts each second) and a red Stop Sharing; opens `AllowDialog` while Asking), `Pages/TakeControl`
  (route `/take`, Their Code panel with an outlined Code field (placeholder 123 456 789, numeric,
  max 11, Enter connects) and Connect (disabled until 9 digits) or Cancel; Info Notice "Checking
  the code" / "Waiting for them to say yes"; while Starting or Live: "Their Screen" header with
  a View Only / In Control chip, Full Screen and a red Disconnect, and the remote screen filling
  the page), `Shared/Dialogs/AllowDialog` ("Someone Entered Your Code", "Only say yes if you asked
  this person for help yourself", warning Notice "They will see everything on your screen. Banks,
  shops and the police never call to ask for this", actions Deny (text), View Only (filled grey,
  `Visibility`), Allow Control (tonal blue, `Mouse`); the X means Deny), `AboutDialog`,
  `DialogTitle`, and LetsClip's `Header` (plus a `Fills` option), `Panel`, `SettingRow`,
  `IconButton` (trimmed to what is used), `Tooltip`, `Notice`, `EmptyState`, `Loading`.
- `wwwroot`: `index.html`, `CSS/LetsControl.css` (LetsClip's tokens and base minus clip rules),
  `CSS/Overrides.css` (LetsClip's MudBlazor overrides minus clip rules), `CSS/Session.css` (the
  656 px column, the 72 px code row, the 40 px code, the remote screen: centred at its own shape,
  inner radius, panel shadow, hidden until its first frame then a 150 ms fade, black edge to edge
  in full screen, "Waiting for Their Screen" chip while the link is disconnected), `JS/Page.js`
  (Escape closes menus, device pixel tracking, tooltips kept inside the window, all from LetsClip),
  `JS/Session.js` (below), fonts Nunito (OFL).
- `Icon.ico`: white rounded pointer arrow on LetsClip's `#444444` rounded square (radius 64 of
  256), sizes 16 to 256, rendered with Edge headless; matches LetsClip, SoTF.Editor and WiFiWatch.

Relay (`ROOT\LetsControl.Relay\Program.cs`): `/host` (rate limit 30 per minute per address)
accepts a WebSocket, allocates a random free room 100..999 (64 tries, else close "Busy"; ponytail
ceiling 900 waiting rooms), sends `{room, ice}`, closes "Expired" after 30 minutes unpaired, and
forwards the host's binary messages to its viewer once one joined. `/join/{room}` (10 per minute
per address): 404 unless the room exists and was never joined (`Interlocked.Exchange` on `Taken`:
one join ever, so one guess per code), sends the viewer `{ice, peer:true}` first, then the host
`{peer:true}`, then forwards. Text after pairing, or anything before, ends the link; over 64 KB
closes "MessageTooBig". Either side leaving ends both (`CloseOutputAsync` "Ended"). ICE: `Ice:Urls`
(stun:/turn:/turns:) and `Ice:TurnSecret` → TURN username `<unix expiry>:<room>` (12 h) and
password `base64(HMAC-SHA1(secret, username))`. `appsettings.json` listens on `http://0.0.0.0:5080`
with no ICE servers (LAN only). `ContainerRepository` lets `dotnet publish /t:PublishContainer`
build an image. Logs counts only, never rooms or codes. Behind a proxy set
`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` so rate limits see the client's address.

## 3. Session.js (page side)

- One peer connection at a time. `letsControl.share(dotnet, ice)`: `getDisplayMedia({video:
  {displaySurface:"monitor", frameRate:{ideal:30,max:30}}, audio:false, selfBrowserSurface:
  "exclude", surfaceSwitching:"exclude", monitorTypeSurfaces:"include"})`; a window or tab pick
  asks again (3 tries) and says "Pick a whole screen so they can help you"; `contentHint =
  "detail"`; `addTransceiver(sendonly)`; codec preference AV1, VP9, H264, VP8; data channel
  "input"; offer; then `degradationPreference = "maintain-resolution"`, `maxBitrate 8 Mbps`,
  `maxFramerate 30`. Returns `{id: track.label, width, height}`.
- `letsControl.view(dotnet, ice, allowed)`: answerer; sets the same codec order on its
  transceivers after the offer (the answer decides what the sender uses); on track waits for the
  `remote-screen` video element, marks it `data-ready` on its first frame and attaches input.
- `signal(json)` applies descriptions and candidates in order through a promise queue.
  `setControl(on)` (sharer) tells the helper. `stop()` says `{t:"bye"}` then ends. `stats()`
  returns codec, encoder, decoder, hardware, size, fps, frames, bytes, quality limitation, round
  trip and route (host, srflx, relay). `fullScreen()` requests full screen on the remote box and
  tries `navigator.keyboard.lock()`.
- Input (helper): pointer moves coalesced to one per animation frame; down/up with the button;
  wheel in Windows units (deltaMode 1 ×40, pixels ×1.2, dy negated); keys by `event.code` with
  `preventDefault`; context menu suppressed; blur releases everything still held; nothing is
  sent while control is not allowed (the sharer also refuses).
- End reasons: "stopped" (local), "bye" (other side), "lost" (failed or closed connection),
  "closed" (data channel closed). "disconnected" shows the waiting chip until it heals or fails.

## 4. Security Model

- Assets: the sharer's screen and input; secondary: who talks to whom.
- Adversaries: a scammer with a persuaded victim (the main real world harm, FBI IC3 2025: tech
  support fraud $2.13B); a guesser of codes; a malicious or breached relay or TURN; a network
  attacker; a malicious helper page or peer sending crafted input or signaling.
- Defences: the sharer starts every session and consents each time (no unattended access, no
  accounts, no service, no driver, no URI handler, no stored secrets, no autostart, no tray);
  consent is explicit with View Only or Allow Control; control can be taken back at any time and
  is enforced on the sharer; an unmissable frame and bar with one click Stop; a 30 minute
  re-confirmation; codes are single use, expire after 30 minutes unpaired, and a wrong guess burns
  the code on both sides and warns the sharer; J-PAKE means the relay gets one live guess per code
  and nothing to brute force offline (6 digits: 1 in 1,000,000; at most 2 in a million with the
  relay attacking both sides); signaling is sealed so the relay cannot swap DTLS fingerprints;
  media and input are DTLS encrypted peer to peer; IP addresses are only exchanged after the code
  is verified and the sharer said yes; WebView2 is locked down (no permissions, no new windows,
  no browser keys) and the screen capture itself is gated in C#; TLS to the relay beyond the LAN.
- Not protected / limits: the helper's identity is not verified (the dialog says only say yes if
  you asked for help yourself; names were dropped on purpose since a typed name could say
  "Microsoft Support"); a sharer who is talked into saying yes is still at risk (warnings only);
  input into elevated windows and UAC prompts does not work (no SYSTEM service by design); the
  relay sees room numbers, IP addresses, timing and sizes; denial of service by joining rooms is
  limited by rate limits only.

## 5. Measured This Round (laptop i5-1335U, 1920 x 1080 at 125%, both copies on one PC, relay on localhost)

- Code to live: helper connects 0.4 s after the code is typed, consent dialog appears, after
  Allow Control the helper sees 1920 x 1080 within 1.7 s.
- Video: AV1 by libaom (software, `powerEfficientEncoder` false), 29 fps, 230 KB in the first
  4 s of a mostly still desktop (about 460 kbps), quality limitation none, round trip 1 ms, route
  host (same machine). Capture keeps running while the sharer's window is minimised.
- Input: helper pointer shares 0.25/0.25, 0.75/0.5 and 0.5/0.9 landed exactly on 480,270,
  1439,540 and 960,971 of the 1920 x 1080 screen. Shift down/up from the helper was seen held
  and released on the sharer (`GetAsyncKeyState`).
- Scenario test, all on two sandboxed copies: wrong code refused on both sides with a new code;
  Deny; View Only blocks input; Chromium notice hidden; control given from the page reaches the
  helper (chip and snackbar); keys reach the sharer; control taken back blocks input again;
  helper disconnect ends both at once; sharer Stop ends both at once.
- Same PC caveat: with both copies on one screen, an injected pointer that lands on the
  helper's own view fires a new move: a mirror feedback loop that settles where the pointer
  leaves the video. Impossible across two PCs; on one PC test with View Only or keep the pointer
  off the helper window.

## 6. Test Harness (Debug only)

- `LETSCONTROL_ROOT=<folder>`: every folder under it, own single instance name, so two copies
  run side by side. `LETSCONTROL_DEBUG_PORT=<port>`: `--remote-debugging-port` for driving the
  page over the DevTools protocol. `LETSCONTROL_SHOW_BAR=1`: the frame and bar appear in
  captures. `LETSCONTROL_HIDE_WINDOW=1`: the main window is kept out of captures (demo).
- Scripts (Node 24, global WebSocket): `cdp.mjs` (connect, evaluate, screenshot, until,
  clickText), `scenarios.mjs` (the scenario test), `restart.ps1` (stop, build, start sharer on
  9301 and helper on 9302), demo scripts (stage page, setup, grab, compose).
- Run the relay: `dotnet run --project LetsControl.Relay -- --urls http://localhost:5080`.

## 7. Decisions And Why

- WebRTC inside WebView2 over a native capture and encode pipeline (LetsClip's FFmpeg) and over
  SIPSorcery: Chromium brings capture, encoders, congestion control, NAT traversal, DTLS-SRTP;
  far less code, battle tested by Chrome Remote Desktop and Meet. Costs: a test only switch for
  the auto pick, the picker for several monitors, the `screen:N:0` mapping relies on Chromium
  internals (checked by size, with fallbacks).
- J-PAKE from BouncyCastle over a hand written SPAKE2 or CPace: no .NET library for SPAKE2 or
  CPace is maintained or audited; .NET 11 has X25519 but no PAKE or point arithmetic; J-PAKE is
  RFC 8236 with built in key confirmation from a maintained library. Caveat: BouncyCastle 2.7.0
  does variable time exponentiation; hardening landed on master on 16 and 17 November 2026, take
  2.8 when it ships.
- A plain number code (9 digits, read aloud in threes) over words: easy to read on the phone.
- No names in the consent dialog: an unverified typed name is a scam vector.
- View Only, Allow Control and Deny as three explicit buttons: one click either way, no default
  bias (CISA recommends view only by default; Quick Assist lets the sharer pick).
- The relay steps out once connected: sessions survive relay restarts; the room frees at once.
- `maintain-resolution` over `maintain-framerate`: text stays sharp, a busy link lowers frame
  rate. AV1 first: screen content tools; hardware AV1 encode is off in Chromium on Windows, so it
  runs in software; measured fine at 1080p30 on the i5. Revisit with `stats()` on 1440p and 4K.
- Hidden from captures (`WDA_EXCLUDEFROMCAPTURE`): the frame and bar never cover what the helper
  sees.
- Hiding Chromium's own notice: it named the page `0.0.0.1`, looked suspicious and doubled the
  bar; the frame and bar already say it all.
- 40 px code: the one text size above LetsClip's five (12, 14, 16, 20, 24), read aloud across a
  desk. One shared column 656 px wide (LetsClip's Settings column).
- No tray, no start with Windows, closing exits: nothing listens while LetsControl is closed.

## 8. Research Summary (three agents, 26 November 2026; full reports go into Docs/Research.md)

- Incidents: TeamViewer 2016 takeovers (password reuse), TeamViewer 2024 APT29 corporate
  breach, AnyDesk 2024 production breach and certificate revocation, ScreenConnect
  CVE-2024-1709 (auth bypass, CVSS 10) and CVE-2026-84869 (guest runs files on the technician),
  SimpleHelp 2025 path traversal and 2026 CVE-2026-48558, BeyondTrust 2024 API key and
  CVE-2026-1731, RustDesk CVE-2024-25140 and CVE-2026-30789 (rogue relay cracks the password
  proof offline: use a PAKE), TeamViewer CVE-2020-13699 (URI handler), CVE-2019-18988 (shared
  AES key), CVE-2024-7479/7481 (driver install). Lessons: harm comes from scams and server side
  features, not broken crypto; keep features few.
- PAKE: BouncyCastle C# 2.7.0 has J-PAKE and SRP-6a; Magic Wormhole's one guess per code model
  makes 6 digits enough.
- WebRTC: WebView2 `getDisplayMedia` works (picker as a child dialog; unusable under 600 px
  tall since runtime 134; open issue of a deadlock on picker close on runtime 155);
  `ScreenCaptureStarting` allows or cancels only; the auto select switch is a substring match;
  set `maxBitrate` (else 2.5 Mbps cap); `jitterBufferTarget` cannot go below the browser minimum;
  the answer's codec order decides; about 22% of sessions needed TURN in callstats data; coturn
  REST credentials as implemented; managed TURN: Cloudflare Realtime TURN 1,000 GB a month free
  then $0.05/GB (credentials from an API, 48 h max), Twilio $0.40 to $0.80/GB, Metered 20 GB free.
- Azure note for the next round: App Service (the B1 plan) runs the relay (enable WebSockets,
  Always On, HTTPS only, forwarded headers) but cannot run TURN (UDP); TURN needs a VM with coturn
  or Cloudflare TURN (needs a small relay change to fetch credentials).

## 9. Not Done, Later

Public relay and TURN; `AppInfo.DefaultServer` to it; signed self updates (LetsClip's Updater);
clipboard text; file transfer (off by design for now); several monitors switch mid session;
an admin off switch (policy key); the helper seeing the sharer's cursor shape; Ctrl+Alt+Del and
the Windows key outside full screen; verifying `keyboard.lock` in WebView2; code signing;
installer like LetsClip (`%LocalAppData%\Programs`); tests across two real networks.
