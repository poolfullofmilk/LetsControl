# A Small No Focus Window Flashing, So The Shared Screen Changes
param([int]$Left, [int]$Top, [int]$Width = 120, [int]$Height = 60, [double]$Seconds = 1.5)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public class Blinker : Form {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var created = base.CreateParams; created.ExStyle |= 0x08000000 | 0x80 | 0x8 | 0x20 | 0x80000; return created; } }
    protected override void WndProc(ref Message message) { if (message.Msg == 0x21) { message.Result = (IntPtr)3; return; } base.WndProc(ref message); }
}
'@
[Blinker]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null
$form = New-Object Blinker
$form.Text = "LetsControl Blink Test"
$form.FormBorderStyle = "None"
$form.StartPosition = "Manual"
$form.ShowInTaskbar = $false
$form.TopMost = $true
$form.Bounds = New-Object System.Drawing.Rectangle($Left, $Top, $Width, $Height)
$form.Show()
$end = (Get-Date).AddSeconds($Seconds)
$step = 0
while ((Get-Date) -lt $end) {
    # A New Grey Every 30 Milliseconds
    $step++
    $grey = 40 + ($step % 2) * 80
    $form.BackColor = [System.Drawing.Color]::FromArgb($grey, $grey, $grey)
    $form.Refresh()
    [System.Windows.Forms.Application]::DoEvents()
    Start-Sleep -Milliseconds 30
}
$form.Close()
