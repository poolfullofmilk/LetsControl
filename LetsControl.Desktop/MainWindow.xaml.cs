using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using LetsControl.Data.Enums;
using LetsControl.Data.Helpers;
using LetsControl.Desktop.Components;
using LetsControl.Desktop.Interop;
using LetsControl.Services.Session;
using LetsControl.Services.Storage;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Web.WebView2.Core;
using NLog;
using Drawing = System.Drawing;

namespace LetsControl.Desktop;

public partial class MainWindow : Window
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    private readonly IServiceProvider _services;
    private readonly Sharing _sharing;
    private readonly Controlling _controlling;
    private WindowState _windowedState;
    private Size _windowedSize;
    private ShareState _shownState;
    private SessionBar? _bar;
    private uint _browserProcessId;
    private bool _ending;

    public MainWindow(IServiceProvider services, Sharing sharing, Controlling controlling)
    {
        InitializeComponent();
        _services = services;
        _sharing = sharing;
        _controlling = controlling;
        _sharing.Changed += () => Dispatcher.InvokeAsync(ShowSharing);
        SourceInitialized += (_, _) =>
        {
            WindowCaptionTheme.Apply(this);
#if DEBUG
            // The Demo's Helper Copy Stays Out Of The Shared Screen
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
        Content = CreatePage();
    }

    public void ShowInFront()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private BlazorWebView CreatePage()
    {
        var page = new BlazorWebView
        {
            HostPage = @"wwwroot\index.html",
            Services = _services,

            // The Plain Control, The Composition One Copies Every Frame
            Template = new ControlTemplate
            {
                VisualTree = new FrameworkElementFactory(typeof(PageWebView), "WebView"),
            },
        };
        page.RootComponents.Add(
            new RootComponent { Selector = "#app", ComponentType = typeof(Routes) }
        );
        page.BlazorWebViewInitializing += (_, initializing) =>
        {
            // Set In Code, Elevated Starts Ignore Environment Variables
            initializing.UserDataFolder = Path.Combine(AppInfo.LocalDirectory, "WebView2");
            initializing.EnvironmentOptions = new CoreWebView2EnvironmentOptions(BrowserArguments())
            {
                // A Lone Monitor Reads Entire Screen Only In English
                Language = "en-US",
            };
        };
        page.BlazorWebViewInitialized += (_, initialized) =>
            SetUpBrowser(page, initialized.WebView.CoreWebView2);
        return page;
    }

    private static string BrowserArguments()
    {
        // One Monitor Shares Without A Picker, Several Show Chromium's Own
        var screen = "Entire screen";
#if DEBUG
        // Tests On Several Monitors Name The One To Share
        if (Environment.GetEnvironmentVariable("LETSCONTROL_SCREEN") is { Length: > 0 } named)
        {
            screen = named;
        }
#endif
        var arguments = $"--auto-select-desktop-capture-source=\"{screen}\"";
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
        _browserProcessId = browser.BrowserProcessId;

        // Page Background Before The First Paint, No White Flash
        page.WebView.DefaultBackgroundColor = Drawing.Color.FromArgb(0x20, 0x20, 0x20);

        // A Crashed Page Reloads, Its Session Ends On Both Sides
        browser.ProcessFailed += (_, failed) =>
        {
            s_logger.Warn($"Failed In The Browser, {failed.ProcessFailedKind}");
            if (failed.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                _ = ReplacePageAsync(page);
            }
            else if (
                failed.ProcessFailedKind
                is CoreWebView2ProcessFailedKind.RenderProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive
            )
            {
                browser.Reload();
            }
        };

        // No Browser Keys, Zoom, Menus Or Popups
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

        // Captured Only After The Sharer's Yes, Whatever The Page Asks
        browser.ScreenCaptureStarting += (_, starting) =>
        {
            starting.Cancel = !_sharing.MayCapture;
            s_logger.Info(
                starting.Cancel ? "Refused A Screen Capture" : "Allowed The Screen Capture"
            );
        };
        browser.ContainsFullScreenElementChanged += (_, _) =>
            ShowFullScreen(browser.ContainsFullScreenElement);
    }

    private async Task ReplacePageAsync(BlazorWebView dead)
    {
        // The Whole Browser Gone, A New One Takes Its Place
        await dead.DisposeAsync();
        Content = CreatePage();
    }

    private void ShowSharing()
    {
        // The Question Brings The Window Forward, Once
        var state = _sharing.State;
        if (state == ShareState.Asking && _shownState != ShareState.Asking)
        {
            ShowInFront();
        }

        _shownState = state;
        if (state != ShareState.Live)
        {
            // The Session Over, The Bar Goes And The Window Returns
            if (_bar is not null)
            {
                _bar.Close();
                _bar = null;
                ShowInFront();
            }

            return;
        }

        // A Frame And Bar On The Shared Screen, Never Captured
        if (_bar is null)
        {
            _bar = new SessionBar(
                _sharing.Screen,
                _sharing.StopAsync,
                _sharing.SetControlAsync,
                _sharing.KeepSharing,
                _sharing.LiveSince ?? DateTimeOffset.Now
            );
            SessionBar.HideBrowserNotice(_browserProcessId);
            WindowState = WindowState.Minimized;
        }

        _bar.Update(_sharing.ControlAllowed, _sharing.AskingToKeep);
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
        // Goodbye First, So The Other Side Knows At Once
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
        try
        {
            await Task.WhenAll(_sharing.StopAsync(), _controlling.StopAsync())
                .WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception exception)
        {
            // A Hung Or Failed Goodbye Never Keeps The Window
            s_logger.Warn($"Failed To Say Goodbye, {exception.GetType().Name}");
        }

        Close();
    }
}
