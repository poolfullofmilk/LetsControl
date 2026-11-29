using LetsControl.Data.ViewModels;
using LetsControl.Desktop.Interop;
using LetsControl.Services.Input;
using LetsControl.Services.Session;
using Microsoft.AspNetCore.Components;

namespace LetsControl.Desktop.Components.Shared.Common;

public partial class ScreenSelect : IDisposable
{
    [Inject]
    public required Sharing Sharing { get; set; }

    // Read Again Whenever The List Opens, Monitors Come And Go
    private IReadOnlyList<ScreenBounds> _screens = [];
    private ScreenBounds _chosen;

    protected override void OnInitialized()
    {
        Read();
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
        ScreenOutlines.Hide();
        GC.SuppressFinalize(this);
    }
}
