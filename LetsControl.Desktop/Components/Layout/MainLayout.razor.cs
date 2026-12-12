using System.Windows;
using LetsControl.Data.Enums;
using LetsControl.Services.Session;
using LetsControl.Services.Storage;
using LetsShared.Desktop.Components;
using LetsShared.Desktop.Updates;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsControl.Desktop.Components.Layout;

public partial class MainLayout : IDisposable
{
    // Once A Run, Not For A Replaced Page
    private static bool s_started;

    // Found Once A Run, Kept Through A New Page
    private static ReleaseInfo? s_availableUpdate;

    [Inject]
    public required Sharing Sharing { get; set; }

    [Inject]
    public required Controlling Controlling { get; set; }

    [Inject]
    public required IDialogService DialogService { get; set; }

    [Inject]
    public required ISnackbar Snackbar { get; set; }

    // What Runs Now, Said In The App Bar
    private string? SessionText =>
        Sharing.State == ShareState.Live ? "Sharing Your Screen"
        : Controlling.State != ControlState.Live ? null
        : Controlling.ControlAllowed ? "Controlling Their Screen"
        : "Viewing Their Screen";

    // The Window Knows When A Session Runs
    private static MainWindow AppWindow => (MainWindow)Application.Current.MainWindow;

    protected override void OnInitialized()
    {
        Sharing.Changed += OnChanged;
        Controlling.Changed += OnChanged;
        Sharing.Said += OnSaid;
        Controlling.Said += OnSaid;
    }

    protected override void OnAfterRender(bool firstRender)
    {
        if (!firstRender || s_started)
        {
            return;
        }

        s_started = true;
        _ = StartUpdatesAsync();

        // The Page Showed, So Older Exes Can Go
        _ = Task.Run(Updater.DeleteOtherVersions);
    }

    private async Task StartUpdatesAsync()
    {
        // What Changed Shows First, Then A Newer Release
        if (await Updater.FindChangesAsync(UserSettings.Load().SeenCommit) is { } changes)
        {
            (UserSettings.Load() with { SeenCommit = Updater.App.Commit }).Save();
            if (changes.Count > 0)
            {
                await ChangesDialog.ShowAsync(DialogService, changes);
            }
        }

        if (await Updater.CheckAsync() is not { } latest || latest.Version <= Updater.App.Version)
        {
            return;
        }

        // Offered At Start, Never Over A Session
        s_availableUpdate = latest;
        await InvokeAsync(StateHasChanged);
        if (!AppWindow.IsInSession)
        {
            await OfferUpdateAsync(DialogService, Snackbar, latest);
        }
    }

    private async Task OfferByHandAsync(ReleaseInfo release)
    {
        s_availableUpdate = release;
        await OfferUpdateAsync(DialogService, Snackbar, release);
    }

    internal static Task OfferUpdateAsync(
        IDialogService dialogs,
        ISnackbar snackbar,
        ReleaseInfo release
    )
    {
        return UpdateDialog.OfferAsync(dialogs, release, (latest, progress) =>
            InstallAsync(snackbar, latest, progress)
        );
    }

    private static async Task<bool> InstallAsync(
        ISnackbar snackbar,
        ReleaseInfo release,
        IProgress<(long Received, long Total)> progress
    )
    {
        // Restarting Ends A Session, Checked Before And After Downloading
        var path = AppWindow.IsInSession
            ? null
            : await Updater.DownloadNewestAsync(release, progress);
        if (path is null || AppWindow.IsInSession)
        {
            snackbar.Add("End the session first, updating restarts LetsControl", Severity.Warning);
            return false;
        }

        Updater.Launch(path);
        AppWindow.Close();
        return true;
    }

    private void OnChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    private void OnSaid(string text, NoticeLevel level)
    {
        var severity = level switch
        {
            NoticeLevel.Warning => Severity.Warning,
            NoticeLevel.Error => Severity.Error,
            _ => Severity.Info,
        };
        _ = InvokeAsync(() => Snackbar.Add(text, severity));
    }

    public void Dispose()
    {
        Sharing.Changed -= OnChanged;
        Controlling.Changed -= OnChanged;
        Sharing.Said -= OnSaid;
        Controlling.Said -= OnSaid;
        GC.SuppressFinalize(this);
    }
}
