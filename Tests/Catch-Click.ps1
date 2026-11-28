# A No Focus Window, Reporting A Click Or Every Press
param([int]$Left, [int]$Top, [int]$Width, [int]$Height, [int]$Seconds = 8, [switch]$All)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public class Catcher : Form {
    public string Clicked = "none";
    public List<string> Presses = new List<string>();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var created = base.CreateParams; created.ExStyle |= 0x08000000 | 0x80 | 0x8; created.ClassStyle |= 0x8; return created; } }
    protected override void OnMouseDown(MouseEventArgs press) { Clicked = press.X + "," + press.Y; Presses.Add(press.Button + (press.Clicks > 1 ? " Double" : "") + " " + press.X + "," + press.Y); base.OnMouseDown(press); }
    protected override void WndProc(ref Message message) { if (message.Msg == 0x21) { message.Result = (IntPtr)3; return; } base.WndProc(ref message); }
}
'@
[Catcher]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null
$form = New-Object Catcher
$form.Text = "LetsControl Click Test"
$form.FormBorderStyle = "None"
$form.StartPosition = "Manual"
$form.ShowInTaskbar = $false
$form.TopMost = [bool]$All
$form.BackColor = [System.Drawing.Color]::FromArgb(32, 32, 32)
$form.Bounds = New-Object System.Drawing.Rectangle($Left, $Top, $Width, $Height)
$form.Show()
$end = (Get-Date).AddSeconds($Seconds)
while ((Get-Date) -lt $end -and ($All -or $form.Clicked -eq "none")) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 10 }
$form.Close()
if ($All) { $form.Presses -join "; " } else { $form.Clicked }
