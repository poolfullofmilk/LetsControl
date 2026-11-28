using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;
using LetsControl.Desktop.Interop;
using LetsControl.Services.Input;
using LetsControl.Services.Session;
using LetsControl.Services.Storage;
using Icons = MudBlazor.Icons;

namespace LetsControl.Desktop;

public sealed unsafe partial class SessionBar : Window
{
    private const int RawInputMessage = 0xFF;
    private const uint InputSink = 0x100;
    private const uint RemoveDevice = 0x1;
    private const uint InputData = 0x10000003;
    private const uint ForegroundEvent = 0x3;

    // The Bar On Screen, For The Foreground Hook To Raise
    private static SessionBar? s_shown;

    // Room For The Shadow, As In The Markup
    private const double PillMargin = 40;

    // The Helper's Dot, Room Round It For Its Glow
    private const double PointerSide = 32;

    // The Helper's Own Chip Icons, Straight From MudBlazor
    private static readonly Geometry s_viewIcon = Overlay.IconOf(Icons.Material.Rounded.Visibility);
    private static readonly Geometry s_controlIcon = Overlay.IconOf(Icons.Material.Rounded.Mouse);
    private static readonly Geometry s_timeIcon = Overlay.IconOf(Icons.Material.Rounded.Schedule);
    private static readonly Geometry s_toCornerIcon = Overlay.IconOf(
        Icons.Material.Rounded.NorthWest
    );
    private static readonly Geometry s_toMiddleIcon = Overlay.IconOf(Icons.Material.Rounded.East);

    // Every Word The Bar Shows
    private static readonly string[] s_modes = ["View Only", "In Control"];
    private static readonly string[] s_pauses = ["Pause", "Resume"];
    private static readonly string[] s_actions =
    [
        "Allow Control",
        "Take Back Control",
        "Keep Sharing",
    ];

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
    private readonly nint _foregroundHook;
    private ScreenBounds _screen;
    private bool _inCorner = UserSettings.Load().BarInCorner;
    private bool _faded;
    private bool _pointerShown;

    public SessionBar(Sharing sharing)
    {
        InitializeComponent();
        (_sharing, _screen) = (sharing, sharing.Screen);
        TimeIcon.Data = s_timeIcon;
        ShowCorner();

        // Mode And Buttons Keep Their Widest's Room, Measured Once Styled
        Loaded += (_, _) =>
        {
            Reserve(Mode, text => Mode.Text = text, s_modes);
            Reserve(PauseButton, text => PauseButton.Content = text, s_pauses);
            Reserve(ActionButton, text => ActionButton.Content = text, s_actions);
            Update();
        };

        // A Red Frame Round The Screen, Clicks Pass Through
        _frame = Overlay.Create(
            new Border
            {
                BorderBrush = (Brush)FindResource("LiveRed"),
                BorderThickness = new Thickness(3),
            },
            SizeToContent.Manual,
            "LetsControl Frame"
        );
        _frame.SourceInitialized += (_, _) =>
            Overlay.Prepare(_frame, Overlay.ClickThrough, PlaceFrame);

        // WPF Resizes It On Another Scale, So It Fits Again
        _frame.DpiChanged += (_, _) => PlaceFrame();

        // Where They Point While Only Watching, Light Blue Like Them
        _pointer = Overlay.Create(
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
            Overlay.Prepare(
                _pointer,
                Overlay.ClickThrough,
                () => Overlay.Place(_pointer, _screen.Left, _screen.Top, 0, 0)
            );
        SourceInitialized += (_, _) =>
            Overlay.Prepare(
                this,
                0,
                () =>
                {
                    Overlay.Place(this, _screen.Left, _screen.Top, 0, 0);
                    ListenForYourInput();
                }
            );

        // Measured Once Shown On Its Screen, Then On Every Change
        ContentRendered += (_, _) => PlaceBar();
        SizeChanged += (_, _) => PlaceBar();
        DpiChanged += (_, _) => PlaceBar();
        PreviewMouseDown += IgnoreTheirs;
        PreviewMouseUp += IgnoreTheirs;
        _everySecond.Tick += (_, _) =>
        {
            ShowTime();
            RaiseAll();
        };

        // Another Window In Front, Bar And Frame Rise At Once
        s_shown = this;
        _foregroundHook = SetWinEventHook(
            ForegroundEvent,
            ForegroundEvent,
            0,
            &OnForeground,
            0,
            0,
            0
        );
        _pointerRest.Tick += (_, _) => HidePointer();
        _solidAgain.Tick += (_, _) =>
        {
            _solidAgain.Stop();
            Overlay.SetClickThrough(this, false);
        };
    }

    public void Update()
    {
        // Their Mode Like The Helper's Chip, Dot Amber While Reconnecting
        ModeIcon.Data = _sharing.ControlAllowed ? s_controlIcon : s_viewIcon;
        Mode.Text = s_modes[_sharing.ControlAllowed ? 1 : 0];
        Dot.Fill = Paint(_sharing.Reconnecting ? "Warning" : "LiveRed");

        // A Request Or The Half Hour Check Lights The Button
        var waiting =
            _sharing.AskingToKeep ? "Sharing stops in a minute"
            : _sharing.AskedForControl ? "They are asking for control"
            : "";
        ActionButton.Style = (Style)FindResource(waiting.Length > 0 ? "LitButton" : "BarButton");
        AutomationProperties.SetItemStatus(ActionButton, waiting);
        PauseButton.Content = s_pauses[_sharing.Paused ? 1 : 0];
        ActionButton.Content = s_actions[
            _sharing.AskingToKeep ? 2
            : _sharing.ControlAllowed ? 1
            : 0
        ];
        if (_sharing.Screen != _screen)
        {
            // Another Screen Or Another Size, The Frame And Bar Follow
            _screen = _sharing.Screen;
            PlaceFrame();
            PlaceBar();
        }

        ShowTime();
        if (!IsVisible)
        {
            _frame.Show();
            _pointer.Show();
            Show();
            Overlay.FadeTo(_frame, 1);
            Overlay.FadeTo(this, Overlay.Shown);
            _everySecond.Start();
        }
    }

    public void HelperAt(int x, int y, bool clicking)
    {
        // Faded Under Their Pointer, Their Click Alone Passes Through
        var over = Overlay.WindowRect(this).Contains(x, y);
        if (over != _faded)
        {
            _faded = over;
            Overlay.FadeTo(this, over ? Overlay.Shown / 2 : Overlay.Shown);
        }

        if (over && clicking)
        {
            Overlay.SetClickThrough(this, true);
            _solidAgain.Stop();
            _solidAgain.Start();
        }
    }

    public void ShowPointer(int x, int y)
    {
        // Centred On Their Pixel, However Big Windows Made The Window
        var window = Overlay.WindowRect(_pointer);
        Overlay.Place(_pointer, x - (int)(window.Width / 2), y - (int)(window.Height / 2), 0, 0);
        if (!_pointerShown)
        {
            _pointerShown = true;
            Overlay.FadeTo(_pointer, 1);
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
            Overlay.FadeTo(_pointer, 0);
        }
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
        _ = UnhookWinEvent(_foregroundHook);
        s_shown = null;
        RawDevice[] mouse = [new(1, 2, RemoveDevice, 0)];
        _ = RegisterRawInputDevices(mouse, 1, (uint)sizeof(RawDevice));
        _frame.Close();
        _pointer.Close();
        base.Close();
    }

    [UnmanagedCallersOnly]
    private static void OnForeground(
        nint hook,
        uint kind,
        nint window,
        int item,
        int child,
        uint thread,
        uint time
    )
    {
        // Out Of Context, It Arrives On The Window's Thread
        s_shown?.RaiseAll();
    }

    private void RaiseAll()
    {
        Overlay.Raise(_frame);
        Overlay.Raise(_pointer);
        Overlay.Raise(this);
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

    private static void Reserve(FrameworkElement element, Action<string> show, string[] texts)
    {
        // Measured With Each Text, Then Never Narrower Than The Widest
        var widest = 0.0;
        foreach (var text in texts)
        {
            show(text);

            // A Button's New Content Leaves Its Old Size Cached
            element.InvalidateMeasure();
            element.UpdateLayout();
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            widest = Math.Max(
                widest,
                element.DesiredSize.Width - element.Margin.Left - element.Margin.Right
            );
        }

        // One Pixel Spare, So Rounding Never Widens It
        element.MinWidth = Math.Ceiling(widest) + 1;
        show("");
    }

    private Brush Paint(string key)
    {
        return (Brush)FindResource(key);
    }

    private void ShowTime()
    {
        Time.Text = Formatter.FormatDuration(
            _sharing.LiveSince == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(_sharing.LiveSince)
        );
    }

    private void ShowCorner()
    {
        // The Arrow Points Where The Bar Would Go
        var label = _inCorner ? "Move to the Middle" : "Move to the Corner";
        MoveIcon.Data = _inCorner ? s_toMiddleIcon : s_toCornerIcon;
        MoveButton.ToolTip = label;
        AutomationProperties.SetName(MoveButton, label);
    }

    private void OnMove(object sender, RoutedEventArgs eventArgs)
    {
        // Stays Where It Was Put, Session After Session
        _inCorner = !_inCorner;
        (UserSettings.Load() with { BarInCorner = _inCorner }).Save();
        ShowCorner();
        PlaceBar();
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

    private void PlaceFrame()
    {
        Overlay.Place(_frame, _screen.Left, _screen.Top, _screen.Width, _screen.Height);
    }

    private void PlaceBar()
    {
        Overlay.PlaceAtTop(this, _screen, PillMargin, _inCorner);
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

    [LibraryImport("user32.dll")]
    private static partial nint SetWinEventHook(
        uint first,
        uint last,
        nint module,
        delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> callback,
        uint process,
        uint thread,
        uint flags
    );

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWinEvent(nint hook);
}
