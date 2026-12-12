# LetsControl, Release

Only when the owner says publish. The release commit is the tested tree plus the version bump: nothing that passed runs again and no separate check agent runs, since the release verify below is the check.

## Steps
1. `git pull` first, since the owner edits the README on GitHub. Change the README only where a fact changed, and make a fresh demo only when a screen it shows changed.
2. Bump `<Version>` in `LetsControl.Desktop.csproj` by one patch step (`1.0.8` becomes `1.0.9`), unless the owner names another: LetsControl keeps LetsClip's three part versions, overriding the global two part rule.
3. Commit and push to `master`, with a Title Case title that names no version.
4. Publish after the commit, since the exe stamps that commit for What Changed. Delete `*/bin/Release` and `*/obj/Release` so nothing stale ships, check that `dotnet --list-sdks` holds the newest 11.0.x (the exe carries the build PC's runtime patch), then run `dotnet publish LetsControl.Desktop -c Release -o <empty folder>` (never with a custom `BaseOutputPath`), which leaves the exe alone there. When the machine wide SDK is behind and nobody can answer its admin prompt, Microsoft's `dotnet-install.ps1 -Version <sdk> -InstallDir <scratch folder> -NoPath` installs one beside, used first on `PATH` and as `DOTNET_ROOT`, run from PowerShell.
5. The lone exe test: copy the exe alone into an empty folder (a started exe installs itself and is deleted afterwards), start it through an `explorer.exe` script with the owner's copy closed, see a code from the relay, and close it. A Release exe always installs for real (`Docs/Verify.md`, Driving A Release Copy).
6. Sign and release in Git Bash; the exe is the only asset and the signature the whole body, and installs refuse anything unsigned:
   ```bash
   openssl dgst -sha256 -sign ~/.letscontrol/update-signing.pem LetsControl_v<version>.exe | base64 -w0 > signature.txt
   gh release create v<version> LetsControl_v<version>.exe --title "LetsControl v<version>" --notes-file signature.txt
   ```
7. Verify in Git Bash:
   ```bash
   R=poolfullofmilk/LetsControl
   curl -sI https://github.com/$R/releases/latest | grep -i ^location            # the new tag
   gh api repos/$R/releases/latest -q '.assets[0].digest'                         # sha256: of the local exe
   gh api repos/$R/releases/latest -q .body | tr -d '\r\n' | base64 -d > signature.der
   openssl pkey -in ~/.letscontrol/update-signing.pem -pubout -out public.pem
   openssl dgst -sha256 -verify public.pem -signature signature.der LetsControl_v<version>.exe   # Verified OK
   ```
8. The real-install update test, only when `LetsShared.Desktop/Updates` or the install code in `App.xaml.cs` changed: publish a second exe one version back (`-p:Version=<previous>`) from the tree before the release commit, so What Changed has something to show, install it and update it with Update Now (`Docs/Verify.md`, Driving A Release Copy). Otherwise the signature verify is enough.
9. Only now raise `Update.Latest` in `LetsControl.Relay/appsettings.json` to the new version, since sooner would refuse every copy before the new one can be downloaded. Commit it on its own, push, and deploy the relay once, carrying any relay change with it.
10. Two minutes after the release went up, delete the previous one with its tag (`gh release delete v<old> --yes --cleanup-tag`, then `git tag -d v<old>`) and leave one workflow run (`CLAUDE.md`, Every Repository Of The Owner's).

## Deploying The Relay
```powershell
dotnet publish LetsControl.Relay -c Release -o <folder>
Push-Location <folder>; C:\Windows\System32\tar.exe -a -cf ..\relay.zip *; Pop-Location
az webapp deploy -g General -n LetsControl --subscription "Mijn Azure Abonnement" --src-path <zip> --type zip
```
- Every `az` call names the subscription, since the work laptop's default is the employer's; the laptop signs in with `az login --use-device-code`. Zip with Windows' own `tar`, never `Compress-Archive`, which writes backslashes that Linux reads as file names.
- If Kudu answers 403, post the zip to `https://letscontrol.scm.azurewebsites.net/api/zipdeploy?isAsync=true` with a bearer token from `az account get-access-token --subscription "Mijn Azure Abonnement" --resource https://management.azure.com`, then poll `/api/deployments/latest` until `complete`. With basic authentication off, the CLI's poll can keep saying `Starting the site` long after; `/api/logs/docker` shows `Site started`.
- The old container answers for about a minute. Then probe the gate in Git Bash:
  ```bash
  probe() { curl -s -o /dev/null --http1.1 --max-time 8 -w '%{http_code}\n' -H 'Connection: Upgrade' -H 'Upgrade: websocket' -H 'Sec-WebSocket-Version: 13' -H 'Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==' "$@"; }
  probe -H 'LetsControl-Version: <old>' https://letscontrol.azurewebsites.net/host   # 426
  probe -H 'LetsControl-Version: <new>' https://letscontrol.azurewebsites.net/host   # 101
  ```
- Live sessions carry on through the restart and waiting codes get a new one. The relay stays a normal publish: trimmed, ReadyToRun and Native AOT builds measured no clear win.

## The Exe
- One self contained exe of about 111 MB: `IncludeAllContentForSelfExtract` and the `BundleWebRoot` target pack `wwwroot` inside it, unpacked on first start; ReadyToRun; `NETSDK1244` turned into a message, like LetsClip's. `RemoveLooseWebRoot` deletes the loose `wwwroot` only from a single file publish.
- The `AddCommit` target stamps the commit (`AppInfo.Commit`) that What Changed counts from, and `Directory.Build.props` embeds the shared projects' symbols, else their `.pdb` lands beside the exe.

## The Demo
`Demo/Demo.webp` is the README's one picture: both screens side by side, `Sharing PC` and `Helping PC`, the whole story in about 19 s (the code typed, Allow Control, the frame and bar, Night Light turned on remotely, Stop Sharing). It is made on the gaming PC's own 2560 x 1440 screen at 125% with the relay on Azure and nobody touching the PC, since each pass takes the screen for about a minute, with Python 3.13 and Pillow on `PATH`:

```powershell
powershell -File Tests\Demo\Set-Stage.ps1 -ShowBar
node Tests\Demo\demo.mjs bar "$env:TEMP\LetsControl Tests\pass1"
powershell -File Tests\Demo\Set-Stage.ps1
node Tests\Demo\demo.mjs record "$env:TEMP\LetsControl Tests\pass2"
powershell -File Tests\Demo\Set-Stage.ps1 -Stop
python Tests\Demo\compose.py "$env:TEMP\LetsControl Tests\pass2" "$env:TEMP\LetsControl Tests\pass1" Demo\Demo.webp LetsControl.Desktop\Icon.ico
```

- Start from empty `pass1` and `pass2` folders: a `stop` file left in one makes `grab.py` stop at once.
- The Edge stage is always InPrivate: a fresh Edge profile signs itself in with the owner's Microsoft account and covers the screen with a sync dialog.
- Look at every frame before keeping it (contact sheets with each frame's time, the key moments full size), the corners included: a LetsClip notification once sat in the sharing screen's corner. The bar and frame must end exactly at the Stop click (`stopped` in `events.json`).
- `DEMO_ZOOM` draws the same layout bigger (`2560 / 768` gives each screen its native pixels); 1 is the README size.
