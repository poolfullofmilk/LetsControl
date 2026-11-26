# LetsControl, Verify

How a change is checked, the scripts that do it and the numbers to compare with. Read at step 6 of every round. Part of `CLAUDE.md`, its rules bind the same way.

## Checks

- `dotnet build LetsControl.slnx` with zero errors and warnings; `dotnet build LetsControl.slnx -c Release -warnaserror` is what the GitHub workflow runs.
- `dotnet format analyzers` and `dotnet format style` with `--verify-no-changes --severity info` on `LetsControl.Data`, `LetsControl.Services`, `LetsControl.Desktop` and `LetsControl.Relay`, one at a time (they refuse the `.slnx`).
- `csharpier format .` then `csharpier check .`; `powershell -File ~/.claude/scripts/RazorStyle.ps1` from the root; `git ls-files --eol` with no `w/lf` (new files counted with `git add -N`).
- Comments: a throwaway Node scan reads every comment in the C#, CSS, JS, Razor, XAML and the `Tests` scripts and reports one over ten words, a word starting lower case, one ending in a symbol, two comment lines in a row, and a C# comment above a type or method. Its one known false alarm: the comment above `InputInjector.s_buttons`, a tuple array it reads as a method.
- Title Case: a throwaway Node scan reads every string in the C#, Razor, XAML and CSS and reports a label whose words mix capitals, a capitalised joining word, a string ending in a symbol, and two sentences in one string; log lines (every word capitalised) are its only false alarms.

## The Sandbox

- Debug builds only, each switch an environment variable:

| Switch | What |
|---|---|
| `LETSCONTROL_ROOT=<folder>` | Every folder under it (`AppData`, `LocalAppData`, `Documents`) and its own single instance signal, so copies run side by side and never touch an installed LetsControl |
| `LETSCONTROL_DEBUG_PORT=<port>` | `--remote-debugging-port` for driving the page over the DevTools protocol |
| `LETSCONTROL_SCREEN=<name>` | The picker entry to share without asking (`Screen 1`, `Screen 2`), for PCs with several monitors |
| `LETSCONTROL_SHOW_BAR=1` | The bar and frame show in captures, the helper's picture included |
| `LETSCONTROL_HIDE_WINDOW=1` | The main window stays out of captures (the demo's helper) |
| `LETSCONTROL_CHECK_SECONDS=<seconds>` | The 30 minute keep sharing check, and the minute to answer it, both become this many seconds |

- `Tests/Start-Copies.ps1` stops the sandboxed copies, builds Debug (`-NoBuild` skips it), seeds each sandbox's `settings.json` and starts a sharer (`sandbox-a`, port 9301) and a helper (`sandbox-b`, port 9302) under `%TEMP%\LetsControl Tests`. `-Screen` names the monitor to share (`Screen 1` by default); both windows go on the monitor that is not shared, so the helper's picture never sits under the injected pointer (on the owner's PC the portrait one at 2560, -510). `-Server ws://localhost:5080` points both at a local relay, `-ShowBar` keeps the bar in captures, `-Check <seconds>` shortens the keep sharing check.
- `Tests/Read-Bar.ps1` prints the bar's texts and buttons with their centres in screen pixels, through UI Automation, so a test can read the bar and press its buttons with a real click even though no capture shows it.
- The sandboxes use the Azure relay by default. It allows 10 joins a minute per address, so leave a minute between full scenario runs.
- Stop every copy, `node.exe` and stage Edge window a test started before ending a turn (`Stop-Process -Id`).

## The Scenario Test

`node Tests/scenarios.mjs <folder> [sharer address] [helper address]`, after `Start-Copies.ps1`, 16 checks, each read on both sides:

1. A wrong code is refused on both sides and the sharer gets a new one.
2. Deny tells the helper `They chose not to share their screen`, the sharer gets a new code.
3. View Only: the monitor is mapped (from the sharer's log), the pointer does not move, Chromium's notice is hidden, the time from Connect to the dialog and from the answer to the picture, both sides' `stats()`.
4. Control given from the sharer's page: the pointer lands within 2 px at four spots (0.02/0.98, 0.25/0.25, 0.75/0.5, 0.5/0.9) and Shift is seen held and let go on the sharer (`GetAsyncKeyState`).
5. Control taken back: the pointer stops moving again.
6. The helper disconnects: the sharer reads `They disconnected` and gets a new code.
7. The sharer stops from the page: the helper reads `They stopped sharing`.

- A helper address like `74.152.65.179:9312` drives a copy on another PC: everything checked on the sharer (pointer, keys, notice) stays on this one.
- Results on 26 November 2026, all 16 passing: one PC on `Screen 1` (2560 x 1440) and `Screen 2` (the rotated 1440 x 2560 at 2560, -510), and across two networks with the helper on an Azure VM, both monitors; that evening again through the Azure relay once checks 6 and 7 read the messages (the dialog 379 ms after Connect, the picture 1169 ms after the answer).

## The Edge Case Pass

`node Tests/edges.mjs [folder] [first case]` builds nothing (build Debug first), starts its own local relay from `LetsControl.Relay\bin\Debug`, restarts the sandboxes as it needs (`-Check 8` for the keep sharing cases) and prints a line per case; the second argument resumes from a case number. About 20 minutes, a minute of it waiting out the join limit and two minutes for the unanswered question. It moves the real pointer and clicks the bar, so nobody uses the PC meanwhile. The cases:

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
12. The keep sharing check, kept by a real click on the bar's Keep Sharing.
13. The check unanswered: sharing stops on both sides and the bar goes.
14. The bar's Allow Control, Take Back Control and Stop Sharing by real clicks, each followed on the helper.
15. A key held while control is taken back is let go on the sharer.
16. A key held while the helper leaves its window is let go.
17. The helper's app killed during a session: the sharer ends once its connection fails, about 16 s later, with `Lost the connection, check the internet on both PCs`, and the bar goes.
18. The sharer's app killed during a session: the helper ends the same way.
19. The sharer's page crashed during a session: it reloads to a new code saying nothing, the bar goes, the helper reads `Lost the connection`.
20. The helper's page crashed during a session: it reloads to its code field saying nothing, the sharer reads `Lost the connection`.
21. The sharer closes LetsControl during a session: the helper reads `They stopped sharing` within a second.
22. The helper closes LetsControl during a session: the sharer reads `They disconnected` within a second.
23. The sharer closes LetsControl while asked: `They closed LetsControl before answering`.
24. A second start of the same copy only shows the first window, restored.
25. The question brings a minimised window forward.
26. Six sessions in a row, with the time each took to go live and the sharer's memory.
27. Copy Code puts the 9 digits on the clipboard. What was copied before comes back through Windows' clipboard history (`Tests/Restore-Clipboard.ps1`), whatever its format, and the test's code leaves the history; with clipboard history off the case is skipped. Its first version put the text back through a command line, which broke on typographic quotes and left the code on the owner's clipboard.

- 26 November 2026, the final build of round 2: 27 of 27, every session live 1.3 to 1.7 s after Connect, the sharer's memory 197 MB to 255 MB over six sessions.

## By Hand

- Chromium's picker (`Start-Copies.ps1 -Screen NoSuchScreen` makes it appear on a PC with several monitors; pressed with real clicks through `Tests/Demo/Move-Pointer.ps1`, positions read from a screen grab): the helper still waiting after 40 s with no message; Screen 2 picked after 85 s and live at once; Cancel gives the sharer `Nothing was shared` and a new code and the helper `They stopped before the session started`; a window picked gives `Pick a whole screen so they can help you` and the picker again on Entire Screen.
- The whole WebView2 browser killed (the `msedgewebview2.exe` of a sandbox without `--type`): while waiting, a new page with a new code within seconds; during a session on either side, that side starts over saying nothing and the other reads `Lost the connection, check the internet on both PCs` about 16 s later.
- Every state at four page sizes (1920 x 1009, 1600 x 845, 1264 x 680 and 944 x 561, through `Emulation.setDeviceMetricsOverride`): the code, the empty and typed field, the menu, About, the question, waiting, live view only and in control on both sides, and the end, each measured for sideways scrolling, wrapped or clipped labels, anything past the window and overlapping rows. None on 26 November 2026; the offline panel and the bar were looked at too.

## Two Networks

- The owner's PC shares, a temporary Windows Server 2025 VM in Azure helps (Standard D2s v6 in Belgium Central; the DSv5 family had no quota there and `Microsoft.Compute` needed registering first). Its desktop runs through auto logon and an interactive scheduled task (a Startup folder entry did not start it), a Debug self-contained build comes from a temporary storage blob, and a port proxy plus an NSG rule open its DevTools port to the owner's address only. Everything went in one resource group, deleted with the Network Watcher group Azure made for it right after (the owner's rule: nothing left behind).
- Measured on 26 November 2026 across the home connection and Azure: route `srflx` (STUN), round trip 7 to 18 ms, the dialog 0.4 s after Connect, the picture 1.0 to 1.1 s after the answer.
- Typing: the helper clicked a text box on the shared screen and typed Shift+H, e, l, l, o, space, 1, 2, 3, Enter, x, Backspace; the box read `Hello 123` and a new line.
- Full Screen needs a real mouse press (Chromium refuses DevTools clicks, `Docs/Behaviour.md`): pressed with `mouse_event`, the remote box filled the monitor and `navigator.keyboard.lock()` resolved.

## Frame Rate

- Measure with motion on the shared screen (an animated page, InPrivate Edge full screen on that monitor), reading both sides' `stats()` every 2 s for 30 s.
- 26 November 2026, 2560 x 1440 at 240 Hz, across two networks, the real app: 59.90 and 59.94 fps sent and shown, every 2 s window between 59.4 and 60.4, AV1 at 2.3 Mbps, about half of one core for LetsControl and its WebView2.
- The trials behind the settings (capture asked / sender cap): 30/30 gave 29.3; 60/60 57.4; 120/120 59.8 to 60.0; 120/61 58.3; 120/30.5 30.0; nothing asked 29.3; with Windows Graphics Capture switched off (`--disable-features=AllowWgcScreenCapturer`) 240/240 still 59.9. VP9 at 60: 3.1 Mbps, 56% of a core; H.264 on the AMD encoder: 9.8 Mbps, 73%; AV1: 2.3 Mbps, 50%.
- Never leave a trial's patched page behind: a page patched over DevTools keeps its patch until reloaded, and one forced H.264 on a later run.

## Looking At It

- Pages: a CDP screenshot of each copy (`Page.captureScreenshot`); the bar and frame: a screen grab with `-ShowBar`, since they are kept out of every capture otherwise.
- The lone exe: start the published exe alone in an empty folder with `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=--remote-debugging-port=9333` and read its page: on 26 November 2026 v1.0 showed a code from the Azure relay and logged `Started LetsControl v1.0 On Windows 11 Build 26300`.
