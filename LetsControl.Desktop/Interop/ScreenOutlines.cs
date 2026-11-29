using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LetsControl.Data.ViewModels;

namespace LetsControl.Desktop.Interop;

public static class ScreenOutlines
{
    // LetsClip's Outlines: An Edge Round Each Monitor, Its Name
    private const double EdgeThickness = 8;
    private const double NameSize = 22;
    private static readonly FontFamily s_font = new("Segoe UI Variable Display, Segoe UI");

    // The Pick Stays Outlined A Moment After The List Closes
    private static readonly TimeSpan s_flashTime = TimeSpan.FromSeconds(1.5);

    private static readonly List<Window> s_shown = [];
    private static Window? s_flash;
    private static DispatcherTimer? s_flashTimer;

    public static void Show(IEnumerable<ScreenBounds> screens, ScreenBounds chosen)
    {
        Hide();
        CloseFlash();
        foreach (var screen in screens)
        {
            s_shown.Add(Open(screen, screen.Device == chosen.Device));
        }
    }

    public static void Flash(ScreenBounds screen)
    {
        Hide();
        CloseFlash();
        s_flash = Open(screen, true);
        s_flashTimer ??= new DispatcherTimer(
            s_flashTime,
            DispatcherPriority.Normal,
            (_, _) => CloseFlash(),
            Dispatcher.CurrentDispatcher
        );
        s_flashTimer.Start();
    }

    public static void Hide()
    {
        foreach (var window in s_shown)
        {
            window.Close();
        }

        s_shown.Clear();
    }

    public static void CloseFlash()
    {
        s_flashTimer?.Stop();
        s_flash?.Close();
        s_flash = null;
    }

    private static Window Open(ScreenBounds screen, bool isChosen)
    {
        var resources = Application.Current.Resources;
        var name = new TextBlock
        {
            Text = screen.Name,
            Foreground = (Brush)resources[isChosen ? "ChromeSurface" : "TextPrimary"],
            FontFamily = s_font,
            FontSize = NameSize,
            FontWeight = FontWeights.SemiBold,
        };
        // The Bar's Pill, Light Blue For The Chosen One
        var badge = new Border
        {
            Child = name,
            Style = (Style)resources["OverlayPill"],
            Background = (Brush)resources[isChosen ? "AccentLight" : "RaisedSurface"],
            Padding = new Thickness(20, 10, 20, 10),
            Margin = new Thickness(0, 40, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        };

        var outline = Overlay.Create(
            new Grid
            {
                Children =
                {
                    new Border
                    {
                        BorderBrush = (Brush)resources[isChosen ? "AccentLight" : "TextFaint"],
                        BorderThickness = new Thickness(EdgeThickness),
                    },
                    badge,
                },
            },
            SizeToContent.Manual,
            "LetsControl Screen"
        );

        // Placed Again When Windows Changes Its Scale
        void Place()
        {
            Overlay.Place(outline, screen.Left, screen.Top, screen.Width, screen.Height);
        }

        outline.SourceInitialized += (_, _) =>
            Overlay.Prepare(outline, Overlay.ClickThrough, Place);
        outline.DpiChanged += (_, _) => Place();
        outline.Show();
        Overlay.FadeTo(outline, 1);
        return outline;
    }
}
