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
    private const uint InputHeader = 0x10000005;
    private const uint MouseType = 0;
    private const uint DeviceType = 2;
    private const uint MouseKeysRequest = 0x36;
    private const uint MouseKeysOn = 0x1;
    private const uint ForegroundEvent = 0x3;

    // The Mouse, Then Touch Screens, Pens And Touchpads
    private static readonly (ushort Page, ushort Usage)[] s_yourDevices =
    [
        (0x01, 0x02),
        (0x0D, 0x04),
        (0x0D, 0x02),
        (0x0D, 0x05),
    ];

    // The Bar On Screen, For The Foreground Hook To Raise
    private static SessionBar? s_shown;

    // Room For The Shadow, As In The Markup
    private const double PillMargin = 40;

    // The Helper's Dot, Room Round It For Its Glow
    private const double PointerSide = 32;

    // The Helper's Own Chip Icons, Straight From MudBlazor
    private static readonly Geometry s_viewIcon = Overlay.IconOf(
        Icons.Material.Rounded.DesktopWindows
    );
    private static readonly Geometry s_controlIcon = Overlay.IconOf(Icons.Material.Rounded.Mouse);
    private static readonly Geometry s_timeIcon = Overlay.IconOf(Icons.Material.Rounded.Schedule);
    private static readonly Geometry s_countIcon = Overlay.IconOf(Icons.Material.Rounded.Group);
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
    private readonly SolidColorBrush _dot = new();
    private bool _faded;
    private bool _pointerShown;
    private long _pressedAt;
    private long _actionChangedAt;

    public SessionBar(Sharing sharing)
    {
        InitializeComponent();
        (_sharing, _screen) = (sharing, sharing.Screen);
        TimeIcon.Data = s_timeIcon;
        CountIcon.Data = s_countIcon;
        _dot.Color = ColorOf("LiveRed");
        Dot.Fill = _dot;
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
            Overlay.Prepare(_pointer, Overlay.ClickThrough, () =>
                Overlay.Place(_pointer, _screen.Left, _screen.Top, 0, 0)
            );
        SourceInitialized += (_, _) => Overlay.Prepare(this, 0, () =>
            {
                Overlay.Place(this, _screen.Left, _screen.Top, 0, 0);
                ListenForYourInput();
            });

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

        // Several Helpers Watching, Counted Where The Sharer Looks
        var helpers = _sharing.Helpers.Count;
        CountChip.Visibility = helpers > 1 ? Visibility.Visible : Visibility.Collapsed;
        Count.Text = $"{helpers} Helpers";
        Overlay.ColorTo(_dot, ColorOf(_sharing.Reconnecting ? "Warning" : "LiveRed"));

        // A Request Or The Half Hour Check Lights The Button
        var waiting =
            _sharing.AskingToKeep ? "Sharing stops in a minute"
            : _sharing.AskedForControl ? "They are asking for control"
            : "";
        ActionButton.Tag = waiting.Length > 0 ? "Lit" : null;
        AutomationProperties.SetItemStatus(ActionButton, waiting);
        PauseButton.Content = s_pauses[_sharing.Paused ? 1 : 0];
        var action = s_actions[
            _sharing.AskingToKeep ? 2
            : _sharing.ControlAllowed ? 1
            : 0
        ];

        // A New Meaning Takes No Press At Once
        if (!Equals(ActionButton.Content, action))
        {
            ActionButton.Content = action;
            _actionChangedAt = Stopwatch.GetTimestamp();
        }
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

    public new void Close()
    {
        _everySecond.Stop();
        _pointerRest.Stop();
        _solidAgain.Stop();
        _ = UnhookWinEvent(_foregroundHook);
        s_shown = null;
        RawDevice[] devices =
        [
            .. s_yourDevices.Select(device => new RawDevice(
                device.Page,
                device.Usage,
                RemoveDevice,
                0
            )),
        ];
        _ = RegisterRawInputDevices(devices, (uint)devices.Length, (uint)sizeof(RawDevice));
        Overlay.FadeOutAndClose(_frame);
        Overlay.FadeOutAndClose(_pointer);
        IsHitTestVisible = false;
        Overlay.FadeTo(this, 0, base.Close);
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

    private Color ColorOf(string key)
    {
        return ((SolidColorBrush)FindResource(key)).Color;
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
        if (Refuses(sender))
        {
            return;
        }

        // Stays Where It Was Put, Session After Session
        _inCorner = !_inCorner;
        (UserSettings.Load() with { BarInCorner = _inCorner }).Save();
        ShowCorner();
        Overlay.PlaceAtTop(this, _screen, PillMargin, _inCorner, slide: true);
    }

    private void OnPause(object sender, RoutedEventArgs eventArgs)
    {
        // Does What Its Label Says, Never A Toggle
        if (!Refuses(sender))
        {
            _ = _sharing.SetPausedAsync(Equals(PauseButton.Content, s_pauses[0]));
        }
    }

    private void OnAction(object sender, RoutedEventArgs eventArgs)
    {
        if (Refuses(sender))
        {
            return;
        }

        // Does What Its Label Says, Never A Toggle
        if (Equals(ActionButton.Content, s_actions[2]))
        {
            _sharing.KeepSharing();
            return;
        }

        _ = _sharing.SetControlAsync(Equals(ActionButton.Content, s_actions[0]));
    }

    private void OnStop(object sender, RoutedEventArgs eventArgs)
    {
        // Stopping Only Ever Protects, Nothing Holds It Back
        _ = _sharing.StopAsync();
    }

    private bool Refuses(object button)
    {
        // Their Input Came Last, Through Any Tool On This PC
        if (_sharing.TheirsCameLast)
        {
            return true;
        }

        // A Double Click Presses Once, A Changed Label Waits
        var now = Stopwatch.GetTimestamp();
        var repeat = TimeSpan.FromMilliseconds(GetDoubleClickTime());
        var refused =
            Stopwatch.GetElapsedTime(_pressedAt, now) < repeat
            || (button == ActionButton && Stopwatch.GetElapsedTime(_actionChangedAt, now) < repeat);
        _pressedAt = now;
        return refused;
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
        // Every Move, Click And Touch, Whichever App Is In Front
        var handle = new WindowInteropHelper(this).Handle;
        RawDevice[] devices =
        [
            .. s_yourDevices.Select(device => new RawDevice(
                device.Page,
                device.Usage,
                InputSink,
                handle
            )),
        ];
        _ = RegisterRawInputDevices(devices, (uint)devices.Length, (uint)sizeof(RawDevice));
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
        // A Touch Or Pen Is Always The Sharer's Own Hand
        var header = (uint)sizeof(RawHeader);
        RawHeader kind;
        var size = header;
        if (GetRawInputData(input, InputHeader, (byte*)&kind, ref size, header) == uint.MaxValue)
        {
            return false;
        }

        if (kind.Type == DeviceType)
        {
            return true;
        }

        // Theirs Carry The Marker, Every Other Move Is The Sharer's
        var buffer = stackalloc byte[64];
        size = 64;
        if (
            kind.Type != MouseType
            || GetRawInputData(input, InputData, buffer, ref size, header) == uint.MaxValue
            || *(uint*)(buffer + header + 20) == InputInjector.Marker
        )
        {
            return false;
        }

        // Mouse Keys Moves For Their Keys, Without A Device
        return kind.Device != 0 || !AreMouseKeysOn();
    }

    private static bool AreMouseKeysOn()
    {
        var settings = new MouseKeys { Size = (uint)sizeof(MouseKeys) };
        return SystemParametersInfoW(MouseKeysRequest, settings.Size, &settings, 0)
            && (settings.Flags & MouseKeysOn) != 0;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseKeys
    {
        public uint Size;
        public uint Flags;
        public uint MaxSpeed;
        public uint TimeToMaxSpeed;
        public uint ControlSpeed;
        public uint ReservedFirst;
        public uint ReservedSecond;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetMessageExtraInfo();

    [LibraryImport("user32.dll")]
    private static partial uint GetDoubleClickTime();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfoW(
        uint action,
        uint size,
        void* value,
        uint update
    );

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
