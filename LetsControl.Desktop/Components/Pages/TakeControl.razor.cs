using LetsControl.Data.Enums;
using LetsControl.Data.Helpers;
using LetsControl.Desktop.Components.Shared.Dialogs;
using LetsControl.Services.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;

namespace LetsControl.Desktop.Components.Pages;

public partial class TakeControl : IDisposable
{
    [Inject]
    public required Controlling Controlling { get; set; }

    [Inject]
    public required IJSRuntime JavaScript { get; set; }

    [Inject]
    public required IDialogService DialogService { get; set; }

    private string? _code;
    private MudMenu? _keysMenu;

    protected override void OnInitialized()
    {
        Controlling.Changed += OnChanged;
    }

    private void OnChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    private async Task OnKeyDownAsync(KeyboardEventArgs key)
    {
        if (key.Key == "Enter" && SessionCode.RoomOf(_code) is not null)
        {
            await ConnectAsync();
        }
    }

    private async Task ConnectAsync()
    {
        // A Code Works Once, So A Used One Is Cleared
        if (await Controlling.ConnectAsync(JavaScript, _code ?? ""))
        {
            _code = null;
        }
    }

    private Task OpenKeysAsync()
    {
        // A MudBlazor Button Keeps Its Press From The Activator
        return _keysMenu?.ToggleMenuAsync(EventArgs.Empty) ?? Task.CompletedTask;
    }

    private async Task TypeTextAsync()
    {
        if (await TypeTextDialog.AskAsync(DialogService) is { Length: > 0 } text)
        {
            await Controlling.TypeAsync(text);
        }
    }

    public void Dispose()
    {
        Controlling.Changed -= OnChanged;

        // The Page Gone, Its Session Goes With It
        if (Controlling.State != ControlState.Off)
        {
            _ = Controlling.StopAsync();
        }

        GC.SuppressFinalize(this);
    }
}
