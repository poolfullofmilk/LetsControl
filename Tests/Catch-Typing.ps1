# A Text Box Reporting What Reached It
param([int]$Left, [int]$Top, [int]$Width, [int]$Height, [int]$Seconds = 20, [string]$Done)
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public class Typist : Form {
    public TextBox Box = new TextBox { Multiline = true, AcceptsReturn = true, AcceptsTab = true, Dock = DockStyle.Fill };
    public bool Shut;
    public int Lost;
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    public Typist() { Controls.Add(Box); }
    protected override void OnDeactivate(EventArgs leaving) { Lost++; base.OnDeactivate(leaving); }
    protected override void OnFormClosing(FormClosingEventArgs closing) { Shut = true; closing.Cancel = true; Hide(); }
}
'@
[Typist]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null
$form = New-Object Typist
$form.Text = "LetsControl Typing Test"
$form.StartPosition = "Manual"
$form.ShowInTaskbar = $false
$form.TopMost = $true
$form.Box.Font = New-Object System.Drawing.Font("Consolas", 14)
$form.Bounds = New-Object System.Drawing.Rectangle($Left, $Top, $Width, $Height)
$form.Show()

# Until Told Done, Closed, Or Out Of Time
$end = (Get-Date).AddSeconds($Seconds)
while ((Get-Date) -lt $end -and -not $form.Shut -and -not ($Done -and (Test-Path $Done))) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20 }
$text = $form.Box.Text
$selected = $form.Box.SelectedText
$form.Dispose()
[ordered]@{ text = $text; selected = $selected; closed = $form.Shut; lost = $form.Lost } | ConvertTo-Json -Compress
