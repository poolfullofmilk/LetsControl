# Moves The Pointer Like A Hand, Or Finds The Bar
param([int]$X, [int]$Y, [switch]$Click, [switch]$Park, [switch]$Bar, [switch]$Jump)
Add-Type -Namespace P -Name U -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, System.UIntPtr extra);
[DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc callback, System.IntPtr state);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(System.IntPtr window, System.Text.StringBuilder text, int length);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr window, out uint process);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr window, out RECT rect);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr window);
public delegate bool EnumProc(System.IntPtr window, System.IntPtr state);
public struct POINT { public int X; public int Y; }
public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
'@
[P.U]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null
if ($Park) { [P.U]::SetCursorPos($X, $Y) | Out-Null; return }
if ($Bar) {
    # The Bar Is A Small Visible LetsControl Window
    $apps = @(Get-Process LetsControl.Desktop -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    $found = $null
    [P.U]::EnumWindows({ param($window, $state)
        $text = New-Object System.Text.StringBuilder 64
        [P.U]::GetWindowText($window, $text, 64) | Out-Null
        $process = 0
        [P.U]::GetWindowThreadProcessId($window, [ref]$process) | Out-Null
        $rect = New-Object P.U+RECT
        [P.U]::GetWindowRect($window, [ref]$rect) | Out-Null
        if ([P.U]::IsWindowVisible($window) -and $apps -contains $process -and $text.ToString() -eq "LetsControl" -and $rect.Left -gt -30000 -and ($rect.Right - $rect.Left) -lt 1000 -and ($rect.Bottom - $rect.Top) -lt 300) {
            $script:found = "$($rect.Left),$($rect.Top),$($rect.Right),$($rect.Bottom)"
        }
        return $true
    }, [System.IntPtr]::Zero) | Out-Null
    $script:found
    return
}
$start = New-Object P.U+POINT
[P.U]::GetCursorPos([ref]$start) | Out-Null
$steps = 14

# Tests Jump Straight There, Never Crossing Another Screen
if ($Jump) { [P.U]::SetCursorPos($X, $Y) | Out-Null }
else {
    for ($i = 1; $i -le $steps; $i++) { [P.U]::SetCursorPos($start.X, [int]($start.Y + ($Y - $start.Y) * $i / $steps)) | Out-Null; Start-Sleep -Milliseconds 25 }
    for ($i = 1; $i -le $steps; $i++) { [P.U]::SetCursorPos([int]($start.X + ($X - $start.X) * $i / $steps), $Y) | Out-Null; Start-Sleep -Milliseconds 25 }
}
if ($Click) {
    Start-Sleep -Milliseconds 250
    [P.U]::mouse_event(0x2, 0, 0, 0, [System.UIntPtr]::Zero)
    Start-Sleep -Milliseconds 90
    [P.U]::mouse_event(0x4, 0, 0, 0, [System.UIntPtr]::Zero)
}
