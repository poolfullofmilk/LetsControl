# Builds Debug, Then Starts A Sharer And A Helper
# Each Copy Keeps Its Files Under Its Own Sandbox
param([switch]$NoBuild, [switch]$ShowBar, [string]$Server, [string]$Screen = "Screen 1", [int]$Check)
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $env:TEMP "LetsControl Tests"
$exe = "$root\LetsControl.Desktop\bin\Debug\net11.0-windows\LetsControl.Desktop.exe"
Get-Process LetsControl.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep -Milliseconds 800
if (-not $NoBuild) {
    $output = dotnet build "$root\LetsControl.Desktop" -nologo -v q 2>&1
    $output | Select-String -Pattern "error|warning" | ForEach-Object { $_.Line -replace '\[C:.*\]', '' } | Sort-Object -Unique
}

# Both Windows On The Monitor That Is Not Shared
$windows = @{ a = @(2560, -510, 4000, 740); b = @(2560, 740, 4000, 1990) }
if ($Screen -ne "Screen 1") { $windows = @{ a = @(0, 0, 1280, 1380); b = @(1280, 0, 2560, 1380) } }
foreach ($pair in @(@("a", 9301), @("b", 9302))) {
    $sandbox = "$work\sandbox-$($pair[0])"
    $folder = "$sandbox\AppData\LetsControl Debug"
    New-Item -ItemType Directory -Force $folder | Out-Null
    $left, $top, $right, $bottom = $windows[$pair[0]]
    $settings = [ordered]@{ Window = [ordered]@{ Left = $left; Top = $top; Right = $right; Bottom = $bottom; IsMaximized = $false } }
    if ($Server) { $settings.Server = $Server }
    [System.IO.File]::WriteAllText("$folder\settings.json", ($settings | ConvertTo-Json))
    $env:LETSCONTROL_ROOT = $sandbox
    $env:LETSCONTROL_DEBUG_PORT = "$($pair[1])"
    $env:LETSCONTROL_SCREEN = $Screen
    $env:LETSCONTROL_SHOW_BAR = if ($ShowBar) { "1" } else { $null }
    $env:LETSCONTROL_CHECK_SECONDS = if ($Check) { "$Check" } else { $null }
    Start-Process -FilePath $exe | Out-Null
}
foreach ($port in 9301, 9302) {
    for ($i = 0; $i -lt 60; $i++) {
        try { Invoke-WebRequest -UseBasicParsing "http://localhost:$port/json" | Out-Null; break } catch { Start-Sleep -Milliseconds 250 }
    }
}
"ready"
