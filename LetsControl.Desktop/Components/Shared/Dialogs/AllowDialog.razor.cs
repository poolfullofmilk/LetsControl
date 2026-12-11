using System.Diagnostics;
using LetsControl.Data.Enums;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsControl.Desktop.Components.Shared.Dialogs;

public partial class AllowDialog
{
    // A Click Already Under Way Never Answers, Like Chromium's Prompts
    private static readonly TimeSpan s_armedAfter = TimeSpan.FromMilliseconds(500);

    private readonly long _shown = Stopwatch.GetTimestamp();

    // Brought Forward By The App, The Guard Counts From Later
    private static long s_forwardAt;

    [CascadingParameter]
    public required IMudDialogInstance MudDialog { get; set; }

    public static async Task<ShareAnswer> AskAsync(
        IDialogService dialogService,
        Action<IDialogReference> shown
    )
    {
        // Closed With Escape Or From Outside, It Says No
        var dialog = await dialogService.ShowAsync<AllowDialog>(
            (string?)null,
            new DialogOptions { MaxWidth = MaxWidth.ExtraSmall, FullWidth = true }
        );
        shown(dialog);
        return await dialog.Result is { Canceled: false, Data: ShareAnswer answer }
            ? answer
            : ShareAnswer.Deny;
    }

    public static void CameForward()
    {
        s_forwardAt = Stopwatch.GetTimestamp();
    }

    private void Answer(ShareAnswer answer)
    {
        var since = Math.Max(_shown, s_forwardAt);
        if (answer == ShareAnswer.Deny || Stopwatch.GetElapsedTime(since) >= s_armedAfter)
        {
            MudDialog.Close(DialogResult.Ok(answer));
        }
    }
}
