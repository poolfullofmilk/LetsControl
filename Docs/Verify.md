# LetsControl, Verify

The checks, which tests a change needs, how to run them and what they should show. Every test runs once per round, on the final code, and only where the change reaches.

## Checks
- `powershell -File ~/.claude/scripts/Check.ps1` from the repository root, then `powershell -File ..\LetsShared\Sync.ps1 -App . -Check`, which prints `Shared Copy Matches <commit>` when the shared copies are byte for byte the commit `LetsShared.pin` names. CI cannot run the second, since LetsShared is private.
- CI (`.github/workflows/build.yml`, every push and every Monday) restores in locked mode, builds Release with warnings as errors, runs `node Tests/relay.mjs Release` and the format and CSharpier checks.
- `Formatter`, `PictureRate`, `SessionCode`, `SecureChannel`, `Nv12`, `InputInjector` and `ScreenMap` carry a `SelfTestPasses` run under `Debug.Assert` in Debug builds.

## Which Tests
- `node Tests/relay.mjs` (25 checks, about 7 s, no screen) whenever the relay changed. It starts built relays itself and reads `Update.Latest` from the relay's `bin` copy of `appsettings.json`, so build first. It leaves out what takes long or many rooms: the 30 minute expiry, the minute a resume waits and `Busy` at 900 rooms.
- The scenario test (about 2 minutes with its setup) for connect, consent and the session flow.
- The edge pass only for input, capture, the session bar, the clipboard or window code, and then only the groups that cover it (`node Tests/edges.mjs <folder> <from> <to>`, `SKIP=` leaves groups out); all 70 checks only when the engine changed broadly:

| Change | Groups |
|---|---|
| Input, keys, the keyboard hook | 3 to 6 |
| Capture, the picture, cursor or sound | 8, and 13 for a size change |
| The session bar or the frame | 4 to 5, and 11 for its check |
| The clipboard | 2 |
| Windows, closing, crashes | 6, 10 and 14 |
| Resume, freezes, the version gate | 1, 9 and 12 |

Groups apart from each other run as one range with `SKIP=` for those between, such as `SKIP=7,8,9,11,12,13 node Tests/edges.mjs <folder> 6 14` in Git Bash.

- The two network test only for ICE, resume or relay pairing changes (Two Networks below).
- A look over CDP only at the screens the change touched. The bar and frame show in a screen grab only with `-ShowBar`, since they are kept out of every capture.
- The scenario test and the edge pass inject real pointer and key input and the copy check touches the clipboard: they need the owner's OK and nobody at the mouse, since the owner's own mouse holds the helper back and fails pointer checks.

## Screens And Sign Ins
- Gaming PC: every test window, sandbox, pattern and click goes on the portrait monitor (`Screen 2`, `\\.\DISPLAY2`, 1440 x 2560 at x 2560), which must be clear of other apps' windows (a LetsPlay window there failed check 6.4). The main monitor may be captured but nothing opens there, the owner's words: `I don't want the windows open on top of my Netflix screen`.
- Work laptop: its big right screen shows nothing, ever (`Absolutely do not show anything on my right (bigger) screen`): everything stays on the laptop screen (`Start-Copies.ps1 -SameScreen`, `LETSCONTROL_ONLY_SCREEN=\\.\DISPLAY1`), test processes stay hidden, no browser opens and nothing is typed into the owner's apps, since the owner keeps working there. Nothing is tuned for its speed. Its antivirus blocks the edge pass's PowerShell helper (`ScriptContainedMaliciousContent`), so the edge pass runs on the gaming PC only.
- Tests never touch the owner's sign ins: test browsers are InPrivate or headless and their profiles are deleted afterwards. Stop every copy, `node.exe` and stage window a test started before ending; other `node.exe` processes are not the test's.

## The Sandbox
Debug builds only, each switch an environment variable read through `AppInfo.TestSwitch`:

| Switch | What |
|---|---|
| `LETSCONTROL_ROOT=<folder>` | Every folder under it and its own signals, so copies run side by side and never touch an installed LetsControl |
| `LETSCONTROL_DEBUG_PORT=<port>` | `--remote-debugging-port` for driving the page over CDP |
| `LETSCONTROL_SHOW_BAR=1` | The bar and frame show in captures, the helper's picture included |
| `LETSCONTROL_HIDE_WINDOW=1` | The main window stays out of captures (the demo's helper) |
| `LETSCONTROL_CHECK_SECONDS=<n>` | The 30 minute keep sharing check and its minute both become n seconds |
| `LETSCONTROL_ASK_SECONDS=<n>` | The consent question's 2 minutes become n seconds |
| `LETSCONTROL_QUIET=1` | The window never takes focus |
| `LETSCONTROL_ONLY_SCREEN=<device>` | Sharing any other monitor stops before the bar or frame is drawn |

- `Tests/Start-Copies.ps1` stops the sandboxed copies, builds Debug (`-NoBuild` skips it), seeds each `settings.json` and starts a quiet sharer (`sandbox-a`, port 9301) and helper (`sandbox-b`, port 9302) under `%TEMP%\LetsControl Tests`, guarded to the shared monitor. `-Screen "Screen N"` shares Windows' Nth display (`Screen 1` by default); both windows go on the other monitor unless `-SameScreen` puts them on the shared one. `-Server ws://localhost:5080` uses a local relay, `-ShowBar` keeps the bar in captures, `-Check` and `-Ask` set the waiting switches.
- `Read-Bar.ps1` reads the bar's texts and buttons with their screen positions through UI Automation (`-Title "LetsControl Question"` for the card), since no capture shows the bar. `Catch-Click.ps1` and `Catch-Typing.ps1` put a window that reports clicks or typing on the shared screen; the edge pass types only while the catcher holds the foreground, since a failed catcher once let the test type into the owner's app. `Set-Resolution.ps1` refuses to run without `-Device`, since a default once changed the owner's main monitor; `-Reset` puts every monitor back. `Restore-Clipboard.ps1` puts the copied text back from clipboard history.
- The Azure relay allows 10 joins a minute per address, so leave a minute between scenario runs through it.

## The Scenario Test
`node Tests/scenarios.mjs <folder> [sharer port] [helper port]` after `Start-Copies.ps1`, 16 checks read on both sides: a wrong code refused and replaced; Deny; View Only (the monitor mapped, the pointer still, View Only the coloured choice by its `text-info` class); control given (the pointer within 2 px at four spots, Shift held and let go on the sharer); control taken back; the helper disconnecting; the sharer stopping. A helper address like `<ip>:<port>` drives a copy on another PC. Every script answers the question 600 ms after it shows, since a yes counts only after half a second.

Baseline, 12 December 2026 on the portrait monitor through the Azure relay: 16 of 16 in 24 s, the question 978 ms after Connect, the picture 1175 ms after the answer, AV1 on the GPU at 100 fps, route `host`. Compare timings only on a monitor that is on, since one in power saving sends its first frame late.

## The Edge Pass
`node Tests/edges.mjs [folder] [from] [to]` builds nothing (build Debug first), starts its own relay on 5080 from `LetsControl.Relay\bin\Debug`, restarts the sandboxes where a group needs it and prints a line per check, a line per group and the total. Set `SCREEN="Screen 2"` on the gaming PC. `RESOLUTION=1` adds group 13, which flickers the monitor; `ROUNDS=50` makes group 7 a soak. Baseline: 70 of 70 in 449 to 501 s on 12 December 2026.

| Group | Covers |
|---|---|
| 1 | The relay down and back: the Offline panel, Try Again, restarts while waiting and during a session |
| 2 | Codes without a session: spacing, short codes, wrong codes, double Connect, Cancel, a silent join, the code copied |
| 3 | One View Only session: the dot, Ask for Control, keys leaving the page, Actual Size, notices, minimising, a display change |
| 4 | One Allow Control session: typing, every button, a drag, pause, forged messages, held keys let go, clicks through the bar, your own mouse first, control switched ten times |
| 5 | The bar: real clicks, a double click pressing once, nothing moving while texts change, rising over a window, the corner arrow |
| 6 | Windows and keys: a second start, the question bringing the window, the card, Alt+F4, every key going over |
| 7 | Three sessions in a row with the sharer's memory |
| 8 | The Screen select, the frame rate, the cursor, the sound, the sharer's own mouse, pause |
| 9 | The network: freezes of either side, control switched in a freeze, a click while the link was down never landing |
| 10 | Crashes and closes: either page crashing, the helper's app killed |
| 11 | Keep sharing and nobody answering (`-Check 8 -Ask 6`) |
| 12 | An outdated copy told to update |
| 13 | A real resolution change moving clicks and the frame (`RESOLUTION=1` only) |
| 14 | Closed during a session, then too many tries, last so nothing waits out the minute |

Known flakes, until the app fix ships:
- 4.4: the Catch-Click window is created topmost, so the check's guard refuses to click until the bar rises on a foreground change. A failure ends group 4, so read a lone 4.4 failure as the flake and rerun `node Tests/edges.mjs <folder> 4 4`.
- 4.7: a mouse jiggler's zero distance `SendInput` move (Keep-Awake's) carries no LetsControl marker, so `SessionBar.IsYours` counts it as the sharer's own mouse and holds the helper's input back for 1 s. A real sharer running a jiggler is hit the same way. The fix, ignoring zero distance moves, needs a release and is the next round's follow-up. Until then never run the edge pass while Keep-Awake runs.

## By Hand
Left for the owner, since no test can do them: the lock screen and a UAC prompt during a session, the Screen select moving a live session, a touch tap on the bar, a monitor unplugged during a session (it should end with `Could not capture your screen, try again`), the speakers changed while sound is shared (back within a second), Mouse Keys during a session (the bar ignores its clicks), Full Screen on a monitor bigger than the shared screen, and a lost GPU. Never measured: real packet loss (Windows drops no packets on purpose without a driver such as WinDivert, which needs the owner's install), Intel and NVIDIA GPUs and a 4K screen; every picture measurement so far is the gaming PC's RX 9070 XT.

## Driving A Release Copy
- A Release exe ignores `LETSCONTROL_ROOT` and every `WEBVIEW2_*` variable, so it always installs for real and offers no CDP port. Start it through an `explorer.exe` script with the owner's copy closed, and put back what it changed (window placement, a first install's Desktop shortcut the owner never had).
- Drive it with UI Automation: invoke buttons by name (`More` exists twice; use the one with an invoke pattern). `PrintWindow` with flag 2 rendered its WebView2 page correctly on 12 December 2026, even when covered, while `SetWindowPos` topmost was ignored. The uninstall's message box answers to `WM_COMMAND` id 2, since its OK has no invoke pattern.

## Two Networks
The owner's PC shares and a temporary Windows Server 2025 VM in Azure helps, both deleted right after with the `NetworkWatcherRG` group Azure makes. It ran on `Standard_E2bs_v6` in Belgium Central when D2s v6 had no capacity, in a group of its own with a storage blob for the Debug build. A standard user signs in, since Azure's administrator runs elevated and LetsControl refuses it; a port proxy and an NSG rule open its DevTools port to this PC's address alone. `az vm run-command` splits a script argument at `&` and spaces, so commands go inside the script. Measured on 30 November 2026: route `srflx`, a round trip of 8 to 10 ms, and with both VM adapters off for 20 s the session resumed 5 s after the sharer noticed.

The measuring methods for picture quality, frame rate and delay, and every dated result, are in git: `git show f886017:Docs/Verify.md`, and the same commit's `Docs/Session.md` and `Docs/History.md`.
