using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;
using LetsControl.Services.Input;
using LetsControl.Services.Session;
using Icons = MudBlazor.Icons;

namespace LetsControl.Desktop;

public sealed unsafe partial class SessionBar : Window
{
    private const int ExtendedStyle = -20;
    private const int ClickThrough = 0x20;
    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x8000000;
    private const uint ExcludeFromCapture = 0x11;
    private const uint NoSize = 0x1;
    private const uint NoMove = 0x2;
    private const uint NoActivation = 0x10;
    private const int RawInputMessage = 0xFF;
    private const uint InputSink = 0x100;
    private const uint RemoveDevice = 0x1;
    private const uint InputData = 0x10000003;

    // The Helper's Dot, Room Round It For Its Glow
    private const double PointerSide = 32;
    private static readonly nint s_topmost = -1;

    // The Helper's Own Chip Icons, Straight From MudBlazor
    private static readonly Geometry s_viewIcon = IconOf(Icons.Material.Rounded.Visibility);
    private static readonly Geometry s_controlIcon = IconOf(Icons.Material.Rounded.Mouse);
    private static readonly Duration s_fade = TimeSpan.FromMilliseconds(150);

    // Tests May Photograph The Bar, Release Builds Never
    private static readonly uint s_affinity = AppInfo.TestSwitch("LETSCONTROL_SHOW_BAR") is null
        ? ExcludeFromCapture
        : 0;

    private readonly Sharing _sharing;
    private readonly Window _frame;
    private readonly Window _pointer;

    // Each Second The Time Counts And Every Window Rises Again
    private readonly DispatcherTimer _everySecond = new() { Interval = TimeSpan.FromSeconds(1) };

    // Their Dot Fades Once It Rests This Long
    private readonly DispatcherTimer _pointerRest = new() { Interval = TimeSpan.FromSeconds(3) };

    // Solid Again Right After Their Click Went Through
    private readonly DispatcherTimer _solidAgain = new()
    {
        Interval = TimeSpan.FromMilliseconds(100),
    };
    private ScreenBounds _screen;
    private bool _faded;
    private bool _pointerShown;

    public SessionBar(Sharing sharing)
    {
        InitializeComponent();
        (_sharing, _screen) = (sharing, sharing.Screen);

        // A Red Frame Round The Screen, Clicks Pass Through
        _frame = Overlay(
            new Border
            {
                BorderBrush = (Brush)FindResource("LiveRed"),
                BorderThickness = new Thickness(3),
            },
            SizeToContent.Manual,
            "LetsControl Frame"
        );
        _frame.SourceInitialized += (_, _) => Prepare(_frame, ClickThrough, PlaceFrame);

        // WPF Resizes It On Another Scale, So It Fits Again
        _frame.DpiChanged += (_, _) => PlaceFrame();

        // Where They Point While Only Watching, Light Blue Like Them
        _pointer = Overlay(
            new Grid
            {
                Width = PointerSide,
                Height = PointerSide,
                Children =
                {
                    new Ellipse
                    {
                        Width = 18,
                        Height = 18,
                        Fill = (Brush)FindResource("AccentLight"),
                        Stroke = Brushes.White,
                        StrokeThickness = 2,
                        Effect = new DropShadowEffect
                        {
                            BlurRadius = 10,
                            ShadowDepth = 0,
                            Opacity = 0.6,
                            Color = Colors.Black,
                        },
                    },
                },
            },
            SizeToContent.WidthAndHeight,
            "LetsControl Pointer"
        );
        _pointer.SourceInitialized += (_, _) =>
            Prepare(_pointer, ClickThrough, () => Place(_pointer, _screen.Left, _screen.Top, 0, 0));
        SourceInitialized += (_, _) =>
            Prepare(
                this,
                0,
                () =>
                {
                    Place(this, _screen.Left, _screen.Top, 0, 0);
                    ListenForYourInput();
                }
            );

        // Measured Once Shown On Its Screen, Then On Every Change
        ContentRendered += (_, _) => Centre();
        SizeChanged += (_, _) => Centre();
        DpiChanged += (_, _) => Centre();
        PreviewMouseDown += IgnoreTheirs;
        PreviewMouseUp += IgnoreTheirs;
        _everySecond.Tick += (_, _) =>
        {
            ShowTime();
            Raise(_frame);
            Raise(_pointer);
            Raise(this);
        };
        _pointerRest.Tick += (_, _) => HidePointer();
        _solidAgain.Tick += (_, _) =>
        {
            _solidAgain.Stop();
            SetClickThrough(false);
        };
    }

    public void Update()
    {
        // Their Mode Like The Helper's Chip, Then Any Passing Word
        ModeIcon.Data = _sharing.ControlAllowed ? s_controlIcon : s_viewIcon;
        Mode.Text = _sharing.ControlAllowed ? "In Control" : "View Only";
        Message.Text =
            _sharing.AskingToKeep ? "Sharing stops in a minute"
            : _sharing.Paused ? "Sharing is paused"
            : _sharing.AskedForControl ? "They are asking for control"
            : "";
        Message.Visibility = Message.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PauseButton.Content = _sharing.Paused ? "Resume" : "Pause";
        ActionButton.Content =
            _sharing.AskingToKeep ? "Keep Sharing"
            : _sharing.ControlAllowed ? "Take Back Control"
            : "Allow Control";
        if (_sharing.Screen != _screen)
        {
            // Another Screen Or Another Size, The Frame And Bar Follow
            _screen = _sharing.Screen;
            PlaceFrame();
            Centre();
        }

        ShowTime();
        if (!IsVisible)
        {
            _frame.Show();
            _pointer.Show();
            Show();
            FadeTo(_frame, 1);
            FadeTo(this, 1);
            _everySecond.Start();
        }
    }

    public void HelperAt(int x, int y, bool clicking)
    {
        // Faded Under Their Pointer, Their Click Alone Passes Through
        var over = WindowRect(this).Contains(x, y);
        if (over != _faded)
        {
            _faded = over;
            FadeTo(this, over ? 0.5 : 1);
        }

        if (over && clicking)
        {
            SetClickThrough(true);
            _solidAgain.Stop();
            _solidAgain.Start();
        }
    }

    public void ShowPointer(int x, int y)
    {
        // Centred On Their Pixel, However Big Windows Made The Window
        var window = WindowRect(_pointer);
        _ = SetWindowPos(
            new WindowInteropHelper(_pointer).Handle,
            s_topmost,
            x - (int)(window.Width / 2),
            y - (int)(window.Height / 2),
            0,
            0,
            NoSize | NoActivation
        );
        if (!_pointerShown)
        {
            _pointerShown = true;
            FadeTo(_pointer, 1);
        }

        _pointerRest.Stop();
        _pointerRest.Start();
    }

    public void HidePointer()
    {
        _pointerRest.Stop();
        if (_pointerShown)
        {
            _pointerShown = false;
            FadeTo(_pointer, 0);
        }
    }

    public static void KeepOutOfCaptures(Window window)
    {
        _ = SetWindowDisplayAffinity(new WindowInteropHelper(window).Handle, ExcludeFromCapture);
    }

    public static void HideBrowserNotice(uint browserProcess)
    {
        // Chromium's Own Notice Names 0.0.0.1, Hidden Like Its Button
        var context = (browserProcess, new List<nint>());
        var handle = GCHandle.Alloc(context);
        try
        {
            _ = EnumWindows(&Collect, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        foreach (var window in context.Item2)
        {
            _ = ShowWindow(window, 0);
        }
    }

    public new void Close()
    {
        _everySecond.Stop();
        _pointerRest.Stop();
        _solidAgain.Stop();
        RawDevice[] mouse = [new(1, 2, RemoveDevice, 0)];
        _ = RegisterRawInputDevices(mouse, 1, (uint)sizeof(RawDevice));
        _frame.Close();
        _pointer.Close();
        base.Close();
    }

    [UnmanagedCallersOnly]
    private static int Collect(nint window, nint state)
    {
        var (browserProcess, found) = ((uint, List<nint>))GCHandle.FromIntPtr(state).Target!;
        var title = stackalloc char[128];
        var length = GetWindowTextW(window, title, 128);
        if (
            GetWindowThreadProcessId(window, out var process) != 0
            && process == browserProcess
            && new string(title, 0, length).EndsWith(
                " is sharing your screen.",
                StringComparison.Ordinal
            )
        )
        {
            found.Add(window);
        }

        return 1;
    }

    private void ShowTime()
    {
        Time.Text = Formatter.FormatDuration(
            _sharing.LiveSince == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(_sharing.LiveSince)
        );
    }

    private void OnPause(object sender, RoutedEventArgs eventArgs)
    {
        _ = _sharing.SetPausedAsync(!_sharing.Paused);
    }

    private void OnAction(object sender, RoutedEventArgs eventArgs)
    {
        if (_sharing.AskingToKeep)
        {
            _sharing.KeepSharing();
            return;
        }

        _ = _sharing.SetControlAsync(!_sharing.ControlAllowed);
    }

    private void OnStop(object sender, RoutedEventArgs eventArgs)
    {
        _ = _sharing.StopAsync();
    }

    private void IgnoreTheirs(object sender, MouseButtonEventArgs eventArgs)
    {
        // A Click Of Theirs Never Presses A Button Here
        if ((uint)GetMessageExtraInfo() == InputInjector.Marker)
        {
            eventArgs.Handled = true;
        }
    }

    private void ListenForYourInput()
    {
        // Every Mouse Move And Click, Whichever App Is In Front
        var handle = new WindowInteropHelper(this).Handle;
        RawDevice[] mouse = [new(1, 2, InputSink, handle)];
        _ = RegisterRawInputDevices(mouse, 1, (uint)sizeof(RawDevice));
        HwndSource.FromHwnd(handle).AddHook(OnMessage);
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        // Yours Comes First, Theirs Waits A Moment
        if (message == RawInputMessage && IsYours(lParam))
        {
            _sharing.OnSharerInput();
        }

        return 0;
    }

    private static bool IsYours(nint input)
    {
        // Theirs Carry The Marker, Every Other Move Is The Sharer's
        var buffer = stackalloc byte[64];
        var size = 64u;
        var header = (uint)sizeof(RawHeader);
        return GetRawInputData(input, InputData, buffer, ref size, header) != uint.MaxValue
            && *(uint*)(buffer + header + 20) != InputInjector.Marker;
    }

    private void SetClickThrough(bool clickThrough)
    {
        // Solid For Every Touch And Click Of Yours
        var handle = new WindowInteropHelper(this).Handle;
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

    private static Rect WindowRect(Window window)
    {
        return GetWindowRect(new WindowInteropHelper(window).Handle, out var rect)
            ? new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top)
            : Rect.Empty;
    }

    private void PlaceFrame()
    {
        Place(_frame, _screen.Left, _screen.Top, _screen.Width, _screen.Height);
    }

    private void Centre()
    {
        // Top Middle Of The Shared Screen, In Its Own Pixels
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0)
        {
            return;
        }

        var width = (int)Math.Round(ActualWidth * GetDpiForWindow(handle) / 96.0);
        _ = SetWindowPos(
            handle,
            s_topmost,
            _screen.Left + ((_screen.Width - width) / 2),
            _screen.Top,
            0,
            0,
            NoSize | NoActivation
        );
    }

    private static Geometry IconOf(string svg)
    {
        // Every Drawn Path, The Empty Frame Left Out
        var geometry = Geometry.Parse(
            string.Join(" ", DrawnPath().Matches(svg).Select(match => match.Groups["path"].Value))
        );
        geometry.Freeze();
        return geometry;
    }

    [GeneratedRegex("<path d=\"(?<path>[^\"]+)\"(?! fill=\"none\")")]
    private static partial Regex DrawnPath();

    private static Window Overlay(UIElement content, SizeToContent sizing, string title)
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

    private static void FadeTo(Window window, double opacity)
    {
        // The App's 150 Ms Crossfade, Here In WPF
        window.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, s_fade));
    }

    private static void Prepare(Window window, int style, Action place)
    {
        // Never Focused, Never In Alt Tab, Never In A Capture
        var handle = new WindowInteropHelper(window).Handle;
        _ = SetWindowLongPtrW(
            handle,
            ExtendedStyle,
            GetWindowLongPtrW(handle, ExtendedStyle) | style | ToolWindow | NoActivate
        );
        _ = SetWindowDisplayAffinity(handle, s_affinity);
        place();
    }

    private static void Raise(Window window)
    {
        _ = SetWindowPos(
            new WindowInteropHelper(window).Handle,
            s_topmost,
            0,
            0,
            0,
            0,
            NoMove | NoSize | NoActivation
        );
    }

    private static void Place(Window window, int left, int top, int width, int height)
    {
        // Topmost In Screen Pixels, No Size Keeps Its Own
        _ = SetWindowPos(
            new WindowInteropHelper(window).Handle,
            s_topmost,
            left,
            top,
            width,
            height,
            (width == 0 ? NoSize : 0) | NoActivation
        );
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct RawDevice(ushort Page, ushort Usage, uint Flags, nint Target);

    [StructLayout(LayoutKind.Sequential)]
    private struct RawHeader
    {
        public uint Type;
        public uint Size;
        public nint Device;
        public nint WParam;
    }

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

    [LibraryImport("user32.dll")]
    private static partial nint GetMessageExtraInfo();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(
        [In] RawDevice[] devices,
        uint count,
        uint size
    );

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(
        nint input,
        uint command,
        byte* data,
        ref uint size,
        uint headerSize
    );

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(
        delegate* unmanaged<nint, nint, int> callback,
        nint state
    );

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextW(nint window, char* text, int length);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);
}
