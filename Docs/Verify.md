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
| `LETSCONTROL_SCREEN=<name>` | The picker entry to share without asking (`Screen 1`, `Screen 2`), for PCs with several monitors |
| `LETSCONTROL_SHOW_BAR=1` | The bar and frame show in captures, the helper's picture included |
| `LETSCONTROL_HIDE_WINDOW=1` | The main window stays out of captures (the demo's helper) |
| `LETSCONTROL_CHECK_SECONDS=<seconds>` | The 30 minute keep sharing check, and the minute to answer it, both become this many seconds |
| `LETSCONTROL_QUIET=1` | The window never takes focus: it opens and comes forward without activating, for tests on a PC someone is using |
| `LETSCONTROL_ONLY_SCREEN=<device>` | Sharing any monitor but this one (`\\.\DISPLAY1`) stops before the bar or frame is drawn |

- `Tests/Start-Copies.ps1` stops the sandboxed copies, builds Debug (`-NoBuild` skips it), seeds each sandbox's `settings.json` and starts a sharer (`sandbox-a`, port 9301) and a helper (`sandbox-b`, port 9302) under `%TEMP%\LetsControl Tests`, both quiet and guarded to the shared monitor (Chromium's `Screen N` is Windows' Nth attached display). `-Screen` names the monitor to share (`Screen 1` by default); by default both windows go on the monitor that is not shared, so the helper's picture never sits under the injected pointer (on the owner's PC the portrait one at 2560, -510); `-SameScreen` puts both on the shared one instead, the sharer top left and the helper bottom right at the window's smallest size. `-Server ws://localhost:5080` points both at a local relay, `-ShowBar` keeps the bar in captures, `-Check <seconds>` shortens the keep sharing check.
- `Tests/Read-Bar.ps1` prints the bar's texts and buttons with their centres and widths in screen pixels and each button's automation status (why it is lit), through UI Automation, so a test can read the bar and press its buttons with a real click even though no capture shows it. It reads only the window named `LetsControl`, or the one `-Title` names (`-Title "LetsControl Question"` for the question card); the frame and the helper's dot are `LetsControl Frame` and `LetsControl Pointer`. The bar's arrow reads `Move to the Corner` or `Move to the Middle`, its automation name.
- `Tests/Catch-Typing.ps1` shows a topmost window with a text box at a given rectangle and prints, as UTF-8 JSON, its text, whether something tried to close it and how often it lost the foreground. The edge pass types into it only while it holds the foreground (`guard`): on 28 November 2026 a first version that failed to start let the helper's click land on the app beneath, and the test's text was typed into that app.
- `Tests/Set-Resolution.ps1 -Device \\.\DISPLAY2 -Width 1080 -Height 1920` changes the named monitor's resolution without writing it to the registry, so a restart undoes it too; it refuses to run without `-Device`, since a default of `\\.\DISPLAY1` changed the owner's main monitor during a pass on the second one on 28 November 2026; `-Reset` puts every monitor back. The edge pass always resets, whatever happened.
- On a PC with one monitor, `Start-Copies.ps1` shares `Entire screen` (Chromium's name for a lone monitor; `Screen 1` matches nothing there and the picker would wait) and puts both windows on it, as `-SameScreen` does. With `-Screen NoSuchScreen` the windows go on the first monitor.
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

`node Tests/edges.mjs [folder] [first case] [last case]` (61 cases, about 55 minutes) builds nothing (build Debug first), starts its own local relay from `LetsControl.Relay\bin\Debug`, restarts the sandboxes as it needs on the shared screen (`-SameScreen`, `-Check 8` for the keep sharing cases) and prints a line per case; `SKIP=27,10` leaves cases out, `ROUNDS=50` makes case 26 a soak, `SCREEN="Screen 2"` runs it all on the second monitor (the owner's rule of 28 November 2026: `I don't want the windows open on top of my Netflix screen`, so while the owner uses the main monitor every test window, bar, frame and test box goes on the other one). A minute of it waiting out the join limit and two minutes for the unanswered question. It moves the real pointer, clicks the bar and holds Shift a moment, so the PC's owner sees their pointer jump now and then; cases 42 to 45 also type into their own text box, open Start, press Alt+F4 and change the resolution for a few seconds, so run those on a PC nobody is using. The cases:

1. Relay down at start: the Offline panel, then Try Again brings a code.
2. The helper with the relay down: `Could not reach the server, check your internet`.
3. Relay restart while a code waits: a new code within about 10 s.
4. Relay down during a session: frames keep coming, both stay live, Stop still reaches the helper.
5. The helper cancels while the sharer is asked: the dialog closes with `They left before you answered`, a new code.
6. The sharer leaves the page while a code waits: the old code finds nobody, coming back shows a new one.
7. A code typed with spaces and dashes connects, and the used code clears from the field.
8. Eight digits: Connect stays disabled and Enter does nothing.
9. Three wrong codes in a row, each burning one, then the fourth code works.
10. More than 10 joins a minute: `Too many tries, wait a minute and try again`.
11. Nobody answers: after exactly 2 minutes the helper reads `They chose not to share their screen`.
12. The keep sharing check, kept by a real click on the bar's lit Keep Sharing (automation status `Sharing stops in a minute`); the helper sees `asking` meanwhile.
13. The check unanswered: sharing stops on both sides with `Sharing stopped, nobody said to keep going` and the bar goes.
14. The bar's Allow Control, Take Back Control and Stop Sharing by real clicks, each followed on the helper.
15. A key held while control is taken back is let go on the sharer.
16. A key held while the helper leaves its window is let go.
17. The helper's app killed during a session: the sharer ends once its connection fails, about 16 s later, with `Lost the connection, check the internet on both PCs`, and the bar goes.
18. The sharer's app killed during a session: the helper ends the same way.
19. The sharer's page crashed during a session: it reloads to a new code saying nothing, the bar goes, the helper reads `They stopped sharing` within about 4 s (read from its log).
20. The helper's page crashed during a session: it reloads to its code field saying nothing, the sharer reads `They disconnected` within about 4 s.
21. The sharer closes LetsControl during a session: the helper reads `They stopped sharing` within a second.
22. The helper closes LetsControl during a session: the sharer reads `They disconnected` within a second.
23. The sharer closes LetsControl while asked: `They closed LetsControl before answering`.
24. A second start of the same copy only shows the first window, restored.
25. The question brings a minimised window forward.
26. Six sessions in a row, with the time each took to go live and the sharer's memory.
27. Copy Code puts the 9 digits on the clipboard. What was copied before comes back through Windows' clipboard history (`Tests/Restore-Clipboard.ps1`), whatever its format, and the test's code leaves the history; with clipboard history off the case is skipped. Its first version put the text back through a command line, which broke on typographic quotes and left the code on the owner's clipboard.
28. Paused: the helper's chip and blur, no frame leaves while the screen changes, the bar shows Resume, the helper's pointer does nothing, and neither forged messages from the helper's page nor a marked click on Resume unpause it; the page's switch resumes it and frames flow.
29. Watching only, the helper's dot follows their pointer, centred on the right pixel, and the real pointer never moves.
30. Ask for Control lights the bar's Allow Control (automation status `They are asking for control`), its button waits, and giving control clears it.
31. Actual Size: one of their pixels per screen pixel, scrollable, the dot still landing right when scrolled, Fit to Window back.
32. Type Text leaves the helper's page as sent, kept from the sharer so nothing is typed, and the picture chip reads `<width> × <height> · ...`.
33. A click carrying the helper's marker on Stop Sharing does nothing.
34. The helper's click on the bar passes through to a catcher window beneath, the bar solid while they only hover and after, its button not pressed.
35. The sharer's own move holds the helper's pointer back, and a second later it lands.
36. `WM_DISPLAYCHANGE` makes the sharer measure its screen again.
37. Each reason the picture stopped shows over it: locked, a prompt, the check, then nothing.
38. A join that never proves a code: a new code and the wrong code warning 30 s later, never the offline panel.
39. A relay with `--Update:Latest=9.9`: both pages show the update panel.
40. The sharer's network frozen 24 s (`NtSuspendProcess` on its WebView2 network service): the helper waits, the sharer logs `Lost The Picture's Link, Reconnecting` (its bar's dot amber), both resume, the sharer logs `Got The Picture's Link Back`, frames flow again, both still live.
41. Shift held by the helper, then the helper's network frozen 9 s: the sharer lets go of Shift while the link is down, and the link heals.
42. Type Text and keys into a real text box on the sharer's screen (`Catch-Typing.ps1`), clicked through the helper's picture: `Hello there, ünïcödé €`, a new line and a tab arrive whole, then X, Backspace and Y.
43. Real keys on the helper's keyboard (`keybd_event` with scan codes): with the helper's window brought forward by a real click on its title bar and its picture focused, the Windows key, Alt+Tab, Alt+F4 and A leave the helper's page as `MetaLeft+ MetaLeft- AltLeft+ Tab+ Tab- AltLeft- AltLeft+ F4+ F4- AltLeft- KeyA+ KeyA-`, kept from the sharer, while the helper's window stays in front and open and no Start opens. Each key is pressed only while the helper's window holds the foreground. Until 28 November 2026 this case clicked the Keys menu into the test box.
44. A real resolution change of the shared monitor alone during a session (`Set-Resolution.ps1 -Device` from the sharer's log, 1920 x 1080 or 1080 x 1920 in its own shape, and back): each time the sharer measures the screen again, the frame fits it exactly and two pointer spots land within 2 px.
45. A real Alt+F4 in the helper's window during a session, once with its title bar focused and once its picture: the window stays and the session runs on. The WPF `PreviewKeyDown` guard sees the key even while focus is inside WebView2.
46. Left, right and middle clicks and a double click through the helper's picture land on a catcher window (`Catch-Click.ps1 -All`) as those buttons, at its centre within 2 px.
47. A press, five moves and a release through the picture select text in the test box: drags work.
48. Text and keys forged from the helper's page while paused, then while only watching, never reach the box; once control is back, typed text does.
49. A forged text of 2500 characters types exactly 2000 (`InputInjector.MostText`).
50. Two network drops in one session, the sharer's then the helper's: both resume, each side logging two resumes.
51. The sharer closes LetsControl while the picture's link is frozen: the helper reads `They stopped sharing` within a second, through the goodbye sent over the relay.
52. Neither page can be left during a session: the sharer's Take Control link does nothing, the helper has no links.
53. Control switched ten times in a second: the helper's chip, the bar and the switch agree.
54. The helper's window minimised and restored: the session stays live and frames flow again.
55. Connect pressed twice at once joins once: no `Nobody is waiting`, no burnt code.
56. Enter in the code field and Connect at once: the same.
57. The question card shows while the sharer is asked and its window is not in front, goes once answered, and asked again its Open (a real click, only once the card is under the pointer) brings the sharer's window to the foreground with the question still up.
58. The bar's arrow: a marked click does nothing, a real click puts the bar in the screen's top left corner, saved, the next session starts there, and the arrow brings it back to the middle.
59. Control taken back while the helper's network is frozen 9 s reaches the helper once the link heals: its chip reads `View Only`.
60. Nothing moves while texts change: for 75 s, through View Only, In Control, paused, asked and a frozen network, with the time passing 10 s, a minute and 1m10s, the bar window, every bar button, the bar's mode chip, the helper's title, mode chip and buttons and the app bar's buttons hold their place each second; only the chips whose own text changes may move their own edge.
61. The bar rises over a window brought to the front: a topmost test box over the bar is clicked three times at different moments, and 200 ms after each the bar's Stop Sharing is on top again (`WindowFromPoint`).

- Cases 42 to 49 type, click and press for real: they act only while the test's own window is under the pointer or in front (`guard`, `windowAt`). Cases 43 and 47 to 49 follow on from the case before and run after it.

- 28 November 2026 on the gaming PC, one monitor attached and switched off: 41 of 41 on the round 3 build (every session live 1.6 to 2.2 s after Connect, the sharer's memory 169 MB to 235 MB over six, the clipboard case included); then 55 of 56 on the next build, case 20 expecting the old 16 s `Lost the connection` where the sharer now hears `They disconnected` at once; 17 to 22 again after the sharer's page also said goodbye, all passing.
- 28 November 2026, the soak (`ROUNDS=50`, case 26): 50 sessions, each live 2.5 to 2.9 s after Connect, the sharer's memory 167 MB after the first and 254 MB after the fiftieth, about where six sessions leave it, so nothing builds up.
- 26 November 2026, the final build of round 2: 27 of 27, every session live 1.3 to 1.7 s after Connect, the sharer's memory 197 MB to 255 MB over six sessions.

## By Hand

- Chromium's picker (`Start-Copies.ps1 -Screen NoSuchScreen` makes it appear on a PC with several monitors; pressed with real clicks through `Tests/Demo/Move-Pointer.ps1`, positions read from a screen grab): the helper still waiting after 40 s with no message; Screen 2 picked after 85 s and live at once; Cancel gives the sharer `Nothing was shared` and a new code and the helper `They stopped before the session started`; a window picked gives `Pick a whole screen so they can help you` and the picker again on Entire Screen.
- The whole WebView2 browser killed (the `msedgewebview2.exe` of a sandbox without `--type`): while waiting, a new page with a new code within seconds; during a session on either side, that side starts over saying nothing and the other reads `They stopped sharing` or `They disconnected` 0.8 s later (28 November 2026; before the goodbye also went over the relay it was `Lost the connection` about 16 s later).
- The helper leaving while the sharer's picker is open (`-Screen NoSuchScreen`, the helper's Disconnect, then the screen picked by real clicks): nothing is offered, the sharer reads `They left before the session started` and gets a new code (28 November 2026). `ScreenCaptureStarting` fires as the picker opens, before the pick, so it is the page's `stopping` that refuses the capture here; `MayCapture` refuses a capture asked after the helper left.
- Every state at four page sizes (1920 x 1009, 1600 x 845, 1264 x 680 and 944 x 561, through `Emulation.setDeviceMetricsOverride`): the code, the empty and typed field, the menu, About, the question, waiting, live view only and in control on both sides, paused, the Keys menu, Type Text, Actual Size, each reason the picture stopped, and the end, each measured for sideways scrolling, clipped labels and anything past the window. None on 26 and 28 November 2026; on 28 November the pictures showed Actual Size centring an oversized picture past its left edge, out of scrolling's reach, now fixed (`place-content: safe center`) and checked by case 31. The bar was grabbed with `-ShowBar` in View Only, asked, In Control and paused.
- Left for the owner after 28 November 2026: the lock screen and a UAC prompt during a session (nobody at the PC can unlock it or answer the prompt), Switch Screen (the portrait monitor was not attached), and a touch tap on the bar (no touchscreen).

## Two Networks

- The owner's PC shares, a temporary Windows Server 2025 VM in Azure helps (Standard D2s v6 in Belgium Central; the DSv5 family had no quota there and `Microsoft.Compute` needed registering first). Its desktop runs through auto logon and an interactive scheduled task (a Startup folder entry did not start it), a Debug self-contained build comes from a temporary storage blob, and a port proxy plus an NSG rule open its DevTools port to the owner's address only. Everything went in one resource group, deleted with the Network Watcher group Azure made for it right after (the owner's rule: nothing left behind).
- Measured on 26 November 2026 across the home connection and Azure: route `srflx` (STUN), round trip 7 to 18 ms, the dialog 0.4 s after Connect, the picture 1.0 to 1.1 s after the answer.
- 28 November 2026, the same way (the group `LetsControlTest`, a storage blob, a password made for the VM alone and deleted with it; `start.cmd` written with `WriteAllLines`, since a here document left literal `
` in it once): the scenario test 16 of 16 through the new Azure relay, route `srflx`, round trip 9 to 10 ms, the dialog 1.0 s after Connect, the picture 1.7 s after the answer. Then the real network change: a `NetDrop` task on the VM (run as SYSTEM through `az vm run-command`) turned its adapter off for 20 s during a live session, and both sides resumed (`Docs/Session.md`). Both resource groups, the test's and the `NetworkWatcherRG` Azure made for it, were deleted right after.
- Typing: the helper clicked a text box on the shared screen and typed Shift+H, e, l, l, o, space, 1, 2, 3, Enter, x, Backspace; the box read `Hello 123` and a new line.
- Full Screen needs a real mouse press (Chromium refuses DevTools clicks, `Docs/Behaviour.md`): pressed with `mouse_event`, the remote box filled the monitor and `navigator.keyboard.lock()` resolved.

## Picture Fidelity

- How sharp and how smooth the picture really is, measured with throwaway scripts (28 November 2026): a WinForms window of small coloured text and thin lines on the shared monitor, still or scrolling a pixel per paint (`Refresh` in a loop, so it changes every frame at 165 Hz); the real screen with `CopyFromScreen` as raw BGRA; the helper's decoded frame drawn from its `<video>` into a canvas and read as raw RGBA through `FileReader`; the captured frame through `ImageCapture.grabFrame` on the sharer, with `getDisplayMedia` wrapped over DevTools to keep the track; both compared in Y, Cb and Cr PSNR over the still part of the screen. Frames counted at capture (`MediaStreamTrack.stats`), encoding and decoding over the same seconds, the quantiser from `qpSum` over `framesEncoded`, CPU from the sharer's processes. Sender settings were patched into the page over DevTools (`setParameters`, `setCodecPreferences` on both sides, the answer's `fmtp`) and every trial started fresh copies, so no patched page outlived it.
- The numbers are in `Docs/Session.md`, Picture Fidelity. The helper's window was kept out of captures (`LETSCONTROL_HIDE_WINDOW=1` on both copies), so the picture never showed itself.
- Compare the encoder only on a still part of the screen: anything that changes between the grab of the real screen and the helper's frame (a streaming chat, a clock) reads as loss.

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
