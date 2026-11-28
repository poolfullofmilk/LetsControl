# The Bar's Texts And Buttons, In Screen Pixels, As JSON
# Or The Question Card's, By Its Title
param([string]$Title = "LetsControl")
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -Namespace R -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v);'
[R.U]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null
$automation = [System.Windows.Automation.AutomationElement]
$found = @{ texts = @(); buttons = @() }
foreach ($process in Get-Process LetsControl.Desktop -ErrorAction SilentlyContinue) {
    $condition = New-Object System.Windows.Automation.PropertyCondition($automation::ProcessIdProperty, $process.Id)
    foreach ($window in $automation::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)) {
        # The Bar Is The Small Window, Never A Minimised One
        $box = $window.Current.BoundingRectangle
        if ($box.IsEmpty -or $box.X -lt -30000 -or $box.Height -gt 300 -or $box.Width -gt 1600 -or $box.Width -lt 50) { continue }
        if ($window.Current.Name -ne $Title) { continue }
        foreach ($element in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            $kind = $element.Current.ControlType.ProgrammaticName
            $rect = $element.Current.BoundingRectangle
            if ($rect.IsEmpty) { continue }
            $item = [ordered]@{ name = $element.Current.Name; x = [int]($rect.X + $rect.Width / 2); y = [int]($rect.Y + $rect.Height / 2); width = [int]$rect.Width; status = $element.Current.ItemStatus }
            if ($kind -eq "ControlType.Button") { $found.buttons += $item }
            elseif ($kind -eq "ControlType.Text" -and $element.Current.Name) { $found.texts += $item }
        }
        $found.window = [ordered]@{ left = [int]$box.X; top = [int]$box.Y; width = [int]$box.Width; height = [int]$box.Height; process = $process.Id }
    }
}
$found | ConvertTo-Json -Depth 4 -Compress
