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

    // MudBlazor Defaults To Outlined Icons, LetsControl Uses Rounded
    private string Icon =>
        Severity switch
        {
            Severity.Error => Icons.Material.Rounded.Error,
            Severity.Success => Icons.Material.Rounded.CheckCircle,
            Severity.Info or Severity.Normal => AppTheme.InfoIcon,
            _ => Icons.Material.Rounded.Warning,
        };
}
