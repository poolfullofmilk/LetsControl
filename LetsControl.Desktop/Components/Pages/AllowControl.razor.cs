using System.Runtime.InteropServices;
using System.Windows;
using LetsControl.Data.Enums;
using LetsControl.Desktop.Components.Shared.Dialogs;
using LetsControl.Services.Session;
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

            // Answered, Timed Out Or Its Helper Gone, It Closes
            if (!Sharing.IsAsking)
            {
                _question?.Close();
                return;
            }

            if (_asking)
            {
                return;
            }

            _asking = true;
            var question = Sharing.Question;
            var answer = await AllowDialog.AskAsync(DialogService, shown =>
            {
                // Its Helper Gone Before It Showed, It Closes At Once
                _question = shown;
                if (!Sharing.IsAsking || Sharing.Question != question)
                {
                    shown.Close();
                }
            });
            (_asking, _question) = (false, null);

            // An Answer Only Reaches The Question It Was Asked For
            if (Sharing.Question == question)
            {
                Sharing.Answer(answer);
            }
            else if (Sharing.IsAsking)
            {
                OnChanged();
            }
        });
    }

    private string ControlTitle(Helper helper)
    {
        // One Helper Reads As Before, Several By Number
        return Sharing.Helpers.Count == 1 ? "Allow Control" : $"Let Helper {helper.Number} Control";
    }

    private bool CanRemove => Sharing.Helpers.Count > 1;

    private bool ShowsInvite => Sharing.Helpers.Count < Sharing.MostHelpers;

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

    private async Task LeaveAsync()
    {
        // Goodbye Over The Relay First, Stopping Closes Its Link
        await Sharing.LeaveAsync();
        await _stop.CancelAsync();
    }

    public void Dispose()
    {
        Sharing.Changed -= OnChanged;
        _ = LeaveAsync();
        _question?.Close();
        GC.SuppressFinalize(this);
    }
}
