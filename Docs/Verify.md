# LetsControl, Verify

How a change is checked, the scripts that do it and the numbers to compare with. Read at step 6 of every round. Part of `CLAUDE.md`, its rules bind the same way.

## Checks

- `dotnet build LetsControl.slnx` with zero errors and warnings; `dotnet build LetsControl.slnx -c Release -warnaserror` is what the GitHub workflow runs, then `node Tests/relay.mjs Release`.
- `dotnet format analyzers` and `dotnet format style` with `--verify-no-changes --severity info` on `LetsControl.Data`, `LetsControl.Services`, `LetsControl.Desktop` and `LetsControl.Relay`, one at a time (they refuse the `.slnx`).
- `csharpier format .` then `csharpier check .`; `powershell -File ~/.claude/scripts/RazorStyle.ps1` from the root (the gaming PC only; on the work laptop the Razor files are checked by hand against the ones around them); `git ls-files --eol` with no `w/lf` (new files counted with `git add -N`). Files written by tools or `sed` come out LF and are turned back to CRLF before the check.
- Comments: a throwaway Node scan reads every comment in the C#, CSS, JS, Razor, XAML and the `Tests` scripts and reports one over ten words, a word starting lower case, one ending in a symbol, two comment lines in a row, and a C# comment above a type or method. Its known false alarms: the comments above `InputInjector.s_buttons` and `s_virtualKeys` (tuple types it reads as methods), the local `Back` in the same file's self test, and `v1.0` in `AppInfo`.
- Title Case: a throwaway Node scan reads every string in the C#, Razor, XAML and CSS and reports a label whose words mix capitals, a capitalised joining word, a string ending in a symbol, and two sentences in one string; log lines (every word capitalised), notice sentences, `Sharing For` and the empty state's sentence are its false alarms.
- Self tests: each class with one runs it under `Debug.Assert` in Debug builds. To run them without an assert that could kill a test copy, a throwaway file based app (`dotnet run SelfTest.cs`, `#:project` on Services, `Configuration=Release`, `JsonSerializerIsReflectionEnabledByDefault=true` since file based apps turn reflection JSON off, per monitor aware) calls each `SelfTestPasses` by reflection: all true on 27 November 2026.

## The Sandbox

- Debug builds only, each switch an environment variable read through `AppInfo.TestSwitch`:

| Switch | What |
|---|---|
| `LETSCONTROL_ROOT=<folder>` | Every folder under it (`AppData`, `LocalAppData`, `Documents`) and its own single instance signal, so copies run side by side and never touch an installed LetsControl |
| `LETSCONTROL_DEBUG_PORT=<port>` | `--remote-debugging-port` for driving the page over the DevTools protocol |
| `LETSCONTROL_SHOW_BAR=1` | The bar and frame show in captures, the helper's picture included |
| `LETSCONTROL_HIDE_WINDOW=1` | The main window stays out of captures (the demo's helper) |
| `LETSCONTROL_CHECK_SECONDS=<seconds>` | The 30 minute keep sharing check, and the minute to answer it, both become this many seconds |
| `LETSCONTROL_ASK_SECONDS=<seconds>` | The consent question's 2 minutes become this many seconds |
| `LETSCONTROL_QUIET=1` | The window never takes focus: it opens and comes forward without activating, for tests on a PC someone is using |
| `LETSCONTROL_ONLY_SCREEN=<device>` | Sharing any monitor but this one (`\\.\DISPLAY1`) stops before the bar or frame is drawn |

- `Tests/Start-Copies.ps1` stops the sandboxed copies, builds Debug (`-NoBuild` skips it), seeds each sandbox's `settings.json` and starts a sharer (`sandbox-a`, port 9301) and a helper (`sandbox-b`, port 9302) under `%TEMP%\LetsControl Tests`, both quiet and guarded to the shared monitor (Chromium's `Screen N` is Windows' Nth attached display). `-Screen` names the monitor to share (`Screen 1` by default); by default both windows go on the monitor that is not shared, so the helper's picture never sits under the injected pointer (on the owner's PC the portrait one at 2560, -510); `-SameScreen` puts both on the shared one instead, the sharer top left and the helper bottom right at the window's smallest size. `-Server ws://localhost:5080` points both at a local relay, `-ShowBar` keeps the bar in captures, `-Check <seconds>` shortens the keep sharing check.
- `Tests/Read-Bar.ps1` prints the bar's texts and buttons with their centres and widths in screen pixels and each button's automation status (why it is lit), through UI Automation, so a test can read the bar and press its buttons with a real click even though no capture shows it. It reads only the window named `LetsControl`, or the one `-Title` names (`-Title "LetsControl Question"` for the question card); the frame and the helper's dot are `LetsControl Frame` and `LetsControl Pointer`. The bar's arrow reads `Move to the Corner` or `Move to the Middle`, its automation name.
- `Tests/Catch-Typing.ps1` shows a topmost window with a text box at a given rectangle and prints, as UTF-8 JSON, its text, whether something tried to close it and how often it lost the foreground. The edge pass types into it only while it holds the foreground (`guard`): on 28 November 2026 a first version that failed to start let the helper's click land on the app beneath, and the test's text was typed into that app.
- `Tests/Set-Resolution.ps1 -Device \\.\DISPLAY2 -Width 1080 -Height 1920` changes the named monitor's resolution without writing it to the registry, so a restart undoes it too; it refuses to run without `-Device`, since a default of `\\.\DISPLAY1` changed the owner's main monitor during a pass on the second one on 28 November 2026; `-Reset` puts every monitor back. The edge pass always resets, whatever happened.
- `Start-Copies.ps1 -Screen "Screen N"` writes Windows' Nth display into the sharer's `settings.json` (`Screen`), so the app shares it without anyone choosing; `-Check` and `-Ask` set the two waiting switches. On a PC with one monitor both windows go on it, as `-SameScreen` does.
- `Tests/Catch-Click.ps1` shows a borderless window that never takes focus at a given rectangle for some seconds and prints where it was clicked, so a test can put it under the bar and see the helper's click pass through without clicking anything else.
- The sandboxes use the Azure relay by default. It allows 10 joins a minute per address, so leave a minute between full scenario runs.
- Stop every copy, `node.exe` and stage Edge window a test started before ending a turn (`Stop-Process -Id`); other `node.exe` processes on the PC are not the test's.

## On The Work Laptop

The work laptop (i5-1335U, 32 GB, Iris Xe, Windows 11 Build 26300) has two screens: its own 1920 x 1080 at 125% on the left (`\\.\DISPLAY1`, the primary, with the taskbar) and a big 1920 x 1080 one at 100% on the right (`\\.\DISPLAY2`) that everyone around sees. The owner's rule of 27 November 2026: `Absolutely do not show anything on my right (bigger) screen ... quite literally nothing should be shown there`, and the owner keeps using the PC while tests run.

- Everything runs on the laptop screen: `Start-Copies.ps1 -SameScreen` with `Screen 1`, which `LETSCONTROL_ONLY_SCREEN=\\.\DISPLAY1` guards; the windows open where `settings.json` says, already placed before WPF first shows them (`WindowPlacement` in `SourceInitialized`), so never on the screen under the mouse.
- Every process a test starts is hidden (`windowsHide`), no browser or Edge stage is opened, the clipboard case and the four that type, press keys or change the resolution are skipped (`SKIP=27,42,43,44,45`), and nothing changes a display setting: the display change case sends `WM_DISPLAYCHANGE` to the sharer's own `SystemEvents` window instead.
- The pointer jumps straight to a spot (`Move-Pointer.ps1 -Jump`), never gliding across the big screen, and goes back where it was when a test ends. Spots are picked clear of the helper's window. The owner's own mouse holds the helper back for a second, so pointer checks try again.
- Nothing is typed or pressed into the owner's apps: keys and text are checked as they leave the helper's page and kept from the sharer (`muzzle`), Shift is the only key held, for a few hundred milliseconds. Typing on the sharer, real keys on the helper's keyboard, the lock screen and a UAC prompt are left for the gaming PC.
- .NET 11 lives in `%LocalAppData%\Microsoft\dotnet11`, so each shell sets `DOTNET_ROOT` and `PATH` first; the Azure CLI there is the employer's, so no Azure work (the relay, the two network test) happens from the laptop.

## The Relay Test

`node Tests/relay.mjs [Debug|Release]`, no screen and no window, about 10 s: it starts the built relay on port 5081 and a second with `--Update:Latest=1.0.1` on 5082, and checks the home page, a host and a join pairing and forwarding both ways, the room number freed once paired, one join per room, text after pairing ending both, a browser's `Origin` refused, ten connections per address and the eleventh refused, forwarding capped at 256 KB, a message over 64 KB cut off, a resume pairing two by id and ending with either, other ids refused, every version below the newest refused, and ten joins a minute. 14 of 14 on 27 November 2026, run by the GitHub workflow on every push.

## The Scenario Test

`node Tests/scenarios.mjs <folder> [sharer address] [helper address]`, after `Start-Copies.ps1`, 16 checks, each read on both sides:

1. A wrong code is refused on both sides and the sharer gets a new one.
2. Deny tells the helper `They chose not to share their screen`, the sharer gets a new code.
3. View Only: the monitor is mapped (from the sharer's log), the pointer does not move, Chromium's notice is hidden, the time from Connect to the dialog and from the answer to the picture, both sides' `stats()`.
4. Control given from the sharer's page: the pointer lands within 2 px at four spots clear of the helper's window, and Shift is seen held and let go on the sharer (`GetAsyncKeyState`).
5. Control taken back: the pointer stops moving again.
6. The helper disconnects: the sharer reads `They disconnected` and gets a new code.
7. The sharer stops from the page: the helper reads `They stopped sharing`.

- The consent dialog ignores a yes for its first half second, so the test waits 600 ms before answering.
- A helper address like `74.152.65.179:9312` drives a copy on another PC: everything checked on the sharer (pointer, keys, notice) stays on this one.
- Results on 26 November 2026, all 16 passing: one PC on `Screen 1` (2560 x 1440) and `Screen 2` (the rotated 1440 x 2560 at 2560, -510), and across two networks with the helper on an Azure VM, both monitors; that evening again through the Azure relay once checks 6 and 7 read the messages (the dialog 379 ms after Connect, the picture 1169 ms after the answer).
- 28 November 2026 on the gaming PC with its main monitor alone attached and switched off (capture runs on regardless), through the Azure relay, 16 of 16: the dialog 966 ms after Connect, the picture 1150 ms after the answer, route `host`, every pointer spot exact. Two hours later the picture took 2.4 s after the answer on the final build and 2.5 s on the round 3 build alike: a monitor left off goes into power saving and its first frame comes late, so compare timings only on a monitor that is on.
- 27 November 2026 on the work laptop through the Azure relay, 16 of 16: the laptop screen mapped as `\\.\DISPLAY1`, route `host` with the real address `192.168.0.186`, AV1 in software, the dialog 1228 ms after Connect, the picture 1365 ms after the answer, every pointer spot within 1 px.

## The Edge Case Pass

`node Tests/edges.mjs [folder] [first group] [last group]` (14 groups, 66 checks, about 8 minutes; the owner asked for 15 to 20 minutes of testing a round, which the pass, the scenario test and the measurements fill) builds nothing (build Debug first), starts its own local relay from `LetsControl.Relay\bin\Debug`, restarts the sandboxes only where a group needs it (`-SameScreen`, `-Check 8 -Ask 6` for the waiting groups) and prints a line per check with the seconds it took, a line per group and the total; `SKIP=7,12` leaves groups out, `ROUNDS=50` makes group 7 a soak, `RESOLUTION=1` runs group 13, `SCREEN="Screen 2"` runs it all on the second monitor (the owner's rule of 28 November 2026: `I don't want the windows open on top of my Netflix screen`, so while the owner uses the main monitor every test window, sandbox and click stays on the portrait one). It waits only where nothing can be observed and polls everything else; the relay's 10 joins a minute per address are counted, and only group 2 waits for them. Rewritten on 29 November 2026 from 61 cases and 55 minutes, the owner's word: `Do like 10 or 20 shorter ones from now on, maybe rewrite or do something so it's efficient`. The cursor alone no longer changes the picture, so the pass flashes a small window of its own (`Tests/Blink.ps1`, never focused, click-through) wherever it needs frames to flow.

1. Relay down and back: the Offline panel at start and Try Again; the helper with the relay down; a relay restart while waiting gives a new code; a relay restart during a session keeps it.
2. Codes without a session: dashes and spaces; too few digits and Enter (says so); three wrong codes, then the right one; Connect twice joins once; Enter and Connect at once join once; the helper cancels while asked; the sharer leaves the page while waiting; a silent join gives a new code and never the Offline panel; the code copied (with clipboard history on).
3. One View Only session: the dot lands and the real pointer stays still; Ask for Control lights the bar; Type Text leaves the page as sent; Actual Size scrolls and the dot still lands; the notices over the picture; neither page can be left; the helper's window minimised and back; a display change measures the screen again.
4. One Allow Control session with one text box: typed text and keys reach it; every mouse button and a double click; a drag selects text; paused, nothing leaves and nothing they send unpauses it; nothing forged lands while paused or only watching; typed text stops at 2000 characters; held keys let go when control is taken back and when the picture loses focus; your own mouse comes first; their click never presses the bar; the bar lets their click through; control switched ten times; the box stayed open.
5. The bar: Allow and Take Back by real clicks; nothing moves while texts change (25 s, a 6 s freeze in it); the bar rises over a window brought to the front; the arrow ignores their marked click and moves it to the corner, kept for the next session, then back.
6. Windows and keys: a second start shows the first window; the question brings a minimised window forward; the question card and its Open; Alt+F4 keeps the helper open; every key on the helper's keyboard goes over.
7. Sessions in a row: three, each timed, the sharer's memory before and after.
8. The screen, the cursor, the sound and the mouse: the Screen select names the shared monitor; the picture's frame rate follows the monitor; their cursor comes apart from the picture; a title button gives the keyboard back to the picture; their sound flows once shared and Mute shows; the sharer's own mouse shows `Waiting for Their Mouse`; paused, no cursor and no sound.
9. The network: Shift held and the helper frozen 9 s, let go; control switched during the freeze reaches the helper once healed; the sharer frozen 20 s, lost, the bar's dot amber, back, frames flowing; closing LetsControl while the picture is down says so at once.
10. Crashes and closes: the sharer's page crashes, the helper's page crashes, the helper's app killed.
11. Keep sharing and nobody answers (`-Check 8 -Ask 6`): nobody answers the question; keep sharing asked and kept; then left unanswered; the sharer closes LetsControl while asked.
12. An outdated copy is told to update (the relay started with `--Update:Latest=9.9`).
13. A real resolution change moves clicks and the frame (`RESOLUTION=1` only, it flickers the monitor).
14. The sharer closes LetsControl during a session, then too many tries, last, so nothing waits out the minute after.

- 29 November 2026, round 11: 66 of 66 in 441 s on the third run; 64 of 66 on the second, both left fixed and passing on their own (a Connect pressed before Blazor enabled it, the drawn cursor not hidden on a pause until the next move); the first run found two real faults the old pass could not see, since they came with this round: the sharer's minimised page delayed its timers by a second (moves held back 4 ms lagged, and a sharpening timer slept), and a helper that skipped to a whole frame while minimised waited for good when its one ask was refused. The second run took 463 s.

## By Hand

- The whole WebView2 browser killed (the `msedgewebview2.exe` of a sandbox without `--type`): while waiting, a new page with a new code within seconds; during a session on either side, that side starts over saying nothing and the other reads `They stopped sharing` or `They disconnected` 0.8 s later (28 November 2026; before the goodbye also went over the relay it was `Lost the connection` about 16 s later).
- Every state at four page sizes (1920 x 1009, 1600 x 845, 1264 x 680 and 944 x 561, through `Emulation.setDeviceMetricsOverride`): the code, the empty and typed field, the menu, About, the question, waiting, live view only and in control on both sides, paused, the Keys menu, Type Text, Actual Size, each reason the picture stopped, and the end, each measured for sideways scrolling, clipped labels and anything past the window. None on 26 and 28 November 2026; on 28 November the pictures showed Actual Size centring an oversized picture past its left edge, out of scrolling's reach, now fixed (`place-content: safe center`) and checked by case 31. The bar was grabbed with `-ShowBar` in View Only, asked, In Control and paused.
- Left for the owner after 28 November 2026: the lock screen and a UAC prompt during a session (nobody at the PC can unlock it or answer the prompt), the Screen select moving a live session to another monitor (the sandboxes are kept to one monitor by `LETSCONTROL_ONLY_SCREEN`, so its list holds one), and a touch tap on the bar (no touchscreen).

## Two Networks

- The owner's PC shares, a temporary Windows Server 2025 VM in Azure helps (Standard D2s v6 in Belgium Central; the DSv5 family had no quota there and `Microsoft.Compute` needed registering first). Its desktop runs through auto logon and an interactive scheduled task (a Startup folder entry did not start it), a Debug self-contained build comes from a temporary storage blob, and a port proxy plus an NSG rule open its DevTools port to the owner's address only. Everything went in one resource group, deleted with the Network Watcher group Azure made for it right after (the owner's rule: nothing left behind).
- Measured on 26 November 2026 across the home connection and Azure: route `srflx` (STUN), round trip 7 to 18 ms, the dialog 0.4 s after Connect, the picture 1.0 to 1.1 s after the answer.
- 28 November 2026, the same way (the group `LetsControlTest`, a storage blob, a password made for the VM alone and deleted with it; `start.cmd` written with `WriteAllLines`, since a here document left literal `
` in it once): the scenario test 16 of 16 through the new Azure relay, route `srflx`, round trip 9 to 10 ms, the dialog 1.0 s after Connect, the picture 1.7 s after the answer. Then the real network change: a `NetDrop` task on the VM (run as SYSTEM through `az vm run-command`) turned its adapter off for 20 s during a live session, and both sides resumed (`Docs/Session.md`). Both resource groups, the test's and the `NetworkWatcherRG` Azure made for it, were deleted right after.
- Typing: the helper clicked a text box on the shared screen and typed Shift+H, e, l, l, o, space, 1, 2, 3, Enter, x, Backspace; the box read `Hello 123` and a new line.
- Full Screen needs a real mouse press (Chromium refuses DevTools clicks, `Docs/Behaviour.md`): pressed with `mouse_event`, the remote box filled the monitor and `navigator.keyboard.lock()` resolved.

## Picture Fidelity

- How sharp and how smooth the picture really is, measured with throwaway scripts (28 November 2026): a WinForms window of small coloured text and thin lines on the shared monitor, still or scrolling a pixel per paint (`Refresh` in a loop, so it changes every frame at 165 Hz); the real screen with `CopyFromScreen` as raw BGRA; the helper's decoded frame drawn from its `<video>` into a canvas and read as raw RGBA through `FileReader`; the captured frame through `ImageCapture.grabFrame` on the sharer, with `getDisplayMedia` wrapped over DevTools to keep the track; both compared in Y, Cb and Cr PSNR over the still part of the screen. Frames counted at capture (`MediaStreamTrack.stats`), encoding and decoding over the same seconds, the quantiser from `qpSum` over `framesEncoded`, CPU from the sharer's processes. Sender settings were patched into the page over DevTools (`setParameters`, `setCodecPreferences` on both sides, the answer's `fmtp`) and every trial started fresh copies, so no patched page outlived it.
- The numbers are in `Docs/Classic.md`, Measured. The helper's window was kept out of captures (`LETSCONTROL_HIDE_WINDOW=1` on both copies), so the picture never showed itself.
- Other encoders without a session: the grab sent into a page as raw RGBA over DevTools, drawn into an `OffscreenCanvas` (still, scrolled a pixel a frame, or a panning photo with text) or wrapped straight as an `RGBX` `VideoFrame`, encoded with `VideoEncoder` paced at 60, decoded with `VideoDecoder` and compared in Y, Cb and Cr; a decoder handed frames it never gets back stalls, so close every frame but the last. A limited range decode reads as lost brightness, so check the fitted Y as well.
- Slow links without a slow network: the sender capped with `setParameters` (`maxBitrate` 3, 1.5 or 0.6 Mbps) makes the encoder's `targetBitrate` and quantiser behave as under congestion; a panning photo for video-like content is an InPrivate Edge app window over the shared area, placed with `SetWindowPos`, since Edge's own window position is in its scale. The `Slow Network` chip: squeezed to 3 Mbps mid session it showed after 3 to 5 s, freed to 60 Mbps it went within 5 s, and a still screen never showed it.
- Compare the encoder only on a still part of the screen: anything that changes between the grab of the real screen and the helper's frame (a streaming chat, a clock) reads as loss.

## Measuring The Picture

- Classic Sharing was compared the same way while it existed (28 November 2026, a `ClassicSharing` setting since removed); its numbers are in `Docs/Classic.md`.

- Each run starts fresh copies, an InPrivate Edge app window over the shared monitor placed with `SetWindowPos` (its client area at the monitor's corner), drawing scrolling text, a panning photo, a video at 60 changes a second, a game (a fast pan and zoom with 60 spinning shapes every frame) or a still page with typing, plus a time code: a red marker and 32 bits of `Date.now()` in 16 px squares, redrawn every frame.
- The helper finds the marker once, then reads the time off every frame it shows (`requestVideoFrameCallback`), so the delay is the stage's paint to the helper's frame on one clock. Frames a second come from the picture chip, bitrate from `stats()`, CPU from each copy's app and WebView2 processes, sharpness from the still page against `CopyFromScreen`.
- A slow link: WebRTC's encoder capped with `setParameters` and the `picture` channel's `send` wrapped in a token bucket at the same rate, its `bufferedAmount` counting what waits; the bucket must hold at least one 64 KB piece or nothing ever passes. Packet loss cannot be made on this PC without admin rights.
- A freeze: the sharer's network service suspended with `NtSuspendProcess` for 1.5 s half way through a run, as edge case 40 does for 24 s.
- Each run reports every second on its own: frames shown, the delay, the bitrate, the quantizer, the bitrate target and the time in line, since an average hides the dips that matter.
- A forced fallback: `VideoEncoder.isConfigSupported` wrapped in the sharer's page before sharing to refuse the GPU's AV1 (then H.264 is chosen) or every GPU encoder (AV1 in software).
- Pointer delay under load: Allow Control, the game stage, the helper's page moved over the picture 30 times with `Input.dispatchMouseEvent`, a small watcher printing `GetCursorPos` with Unix milliseconds, each move timed until the cursor lands within 4 px.
- Where the delay goes: temporary time stamps in the slot header (Windows' present time from `SystemRelativeTime`, after the copy, into the page), the frame header (encoded) and the helper (arrived, decoded), all on Unix milliseconds of one PC; removed afterwards.
- Startup: the picker, `grabFrame`, `isConfigSupported` and the offer wrapped in the sharer's page, timed from the answer to the helper's `data-ready`. Measure on a freshly started PC too: the graphics driver's device creation slows with thousands of test sessions.
- A soak: the game stage for 600 s, every second's frames and delay, memory read with `Memory.ps1` (private bytes of each copy's app and WebView2 processes) at the start and near the end.
- A Debug build converts on the CPU two and a half times slower than Release, so compare CPU only with the GPU's conversion working (`Converted On The CPU` in the log says it is not).

## Input Latency

- How long a pointer move takes from the helper's page to the sharer's cursor, one PC so one clock: a poller watches `GetCursorPos` while the page moves the pointer (a throwaway script). 28 November 2026 on the gaming PC: median 8 ms fresh, 3 ms after the sharer sat minimised for 5.5 minutes, so nothing slows down while it rests.

## Frame Rate

- Measure with motion on the shared screen (an animated page, InPrivate Edge full screen on that monitor, or the scrolling test pattern of Picture Fidelity), reading both sides' `stats()` every 2 s for 30 s. The helper's picture chip shows the same frame rate live.
- 26 November 2026, 2560 x 1440 at 240 Hz, across two networks, the real app: 59.90 and 59.94 fps sent and shown, every 2 s window between 59.4 and 60.4, AV1 at 2.3 Mbps, about half of one core for LetsControl and its WebView2.
- The trials behind the settings (capture asked / sender cap): 30/30 gave 29.3; 60/60 57.4; 120/120 59.8 to 60.0; 120/61 58.3; 120/30.5 30.0; nothing asked 29.3; with Windows Graphics Capture switched off (`--disable-features=AllowWgcScreenCapturer`) 240/240 still 59.9. VP9 at 60: 3.1 Mbps, 56% of a core; H.264 on the AMD encoder: 9.8 Mbps, 73%; AV1: 2.3 Mbps, 50%.
- Never leave a trial's patched page behind: a page patched over DevTools keeps its patch until reloaded, and one forced H.264 on a later run.
- The work laptop is not measured for speed: the owner's word of 27 November 2026 is that LetsControl mostly runs on better hardware and nothing is tuned for a slow laptop.

## Looking At It

- Pages: a CDP screenshot of each copy (`Page.captureScreenshot`); the bar and frame: a screen grab with `-ShowBar`, since they are kept out of every capture otherwise, cropped to them on a PC in use.
- The lone exe: start the published exe alone in an empty folder with `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=--remote-debugging-port=9333` and read its page: on 26 November 2026 v1.0 showed a code from the Azure relay and logged `Started LetsControl v1.0 On Windows 11 Build 26300`.
