using LetsControl.Desktop.Session;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsControl.Desktop.Components.Shared.Dialogs;

public partial class AllowDialog
{
    [CascadingParameter]
    public required IMudDialogInstance MudDialog { get; set; }

    public static async Task<ShareAnswer> AskAsync(
        IDialogService dialogService,
        Action<IDialogReference> shown
    )
    {
        // Closed With Its X Or From Outside, It Says No
        var dialog = await dialogService.ShowAsync<AllowDialog>(
            (string?)null,
            new DialogOptions { MaxWidth = MaxWidth.ExtraSmall, FullWidth = true }
        );
        shown(dialog);
        return await dialog.Result is { Canceled: false, Data: ShareAnswer answer }
            ? answer
            : ShareAnswer.Deny;
    }

    private void Answer(ShareAnswer answer)
    {
        MudDialog.Close(DialogResult.Ok(answer));
    }
}
