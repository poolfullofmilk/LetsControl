using System.Diagnostics;
using LetsControl.Data.Helpers;
using Microsoft.AspNetCore.Components;

namespace LetsControl.Desktop.Components.Shared.Common;

public partial class Elapsed : IDisposable
{
    // A Stopwatch Timestamp, So Changing The Clock Changes Nothing
    [Parameter]
    public long Since { get; set; }

    private Timer? _clock;

    private string Text => Formatter.FormatDuration(Stopwatch.GetElapsedTime(Since));

    protected override void OnInitialized()
    {
        // Counts Up Each Second, Only This Text Renders Again
        _clock = new Timer(_ => InvokeAsync(StateHasChanged), null, 1000, 1000);
    }

    public void Dispose()
    {
        _clock?.Dispose();
        GC.SuppressFinalize(this);
    }
}
