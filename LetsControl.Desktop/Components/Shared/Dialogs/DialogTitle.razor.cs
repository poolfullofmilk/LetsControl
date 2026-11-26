using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsControl.Desktop.Components.Shared.Dialogs;

public partial class DialogTitle
{
    // MudBlazor Renders Titles Outside The Dialog's Cascade
    [Parameter]
    public required IMudDialogInstance Dialog { get; set; }

    [Parameter]
    public required string Text { get; set; }
}
