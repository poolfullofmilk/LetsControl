using LetsControl.Desktop.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace LetsControl.Desktop.Components.Pages;

public partial class TakeControl : IDisposable
{
    [Inject]
    public required Controlling Controlling { get; set; }

    [Inject]
    public required IJSRuntime JavaScript { get; set; }

    private string? _code;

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

    private Task ConnectAsync()
    {
        return Controlling.ConnectAsync(JavaScript, _code ?? "");
    }

    public void Dispose()
    {
        Controlling.Changed -= OnChanged;
        GC.SuppressFinalize(this);
    }
}
