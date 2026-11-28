# A Full Screen Stage, The Sharer Left, The Helper Elsewhere
# ShowBar Keeps The Bar In Captures, Stop Cleans Up
param([switch]$ShowBar, [switch]$Stop)
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$work = Join-Path $env:TEMP "LetsControl Tests"
$exe = "$root\LetsControl.Desktop\bin\Debug\net11.0-windows\LetsControl.Desktop.exe"
Add-Type -Namespace D -Name W -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v);
[DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr h, System.IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int c);
'@
[D.W]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null
Add-Type -AssemblyName System.Windows.Forms
Get-Process LetsControl.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Get-CimInstance Win32_Process -Filter "Name='msedge.exe'" | Where-Object { $_.CommandLine -like "*letscontrol-stage*" } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
if ($Stop) {
    Remove-Item "$work\letscontrol-stage" -Recurse -Force -ErrorAction SilentlyContinue
    "stopped"
    return
}
Start-Sleep -Milliseconds 800
$build = dotnet build "$root\LetsControl.Desktop" -nologo -v q 2>&1
$build | Select-String -Pattern "rror\(s\)|arning\(s\)" | ForEach-Object { $_.Line.Trim() }

# InPrivate, So Edge Never Signs In Or Asks To Sync
$stage = (Join-Path $PSScriptRoot "stage.html").Replace([char]92, [char]47)
$edgeArguments = @("--inprivate", "--user-data-dir=$work\letscontrol-stage", "--no-first-run", "--no-default-browser-check", "--remote-debugging-port=9303", "--window-position=0,0", "--start-fullscreen", "--app=file:///$stage")
Start-Process "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" -ArgumentList $edgeArguments

# Windows Keeps A New Window Behind The One In Use
$stageWindow = [System.IntPtr]::Zero
for ($i = 0; $i -lt 40 -and $stageWindow -eq [System.IntPtr]::Zero; $i++) {
    Start-Sleep -Milliseconds 250
    $found = Get-Process msedge -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -like "Stage*" } | Select-Object -First 1
    if ($found) { $stageWindow = $found.MainWindowHandle }
}
[D.W]::SetWindowPos($stageWindow, [System.IntPtr](-1), 0, 0, 0, 0, 0x43) | Out-Null

# The Sharer On The Main Screen, The Helper Elsewhere
$main = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$other = [System.Windows.Forms.Screen]::AllScreens | Where-Object { -not $_.Primary } | Select-Object -First 1
$width = [int]($main.Width * 0.625)
$height = [int]($main.Height * 0.695)
$helperPlace = if ($other) { @($other.Bounds.X, $other.Bounds.Y, [Math]::Min($width, $other.Bounds.Width), $height) } else { @([int]($main.Width * 0.375), [int]($main.Height * 0.305), $width, $height) }
$placed = @{}
$sharerPlace = @([int](($main.Width - $width) / 2), [int](($main.Height - $height) / 2), $width, $height)
foreach ($pair in @(@("a", 9301, $sharerPlace), @("b", 9302, $helperPlace))) {
    # Default Settings, Never A Test Relay Left Behind
    Remove-Item "$work\sandbox-$($pair[0])\AppData\LetsControl Debug\settings.json" -ErrorAction SilentlyContinue
    $env:LETSCONTROL_ROOT = "$work\sandbox-$($pair[0])"
    $env:LETSCONTROL_DEBUG_PORT = "$($pair[1])"
    $env:LETSCONTROL_SCREEN = if ($other) { "Screen 1" } else { "Entire screen" }
    $env:LETSCONTROL_SHOW_BAR = if ($ShowBar -and $pair[0] -eq "a") { "1" } else { $null }
    $env:LETSCONTROL_HIDE_WINDOW = if ($pair[0] -eq "b") { "1" } else { $null }
    $process = Start-Process -FilePath $exe -PassThru
    $placed[$pair[0]] = @($process, $pair[2])
}
foreach ($port in 9301, 9302) {
    for ($i = 0; $i -lt 60; $i++) { try { Invoke-WebRequest -UseBasicParsing "http://localhost:$port/json" | Out-Null; break } catch { Start-Sleep -Milliseconds 250 } }
}
Start-Sleep -Milliseconds 800
foreach ($name in "a", "b") {
    $process, $place = $placed[$name]
    $process.Refresh()
    [D.W]::ShowWindow($process.MainWindowHandle, 9) | Out-Null
    [D.W]::SetWindowPos($process.MainWindowHandle, [System.IntPtr](-1), $place[0], $place[1], $place[2], $place[3], 0x40) | Out-Null
}
"ready"
