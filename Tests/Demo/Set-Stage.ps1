# Clean Stage For The Demo: A Plain Full Screen Wallpaper Hides Everything Private, The Sharer Sits Left,
# The Helper Right And Out Of Every Capture; -ShowBar Keeps The Session Bar In Captures For Pass 1, -Stop Cleans Up
param([switch]$ShowBar, [switch]$Stop)
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$work = Join-Path $env:TEMP "LetsControl Tests"
# The Owner's PCs Have .NET 11 Machine Wide; The Work Laptop Keeps It In A User Folder
$dotnet = "dotnet"
if (Test-Path "$env:LOCALAPPDATA\Microsoft\dotnet11\dotnet.exe") {
        $dotnet = "$env:DOTNET_ROOT\dotnet.exe"
}
$exe = "$root\LetsControl.Desktop\bin\Debug\net11.0-windows\LetsControl.Desktop.exe"
Add-Type -Namespace D -Name W -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v);
[DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr h, System.IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int c);
'@
[D.W]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null
Get-Process LetsControl.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Get-CimInstance Win32_Process -Filter "Name='msedge.exe'" | Where-Object { $_.CommandLine -like "*letscontrol-stage*" } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
if ($Stop) { "stopped"; return }
Start-Sleep -Milliseconds 800
$build = & $dotnet build "$root\LetsControl.Desktop" -nologo -v q 2>&1
$build | Select-String -Pattern "rror\(s\)|arning\(s\)" | ForEach-Object { $_.Line.Trim() }

# The Stage First, So Both Copies Open Above It
$stage = (Join-Path $PSScriptRoot "stage.html").Replace([char]92, [char]47)
Start-Process "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" -ArgumentList @("--user-data-dir=$work\letscontrol-stage", "--no-first-run", "--no-default-browser-check", "--remote-debugging-port=9303", "--start-fullscreen", "--app=file:///$stage")
# Windows Keeps A New Window Behind The One In Use, So The Stage Goes Topmost
$stageWindow = [System.IntPtr]::Zero
for ($i = 0; $i -lt 40 -and $stageWindow -eq [System.IntPtr]::Zero; $i++) {
    Start-Sleep -Milliseconds 250
    $found = Get-Process msedge -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -eq "Stage" } | Select-Object -First 1
    if ($found) { $stageWindow = $found.MainWindowHandle }
}
[D.W]::SetWindowPos($stageWindow, [System.IntPtr](-1), 0, 0, 0, 0, 0x43) | Out-Null

$placed = @{}
foreach ($pair in @(@("a", 9301, 0, 0), @("b", 9302, 1200, 330))) {
    $env:LETSCONTROL_ROOT = "$work\sandbox-$($pair[0])"
    $env:LETSCONTROL_DEBUG_PORT = "$($pair[1])"
    $env:LETSCONTROL_SHOW_BAR = if ($ShowBar -and $pair[0] -eq "a") { "1" } else { $null }
    $env:LETSCONTROL_HIDE_WINDOW = if ($pair[0] -eq "b") { "1" } else { $null }
    $process = Start-Process -FilePath $exe -PassThru
    $placed[$pair[0]] = @($process, $pair[2], $pair[3])
}
foreach ($port in 9301, 9302) {
    for ($i = 0; $i -lt 60; $i++) { try { Invoke-WebRequest -UseBasicParsing "http://localhost:$port/json" | Out-Null; break } catch { Start-Sleep -Milliseconds 250 } }
}
Start-Sleep -Milliseconds 800
foreach ($name in "a", "b") {
    $process, $x, $y = $placed[$name]
    $process.Refresh()
    [D.W]::ShowWindow($process.MainWindowHandle, 9) | Out-Null
    [D.W]::SetWindowPos($process.MainWindowHandle, [System.IntPtr](-1), $x, $y, 1200, 750, 0x40) | Out-Null
}
"ready"
