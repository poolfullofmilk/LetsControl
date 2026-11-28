using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsControl.Desktop.Components.Shared.Dialogs;

public partial class TypeTextDialog
{
    private string? _text;

    [CascadingParameter]
    public required IMudDialogInstance MudDialog { get; set; }

    public static async Task<string?> AskAsync(IDialogService dialogService)
    {
        // Pasted Here, Then Typed On Their PC
        var dialog = await dialogService.ShowAsync<TypeTextDialog>(
            (string?)null,
            new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true }
        );
        return await dialog.Result is { Canceled: false, Data: string text } ? text : null;
    }
}
