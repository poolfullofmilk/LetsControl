# LetsControl

A remote support app, "like TeamViewer, but very safe, still fast and simple to use" in the owner's words: one person (the sharer) lets someone they trust (the helper) see and, only if allowed, control their Windows screen. A WPF window hosts a `BlazorWebView` whose UI is MudBlazor, carried over from LetsClip's shell, theme and components. The sharer opens Allow Control and reads out a 9 digit code (`482 913 275`); the helper types it under Take Control; the two apps prove they hold the same code with J-PAKE through a relay that never learns its secret digits; the sharer is asked Deny, View Only or Allow Control; then the app captures the monitor the sharer chose in the app itself, at its own resolution and the monitor's own steady rate up to 100 frames a second, the GPU encodes it (AV1) and a WebRTC data channel carries it peer to peer, DTLS encrypted, while other data channels carry the sharer's cursor (drawn on the helper's side) and the helper's pointer and keys, which the sharer's app alone decides to inject, and, only if the sharer turns it on, their speakers' sound travels as Opus; a helper who only watches shows a dot where they point. While a session runs the shared monitor gets a red frame and a bar at its top with the time it has been shared, Pause, Allow Control or Take Back Control and Stop Sharing, all kept out of the picture the helper sees and never pressed by the helper; every 30 minutes the bar asks to keep sharing. A connection lost to a network change comes back by itself within 30 s. There are no accounts, no install, no tray, no autostart, no service and nothing stored: closing the window ends everything.

| Project | Holds |
|---|---|
| `LetsControl.Data` (`net11.0`) | `Helpers` (`AppInfo` the name, version, folders, the relay address, the fixed STUN servers and the sandbox switch, `Formatter` durations like `4m12s`, `SessionCode` the code made, read aloud and parsed, `PictureRate` the frames a second for a monitor's refresh rate, each with a Debug self test), `ViewModels` (`ScreenBounds` a monitor in screen pixels with its name and refresh rate, `WindowBounds` the remembered window, `PictureInfo` the helper's picture size, frame rate and whether the link is slow), `Enums` (`ShareState`, `ShareAnswer`, `ControlState`, `NoticeLevel`) |
| `LetsControl.Services` (`net11.0-windows10.0.26100.0`) | `Session` (`Sharing` the sharer's side from code to session end, `Controlling` the helper's, `Peer` the relay link and its resume, `SecureChannel` J-PAKE, the sealed messages and resumed keys with a Debug self test, `PageScript` every call into the page, a closing window swallowed), `Picture` (`ScreenCapture` the app's own Windows Graphics Capture, `GpuConverter` BGRA to NV12 on the GPU, `Nv12` the CPU's, with a Debug self test), `Sound` (`SoundCapture` the speakers' sound through WASAPI loopback), `Input` (`InputInjector` the helper's input and text as `SendInput`, marked, `ScreenMap` Windows' monitors with their names and refresh rates, the chosen one found by name, both with Debug self tests, `InputDesktop` whether a prompt or the lock screen took the input), `Storage` (`UserSettings`, `OldUnpacks` older versions' unpacked copies removed at start) |
| `LetsControl.Desktop` (`net11.0-windows10.0.26100.0`) | `App` (startup, logging, single instance, the WebView2 check), `MainWindow` (the page host, browser lockdown, every page capture refused, the page's plain messages, the picture, cursor and sound feeds' lives, full screen, the bar's life with the session, a new page when the browser dies), `SessionBar` (the bar, the red frame and the helper's dot, your own mouse told apart by raw input), `QuestionCard` (the card on top when someone entered the code and the window is behind), `App.xaml` (the colours and styles both share), `Components` (`Layout/MainLayout` the app bar, status chip, navigation and snackbars, `Layout/SelfHealingBoundary`, `Pages/AllowControl`, `Pages/TakeControl`, `Shared/Common` and `Shared/Dialogs` from LetsClip (`ChoiceSelect` and `FieldDetail` among them), `Common/Elapsed` the time shared, rendering alone each second, `Common/PictureQuality` the helper's chips with their screen's size and frames a second and `Slow Network`, rendering alone four times a second, `Common/UpdatePanel` an outdated version's panel, `Common/ScreenSelect` LetsClip's monitor select for the shared screen, `AllowDialog` the consent), `Interop` (`Explorer`, `PictureFeed` the app's own frames into the page through shared buffers, `CursorFeed` the sharer's cursor and its shapes, `ScreenOutlines` LetsClip's monitor outlines while the Screen list is open, `KeyboardCapture` every key of the helper's keyboard sent over while their picture has focus, `Overlay` the topmost, unfocused, uncaptured windows of the bar and card, `PageWebView`, `WindowCaptionTheme`, `WindowPlacement`), `Theming` (`AppTheme`), `wwwroot` (`CSS/LetsControl.css` tokens and base, `Overrides.css`, `Session.css`; `JS/Page.js` page wide listeners from LetsClip, `JS/Session.js` the peer connection, the helper's input and the status, `JS/Picture.js` the picture encoded and decoded) |
| `LetsControl.Relay` (`net11.0`) | `Program.cs`, the whole relay: pairs two apps by a 3 digit room over WebSockets and passes their sealed messages along, brings them back together after a network change, refuses browsers, floods and older versions, hands out STUN servers; `appsettings.json` holds the newest version (`Update:Latest`); hosted as the App Service `LetsControl` (`Docs/Relay.md`) |
| The root | `nuget.config` (nuget.org only, source mapping), `Directory.Build.props` (lock files and the package audit for every project), each project's `packages.lock.json`, `.config/dotnet-tools.json` (CSharpier 1.3.0 for the workflow), `.github` (`workflows/build.yml`, `dependabot.yml`) |
| `Tests` | `cdp.mjs` (drives a page over the DevTools protocol), `relay.mjs` (the relay's rules without a screen, also in CI), `scenarios.mjs` (the 16 check scenario test), `edges.mjs` (the 14 group edge pass on a local relay, about 15 minutes), `Read-Bar.ps1` (the bar or the question card read through UI Automation), `Catch-Click.ps1` (a window under the bar that takes no focus and reports a click), `Catch-Typing.ps1` (a text box on the shared screen that reports what reached it), `Set-Resolution.ps1` (a monitor's resolution changed for this sign in only, or put back), `Restore-Clipboard.ps1` (what was copied before the copy test, put back from Windows' clipboard history), `Start-Copies.ps1` (two sandboxed copies), `Demo/` (the demo's stage, driver, grabber and composer) |

Packages: MudBlazor 9.14.0, `Microsoft.AspNetCore.Components.WebView.Wpf` 11.0.10, `Microsoft.Web.WebView2` 1.0.4370.26, BouncyCastle.Cryptography 2.7.0 (J-PAKE), `Microsoft.JSInterop` 11.0.0 (the session services call the page) and NLog 6.2.2, all the newest stable on 26 November 2026 (BouncyCastle 2.8 is still a beta: take it when it ships, `Docs/Security.md`). Restored from nuget.org alone, locked by `packages.lock.json` (locked mode in the workflow), audited with `NuGetAuditMode` all, Dependabot weekly; a package change commits its lock files with it. .NET 11, Windows 11 only: Services and Desktop declare `windows10.0.22000` like LetsClip. No database.

## Read The Project Memory

"Read the project memory" (or catch up) means this, and every round starts with it before anything is touched:

1. This file, whole.
2. Every file in `Docs` but `History.md`, `Research.md` and `Classic.md`, whole: `Security`, `Session`, `Relay`, `Layout`, `Behaviour`, `Verify` and `Release`. They hold the current rules and bind like this file.
3. `Docs/History.md` and `Docs/Research.md` are searched, never read whole: before changing a behaviour, search History for what the change touches (a class, a setting, a word on screen) for why it is so and what was measured, and Research for the sources behind a security, code or WebRTC choice. `Docs/Classic.md` is the record of the picture's way before 28 November 2026, read only when it matters.

The shared rules in `C:\Users\yusuf\.claude\CLAUDE.md` bind on top; this file wins where the two differ.

| File | Holds |
|---|---|
| `Docs/Classic.md` | Classic Sharing, the way before the app's own picture, removed: how it worked, what it measured, where its code last was |
| `Docs/Security.md` | The threat model, every defence and where the code enforces it, the known limits |
| `Docs/Session.md` | The code, the relay protocol, J-PAKE and the sealed messages, WebRTC settings, the page API, input, states and timeouts |
| `Docs/Relay.md` | The relay's endpoints and rules, its settings, the Azure App Service and how to deploy it, TURN for later |
| `Docs/Layout.md` | Text, sizes, colours and every owner pick about looks: the pages, the consent dialog, the code, the bar, the remote screen |
| `Docs/Behaviour.md` | What looks wrong but is not, and why |
| `Docs/Verify.md` | The sandbox and its switches, the scenario test, the two network test, the measurements |
| `Docs/Release.md` | Publishing, the lone exe test, the demo, the README, releases |
| `Docs/History.md` | Every dated round, newest first: the owner's picks, what was measured, what was left |
| `Docs/Research.md` | The research behind the design, with sources: incidents, PAKEs in .NET, WebRTC in WebView2 |

## Every Round, Start To Release

Do every step below, in order, every round, without being reminded. Measure rather than eyeball, look at every screen the round touched, and never call something done that was not seen working.

1. `git pull` first once the repository is on GitHub, since the owner edits the README there.
2. Read every file the change touches and its callers before editing. A problem the owner points out once is a pattern: search the whole app for the same control, wording, spacing or behaviour and fix every place in the same round.
3. Build with `dotnet build LetsControl.slnx`: zero errors and zero warnings. A running sandbox locks `bin`, so stop it first.
4. Run every check: `dotnet format analyzers` and `dotnet format style` with `--verify-no-changes --severity info` on each of the four projects, `csharpier format .` then `csharpier check .`, `powershell -File ~/.claude/scripts/RazorStyle.ps1`, `git ls-files --eol` showing no `w/lf`, the comment check (ten words at most, every word capitalised, never above a type or method; the C#, CSS, JS and the `Tests` scripts) and the Title Case scan of every label (`Docs/Verify.md`).
5. Run a ponytail ultra audit over what the round touched: dead parameters and fields, single use wrappers, settings nobody sets. Apply what it finds and say what was cut.
6. Run the relay test (`node Tests/relay.mjs`, seconds, no screen) and the scenario test (`Docs/Verify.md`) on sandboxed copies through the Azure relay: all 14 and all 16 checks pass. A change to the session, the relay, the bar or the pages also runs the edge pass (`Tests/edges.mjs <folder> [first group] [last group]`, `SKIP=`), every check passing: the groups it touches, or the whole pass of about 8 minutes (70 checks, 7.6 measured on 30 November 2026) for a round that touches much. Until 29 November 2026 it was 61 cases and an hour, and the owner asked for fewer, shorter ones (`Do like 10 or 20 shorter ones from now on, maybe rewrite or do something so it's efficient`). A change to the session, the relay or networking also gets the two network test, and a change to anything on screen a look at every state it touched.
7. Update the docs: the topic files for what LetsControl does now, `Docs/Behaviour.md` for anything that looks wrong but is not, `Docs/History.md` for the day at its top, and this file for its layout, data and agreement.
8. Release only once the owner said publish (`Docs/Release.md`):
   1. `git pull` again.
   2. Publish, then test the exe alone in an empty folder; make a fresh demo when the screens it shows changed.
   3. Update the README to match what shipped, keeping it short.
   4. Bump `<Version>` in the Desktop csproj (`1.0.5` today; the next is `1.0.6`, like LetsClip's patch steps) unless the owner names another.
   5. Commit everything as one short Title Case line with no body and no attribution, and push to `master`.
   6. `gh release create v<version> <exe> --title "LetsControl v<version>" --notes "SHA-256: <hash>"`, the exe as the only asset and its SHA-256 as the whole body (there is no signed updater yet); then set `Update.Latest` in `LetsControl.Relay/appsettings.json` to the new version and deploy the relay once, carrying any relay change with it (`Docs/Release.md`).
   7. Five minutes after the new release went up, delete the previous one with its tag (`gh release delete <tag> --yes --cleanup-tag`) and every workflow run but the release commit's.
   8. Stop everything a test started: sandboxes, `node.exe`, stage Edge windows.
9. Report in a few lines what changed and anything left for the owner.

## Build, Run And Publish

```bash
dotnet build LetsControl.slnx
```

```bash
dotnet run --project LetsControl.Desktop
```

```bash
dotnet publish LetsControl.Desktop -c Release -o <folder>
```

A local relay for offline work, with `"Server": "ws://localhost:5080"` in a sandbox's `settings.json` (`Tests/Start-Copies.ps1 -Server ws://localhost:5080` writes it):

```bash
dotnet run --project LetsControl.Relay -- --urls http://localhost:5080
```

Deploying the relay to Azure is in `Docs/Relay.md`, publishing and the demo in `Docs/Release.md`.

## Where Data Lives

| What | Where |
|---|---|
| Settings (`UserSettings`: `Server`, `Window`, `BarInCorner`, `Screen` the monitor last chosen) | `%AppData%\LetsControl\settings.json`, written whole to a temporary file and swapped in; missing or damaged means defaults. `Server` is a hidden setting for one's own relay, never shown in the UI |
| WebView2 profile | `%LocalAppData%\LetsControl\WebView2`, set in code (`BlazorWebViewInitializing`) since an elevated start ignores the environment |
| Logs | `%LocalAppData%\LetsControl\Logs` (in `Documents` until 30 November 2026, which OneDrive may sync), one file a day at Debug, the newest 30 kept; every message a person sees is logged as `Said "..."` |
| The exe | Wherever it was started from: no installer, no shortcut, no Run value yet (`Docs/Release.md`). The single file host unpacks to `%Temp%\.net\LetsControl_v<version>\<id>` |
| The relay | Nothing stored: rooms live in memory, its log holds counts only |

A Debug build uses `LetsControl Debug` for all of these (`AppInfo.FolderName`). `LETSCONTROL_ROOT` moves every folder under a scratch folder and gives the copy its own single instance signal, so two copies run side by side (`Docs/Verify.md`).

## This Project's Working Agreement

The owner's standing rules for LetsControl, on top of the shared `CLAUDE.md`:

- LetsClip is the reference for everything: stack, theme, components, rules, docs and how a round runs. Everything super simple, super consistent and super stable. A remark about one place is a rule for every place.
- MIT licensed (`LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`). Since 1 December 2026 every licensed repository of the owner's is MIT too.
- Windows 11 only, like LetsClip: nothing is written, tested or fixed for older Windows, and it is never mentioned.
- Safety first, by design and never to be added: no tray, no start with Windows, no service, no driver, no URI handler, no accounts, no unattended access, no stored secrets, no file transfer. Closing the window ends every session; nothing listens while LetsControl is closed.
- The consent dialog never shows a name the helper typed: an unverified name such as "Microsoft Support" is a scam tool. It warns instead.
- The code is 32 px, the owner's pick A of three on 26 November 2026 (40 px before): the one text size above LetsClip's five.
- The picture is the app's own since 28 November 2026 (`Docs/Session.md`, The Picture): Windows Graphics Capture of the shared monitor, the GPU's video processor to NV12, WebCodecs on the GPU (AV1, then H.264, then AV1 in software), a reliable data channel, the screen's own size always and the monitor's own steady rate up to 100 frames a second (100 on the owner's 240 Hz monitor, 60 on a 60 Hz one; 120 was measured on 29 November 2026 and dropped frames), the owner's words (`Implement the new one entirely ... Consistency and stability is the most important here`, then `100 is also fine, as long as it makes sense and is the most stable, I don't like FPS drops for any reason`). Its bitrate follows the link through each frame's quantizer, never by resetting the encoder; nothing waits in line, so a slow link costs quality first, then frames, never delay. Colour does not matter to the owner (`I don't mind color, the most important thing is Bitrate, but also resolution and FPS`). The helper sees the size and frame rate live in a chip (`show this resolution and FPS in a MudChip`) and `Slow Network` while the link is slow (`With a MudChip showing network is slow?`). Classic Sharing, the WebRTC video before it (60 at most, twice the delay, three times the CPU), was removed whole the same day, the owner's word (`Remove the fallback thing, just keep the now, new, default one. Delete all old code related to it`); its record is `Docs/Classic.md`. Since 29 November 2026 (round 11, the owner's `All of them` to the sweep's list): the screen is chosen in the app with LetsClip's monitor select instead of Chromium's picker (`I have a clean picker in my other project LetsClip, use that`), the cursor travels apart and is drawn by the helper, a still screen sharpens, and the sharer can share their speakers' sound, off at every start.
- Every key goes to the sharer's PC while the helper is in control and their picture has focus, the Windows key, Alt+Tab and Alt+F4 included, caught before Windows (`KeyboardCapture`); the owner's word of 28 November 2026 (`I definitely do not like that I have to press a button "Alt+Tab" ... instead of the screenshare taking all control. Everything needs to be simplified and direct please`) replaced the Keys menu with that and one Type Text button; Type Text went on 30 November 2026 too, once a click anywhere in the helper's window gave the keyboard back to the picture, the owner's word of 30 November 2026 (`What I don't get is, why is there a keyboard button? Like shouldn't literally all input of the keyboard go anyways when the controling guy is focused on LetsControl?`, then `Proceed.` to removing it).
- The icon is the pointer (pick A), the bar the dark one with the time (pick C), both of 26 November 2026; since 27 November the bar shows the helper's mode as the chip the helper sees (`View Only`, `In Control`) instead of a sentence, the owner's ask (`I think that is just way cleaner`); since 28 November it is two lines (pick D of four: the red dot and mode chip, then the time chip and an arrow to the top left corner, then Pause, the control button and Stop Sharing), at 80% opacity like the question card, with no sentences (`I think all these messages are too much and not needed`): a request for control or the half hour check lights the control button up, a reconnect turns the dot amber. Chips are as wide as their words and each changing one sits beside free space, so nothing else moves (`I don't like the empty space in MudChips`). A new look is shown first as a few designs side by side for the owner to pick.
- Azure holds the minimum, the owner's rule of 26 November 2026: one App Service named `LetsControl` on the existing B1 plan `LetsWatch`, in the `LetsWatch` resource group like `kakerank`, Title Case names, no other resource group or resource left behind; anything temporary (a test VM) is deleted right after.
- The relay address is `wss://letscontrol.azurewebsites.net`, the owner's pick over a custom domain. STUN only for now (Cloudflare's and Google's), the owner's pick over Cloudflare Realtime TURN and a coturn VM: about one network in five (strict offices, carriers) will not connect until TURN is added (`Docs/Relay.md`).
- Publish only when the owner says so. The repository `poolfullofmilk/LetsControl` was private from the first publish on 26 November 2026 (`Private repo MIT, with a publish`) and public since 30 November 2026, the owner's own change (`I just made the repository public so keep that in mind`); each release's body is the exe's SHA-256. Signed self updates (LetsClip's `Updater`) and an installer to `%LocalAppData%\Programs\LetsControl` are later rounds; until then the README says how to get past Windows' warning.
- The demo runs on this PC's own screen (2560 x 1440 at 125%) with Python 3.13 and Pillow, installed for the user on 26 November 2026, and its Edge stage always InPrivate: a fresh Edge profile signs itself in with the owner's Microsoft account and starts syncing (`Docs/Release.md`).
- Tests never touch the owner's sign-ins: test browsers are InPrivate or headless and their profile folders are deleted afterwards.
- Sandboxes put their windows on the monitor that is not shared (the portrait one on the owner's PC), so the helper's view never sits under the injected pointer; on the work laptop both go on the laptop screen instead (`Start-Copies.ps1 -SameScreen`), clear of every spot a test points at.
- While the owner uses the gaming PC (a video on the main monitor), tests may capture the main monitor but open nothing there and never get in the way of what they watch: every test window, sandbox, pattern and click goes on the portrait monitor (`Start-Copies.ps1 -SameScreen -Screen "Screen 2"`, `SCREEN="Screen 2"` for the edge pass), the owner's words of 28 November 2026 (`I don't want the windows open on top of my Netflix screen`, then `you can basically share my first monitor, just don't open windows or prevent me from watching my YouTube video`).
- The work laptop's big right screen shows nothing, ever, the owner's rule of 27 November 2026 (`Absolutely do not show anything on my right (bigger) screen ... quite literally nothing should be shown there`): every test window, overlay and pointer move stays on the laptop screen (`LETSCONTROL_ONLY_SCREEN`, `-Jump`, hidden processes, no browser), the owner keeps working meanwhile so input is brief and nothing is typed into their apps, and nothing is tuned for the laptop's speed (`this app will probably mostly be used on better hardware`). A round there goes to a `temp` branch with a `HANDOFF.md`, like LetsClip's; no release, no Azure and no `master` from the laptop (`Docs/Release.md`).
- English only, the owner's word of 27 November 2026.
- Few words about scams (`Don't hammer the scam stuff so hard, keep it simple and short`, 27 November 2026): the consent dialog says one line, the pages none. Notices are as wide as their text, never the whole column. Everything moves like LetsClip: the 150 ms crossfade on every panel, notice and overlay, nothing flashing on a quick step.
- Pause shows the helper `Paused` over their last picture, blurred and frozen, and nothing the helper does can undo it, the owner's words of 27 November 2026 (`Do this safely so it can't be overwritten`): no frame leaves the PC while paused, their input is dropped and the bar never takes their clicks.
- Every older version is refused, the owner's rule of 27 November 2026 (`it should always force update, even if it isn't urgent, just to be sure`): each release raises `Update:Latest` in the relay's `appsettings.json` and older copies show the update panel; a resume is never refused for its version.
- One design scale everywhere, the owner's rule of 30 November 2026 (`All animations and transitions should be consistent. Same for colors, sizes, paddings, shadows, margins, spaces, whatever, a fixed amount or fixed multiple (couple) amounts of each thing so it's consistent`), their pick `One 150 ms`: one 150 ms ease out for every fade in and out, colour, hover and slide, in the page and in WPF alike, none when Windows shows no animations; spacing only 4, 8, 12, 16 and 24 px; radii 20, 15, 10, 6 and pills; three shadows; three opacities; the five type sizes and the code's 32 (`Docs/Layout.md`, The Design Scale). The bar slides to the corner and back in that time, their pick over a slower slide and a crossfade.
- The safer choice is the coloured one: View Only is the consent dialog's filled light blue button and Allow Control is outlined, the owner's pick of 30 November 2026.
- Never as administrator: LetsControl refuses to start elevated, since the helper's input would then reach every elevated app (30 November 2026).
- Agents are fine when used efficiently, the owner's word of 30 November 2026 (`you can use agents, as long as you do it efficiently and smart`): few of them, each given a distinct slice and the context it needs, no two doing the same work, and every finding checked in the code before anyone reports or acts on it. An agent that writes files leaves them LF, so check line endings after it.
- Set aside on 27 November 2026: TURN again (`I don't want an extra layer for now, but it is important for the future`), code signing (`it costs too much and is too much work`), other languages.

## Every Repository Of The Owner's

The owner's rules of 1 December 2026, the same section in every repository's `CLAUDE.md`:

- The README matches the owner's other repositories: the title, at most one picture (a screenshot or the demo, nothing else), then `Features`, `Quick start`, `⚠️ Important` and `Technical details`, a handful of short bullets each with no end punctuation. Every Features bullet starts with a verb (`Keeps`, `Shows`). The last Technical details bullet is the licence, `MIT, see [LICENSE.txt](LICENSE.txt)`. A downloaded exe gets this Important line word for word: `Windows may warn on the first run since the app is not signed: More info, then Run anyway`.
- The repository's description on GitHub is one or two sentences: what the app is, then what it does best.
- One workflow run stays visible in Actions. After every push, cancel the runs it started and delete them (`gh run cancel <id>`, `gh run delete <id>`); a run that makes a release, such as a tag's, finishes first. Then delete every run but the newest: `gh run list -L 100 --json databaseId -q '.[1:][].databaseId' | xargs -rn1 gh run delete`.
