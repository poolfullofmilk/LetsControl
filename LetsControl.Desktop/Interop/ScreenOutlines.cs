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
    private const double NameSize = 20;
    private static readonly FontFamily s_font = new("Segoe UI Variable Display, Segoe UI");

    // The Pick Stays Outlined A Moment After The List Closes
    private static readonly TimeSpan s_flashTime = TimeSpan.FromSeconds(1.5);

    // One Window Per Monitor, Made Once And Shown Again
    private static readonly Dictionary<ScreenBounds, Outline> s_outlines = [];
    private static DispatcherTimer? s_flashTimer;
    private static string? s_flashing;

    public static void Show(IEnumerable<ScreenBounds> screens, ScreenBounds chosen)
    {
        s_flashTimer?.Stop();
        s_flashing = null;
        var wanted = screens.ToList();

        // A Monitor Gone Or Moved Loses Its Old Outline
        foreach (var stale in s_outlines.Keys.Except(wanted).ToList())
        {
            Overlay.FadeOutAndClose(s_outlines[stale].Window);
            s_outlines.Remove(stale);
        }

        foreach (var screen in wanted)
        {
            if (!s_outlines.TryGetValue(screen, out var outline))
            {
                outline = Open(screen, screen.Device == chosen.Device);
                s_outlines[screen] = outline;
            }

            Paint(outline, screen.Device == chosen.Device);
            Appear(outline);
        }
    }

    public static void Flash(ScreenBounds screen)
    {
        // The Pick Turns Light Blue, The Others Fade
        s_flashing = screen.Device;
        foreach (var (shown, outline) in s_outlines)
        {
            if (shown.Device == screen.Device)
            {
                Paint(outline, true);
                Appear(outline);
            }
            else
            {
                Disappear(outline);
            }
        }

        s_flashTimer ??= new DispatcherTimer(
            s_flashTime,
            DispatcherPriority.Normal,
            (_, _) =>
            {
                s_flashing = null;
                Hide();
            },
            Dispatcher.CurrentDispatcher
        );
        s_flashTimer.Stop();
        s_flashTimer.Start();
    }

    public static void Hide()
    {
        // A Pick Being Flashed Stays For Its Moment
        foreach (var (shown, outline) in s_outlines)
        {
            if (shown.Device != s_flashing)
            {
                Disappear(outline);
            }
        }
    }

    private static void Appear(Outline outline)
    {
        if (!outline.Window.IsVisible)
        {
            outline.Window.Show();
        }

        Overlay.FadeTo(outline.Window, Overlay.Shown);
    }

    private static void Disappear(Outline outline)
    {
        // Faded Out, Then Hidden Until The List Opens Again
        Overlay.FadeTo(
            outline.Window,
            0,
            () =>
            {
                if (outline.Window.Opacity == 0)
                {
                    outline.Window.Hide();
                }
            }
        );
    }

    private static void Paint(Outline outline, bool isChosen)
    {
        // Grey Or Light Blue, Crossfaded Like Every Colour
        Overlay.ColorTo(outline.Edge, ColorOf(isChosen ? "AccentLight" : "TextFaint"));
        Overlay.ColorTo(outline.Badge, ColorOf(isChosen ? "AccentLight" : "RaisedSurface"));
        Overlay.ColorTo(outline.Ink, ColorOf(isChosen ? "ChromeSurface" : "TextPrimary"));
    }

    private static Color ColorOf(string key)
    {
        return ((SolidColorBrush)Application.Current.Resources[key]).Color;
    }

    private static Outline Open(ScreenBounds screen, bool isChosen)
    {
        var resources = Application.Current.Resources;
        var edge = new SolidColorBrush(ColorOf(isChosen ? "AccentLight" : "TextFaint"));
        var badgeFill = new SolidColorBrush(ColorOf(isChosen ? "AccentLight" : "RaisedSurface"));
        var ink = new SolidColorBrush(ColorOf(isChosen ? "ChromeSurface" : "TextPrimary"));
        var name = new TextBlock
        {
            Text = screen.Name,
            Foreground = ink,
            FontFamily = s_font,
            FontSize = NameSize,
            FontWeight = FontWeights.SemiBold,
        };

        // The Bar's Pill, Padding And Gap From The Top
        var badge = new Border
        {
            Child = name,
            Style = (Style)resources["OverlayPill"],
            Background = badgeFill,
            Padding = new Thickness(12),
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        };

        var window = Overlay.Create(
            new Grid
            {
                Children =
                {
                    new Border
                    {
                        BorderBrush = edge,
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
            Overlay.Place(window, screen.Left, screen.Top, screen.Width, screen.Height);
        }

        window.SourceInitialized += (_, _) => Overlay.Prepare(window, Overlay.ClickThrough, Place);
        window.DpiChanged += (_, _) => Place();
        return new Outline(window, edge, badgeFill, ink);
    }

    private sealed record Outline(
        Window Window,
        SolidColorBrush Edge,
        SolidColorBrush Badge,
        SolidColorBrush Ink
    );
}
