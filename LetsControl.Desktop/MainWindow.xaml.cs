using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using LetsControl.Data.Enums;
using LetsControl.Data.Helpers;
using LetsControl.Desktop.Components;
using LetsControl.Desktop.Components.Shared.Dialogs;
using LetsControl.Desktop.Interop;
using LetsControl.Services.Session;
using LetsControl.Services.Sound;
using LetsControl.Services.Storage;
using LetsShared.Desktop.Interop;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using NLog;
using Drawing = System.Drawing;

namespace LetsControl.Desktop;

public partial class MainWindow : Window
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    // Tests On A PC In Use Never Take Its Focus
    private static readonly bool s_quiet = AppInfo.TestSwitch("LETSCONTROL_QUIET") is not null;

    private readonly IServiceProvider _services;
    private readonly Sharing _sharing;
    private readonly Controlling _controlling;
    private WindowState _windowedState;
    private Size _windowedSize;
    private bool _shownAsking;
    private SessionBar? _bar;
    private QuestionCard? _card;
    private CoreWebView2? _browser;
    private readonly PictureFeed _feed;
    private readonly CursorFeed _cursor;
    private SoundCapture? _sound;
    private bool _ending;

    // A Session Or Its Question, Which No Update Cuts
    public bool IsInSession =>
        _sharing.IsBusy || _sharing.IsAsking || _controlling.State != ControlState.Off;

    public MainWindow(IServiceProvider services, Sharing sharing, Controlling controlling)
    {
        InitializeComponent();
        _services = services;
        _sharing = sharing;
        _controlling = controlling;
        ShowActivated = !s_quiet;
        _feed = new PictureFeed(() => _browser, Dispatcher, () => _ = _sharing.CaptureLostAsync());
        _cursor = new CursorFeed(() => _browser, Dispatcher);
        TaskbarItemInfo = new TaskbarItemInfo();
        _sharing.Changed += () => Dispatcher.InvokeAsync(ShowSharing);
        _sharing.Pointing += (x, y, clicking) => _bar?.HelperAt(x, y, clicking);
        _sharing.PointerShown += (x, y) => _bar?.ShowPointer(x, y);
        _sharing.PointerHidden += () => _bar?.HidePointer();

        // In Control, Their Picture Focused, Every Key Is Theirs
        _controlling.Changed += () =>
            Dispatcher.InvokeAsync(() =>
                KeyboardCapture.Set(
                    _controlling.KeysCaptured,
                    new WindowInteropHelper(this).Handle,
                    () => WindowStyle == WindowStyle.None,
                    (code, down) => _ = _controlling.SendKeyAsync(code, down)
                )
            );
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        // The Question In Front, Its Card Has Done Its Job
        Activated += (_, _) =>
        {
            CloseCard();
            RefuseTheirSwitch();
        };
        SourceInitialized += (_, _) =>
        {
            WindowCaptionTheme.Apply(this);

            // The Demo's Helper Copy Stays Out Of The Shared Screen
            if (AppInfo.TestSwitch("LETSCONTROL_HIDE_WINDOW") is not null)
            {
                Overlay.KeepOutOfCaptures(this);
            }

            // Opens Where And How It Was Left
            if (UserSettings.Load().Window is { } bounds)
            {
                WindowPlacement.Apply(this, bounds);
            }
        };

        // Outside Full Screen, Alt F4 Would Close This Window
        PreviewKeyDown += (_, key) =>
            key.Handled |=
                _controlling.State == ControlState.Live
                && key.Key == Key.System
                && key.SystemKey == Key.F4;
        Content = CreatePage();
    }

    public void ShowInFront()
    {
        // Brought Forward By The App, The Question's Guard Starts Again
        AllowDialog.CameForward();
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        if (!s_quiet)
        {
            Activate();
        }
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
            initializing.EnvironmentOptions = new CoreWebView2EnvironmentOptions(
                BrowserArguments()
            );
        };
        page.BlazorWebViewInitialized += (_, initialized) =>
            SetUpBrowser(page, initialized.WebView.CoreWebView2);

        // No Link Leaves The App, Every Outside Page Is Refused
        page.UrlLoading += (_, loading) =>
        {
            if (loading.UrlLoadingStrategy != UrlLoadingStrategy.OpenInWebView)
            {
                s_logger.Warn("Refused A Page Outside The App");
                loading.UrlLoadingStrategy = UrlLoadingStrategy.CancelLoad;
            }
        };
        return page;
    }

    private static string BrowserArguments()
    {
        // Addresses Travel Sealed After The Yes, Real Ones Help Offices
        var arguments = "--disable-features=WebRtcHideLocalIpsWithMdns";

        // Their Sound Plays Without A Click In This Window
        arguments += " --autoplay-policy=no-user-gesture-required";

        // Sandboxed Tests Drive The Page Over The DevTools Protocol
        if (AppInfo.TestSwitch("LETSCONTROL_DEBUG_PORT") is { } port)
        {
            arguments += $" --remote-debugging-port={port}";
        }

        return arguments;
    }

    private void SetUpBrowser(BlazorWebView page, CoreWebView2 browser)
    {
        _browser = browser;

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
        browser.Settings.AreHostObjectsAllowed = false;

        // No DevTools, Except For Tests Driving A Sandbox
        browser.Settings.AreDevToolsEnabled =
            AppInfo.TestSwitch("LETSCONTROL_DEBUG_PORT") is not null;
        browser.NewWindowRequested += (_, requested) => requested.Handled = true;

        // No Downloads And Nothing Dropped In From Outside
        browser.DownloadStarting += (_, starting) =>
        {
            starting.Cancel = true;
            s_logger.Warn("Refused A Download");
        };
        page.WebView.AllowExternalDrop = false;

        // No Camera, Microphone, Location Or Anything Else, Ever
        browser.PermissionRequested += (_, requested) =>
        {
            s_logger.Info($"Refused The Page {requested.PermissionKind}");
            requested.State = CoreWebView2PermissionState.Deny;
        };

        // The App Captures Itself, The Page Never Does
        browser.ScreenCaptureStarting += (_, starting) =>
        {
            starting.Cancel = true;
            s_logger.Warn("Refused A Screen Capture");
        };
        // The Helper's Input Comes As A Plain Message, Never Blazor's
        browser.WebMessageReceived += (_, received) =>
        {
            if (
                IsFromApp(browser, received.Source)
                && TextOf(received) is { } message
                && message.StartsWith("input:", StringComparison.Ordinal)
            )
            {
                _sharing.OnInput(message[6..]);
            }
        };
        browser.ContainsFullScreenElementChanged += (_, _) =>
            ShowFullScreen(browser.ContainsFullScreenElement);
    }

    private static bool IsFromApp(CoreWebView2 browser, string source)
    {
        // Only The App's Own Page, Never Another Origin
        return Uri.TryCreate(source, UriKind.Absolute, out var from)
            && Uri.TryCreate(browser.Source, UriKind.Absolute, out var page)
            && from.Scheme == page.Scheme
            && from.Authority == page.Authority;
    }

    private static string? TextOf(CoreWebView2WebMessageReceivedEventArgs received)
    {
        try
        {
            return received.TryGetWebMessageAsString();
        }
        catch (ArgumentException)
        {
            // Not Text, So Not Input
            return null;
        }
    }

    private void RefuseTheirSwitch()
    {
        // The Helper Never Brings LetsControl Forward, Whatever Tool They Use
        if (_sharing.State == ShareState.Live && _sharing.ControlAllowed && _sharing.TheirsCameLast)
        {
            s_logger.Warn("Refused Their Switch To LetsControl");
            Dispatcher.BeginInvoke(() => WindowState = WindowState.Minimized);
        }
    }

    private async Task ReplacePageAsync(BlazorWebView dead)
    {
        // The Whole Browser Gone, A New One Takes Its Place
        await dead.DisposeAsync();
        Content = CreatePage();
    }

    private void ShowSharing()
    {
        // The Question Brings The Window Forward, Once, For Every Helper
        var state = _sharing.State;
        var asking = _sharing.IsAsking;
        if (asking && !_shownAsking)
        {
            ShowInFront();

            // Windows Keeps It Behind The App In Use
            if (!IsActive)
            {
                _card = new QuestionCard(() =>
                {
                    ShowInFront();
                    Activate();
                });
                _card.ShowOnTop();
            }
        }

        if (!asking)
        {
            CloseCard();
        }

        _shownAsking = asking;

        // The Capture Starts While Connecting, Rests When Paused, Ends After
        var sharing = _sharing.Screen.Width > 0 && state is ShareState.Starting or ShareState.Live;
        if (sharing && !_sharing.Paused)
        {
            _feed.Run(_sharing.Screen);
            _cursor.Run(_sharing.Screen);
        }
        else if (sharing)
        {
            _feed.Pause();
            _cursor.Stop();
        }
        else
        {
            _feed.Stop();
            _cursor.Stop();
        }

        // Their Speakers Shared Only While Live, Asked And Unpaused
        if (state == ShareState.Live && _sharing.SoundShared && !_sharing.Paused)
        {
            _sound ??= new SoundCapture(
                (samples, rate) =>
                    Dispatcher.BeginInvoke(() =>
                        _browser?.PostWebMessageAsString(
                            $"sound:{rate}:{Convert.ToBase64String(MemoryMarshal.AsBytes(samples.AsSpan()))}"
                        )
                    )
            );
        }
        else
        {
            _sound?.Dispose();
            _sound = null;
        }

        // Red On The Taskbar Too, Seen From Every Monitor
        TaskbarItemInfo.ProgressState =
            state == ShareState.Live
                ? TaskbarItemProgressState.Error
                : TaskbarItemProgressState.None;
        TaskbarItemInfo.ProgressValue = 1;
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
            _bar = new SessionBar(_sharing);
            WindowState = WindowState.Minimized;
        }

        _bar.Update();
    }

    private void CloseCard()
    {
        _card?.Close();
        _card = null;
    }

    private void OnDisplaysChanged(object? sender, EventArgs eventArgs)
    {
        // A New Size, Scale Or Layout, Once Capture Caught Up
        _ = Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(500);
            _sharing.Remap();
        });
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs eventArgs)
    {
        if (
            eventArgs.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock
        )
        {
            _ = Dispatcher.InvokeAsync(() =>
                _sharing.SetLockedAsync(eventArgs.Reason == SessionSwitchReason.SessionLock)
            );
        }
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

        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _feed.Dispose();
        _cursor.Dispose();
        _sound?.Dispose();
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
