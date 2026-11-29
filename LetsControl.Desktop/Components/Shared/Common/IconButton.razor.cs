using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsControl.Desktop.Components.Shared.Common;

public partial class IconButton
{
    [Parameter]
    public required string Icon { get; set; }

    // The Tooltip And The Name Screen Readers Hear
    [Parameter]
    public required string Text { get; set; }

    [Parameter]
    public Placement Placement { get; set; } = Placement.Top;

    [Parameter]
    public Color Color { get; set; } = Color.Default;

    [Parameter]
    public bool Disabled { get; set; }

    // Said While Disabled, Else The Tooltip Hides Then
    [Parameter]
    public string? DisabledText { get; set; }

    [Parameter]
    public EventCallback OnClick { get; set; }

    private string TooltipText => Disabled ? DisabledText ?? Text : Text;

    private bool TooltipHidden => Disabled && DisabledText is null;
}
