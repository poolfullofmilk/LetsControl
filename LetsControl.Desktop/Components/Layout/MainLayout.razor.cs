using LetsControl.Data.Enums;
using LetsControl.Data.Helpers;
using LetsControl.Desktop.Components.Shared.Dialogs;
using LetsControl.Desktop.Interop;
using LetsControl.Services.Session;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsControl.Desktop.Components.Layout;

public partial class MainLayout : IDisposable
{
    [Inject]
    public required Sharing Sharing { get; set; }

    [Inject]
    public required Controlling Controlling { get; set; }

    [Inject]
    public required IDialogService DialogService { get; set; }

    [Inject]
    public required ISnackbar Snackbar { get; set; }

    private SelfHealingBoundary? _errorBoundary;
    private MudMenu? _moreMenu;

    // What Runs Now, Said In The App Bar
    private string? SessionText =>
        Sharing.State == ShareState.Live ? "Sharing Your Screen"
        : Controlling.State != ControlState.Live ? null
        : Controlling.ControlAllowed ? "Controlling Their Screen"
        : "Viewing Their Screen";

    protected override void OnInitialized()
    {
        Sharing.Changed += OnChanged;
        Controlling.Changed += OnChanged;
        Sharing.Said += OnSaid;
        Controlling.Said += OnSaid;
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

    private Task OpenMoreAsync()
    {
        // A MudBlazor Button Keeps Its Press From The Activator
        return _moreMenu?.ToggleMenuAsync(EventArgs.Empty) ?? Task.CompletedTask;
    }

    private static void OpenLogs()
    {
        Explorer.OpenFolder(AppInfo.LogsDirectory);
    }

    private async Task ShowAboutAsync()
    {
        await DialogService.ShowAsync<AboutDialog>(
            (string?)null,
            new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true }
        );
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
