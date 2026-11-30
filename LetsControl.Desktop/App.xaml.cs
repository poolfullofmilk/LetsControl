using System.Runtime.CompilerServices;
using System.Windows;
using LetsControl.Data.Helpers;
using LetsControl.Desktop.Theming;
using LetsControl.Services.Session;
using LetsControl.Services.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using MudBlazor;
using MudBlazor.Services;
using NLog;

namespace LetsControl.Desktop;

public partial class App : Application
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    private EventWaitHandle? _showSignal;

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
                AppInfo.SignalName("Show"),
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

        // Each Release Unpacks Itself, The Old Copies Go
        _ = Task.Run(OldUnpacks.Remove);
        s_logger.Info(
            $"Started {AppInfo.DisplayName} {AppInfo.VersionText} On {AppInfo.WindowsText}, .NET {Environment.Version}{(AppInfo.SandboxRoot is null ? "" : ", Sandboxed")}"
        );

        var services = new ServiceCollection();
        services.AddWpfBlazorWebView();
#if DEBUG
        services.AddBlazorWebViewDeveloperTools();
#endif
        services.AddMudServices(configuration =>
        {
            // Snackbar Defaults Are Not Rounded, LetsControl Uses Rounded
            configuration.SnackbarConfiguration.ShowCloseIcon = false;
            configuration.SnackbarConfiguration.SuccessIcon = Icons.Material.Rounded.CheckCircle;
            configuration.SnackbarConfiguration.WarningIcon = Icons.Material.Rounded.Warning;
            configuration.SnackbarConfiguration.InfoIcon = AppTheme.InfoIcon;
            configuration.SnackbarConfiguration.ErrorIcon = Icons.Material.Rounded.Error;
            configuration.SnackbarConfiguration.PositionClass = Defaults
                .Classes
                .Position
                .BottomRight;

            // Slightly See-Through With A Quick Fade
            configuration.SnackbarConfiguration.MaximumOpacity = 90;
            configuration.SnackbarConfiguration.ShowTransitionDuration = 150;
            configuration.SnackbarConfiguration.HideTransitionDuration = 150;
        });

        var sharing = new Sharing();
        var controlling = new Controlling();
        services.AddSingleton(sharing);
        services.AddSingleton(controlling);

        var window = new MainWindow(services.BuildServiceProvider(), sharing, controlling);
        MainWindow = window;
        ThreadPool.RegisterWaitForSingleObject(
            _showSignal,
            (_, _) => Dispatcher.InvokeAsync(window.ShowInFront),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false
        );
        window.Show();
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
