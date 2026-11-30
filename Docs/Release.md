# LetsControl, Publish And The Demo

The build and publish notes, the demo and how it is made, the README and how a release goes. Read before a release, before touching the csproj or the `Tests/Demo` scripts. Part of `CLAUDE.md`, its rules bind the same way.

## Publish

- One self contained exe, `LetsControl_v<Version>.exe`, 85.9 MB for v1.0: `IncludeAllContentForSelfExtract` and the `BundleWebRoot` target pack `wwwroot` inside it, unpacked once on first start, and a newer version removes the older unpacked copies at start (`OldUnpacks`); ReadyToRun; `NETSDK1244` turned into a message, like LetsClip. `RemoveLooseWebRoot` deletes the loose `wwwroot` only from a single file publish, so a Debug publish (the two network test's build) keeps it.
- Before publishing, check the .NET 11 SDK is the newest 11.0.x (`dotnet --list-sdks` against the .NET download page): the self contained exe carries whatever runtime patch the build PC has.
- `dotnet publish LetsControl.Desktop -c Release -o <folder>` leaves only the exe there. Without `-o`, publishing while a Debug `bin` exists beside a custom `BaseOutputPath` can pull that `bin` in as content; with `-o` and no `BaseOutputPath` it never did.
- The lone exe test: copy the exe alone into an empty folder and start it there (`Docs/Verify.md`).
- `.github/workflows/build.yml` restores in locked mode, builds Release with warnings as errors, runs the relay test (`node Tests/relay.mjs Release` on Node 24), `dotnet format analyzers` and `style` at info on every project and `dotnet csharpier check .` (CSharpier 1.3.0 from `.config/dotnet-tools.json`) on every push and every Monday morning, like LetsClip's. Since 30 November 2026 it reads the code only (`permissions: contents: read`), keeps no token in the checkout (`persist-credentials: false`), pins every action by commit with its version in a comment above, stops after 20 minutes, and no longer runs twice for a pull request (pushes cover every branch). Dependabot (`.github/dependabot.yml`) checks NuGet packages and the actions every week. RazorStyle and the comment and Title Case scans stay local.
- Versions: `<Version>1.0.4</Version>` in the Desktop csproj (the relay carries its own `1.0`), shown as `v1.0.4` in About and the log. The next release is `1.0.5`, LetsClip's patch steps.

## Releasing

- Only when the owner says publish (`CLAUDE.md`, step 8): `git pull`, publish, the lone exe test, a fresh demo if the screens it shows changed, the README, the version, one commit, push to `master`, then `gh release create v<version> <exe> --title "LetsControl v<version>" --notes "SHA-256: <hash>"` with the exe as its only asset and its hash (`(Get-FileHash <exe> -Algorithm SHA256).Hash`) as the whole body; five minutes later delete the previous release with its tag and every workflow run but the release commit's. Until v1.0.3 the body was empty; the hash is the owner's pick of 30 November 2026 (`Keep private, hash only`), made that evening before they turned the repository public, and older releases still go (`Delete as today`), since the relay refuses every older copy anyway.
- The relay goes with it, once the release is up: set `Update.Latest` in `LetsControl.Relay/appsettings.json` to the released version and deploy the relay (`Docs/Relay.md`), one deploy and one restart carrying any relay change and the new version together, so every older copy is told to update (the owner's rule of 27 November 2026, every release, however small). Until v1.0.4 the version was the app setting `Update__Latest`, raised after a separate deploy, and the site restarted twice. v1.0.1 is the first release that needed both: its relay adds `/resume`, the version gate and the abuse limits. v1.0.4's relay went out ahead of its release on 30 November 2026, still at `1.0.3`, for the two network test of the resume's new path; it serves v1.0.3 unchanged.
- A round done on the work laptop is never released from there, like LetsClip's: its git identity is the owner's work account and its Azure CLI the employer's. It is committed to a `temp` branch with a `HANDOFF.md` at the root and pushed there; on the gaming PC a session brings it onto `master` as one squashed commit, runs what the handoff lists (the tests the laptop could not run), deletes `HANDOFF.md` and `temp`, and releases only on the owner's word.
- `poolfullofmilk/LetsControl` is MIT, described as `Lets someone you trust see and control your screen, only after you say yes`: the owner's word for the first publish on 26 November 2026 was `Private repo MIT, with a publish`, and on 30 November 2026 they made it public themselves (`I just made the repository public so keep that in mind`). Since then the update panel's `releases/latest` opens for anyone, where outsiders got a 404 before (H11 of the review), and a later signed updater can read `releases/latest` without a token.
- Later rounds, not built: signed self updates like LetsClip's `Updater` (ECDSA signature in the release body), an install to `%LocalAppData%\Programs\LetsControl` with a Start menu entry, code signing.

## The README

- LetsClip's rules: short, the demo right under the title, then Features, Quick start, Important and Technical details, a handful of plain bullets each, sentence case, no stills.
- Few words about scams there too (the owner's ask of 27 November 2026): Important keeps one plain line about saying yes only to someone you asked for help, not a warning about banks and police.

## The Demo

- `Demo/Demo.webp`, the README's one picture, and `Demo/Demo-Full.webp` beside it, the same frames at full resolution (each screen at its own 2560 x 1440, 5333 x 1733 in all, about 2 MB), which the README links to, the owner's ask of 28 November 2026 (`So I have a more HD experience at full resolution`): two screens side by side, labelled `Sharing PC` (a red dot) and `Helping PC` (a light blue dot), the whole story in about 19 s: the helper types the code the sharer shows, the sharer allows control, both sides go live with the frame and bar on the sharing PC, the helper turns Night Light on remotely and the stage warms, the sharer stops from the bar, both sides reset. Until 28 November 2026 the switch was `Office Wi-Fi`, which read as the session's own network changing, and the bar going a moment later looked like a dropped link rather than Stop Sharing.
- Made on the owner's PC by the repo's scripts, with the relay on Azure and nobody touching the PC (each pass takes the screen for about a minute). Python 3.13 and Pillow must be on `PATH` (installed for the user on 26 November 2026; Windows' `python` alias otherwise opens the Store):

```powershell
powershell -File Tests\Demo\Set-Stage.ps1 -ShowBar
node Tests\Demo\demo.mjs bar "$env:TEMP\LetsControl Tests\pass1"
powershell -File Tests\Demo\Set-Stage.ps1
node Tests\Demo\demo.mjs record "$env:TEMP\LetsControl Tests\pass2"
powershell -File Tests\Demo\Set-Stage.ps1 -Stop
python Tests\Demo\compose.py "$env:TEMP\LetsControl Tests\pass2" "$env:TEMP\LetsControl Tests\pass1" Demo\Demo.webp LetsControl.Desktop\Icon.ico
$env:DEMO_ZOOM = "3.3333333"
python Tests\Demo\compose.py "$env:TEMP\LetsControl Tests\pass2" "$env:TEMP\LetsControl Tests\pass1" Demo\Demo-Full.webp LetsControl.Desktop\Icon.ico
$env:DEMO_ZOOM = $null
```

- `DEMO_ZOOM` draws the same layout bigger: 2560 / 768 puts each screen at its native pixels, unscaled, and takes about 80 s and 6 GB of memory, since Pillow holds every frame before writing; 1 is the README size.

- `Set-Stage.ps1` builds Debug, opens `stage.html` full screen on the main monitor in Edge InPrivate (a fresh Edge profile signed itself in with the owner's Microsoft account and covered the screen with a sync dialog on 26 November 2026), starts the sharer centred on the main monitor (62.5% by 69.5% of it) and the helper on another monitor, sharing `Screen 1`. The stage scales its 1080p layout to any screen (`zoom` from `innerWidth / 1536`).
- Pass 1 (`bar`) runs the story with the bar kept in captures and films the screen ten times a second (`grab.py`), then photographs it once (`peek.py`, `bar.json`) and stays live 3 s longer than pass 2 will, so every live frame of pass 2 has a bar frame. Pass 2 (`record`) runs it again with the bar kept out of captures, as people see it, filming the sharing screen and the helper's page (`Page.startScreencast`), and moving the real pointer for the sharer's own clicks (`Move-Pointer.ps1`).
- `compose.py` draws each 100 ms: the sharing screen from pass 2 with the taskbar strip covered by the stage and, while live, the bar filmed in pass 1 at the same time after going live (so its time ticks) and the red frame; the helper's page in a window of its own shape on a calm wallpaper with its pointer; both scaled to 768 x 432 with rounded corners and their labels. Identical frames merge, so Pillow writes fewer frames with longer durations.
- Check it frame by frame: decode every frame with Pillow, make contact sheets with each frame's time, and look at the key moments full size (the code typed, the dialog, live, the switch, the stop, the reset). The bar and frame end exactly at the Stop click (`stopped` in `events.json`).
- 26 November 2026: 187 frames composed (108 after merging), 18.7 s, 340 KB, with the 32 px code and the bar's ticking time.
- 29 November 2026, for v1.0.3 with the Screen row on Allow Control: 188 frames composed (115 after merging), 380 KB, the full one 2.2 MB. Start from empty `pass1` and `pass2` folders: a `stop` file left in one by an earlier demo makes `grab.py` stop at once and truncate its frame list, and `compose.py` then fails on an empty list.
- 28 November 2026, for v1.0.2 with both monitors (the helper's window on the portrait one, the sharer's centred on the main one, Night Light in place of `Office Wi-Fi`, the two line bar): 202 frames composed (124 after merging), 20 s, 403 KB. `Set-Stage.ps1` now deletes each sandbox's `settings.json` first, since a copy left pointing at the edge pass's local relay showed no code, and `compose.py` skips a filmed frame whose bar is empty: the bar can lose the top for the instant between a click on the topmost stage and its foreground hook raising it again.
- 28 November 2026, for v1.0.1 on one monitor (`Set-Stage.ps1` shares `Entire screen` there, the helper's window bottom right, clear of the switch): 200 frames (118 after merging), 20.0 s, 337 KB, with the dialog's one line and the bar's mode chip and Pause.
