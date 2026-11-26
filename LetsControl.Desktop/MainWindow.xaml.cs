using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using LetsControl.Desktop.Components;
using LetsControl.Desktop.Helpers;
using LetsControl.Desktop.Interop;
using LetsControl.Desktop.Session;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Web.WebView2.Core;
using NLog;
using Drawing = System.Drawing;

namespace LetsControl.Desktop;

public partial class MainWindow : Window
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    private readonly Sharing _sharing;
    private readonly Controlling _controlling;
    private WindowState _windowedState;
    private Size _windowedSize;
    private bool _ending;

    public MainWindow(IServiceProvider services, Sharing sharing, Controlling controlling)
    {
        InitializeComponent();
        _sharing = sharing;
        _controlling = controlling;
        SourceInitialized += (_, _) =>
        {
            WindowCaptionTheme.Apply(this);
#if DEBUG
            // The Demo Records The Helper's Copy Beside The Shared Screen, Never Inside It
            if (Environment.GetEnvironmentVariable("LETSCONTROL_HIDE_WINDOW") is not null)
            {
                SessionBar.KeepOutOfCaptures(this);
            }
#endif

            // Opens Where And How It Was Left
            if (UserSettings.Load().Window is { } bounds)
            {
                WindowPlacement.Apply(this, bounds);
            }
        };

        var page = new BlazorWebView
        {
            HostPage = @"wwwroot\index.html",
            Services = services,

            // The Plain Control, The Composition One Copies Every Frame
            Template = new ControlTemplate
            {
                VisualTree = new FrameworkElementFactory(typeof(PageWebView), "WebView"),
            },
        };
        page.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Routes) });
        page.BlazorWebViewInitializing += (_, initializing) =>
        {
            // Set In Code, Since An Elevated Start Ignores Them From The Environment
            initializing.UserDataFolder = Path.Combine(AppInfo.LocalDirectory, "WebView2");
            initializing.EnvironmentOptions = new CoreWebView2EnvironmentOptions(BrowserArguments())
            {
                // The Picker Names A Lone Monitor Entire Screen In English Only
                Language = "en-US",
            };
        };
        page.BlazorWebViewInitialized += (_, initialized) =>
            SetUpBrowser(page, initialized.WebView.CoreWebView2);
        Content = page;
    }

    // The WebView2 Browser Process, Whose Sharing Bar The Session Bar Hides
    public uint BrowserProcessId { get; private set; }

    public void ShowInFront()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private static string BrowserArguments()
    {
        // One Monitor Shares Without A Picker, Several Show Chromium's Own
        var arguments = "--auto-select-desktop-capture-source=\"Entire screen\"";
#if DEBUG
        // Sandboxed Tests Drive The Page Over The DevTools Protocol
        if (Environment.GetEnvironmentVariable("LETSCONTROL_DEBUG_PORT") is { Length: > 0 } port)
        {
            arguments += $" --remote-debugging-port={port}";
        }
#endif
        return arguments;
    }

    private void SetUpBrowser(BlazorWebView page, CoreWebView2 browser)
    {
        BrowserProcessId = browser.BrowserProcessId;

        // Page Background Before The First Paint, No White Flash
        page.WebView.DefaultBackgroundColor = Drawing.Color.FromArgb(0x20, 0x20, 0x20);

        // A Crashed Page Reloads Itself, A Session In It Ends Cleanly On Both Sides
        browser.ProcessFailed += (_, failed) =>
        {
            s_logger.Warn($"Browser Failed, {failed.ProcessFailedKind}");
            if (
                failed.ProcessFailedKind
                is CoreWebView2ProcessFailedKind.RenderProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive
            )
            {
                browser.Reload();
            }
        };

        // A Desktop App, Not A Browser: No Browser Keys, Zoom, Menus Or Popups
        browser.Settings.AreBrowserAcceleratorKeysEnabled = false;
        browser.Settings.IsZoomControlEnabled = false;
        browser.Settings.IsPinchZoomEnabled = false;
        browser.Settings.AreDefaultContextMenusEnabled = false;
        browser.Settings.IsStatusBarEnabled = false;
        browser.Settings.IsGeneralAutofillEnabled = false;
        browser.Settings.IsPasswordAutosaveEnabled = false;
        browser.NewWindowRequested += (_, requested) => requested.Handled = true;

        // No Camera, Microphone, Location Or Anything Else, Ever
        browser.PermissionRequested += (_, requested) =>
        {
            s_logger.Info($"Refused The Page {requested.PermissionKind}");
            requested.State = CoreWebView2PermissionState.Deny;
        };

        // The Screen Is Captured Only After The Sharer Said Yes, Whatever The Page Asks
        browser.ScreenCaptureStarting += (_, starting) =>
        {
            starting.Cancel = !_sharing.MayCapture;
            s_logger.Info(starting.Cancel ? "Refused A Screen Capture" : "Allowed The Screen Capture");
        };
        browser.ContainsFullScreenElementChanged += (_, _) =>
            ShowFullScreen(browser.ContainsFullScreenElement);
    }

    private void ShowFullScreen(bool isFullScreen)
    {
        // Their Screen Takes The Whole Monitor
        if (isFullScreen)
        {
            _windowedState = WindowState;
            _windowedSize = new Size(Width, Height);
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
            return;
        }

        // The Size It Had, Full Screen Left It Screen Sized
        WindowStyle = WindowStyle.SingleBorderWindow;
        WindowState = _windowedState;
        (Width, Height) = (_windowedSize.Width, _windowedSize.Height);
    }

    protected override void OnClosing(CancelEventArgs eventArgs)
    {
        // A Session Says Goodbye First, So The Other Side Knows At Once
        if (!_ending && (_sharing.IsBusy || _controlling.IsBusy))
        {
            eventArgs.Cancel = true;
            _ending = true;
            _ = EndThenCloseAsync();
            return;
        }

        if (WindowStyle != WindowStyle.None && WindowPlacement.Read(this) is { } bounds)
        {
            (UserSettings.Load() with { Window = bounds }).Save();
        }

        base.OnClosing(eventArgs);
    }

    private async Task EndThenCloseAsync()
    {
        await Task.WhenAny(
            Task.WhenAll(_sharing.StopAsync(), _controlling.StopAsync()),
            Task.Delay(TimeSpan.FromSeconds(2))
        );
        Close();
    }
}
