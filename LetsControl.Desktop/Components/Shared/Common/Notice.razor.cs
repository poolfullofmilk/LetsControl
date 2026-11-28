using LetsControl.Desktop.Theming;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsControl.Desktop.Components.Shared.Common;

public partial class Notice
{
    [Parameter]
    public required string Text { get; set; }

    [Parameter]
    public Severity Severity { get; set; } = Severity.Warning;

    // Spacing Or Timing From Whatever Sits Around It
    [Parameter]
    public string? Class { get; set; }

    // MudBlazor Defaults To Outlined Icons, LetsControl Uses Rounded
    private string Icon =>
        Severity switch
        {
            Severity.Error => Icons.Material.Rounded.Error,
            Severity.Success => Icons.Material.Rounded.CheckCircle,
            Severity.Info or Severity.Normal => AppTheme.InfoIcon,
            _ => Icons.Material.Rounded.Warning,
        };

    // Warnings Read In Their Own Colour
    private string ClassName =>
        $"{(Severity == Severity.Warning ? "mud-warning-text" : "")} {Class}";
}
