# LetsControl, Publish And The Demo

The build and publish notes, the demo and how it is made, the README and how a release goes. Read before a release, before touching the csproj or the `Tests/Demo` scripts. Part of `CLAUDE.md`, its rules bind the same way.

## Publish

- One self contained exe, `LetsControl_v<Version>.exe`, 85.9 MB for v1.0: `IncludeAllContentForSelfExtract` and the `BundleWebRoot` target pack `wwwroot` inside it, unpacked once on first start; ReadyToRun; `NETSDK1244` turned into a message, like LetsClip. `RemoveLooseWebRoot` deletes the loose `wwwroot` only from a single file publish, so a Debug publish (the two network test's build) keeps it.
- `dotnet publish LetsControl.Desktop -c Release -o <folder>` leaves only the exe there. Without `-o`, publishing while a Debug `bin` exists beside a custom `BaseOutputPath` can pull that `bin` in as content; with `-o` and no `BaseOutputPath` it never did.
- The lone exe test: copy the exe alone into an empty folder and start it there (`Docs/Verify.md`).
- `.github/workflows/build.yml` builds Release with warnings as errors, runs `dotnet format analyzers` and `style` at info on every project and `csharpier check .` (CSharpier 1.3.0) on every push and pull request, like LetsClip's. RazorStyle and the comment and Title Case scans stay local.
- Versions: `<Version>1.0</Version>` in the Desktop csproj (the relay carries its own `1.0`), shown as `v1.0` in About and the log. The next release is `1.0.1`, LetsClip's patch steps.

## Releasing

- Only when the owner says publish (`CLAUDE.md`, step 8): `git pull`, publish, the lone exe test, a fresh demo if the screens it shows changed, the README, the version, one commit, push to `master`, then `gh release create v<version> <exe> --title "LetsControl v<version>"` with an empty body and the exe as its only asset; five minutes later delete the previous release with its tag and every workflow run but the release commit's.
- `poolfullofmilk/LetsControl` is private and MIT, described as `Lets someone you trust see and control your screen, only after you say yes`: the owner's word for the first publish on 26 November 2026 was `Private repo MIT, with a publish`. Only people with access can download a release; a later signed updater reading `releases/latest` without a token needs the repository public first.
- Later rounds, not built: signed self updates like LetsClip's `Updater` (ECDSA signature in the release body), an install to `%LocalAppData%\Programs\LetsControl` with a Start menu entry, code signing.

## The README

- LetsClip's rules: short, the demo right under the title, then Features, Quick start, Important and Technical details, a handful of plain bullets each, sentence case, no stills.

## The Demo

- `Demo.webp` at the root, the README's one picture: two screens side by side, labelled `Sharing PC` (a red dot) and `Helping PC` (a light blue dot), the whole story in about 19 s: the helper types the code the sharer shows, the sharer allows control, both sides go live with the frame and bar on the sharing PC, the helper turns a Wi-Fi switch on remotely, the sharer stops from the bar, both sides reset.
- Made on the owner's PC by the repo's scripts, with the relay on Azure and nobody touching the PC (each pass takes the screen for about a minute). Python 3.13 and Pillow must be on `PATH` (installed for the user on 26 November 2026; Windows' `python` alias otherwise opens the Store):

```powershell
powershell -File Tests\Demo\Set-Stage.ps1 -ShowBar
node Tests\Demo\demo.mjs bar "$env:TEMP\LetsControl Tests\pass1"
powershell -File Tests\Demo\Set-Stage.ps1
node Tests\Demo\demo.mjs record "$env:TEMP\LetsControl Tests\pass2"
powershell -File Tests\Demo\Set-Stage.ps1 -Stop
python Tests\Demo\compose.py "$env:TEMP\LetsControl Tests\pass2" "$env:TEMP\LetsControl Tests\pass1" Demo.webp LetsControl.Desktop\Icon.ico
```

- `Set-Stage.ps1` builds Debug, opens `stage.html` full screen on the main monitor in Edge InPrivate (a fresh Edge profile signed itself in with the owner's Microsoft account and covered the screen with a sync dialog on 26 November 2026), starts the sharer on the main monitor (62.5% by 69.5% of it) and the helper on another monitor, sharing `Screen 1`. The stage scales its 1080p layout to any screen (`zoom` from `innerWidth / 1536`).
- Pass 1 (`bar`) runs the story with the bar kept in captures and films the screen ten times a second (`grab.py`), then photographs it once (`peek.py`, `bar.json`) and stays live 3 s longer than pass 2 will, so every live frame of pass 2 has a bar frame. Pass 2 (`record`) runs it again with the bar kept out of captures, as people see it, filming the sharing screen and the helper's page (`Page.startScreencast`), and moving the real pointer for the sharer's own clicks (`Move-Pointer.ps1`).
- `compose.py` draws each 100 ms: the sharing screen from pass 2 with the taskbar strip covered by the stage and, while live, the bar filmed in pass 1 at the same time after going live (so its time ticks) and the red frame; the helper's page in a window of its own shape on a calm wallpaper with its pointer; both scaled to 768 x 432 with rounded corners and their labels. Identical frames merge, so Pillow writes fewer frames with longer durations.
- Check it frame by frame: decode every frame with Pillow, make contact sheets with each frame's time, and look at the key moments full size (the code typed, the dialog, live, the switch, the stop, the reset). The bar and frame end exactly at the Stop click (`stopped` in `events.json`).
- 26 November 2026: 187 frames composed (108 after merging), 18.7 s, 340 KB, with the 32 px code and the bar's ticking time.
