# Stops The Sandboxed Test Copies, Builds Debug, And Starts A Sharer (Port 9301) And A Helper (Port 9302)
# Each Copy Keeps Its Files Under %TEMP%\LetsControl Tests, Never Touching An Installed LetsControl
param([switch]$NoBuild, [switch]$ShowBar)
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $env:TEMP "LetsControl Tests"
# The Owner's PCs Have .NET 11 Machine Wide; The Work Laptop Keeps It In A User Folder
$dotnet = "dotnet"
if (Test-Path "$env:LOCALAPPDATA\Microsoft\dotnet11\dotnet.exe") {
        $dotnet = "$env:DOTNET_ROOT\dotnet.exe"
}
$exe = "$root\LetsControl.Desktop\bin\Debug\net11.0-windows\LetsControl.Desktop.exe"
Get-Process LetsControl.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep -Milliseconds 800
if (-not $NoBuild) {
    $output = & $dotnet build "$root\LetsControl.Desktop" -nologo -v q 2>&1
    $output | Select-String -Pattern "error|warning" | ForEach-Object { $_.Line -replace '\[C:.*\]', '' } | Sort-Object -Unique
}
foreach ($pair in @(@("a", 9301), @("b", 9302))) {
    $env:LETSCONTROL_ROOT = "$work\sandbox-$($pair[0])"
    $env:LETSCONTROL_DEBUG_PORT = "$($pair[1])"
    $env:LETSCONTROL_SHOW_BAR = if ($ShowBar) { "1" } else { $null }
    Start-Process -FilePath $exe | Out-Null
}
foreach ($port in 9301, 9302) {
    for ($i = 0; $i -lt 60; $i++) {
        try { Invoke-WebRequest -UseBasicParsing "http://localhost:$port/json" | Out-Null; break } catch { Start-Sleep -Milliseconds 250 }
    }
}
"ready"
