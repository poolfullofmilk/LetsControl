using System.Runtime.CompilerServices;
using System.Windows;
using LetsControl.Data.Helpers;
using LetsControl.Services.Session;
using LetsShared.Desktop.Updates;
using LetsShared.Look;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using MudBlazor.Services;
using NLog;

namespace LetsControl.Desktop;

public partial class App : Application
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    private EventWaitHandle? _showSignal;
    private EventWaitHandle? _exitSignal;

    [ModuleInitializer]
    internal static void SetUpLogging()
    {
        // Set Before Any Logger, So No NLog File Loads
        LogManager
            .Setup()
            .LoadConfiguration(configuration =>
                configuration
                    .ForLogger()
                    .FilterMinLevel(NLog.LogLevel.Debug)
                    // A Month Of Daily Logs, Older Ones Go
                    .WriteToFile(
                        Path.Combine(AppInfo.LogsDirectory, "log-${shortdate}.txt"),
                        maxArchiveFiles: 30
                    )
                    // Written On Its Own Thread, Callers Never Wait On Disk
                    .WithAsync(NLog.Targets.Wrappers.AsyncTargetWrapperOverflowAction.Grow)
            );
    }

    protected override void OnStartup(StartupEventArgs eventArgs)
    {
        // Set First, Every Update Call And Panel Reads It
        Updater.Use(
            new ReleasedApp
            {
                Name = AppInfo.DisplayName,
                Author = AppInfo.Author,
                Repository = "poolfullofmilk/LetsControl",
                SigningKey =
                    "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEankT9Qh95RRuuxtuCWiB7fpVP4oorHL98ix0Io6O4Tka04Yw9VcsApOwmfcFkP4K7etP/h8KzzofoZMEqFv2QA==",
                Version = AppInfo.Version,
                Commit = AppInfo.Commit,
                ExitSignalName = AppInfo.SignalName(Updater.ExitSignal),
                IsSandboxed = AppInfo.SandboxRoot is not null,
            }
        );
        base.OnStartup(eventArgs);

        // Release Builds Take No Browser Settings From Outside
#if !DEBUG
        foreach (var name in Environment.GetEnvironmentVariables().Keys.OfType<string>())
        {
            if (name.StartsWith("WEBVIEW2_", StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }
#endif

        // Windows Asked Already, An Uninstall Never Shares A Screen
        if (eventArgs.Args.Contains(Updater.UninstallArgument) && Updater.CanInstall)
        {
            Uninstall();
            return;
        }

        // As Administrator The Helper Could Reach Every App, So Never
        if (Environment.IsPrivilegedProcess)
        {
            s_logger.Warn("Refused To Run As Administrator");
            MessageBox.Show(
                "LetsControl does not run as administrator, start it normally",
                AppInfo.DisplayName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning
            );
            Shutdown(1);
            return;
        }

        // The Replaced Version Exits First, A Download Installs Itself
        var previousVersion = Updater.WaitForPreviousVersion(eventArgs.Args);
        if (Updater.MoveToInstallFolder(eventArgs.Args))
        {
            Shutdown();
            return;
        }

        // A Crash Off The Window's Thread Ends LetsControl, Logged First
        AppDomain.CurrentDomain.UnhandledException += (_, exceptionArgs) =>
        {
            s_logger.Fatal(exceptionArgs.ExceptionObject as Exception, "Crashed");
            LogManager.Shutdown();
        };

        // A Second Launch Shows The First Window Instead
        bool isFirstInstance;
        try
        {
            _showSignal = new EventWaitHandle(
                false,
                EventResetMode.AutoReset,
                AppInfo.SignalName(Updater.ShowSignal),
                out isFirstInstance
            );
        }
        catch (UnauthorizedAccessException)
        {
            // Held By A Copy We Cannot Reach
            s_logger.Warn("Found Another Copy Running");
            Shutdown();
            return;
        }

        if (!isFirstInstance)
        {
            _showSignal.Set();
            Shutdown();
            return;
        }

        // Part Of Windows 11, Only A Stripped Windows Lacks It
        if (!HasWebView())
        {
            MessageBox.Show(
                "LetsControl needs the Microsoft Edge WebView2 Runtime, which comes with Windows 11",
                AppInfo.DisplayName,
                MessageBoxButton.OK,
                MessageBoxImage.Error
            );
            Shutdown(1);
            return;
        }

        // A Failure In The Page Is Logged, Never Fatal
        DispatcherUnhandledException += (_, exceptionArgs) =>
        {
            exceptionArgs.Handled = true;
            s_logger.Error(exceptionArgs.Exception, "Failed In The Page");
        };
        TaskScheduler.UnobservedTaskException += (_, exceptionArgs) =>
        {
            s_logger.Error(exceptionArgs.Exception, "Failed In A Background Task");
            exceptionArgs.SetObserved();
        };

        _ = Task.Run(() => SecureChannel.SelfTest());
        s_logger.Info(
            $"Started {AppInfo.DisplayName} {Updater.App.VersionText} On {AppInfo.WindowsText}, .NET {Environment.Version}{(AppInfo.SandboxRoot is null ? "" : ", Sandboxed")}"
        );

        var services = new ServiceCollection();
        services.AddWpfBlazorWebView();
#if DEBUG
        services.AddBlazorWebViewDeveloperTools();
#endif
        services.AddMudServices(configuration =>
            AppTheme.SetSnackbars(configuration.SnackbarConfiguration)
        );

        var sharing = new Sharing();
        var controlling = new Controlling();
        services.AddSingleton(sharing);
        services.AddSingleton(controlling);
        MainWindow window;
        try
        {
            window = new MainWindow(services.BuildServiceProvider(), sharing, controlling);
        }
        catch (Exception exception)
            when (File.Exists(previousVersion) && previousVersion != Environment.ProcessPath)
        {
            // An Update That Fails Starts The Version It Replaced
            s_logger.Fatal(exception, "Failed To Start");
            Updater.Launch(previousVersion);
            Shutdown(1);
            return;
        }

        MainWindow = window;
        ThreadPool.RegisterWaitForSingleObject(
            _showSignal,
            (_, _) => Dispatcher.InvokeAsync(window.ShowInFront),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false
        );

        // A Newer Install Or The Uninstall Asks It To Exit
        _exitSignal = new EventWaitHandle(
            false,
            EventResetMode.AutoReset,
            Updater.App.ExitSignalName
        );
        ListenForExit(_exitSignal, window);
        window.Show();

        // Started Well, Shortcuts And The Apps Entry Point Here
        var download = Updater.DownloadOf(eventArgs.Args);
        _ = Task.Run(() =>
        {
            // A Takeover Never Brings Back A Deleted Desktop Shortcut
            Updater.Register(isInstall: download is not null && !Updater.IsAfterUpdate);
            Updater.DeleteOldUnpackedVersions();
            if (download is not null)
            {
                Updater.DeleteDownload(download);
            }
        });
    }

    private void Uninstall()
    {
        // A Copy Still Running Keeps Every File And Entry
        if (!Updater.Uninstall([AppInfo.LocalDirectory]))
        {
            MessageBox.Show(
                "Close LetsControl first, then uninstall it",
                AppInfo.DisplayName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning
            );
            Shutdown(1);
            return;
        }

        MessageBox.Show(
            "LetsControl is uninstalled",
            AppInfo.DisplayName,
            MessageBoxButton.OK,
            MessageBoxImage.Information
        );
        Updater.DeleteInstallAfterExit([AppInfo.LocalDirectory]);
        Shutdown();
    }

    private void ListenForExit(EventWaitHandle signal, MainWindow window)
    {
        // Ignored During A Session, Then Listened For Again
        ThreadPool.RegisterWaitForSingleObject(
            signal,
            (_, _) =>
                Dispatcher.InvokeAsync(() =>
                {
                    if (window.IsInSession)
                    {
                        ListenForExit(signal, window);
                    }
                    else
                    {
                        window.Close();
                    }
                }),
            null,
            Timeout.Infinite,
            executeOnlyOnce: true
        );
    }

    private static bool HasWebView()
    {
        try
        {
            return !string.IsNullOrEmpty(
                CoreWebView2Environment.GetAvailableBrowserVersionString()
            );
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return false;
        }
    }
}
