using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;

namespace LetsControl.Desktop;

public sealed partial class SessionBar : Window
{
    private const int ExtendedStyle = -20;
    private const int ClickThrough = 0x20;
    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x8000000;
    private const uint ExcludeFromCapture = 0x11;
    private const uint NoSize = 0x1;
    private const uint NoMove = 0x2;
    private const uint NoActivation = 0x10;
    private static readonly nint s_topmost = -1;

#if DEBUG
    // Tests May Photograph The Bar, Release Builds Never
    private static readonly uint s_affinity = Environment.GetEnvironmentVariable(
        "LETSCONTROL_SHOW_BAR"
    )
        is null
        ? ExcludeFromCapture
        : 0;
#else
    private static readonly uint s_affinity = ExcludeFromCapture;
#endif

    private readonly ScreenBounds _screen;
    private readonly Func<Task> _stop;
    private readonly Func<bool, Task> _setControl;
    private readonly Action _keep;
    private readonly DateTimeOffset _since;
    private readonly Window _frame;

    // Each Second The Time Counts And Both Windows Rise Again
    private readonly DispatcherTimer _everySecond = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _controlAllowed;
    private bool _askingToKeep;

    public SessionBar(
        ScreenBounds screen,
        Func<Task> stop,
        Func<bool, Task> setControl,
        Action keep,
        DateTimeOffset since
    )
    {
        InitializeComponent();
        (_screen, _stop, _setControl, _keep, _since) = (screen, stop, setControl, keep, since);

        // A Red Frame Round The Screen, Clicks Pass Through
        _frame = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            Content = new Border
            {
                BorderBrush = (Brush)FindResource("LiveRed"),
                BorderThickness = new Thickness(3),
            },
        };
        _frame.SourceInitialized += (_, _) =>
            Prepare(_frame, ClickThrough, screen.Left, screen.Top, screen.Width, screen.Height);

        // WPF Resizes It On Another Scale, So It Fits Again
        _frame.DpiChanged += (_, _) =>
            Place(_frame, screen.Left, screen.Top, screen.Width, screen.Height);
        SourceInitialized += (_, _) => Prepare(this, 0, screen.Left, screen.Top, 0, 0);

        // Measured Once Shown On Its Screen, Then On Every Change
        ContentRendered += (_, _) => Centre();
        SizeChanged += (_, _) => Centre();
        DpiChanged += (_, _) => Centre();
        _everySecond.Tick += (_, _) =>
        {
            ShowTime();
            Raise(_frame);
            Raise(this);
        };
    }

    public void Update(bool controlAllowed, bool askingToKeep)
    {
        (_controlAllowed, _askingToKeep) = (controlAllowed, askingToKeep);
        Message.Text =
            askingToKeep ? "Sharing stops in a minute"
            : controlAllowed ? "They can control your screen"
            : "They can see your screen";
        ActionButton.Content =
            askingToKeep ? "Keep Sharing"
            : controlAllowed ? "Take Back Control"
            : "Allow Control";
        ShowTime();
        if (!IsVisible)
        {
            _frame.Show();
            Show();
            _everySecond.Start();
        }
    }

    private void ShowTime()
    {
        Time.Text = Formatter.FormatDuration(DateTimeOffset.Now - _since);
    }

    public static void KeepOutOfCaptures(Window window)
    {
        _ = SetWindowDisplayAffinity(new WindowInteropHelper(window).Handle, ExcludeFromCapture);
    }

    public static unsafe void HideBrowserNotice(uint browserProcess)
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

    [UnmanagedCallersOnly]
    private static unsafe int Collect(nint window, nint state)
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

    public new void Close()
    {
        _everySecond.Stop();
        _frame.Close();
        base.Close();
    }

    private void OnAction(object sender, RoutedEventArgs eventArgs)
    {
        if (_askingToKeep)
        {
            _keep();
            return;
        }

        _ = _setControl(!_controlAllowed);
    }

    private void OnStop(object sender, RoutedEventArgs eventArgs)
    {
        _ = _stop();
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

    private static void Prepare(Window window, int style, int left, int top, int width, int height)
    {
        // Never Focused, Never In Alt Tab, Never In A Capture
        var handle = new WindowInteropHelper(window).Handle;
        _ = SetWindowLongPtrW(
            handle,
            ExtendedStyle,
            GetWindowLongPtrW(handle, ExtendedStyle) | style | ToolWindow | NoActivate
        );
        _ = SetWindowDisplayAffinity(handle, s_affinity);
        Place(window, left, top, width, height);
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
    private static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumWindows(
        delegate* unmanaged<nint, nint, int> callback,
        nint state
    );

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(nint window, char* text, int length);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);
}
