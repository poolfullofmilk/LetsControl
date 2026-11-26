using System.Runtime.InteropServices;
using System.Windows;
using LetsControl.Desktop.Components.Shared.Dialogs;
using LetsControl.Desktop.Helpers;
using LetsControl.Desktop.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;

namespace LetsControl.Desktop.Components.Pages;

public partial class AllowControl : IDisposable
{
    [Inject]
    public required Sharing Sharing { get; set; }

    [Inject]
    public required IJSRuntime JavaScript { get; set; }

    [Inject]
    public required IDialogService DialogService { get; set; }

    [Inject]
    public required ISnackbar Snackbar { get; set; }

    // The Code Lives Only While This Page Is Open
    private readonly CancellationTokenSource _stop = new();
    private IDialogReference? _question;
    private bool _asking;
    private Timer? _clock;

    private string SharingFor =>
        Formatter.FormatDuration(DateTimeOffset.Now - (Sharing.LiveSince ?? DateTimeOffset.Now));

    protected override void OnInitialized()
    {
        Sharing.Changed += OnChanged;
    }

    protected override void OnAfterRender(bool firstRender)
    {
        if (firstRender)
        {
            _ = Sharing.RunAsync(JavaScript, _stop.Token);
        }
    }

    private void OnChanged()
    {
        _ = InvokeAsync(async () =>
        {
            StateHasChanged();

            // Sharing For Counts Up Each Second, Only While Sharing
            if (Sharing.State == ShareState.Live)
            {
                _clock ??= new Timer(_ => InvokeAsync(StateHasChanged), null, 1000, 1000);
            }
            else
            {
                _clock?.Dispose();
                _clock = null;
            }

            // Answered Elsewhere, Unanswered Too Long Or Its Helper Gone, It Closes
            if (Sharing.State != ShareState.Asking)
            {
                _question?.Close();
                return;
            }

            if (!_asking)
            {
                _asking = true;
                var answer = await AllowDialog.AskAsync(DialogService, shown => _question = shown);
                (_asking, _question) = (false, null);
                Sharing.Answer(answer);
            }
        });
    }

    private void CopyCode(string code)
    {
        try
        {
            Clipboard.SetDataObject(code, true);
            Snackbar.Add("Copied, paste it anywhere with Ctrl+V", Severity.Success);
        }
        catch (ExternalException)
        {
            Snackbar.Add("The clipboard is busy, try again", Severity.Warning);
        }
    }

    public void Dispose()
    {
        Sharing.Changed -= OnChanged;
        _stop.Cancel();
        _clock?.Dispose();
        _question?.Close();
        GC.SuppressFinalize(this);
    }
}
