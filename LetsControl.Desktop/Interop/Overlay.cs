using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;

namespace LetsControl.Desktop.Interop;

public static partial class Overlay
{
    public const int ClickThrough = 0x20;
    private const int ExtendedStyle = -20;
    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x8000000;
    private const uint ExcludeFromCapture = 0x11;
    private const uint NoSize = 0x1;
    private const uint NoMove = 0x2;
    private const uint NoActivation = 0x10;

    // The Bar And Card, See Through A Little
    public const double Shown = 0.8;

    // Pill Edge To Screen Edge, In Pixels At 100%
    private const double EdgeGap = 12;
    private static readonly nint s_topmost = -1;

    // The Page's 150 Ms Ease Out, For Everything
    private static readonly Duration s_fade = TimeSpan.FromMilliseconds(150);
    private static readonly CubicEase s_easing = new() { EasingMode = EasingMode.EaseOut };

    // A Slide Under Way, Replaced When Another Starts
    private static readonly Dictionary<Window, EventHandler> s_slides = [];

    // Tests May Photograph Overlays, Release Builds Never
    private static readonly uint s_affinity = AppInfo.TestSwitch("LETSCONTROL_SHOW_BAR") is null
        ? ExcludeFromCapture
        : 0;

    public static Window Create(UIElement content, SizeToContent sizing, string title)
    {
        return new Window
        {
            Title = title,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = sizing,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            Opacity = 0,
            Content = content,
        };
    }

    public static void Prepare(Window window, int style, Action place)
    {
        // Never Focused, Never In Alt Tab, Never In A Capture
        var handle = Handle(window);
        _ = SetWindowLongPtrW(
            handle,
            ExtendedStyle,
            GetWindowLongPtrW(handle, ExtendedStyle) | style | ToolWindow | NoActivate
        );
        _ = SetWindowDisplayAffinity(handle, s_affinity);
        place();
    }

    public static void KeepOutOfCaptures(Window window)
    {
        _ = SetWindowDisplayAffinity(Handle(window), ExcludeFromCapture);
    }

    public static void SetClickThrough(Window window, bool clickThrough)
    {
        var handle = Handle(window);
        if (handle != 0)
        {
            var style = GetWindowLongPtrW(handle, ExtendedStyle);
            _ = SetWindowLongPtrW(
                handle,
                ExtendedStyle,
                clickThrough ? style | ClickThrough : style & ~(nint)ClickThrough
            );
        }
    }

    public static void Place(Window window, int left, int top, int width, int height)
    {
        // Topmost In Screen Pixels, No Size Keeps Its Own
        _ = SetWindowPos(
            Handle(window),
            s_topmost,
            left,
            top,
            width,
            height,
            (width == 0 ? NoSize : 0) | NoActivation
        );
    }

    public static void PlaceAtTop(
        Window window,
        ScreenBounds screen,
        double margin,
        bool inCorner,
        bool slide = false
    )
    {
        // Top Middle Or Top Left, In The Screen's Own Pixels
        var handle = Handle(window);
        if (handle == 0)
        {
            return;
        }

        var scale = GetDpiForWindow(handle) / 96.0;
        var width = (int)Math.Round(window.ActualWidth * scale);
        var left = inCorner
            ? screen.Left - (int)Math.Round((margin - EdgeGap) * scale)
            : screen.Left + ((screen.Width - width) / 2);
        if (slide)
        {
            SlideTo(window, left, screen.Top);
            return;
        }

        StopSlide(window);
        Place(window, left, screen.Top, 0, 0);
    }

    private static void SlideTo(Window window, int left, int top)
    {
        // Glides Along The Top, Or Jumps Without Animations
        StopSlide(window);
        var from = (int)WindowRect(window).Left;
        if (!Animates || from == left)
        {
            Place(window, left, top, 0, 0);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        void Step(object? sender, EventArgs eventArgs)
        {
            var progress = Math.Min(1, Stopwatch.GetElapsedTime(started) / s_fade.TimeSpan);
            var eased = s_easing.Ease(progress);
            Place(window, (int)Math.Round(from + (left - from) * eased), top, 0, 0);
            if (progress >= 1)
            {
                StopSlide(window);
            }
        }

        s_slides[window] = Step;
        CompositionTarget.Rendering += Step;
    }

    private static void StopSlide(Window window)
    {
        if (s_slides.Remove(window, out var step))
        {
            CompositionTarget.Rendering -= step;
        }
    }

    public static void Raise(Window window)
    {
        _ = SetWindowPos(Handle(window), s_topmost, 0, 0, 0, 0, NoMove | NoSize | NoActivation);
    }

    // When Windows Shows No Animations, Neither Does LetsControl
    public static bool Animates => SystemParameters.ClientAreaAnimation;

    // The Bar's Buttons Fade Their Colour In This
    public static Duration Fade => Animates ? s_fade : new Duration(TimeSpan.Zero);

    public static void FadeTo(Window window, double opacity, Action? done = null)
    {
        // The App's 150 Ms Crossfade, Here In WPF
        if (!Animates)
        {
            window.BeginAnimation(UIElement.OpacityProperty, null);
            window.Opacity = opacity;
            done?.Invoke();
            return;
        }

        var fade = new DoubleAnimation(opacity, s_fade) { EasingFunction = s_easing };
        if (done is not null)
        {
            fade.Completed += (_, _) => done();
        }

        window.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public static void FadeOutAndClose(Window window)
    {
        // Fades Out Like Everything Else, Then Goes
        window.IsHitTestVisible = false;
        StopSlide(window);
        FadeTo(window, 0, window.Close);
    }

    public static void ColorTo(SolidColorBrush brush, Color color)
    {
        // A Colour Change Crossfades In The Same Time
        if (!Animates)
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = color;
            return;
        }

        brush.BeginAnimation(
            SolidColorBrush.ColorProperty,
            new ColorAnimation(color, s_fade) { EasingFunction = s_easing }
        );
    }

    public static Rect WindowRect(Window window)
    {
        return GetWindowRect(Handle(window), out var rect)
            ? new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top)
            : Rect.Empty;
    }

    public static Geometry IconOf(string svg)
    {
        // Every Drawn Path, The Empty Frame Left Out
        var geometry = Geometry.Parse(
            string.Join(" ", DrawnPath().Matches(svg).Select(match => match.Groups["path"].Value))
        );
        geometry.Freeze();
        return geometry;
    }

    private static nint Handle(Window window)
    {
        return new WindowInteropHelper(window).Handle;
    }

    [GeneratedRegex("<path d=\"(?<path>[^\"]+)\"(?! fill=\"none\")")]
    private static partial Regex DrawnPath();

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowLongPtrW(nint window, int index);

    [LibraryImport("user32.dll")]
    private static partial nint SetWindowLongPtrW(nint window, int index, nint value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(nint window, uint affinity);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(
        nint window,
        nint after,
        int x,
        int y,
        int width,
        int height,
        uint flags
    );

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Rectangle rectangle);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint window);
}
