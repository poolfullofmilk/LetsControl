# Builds Debug, Then Starts A Sharer And A Helper
# Each Copy Keeps Its Files Under Its Own Sandbox
param([switch]$NoBuild, [switch]$ShowBar, [switch]$SameScreen, [string]$Server, [string]$Screen = "Screen 1", [int]$Check, [int]$Ask)
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $env:TEMP "LetsControl Tests"
$exe = "$root\LetsControl.Desktop\bin\Debug\net11.0-windows10.0.26100.0\LetsControl.Desktop.exe"
Get-Process LetsControl.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep -Milliseconds 800
if (-not $NoBuild) {
    $output = dotnet build "$root\LetsControl.Desktop" -nologo -v q 2>&1
    $output | Select-String -Pattern "error|warning" | ForEach-Object { $_.Line -replace '\[C:.*\]', '' } | Sort-Object -Unique
}

# The Shared Screen: Screen N Is Windows' Nth Display
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class StartCopies {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Device { public int Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key; }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Info { public int Size; public Rect Monitor; public Rect Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }
    public delegate bool Each(IntPtr monitor, IntPtr context, IntPtr bounds, IntPtr state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string device, uint index, ref Device found, uint flags);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr context, IntPtr clip, Each each, IntPtr state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor, ref Info info);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    public static string Attached(int number) {
        int seen = 0;
        for (uint index = 0; index < 16; index++) {
            var found = new Device(); found.Size = Marshal.SizeOf(typeof(Device));
            if (!EnumDisplayDevicesW(null, index, ref found, 0)) break;
            if ((found.Flags & 1) != 0 && ++seen == number) return found.Name;
        }
        return null;
    }
    public static int[] Work(string name) {
        int[] result = null;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, context, bounds, state) => {
            var info = new Info(); info.Size = Marshal.SizeOf(typeof(Info));
            uint x, y;
            if (GetMonitorInfoW(monitor, ref info) && info.Name == name && GetDpiForMonitor(monitor, 0, out x, out y) == 0)
                result = new int[] { info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom, (int)x };
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
'@
[StartCopies]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null
$shared = if ($Screen -match '^Screen (\d+)$') { [StartCopies]::Attached([int]$Matches[1]) } else { $null }

# Both Windows On The Monitor That Is Not Shared
$windows = @{ a = @(2560, -510, 4000, 740); b = @(2560, 740, 4000, 1990) }
if ($Screen -ne "Screen 1") { $windows = @{ a = @(0, 0, 1280, 1380); b = @(1280, 0, 2560, 1380) } }

# A Lone Monitor Holds Both Windows
if (-not [StartCopies]::Attached(2)) {
    $SameScreen = $true
}

# Or Both On The Shared One, Else The First
$placed = if ($shared) { $shared } else { [StartCopies]::Attached(1) }
if ($SameScreen -and $placed) {
    $left, $top, $right, $bottom, $dpi = [StartCopies]::Work($placed)
    $width, $height = [int](960 * $dpi / 96), [int](600 * $dpi / 96)
    $windows = @{ a = @($left, $top, ($left + $width), ($top + $height)); b = @(($right - $width), ($bottom - $height), $right, $bottom) }
}
foreach ($pair in @(@("a", 9301), @("b", 9302))) {
    $sandbox = "$work\sandbox-$($pair[0])"
    $folder = "$sandbox\AppData\LetsControl Debug"
    New-Item -ItemType Directory -Force $folder | Out-Null
    $left, $top, $right, $bottom = $windows[$pair[0]]
    $settings = [ordered]@{ Window = [ordered]@{ Left = $left; Top = $top; Right = $right; Bottom = $bottom; IsMaximized = $false } }
    if ($Server) { $settings.Server = $Server }

    # The App Shares The Monitor Its Settings Name
    if ($shared) { $settings.Screen = $shared }
    [System.IO.File]::WriteAllText("$folder\settings.json", ($settings | ConvertTo-Json))
    $env:LETSCONTROL_ROOT = $sandbox
    $env:LETSCONTROL_DEBUG_PORT = "$($pair[1])"
    $env:LETSCONTROL_SHOW_BAR = if ($ShowBar) { "1" } else { $null }
    $env:LETSCONTROL_CHECK_SECONDS = if ($Check) { "$Check" } else { $null }
    $env:LETSCONTROL_ASK_SECONDS = if ($Ask) { "$Ask" } else { $null }

    # Never Steals Focus, Never Draws Beyond The Screen Meant
    $env:LETSCONTROL_QUIET = "1"
    $env:LETSCONTROL_ONLY_SCREEN = $shared
    Start-Process -FilePath $exe | Out-Null
}
foreach ($port in 9301, 9302) {
    for ($i = 0; $i -lt 60; $i++) {
        try { Invoke-WebRequest -UseBasicParsing "http://localhost:$port/json" | Out-Null; break } catch { Start-Sleep -Milliseconds 250 }
    }
}
"ready $shared"
