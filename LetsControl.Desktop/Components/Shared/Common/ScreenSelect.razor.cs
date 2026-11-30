using LetsControl.Data.ViewModels;
using LetsControl.Desktop.Interop;
using LetsControl.Services.Input;
using LetsControl.Services.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.Win32;

namespace LetsControl.Desktop.Components.Shared.Common;

public partial class ScreenSelect : IDisposable
{
    [Inject]
    public required Sharing Sharing { get; set; }

    // Read Again Whenever The List Opens, Monitors Come And Go
    private IReadOnlyList<ScreenBounds> _screens = [];
    private ScreenBounds _chosen;
    private bool _open;

    protected override void OnInitialized()
    {
        Read();
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
    }

    private void OnDisplaysChanged(object? sender, EventArgs eventArgs)
    {
        // A Monitor Plugged Or Unplugged While Open, The Outlines Follow
        _ = InvokeAsync(() =>
        {
            Read();
            if (_open)
            {
                ScreenOutlines.Show(_screens, _chosen);
            }

            StateHasChanged();
        });
    }

    private void Read()
    {
        _screens = ScreenMap.All();
        _chosen =
            Sharing.IsBusy && Sharing.Screen.Width > 0
                ? ScreenMap.Pick(_screens, Sharing.Screen.Device)
                : Sharing.Chosen;
    }

    private static string Label(ScreenBounds screen)
    {
        return screen.Name;
    }

    private static string Size(ScreenBounds screen)
    {
        return $"{screen.Width} × {screen.Height}";
    }

    private static string? Detail(ScreenBounds screen)
    {
        return screen.Width > 0 ? $"{Size(screen)} · {screen.RefreshRate} Hz" : null;
    }

    private void Outline(bool isOpen)
    {
        // While The List Is Open, Every Monitor Shows Its Name
        _open = isOpen;
        if (isOpen)
        {
            Read();
            ScreenOutlines.Show(_screens, _chosen);
        }
        else
        {
            ScreenOutlines.Hide();
        }
    }

    private void Choose(ScreenBounds screen)
    {
        ScreenOutlines.Flash(screen);
        _chosen = screen;
        Sharing.Choose(screen);
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        ScreenOutlines.Hide();
        GC.SuppressFinalize(this);
    }
}
