# LetsControl

A remote support app, "like TeamViewer, but very safe, still fast and simple to use" in the owner's words. The sharer opens Allow Control and reads out a 9 digit code; the helper types it under Take Control; both apps prove they hold the same code with J-PAKE through a relay that never learns its secret digits; the sharer answers Deny, View Only or Allow Control. The app then captures the chosen monitor, the GPU encodes it and WebRTC data channels carry it peer to peer, along with the helper's pointer and keys, which only the sharer's app decides to inject. A red frame and a bar on the shared monitor show the session and keep the sharer in charge. Up to four helpers can watch, one in control. A Release exe installs itself for the current user, with no tray, no Run value and no service: closing the window ends everything. WPF hosts a `BlazorWebView` with MudBlazor, and LetsClip is the reference for everything.

## Layout

| Project | Holds |
|---|---|
| `LetsControl.Data` (`net11.0`) | `Helpers` (`AppInfo`: name, version, commit, folders, the relay address, the fixed STUN list and the Debug test switches; `SessionCode`, `PictureRate`, `Formatter`), `ViewModels`, `Enums` |
| `LetsControl.Services` (`net11.0-windows10.0.26100.0`) | `Session` (`Sharing` the sharer's side with a `Helper` per helper, `Controlling` the helper's side, `Peer` the relay link and resume, `SecureChannel` J-PAKE and the sealed messages, `PageScript` calls into the page), `Picture` (`ScreenCapture`, `GpuConverter`, `Nv12`), `Sound` (`SoundCapture`), `Input` (`InputInjector`, `ScreenMap`, `InputDesktop`), `Storage` (`UserSettings`) |
| `LetsControl.Desktop` (`net11.0-windows10.0.26100.0`) | `App` (startup: the `WEBVIEW2_*` purge, uninstall, the administrator refusal, install and takeover, single instance, the Exit signal), `MainWindow` (the page host, browser lockdown, the feeds, full screen), `SessionBar` (bar, frame, the helper's dot, raw input), `QuestionCard`, `Components` (`MainLayout` with the More menu, What Changed and the update offer; the two pages, `AllowDialog`, `Elapsed`, `PictureQuality`, `ScreenSelect`), `Interop` (`PictureFeed`, `CursorFeed`, `KeyboardCapture`, `ScreenOutlines`, `Overlay`), `wwwroot` (`JS/Session.js` the peer connection and input, `JS/Picture.js` encoding and decoding, `CSS/Session.css`) |
| `LetsShared.Look` (`net10.0`), `LetsShared.Desktop` (`net11.0-windows`) | Copies of the private `LetsShared` repository at the commit in `LetsShared.pin`, never edited here (LetsShared's `CLAUDE.md` says how to change and sync them): the theme and small components; the shell, More menu, dialogs, update panel, `Updates` (install, signed updates, uninstall) and `ProblemReport` |
| `LetsControl.Relay` (`net11.0`) | `Program.cs`, the whole relay, and `appsettings.json` with `Update:Latest` |
| `Tests` | `relay.mjs`, `scenarios.mjs`, `edges.mjs` and the scripts they drive (`Docs/Verify.md`), `Demo` (`Docs/Release.md`) |
| The root | `Directory.Build.props` (lock files and the package audit everywhere, the shared projects' lock files kept at the root so their copies stay byte for byte, their symbols embedded), `nuget.config` (nuget.org only), `.config/dotnet-tools.json` (CSharpier for CI), `.github` (the workflow, Dependabot) |

`Docs/Security.md` holds the threat model and every defence: read it before touching the session, the relay, the browser settings or anything a person consents to. `Docs/Verify.md` holds the tests, `Docs/Release.md` publishing, the relay's deploy and the demo.

## Build, Run And Publish

```
dotnet build LetsControl.slnx
dotnet run --project LetsControl.Desktop
dotnet run --project LetsControl.Relay -- --urls http://localhost:5080
```

- A local relay serves copies whose `settings.json` holds `"Server": "ws://localhost:5080"` (`Tests/Start-Copies.ps1 -Server ws://localhost:5080` writes it); `--Update:Latest=<version>` on the relay tries the update panel.
- A package change commits its `packages.lock.json` files too, or CI's locked restore fails. Restore and publish with SDK 11.0.101 or newer: an older SDK rewrites the lock file's `Microsoft.NET.ILLink.Tasks` and ships an unpatched runtime.
- Publishing is `dotnet publish LetsControl.Desktop -c Release -o <folder>`, after the commit: `Docs/Release.md`.

## Where Data Lives

| What | Where |
|---|---|
| Settings | `%AppData%\LetsControl\settings.json` (`UserSettings`: `Server`, a hidden setting for one's own relay, `Window`, `BarInCorner`, `Screen`, `SeenCommit`), written to a temporary file and swapped in; missing or damaged means defaults |
| WebView2 profile | `%LocalAppData%\LetsControl\WebView2`, set in code since an elevated start ignores the environment |
| Logs | `%LocalAppData%\LetsControl\Logs`, a file a day at Debug, 30 kept, every message a person sees logged as `Said "..."`; never in Documents, which OneDrive may sync |
| The install | `%LocalAppData%\Programs\LetsControl\LetsControl.exe`, a shortcut in `Start Menu\Programs\01 Apps` (else `Programs`), a Desktop shortcut on the first install only, the HKCU Uninstall entry `LetsControl`; no Run value |
| Unpacked files | `%Temp%\.net\<exe name>\<id>`; every other unpacked copy is deleted at start, newer ones too |
| The relay | Nothing: rooms live in memory and its log holds counts only |

A Debug build uses `LetsControl Debug` for these folders and never installs, updates or registers. `LETSCONTROL_ROOT` (Debug only) moves the folders under a scratch folder and gives the copy its own signals, so copies run side by side. The uninstall deletes the install, its shortcuts and entry and `%LocalAppData%\LetsControl`, and keeps `settings.json`.

## How A Session Works

### Code, Relay And Handshake
- A code is a public 3 digit room plus 6 secret digits from `RandomNumberGenerator`; parsing keeps digits only and anything before the last six is the room. The relay allows one join per room ever, so a wrong code, a join that leaves mid proof or one that proves nothing within 30 s burns the code on both sides and warns the sharer. A code expires after 30 minutes.
- J-PAKE (BouncyCastle, `NIST_3072`, SHA-256) runs all three rounds over the relay, and any failure counts as a wrong code. Each `BigInteger` travels as its signed bytes: a MAC tag is negative half the time, and an unsigned encoding failed key confirmation at random. Its self test runs from `App`, never a static constructor, where its two sides deadlock.
- After the handshake every message is sealed with AES-GCM under HKDF keys from the code, a key each way, with a counter nonce that takes only the exact next counter. A message that fails to open ends the session, rather than silently stopping the relay reader, which once left a later goodbye unheard.
- Both sides ping the relay every 20 s and give up after another 20 s (`KeepAliveTimeout`): a client cannot notice a dead relay from the relay's own pings.
- The relay link stays open all session for late candidates and resumes: dropping it once one side connected made the other think it was left. A relay close during a live session is ignored; an `Ended` close (the other app left) is remembered, then forgotten once a resume moved to a new link, else a second network drop ended the session at once.
- Closing a link waits up to 2 s for the relay's own close (`Peer.DrainAsync`): .NET resets a socket disposed during a pending read, which once threw away a Deny. A goodbye goes over the data channel and, sealed, over the relay, said before a side's page run stops, so it arrives while the picture's link is down.
- A failed picture link resumes: both apps meet on `/resume/{id}/sharer` and `/resume/{id}/helper` by an id derived from the session key, seal under fresh keys from both sides' random halves and restart ICE. The session survives if the picture flows again within 30 s, and the sharer then sends control and pause again, since a message sent while the link was down can wait on SCTP's backoff long after the picture returns. A killed app's relay link closes first, so the other side ends in about 16 s.
- ICE candidates travel sealed and only after the yes, with real local addresses (`WebRtcHideLocalIpsWithMdns` off), which connect on office Wi-Fi where mDNS names fail. STUN only, fixed in the app (`AppInfo.IceServers`); the list the relay sends is ignored.

### The Sharer Decides
- Who may inject what, and when, is in `Docs/Security.md` (Consent, Staying In Charge). Everything LetsControl injects carries `InputInjector.Marker`, which is how the bar tells the sharer's own mouse from the helper's.
- The consent dialog has no X; Escape and two unanswered minutes mean Deny. Starting gets 30 s, an ask for control lights the bar for a minute (the helper may ask again after 10 s), and every 30 minutes the bar asks to keep sharing, stopping a minute later unanswered.
- Up to four helpers (`Sharing.MostHelpers`; each costs the sharer's upload once more, and more would need a media server), each extra one on a fresh code from Get a Code with its own J-PAKE and the same question; numbered, never named; one in control at most. The page encodes once for all of them, so the slowest helper's link sets everyone's quality.
- Ending lets go of every held key and button and drops the helper's keyboard hook before any page call or link closes. Closing the window says goodbye first, 2 s at most.

### The Picture
- The app captures the chosen monitor with Windows Graphics Capture, the GPU turns it into NV12 (`Nv12` on the CPU where it cannot), shared buffers carry it into the page and WebCodecs encodes it (AV1 on the GPU, else H.264 on the GPU, else AV1 in software) onto a reliable data channel. The page never captures: WebView2 refuses every capture it asks for.
- The graphics device, the converter and the shared buffers live as long as the window; pause and another screen only reopen the capture session. A slot the page never freed counts as free after half a second, so a lost message never stalls the picture. Frames, cursor, sound and the helper's input travel as plain web messages, never script or interop calls, which encoded twice and waited for a result; Blazor's own messages start `__bwv:`.
- The process is per monitor aware, so every size is in real pixels. The shared monitor is found by its `\\.\DISPLAYx` name (`ScreenMap`), and a display change measures it again half a second later.
- Always the screen's own size, at the monitor's own rate up to 100 (`PictureRate`): 120 on the owner's 240 Hz monitor measured 62 to 91 fps against a steady 98 to 100. Without a GPU, software AV1 keeps an even 60.
- Traps that each cost a round: ask Windows for a frame every 1 ms, since it rounds a longer interval up to whole refreshes (8.3 ms gave 94 fps); hold the capture item for the capture's life, or Windows stops the capture silently; read a shared buffer's address on the UI thread, the only one it allows; make new slots only after the frame being written is done; feed the GPU encoders our own NV12, since Chromium's conversion measured 23 dB against our 53; tell GPU H.264 60 fps, the most it accepts, and it still encodes 100.
- Measured and set aside: WebRTC video (60 fps at most, its GPU encoders not offered), lossless tiles like VNC (120 to 1800 Mbps), Windows' own RDP engine (21 fps in motion, no way through NAT) and software AV1 4:4:4 (truer colour the owner does not need). Data channel priorities do not work in this WebView2; input never waits behind the picture anyway, since each channel is its own SCTP stream.
- The bitrate follows the link through each frame's quantizer, never by changing the encoder's bitrate, which forces a 1.3 MB whole frame. The link limits are fixed (over 20 ms in line is full, under 8 ms may climb), since limits that followed the target fed back on themselves; a frozen link keeps its old rate. Nothing queues: a frame is skipped when 50 ms wait in line or the encoder is busy, so a slow link costs quality, then frames, never delay.
- A still screen sends nothing new; 150 ms after the last change the app posts `still` and the last frame goes once more at the sharpest step. The app's timer does it because a minimised page delays its own timers to a second, which is also why the page's input limits count rather than time.
- The cursor travels apart (read every 4 ms, each shape once as a PNG) and the helper's page draws it over the picture. Sound is WASAPI loopback of the default speakers, never a microphone, sent as Opus stereo at 128 kbps, and off at the start of every session.
- The helper decodes with `optimizeForLatency` (dav1d otherwise holds 50 ms of frames) and asks for a whole frame every second while it waits, since a single refused ask once left a minimised helper waiting for good.
- Thirty failed reads in a row restart the capture, three times a minute at most, then the session ends with `Could not capture your screen, try again`; so does losing the shared monitor, rather than moving to another. A lost GPU restarts the capture on a new device and is checked for every 2 s. `Slow Network` shows after three slow seconds (over 10 frames skipped, or a target under 5 Mbps) and clears after three fine ones.

### The Helper's Keys And Pointer
- Keys go by scan code, so the sharer's own layout applies; Pause and Num Lock share a scan code and go by virtual key. While in control with the picture focused and the window in front, `KeyboardCapture` hooks the helper's keyboard so the Windows key, Alt+Tab and Alt+F4 go over, and a click anywhere else in the window gives the keyboard back to the picture. The hook is installed afresh each time, since Windows drops a hook that once answered slowly, and swallows a key up only when it caught the down, so nothing sticks on the helper's PC. Escape held in Full Screen still leaves it, and while only watching, Alt+F4 in the helper's window is swallowed.
- `pointer` is unordered with no retransmits and numbered, so a late move never undoes a newer one; everything else goes on the reliable `input`.
- A position becomes a pixel of the shared monitor, then 0 to 65535 over the virtual desktop, aimed at the pixel's middle. Apps running as administrator and UAC prompts refuse `SendInput`, and the helper is told why the picture stopped.

### Updates, Install And Uninstall
- The shared `Updater` (`Updater.Use` in `App.xaml.cs`, no tray): a Release exe started anywhere copies itself to the install folder and restarts from there, and the exe it was started from is deleted after. A newer one takes over a running install, setting the old exe aside as `LetsControl_v<old>.exe`, and a new version that fails to start launches the previous one. A renamed, Debug or sandboxed exe never installs.
- At start, What Changed shows after an update, then a newer release is offered, never over a session. Update Now checks for a session before and after downloading and refuses with `End the session first, updating restarts LetsControl`. An Exit ask from a newer install or the uninstall is ignored during a session, so a newer exe started meanwhile waits 30 s, brings the running window forward and takes over at the next start.
- A download runs only if its SHA-256 matches GitHub's digest, the release body's signature verifies against the key in `App.xaml.cs`, the tag is newer and the version inside matches. The relay answers an older copy 426, and both pages then show the update panel; v1.0.7 and older open the release page instead and are updated by hand. Every installed copy learns of its update this way, so `/host`, `/join/{room}`, the `LetsControl-Version` header and the 426 stay as they are.
- The uninstall signals Exit, waits 5 s and refuses with `Close LetsControl first, then uninstall it` while any copy runs, renamed ones included, so it never ends a session.

## The Relay
- `Program.cs` pairs a host and a join by room over WebSockets and forwards sealed binary messages, with limits for joins, hosts, resumes, connections and sizes that `Docs/Security.md` explains. Its log holds counts only.
- `Update:Latest` lives in `appsettings.json`, read on every request: an app setting restarts the site on every change and would override the file, so none is set. A resume is never refused for its version. For v1.0.3 the relay still sends an `ice` list, which newer copies ignore, and pairs a sideless `/resume/{id}`.
- `appsettings.json` sets no top level `Urls`, since App Service picks the port, and its `AllowedHosts` names the relay's host, so a custom domain needs adding there.
- Azure: the App Service `LetsControl` (`wss://letscontrol.azurewebsites.net`, `AppInfo.DefaultServer`) on the B1 Linux plan `General` in Belgium Central, resource group `General` shared with LetsWatch and KakeRank; stack `dotnet|11`, startup command `dotnet LetsControl.Relay.dll`; WebSockets and Always On on, HTTPS only, TLS 1.3 at least, FTPS, remote debugging, ARR affinity and basic authentication off. App settings: `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, so the limits see the client's address, and `Ice__Urls__0` and `Ice__Urls__1`, the STUN list v1.0.3 still reads. A `CanNotDelete` lock keeps the name: never delete the App Service while released copies exist, since anyone could then claim `letscontrol.azurewebsites.net`.

## The Owner's Rules
- Safety by design, never to be added: no tray, no start with Windows, no service, no driver, no URI handler, no accounts, no unattended access, no stored secrets, no file transfer and never running as administrator (`Docs/Security.md` names the incident behind each).
- The look is LetsShared's, every value LetsClip's (`Use LetsClip's choices`, 10 December 2026); only `CSS/Session.css` is LetsControl's own. A remark about one place is a rule for every place, and a new look is shown first as a few designs side by side.
- MIT, Windows 11 only and English only: nothing is written, tested or fixed for older Windows, and it is never mentioned.
- Labels are Title Case with joining words in lower case (`Ask for Control`, `Waiting for Their Screen`); snackbars, hints and notices are one sentence in sentence case. An expected failure logs the exception type only, while an unexpected one (a crash, a failing page call or background task, the keyboard hook throwing, a resume going wrong) logs the whole exception, since only its stack explains it.
- Few words about scams (`Don't hammer the scam stuff so hard, keep it simple and short`): the consent dialog's one line and nothing on the pages. The dialog never shows a name the helper typed, since an unverified name is a scam tool, and the safer choice is the coloured one: View Only in blue text, Deny and Allow Control in grey.
- The picture: the screen's own size always, the steadiest frame rate (`100 is also fine, as long as it makes sense and is the most stable, I don't like FPS drops for any reason`), the lowest delay, colour last (`I don't mind color`). The helper's chip shows the size and frame rate, and `Slow Network` while the link is slow. Classic Sharing, the WebRTC video before it, went whole on 28 November 2026 (`Remove the fallback thing`); its code is at `b1afb1e`.
- Every key goes over while in control (`Everything needs to be simplified and direct please`): no keys menu and no Type Text, so Ctrl+V pastes the sharer's own clipboard.
- The bar is pick D: two lines and no sentences (`I think all these messages are too much and not needed`); a request or the half hour check lights its second button, and its dot turns amber while reconnecting. It sits at 80% opacity like the question card, its chips are as wide as their words with every changing one beside free space (`I don't like the empty space in MudChips`), its buttons as wide as the widest label they show, so nothing moves, and its arrow slides it to the top left corner and back, remembered in `BarInCorner`.
- When someone enters the code and the window is behind, the question card points at it, the owner's pick over a Windows notification and over the window jumping on top. View Only is the monitor icon everywhere (`I don't like the "Eye" icon`), Ask for Control the mouse.
- One design scale (`One 150 ms`): a 150 ms ease out for every fade, colour and slide in the page and in WPF, the shared 120 ms for a page hover, spacing of 4, 8, 12, 16 and 24 px, radii of 20, 15, 10 and 6 px and pills, and no motion when Windows shows none. What floats over a picture casts a third, deep shadow, `0 12px 40px` at 50% black, since a slighter one vanished on a dark picture: the chip over the helper's picture (the shared `--picture-chip-shadow`) and `OverlayPill` for the bar, the question card and the outlines' badge. The code is 32 px (pick A), the one size above the shared five; the icon is the pointer (pick A).
- Pause cannot be undone by the helper (`Do this safely so it can't be overwritten`): no frame leaves, their input is dropped, and they see `Paused` over their last picture, blurred.
- Every older version is refused (`it should always force update, even if it isn't urgent, just to be sure`): each release raises `Update:Latest`, however small.
- Azure holds the minimum: the one App Service and its lock, Title Case names, nothing temporary left behind. The relay keeps its `azurewebsites.net` address, the owner's pick over a custom domain.
- Test windows go only where `Docs/Verify.md` says: on the gaming PC the portrait monitor, never over what the owner watches; on the work laptop nothing ever on the big right screen.
- Set aside: TURN (`I don't want an extra layer for now, but it is important for the future`), so about one network in five, strict offices and carriers, will not connect; code signing (`it costs too much and is too much work`); other languages. TURN's options and rules are in `Docs/Security.md`.

## Looks Wrong But Is Not
- The sharer's window minimises while live, never hides: a hidden WebView2 throttles its page. Capture runs on while it is minimised.
- The helper's code field empties once a join got in, a wrong code included, since a code works once; after `Nobody is waiting with this code`, usually a typo, it stays.
- A still screen reads 1 to 3 fps or `Still`: frames come only when the screen changes.
- A slow link keeps the full resolution and turns coarser, then slower: a smaller picture measured blurrier for text on every slow link tried. A healed freeze shows a second of old frames.
- Coloured text looks a touch soft: NV12 keeps colour at half resolution, like every video stream.
- Fit to Window never scales a picture above its own size, Full Screen does. Full Screen needs a real click, since Chromium refuses it to scripts and DevTools.
- The sharer's own mouse holds the helper back a second (`Waiting for Their Mouse`), a mouse jiggler's zero distance move included until the fix in `Docs/Verify.md`.
- The helper's clicks never press the bar: it lets their click through to the window beneath and fades under their pointer. Another topmost window can cover the bar for an instant, until the foreground hook raises it again.
- The bar's dot turns amber for a second when Chromium calls a busy link disconnected, often before any resume is needed.
- On one PC with control allowed, the injected pointer over the helper's own window echoes back; across two PCs it cannot.
- `Too many tries, wait a minute and try again` comes after 10 joins a minute from one address, right code or not.
- The relay forwards a message without the sender's abort token: a Deny sent just before leaving must still arrive.
- The helper's Disconnect says nothing; the sharer's Stop Sharing says `You stopped sharing`, since its window comes forward after it.
- After the WebView2 browser crashes, a new page starts on Allow Control with a fresh code (`MainWindow.ReplacePageAsync`); a renderer crash only reloads the page.
- A Release build ignores every test switch and every `WEBVIEW2_*` variable, so nobody can open its page to DevTools; tests drive Release copies with UI Automation (`Docs/Verify.md`).
- A greyed button has no tooltip (the shared rule), so the helper's mode chip reads `Asked for Control` while an ask waits.
- The bar's arrow has a button template of its own: a template shows its content once, and the lit copy took the arrow's icon away.
- The Desktop project names `win-x64` in `RuntimeIdentifiers` and turns the single file analyzer on in every configuration, so Debug and Release restore alike and share one lock file.

## Verify
- Checks: `powershell -File ~/.claude/scripts/Check.ps1` from the repository root, then `powershell -File ..\LetsShared\Sync.ps1 -App . -Check`, which must print `Shared Copy Matches`.
- A ponytail ultra audit over what the round grew (dead parameters, single use wrappers, settings nobody sets), applied and named in the report.
- Then only the tests the change reaches, once, on the final code, and a look over CDP at the screens it touched: `Docs/Verify.md`.

## Every Repository Of The Owner's
The owner's rules of 1 December 2026, beyond the global file:
- The README has at most one picture. Every Features bullet starts with a verb, the last Technical details bullet is the licence (`MIT, see [LICENSE.txt](LICENSE.txt)`), and a downloaded exe gets this Important line word for word: `Windows may warn on the first run since the app is not signed: More info, then Run anyway`.
- The GitHub description is one or two sentences: what the app is, then what it does best.
- One workflow run stays visible in Actions: after a push, cancel and delete the runs it started (a release's run finishes first), then delete every run but the newest with `gh run list -L 100 --json databaseId -q '.[1:][].databaseId' | xargs -rn1 gh run delete`.
