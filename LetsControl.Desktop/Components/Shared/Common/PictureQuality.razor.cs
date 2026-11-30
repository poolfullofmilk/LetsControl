using LetsControl.Data.ViewModels;
using LetsControl.Services.Session;
using Microsoft.AspNetCore.Components;

namespace LetsControl.Desktop.Components.Shared.Common;

public partial class PictureQuality : IDisposable
{
    [Inject]
    public required Controlling Controlling { get; set; }

    private Timer? _clock;
    private PictureInfo? _picture;

    // Slow Network Fades Out Before It Goes, Like It Came
    private bool _leaving;

    private bool ShowsSlow => _picture?.Slow == true || _leaving;

    private string SlowClass => _leaving ? "ma-0 leave" : "ma-0 appear";

    // A Still Screen Sends Nothing New, Nothing Is Lost
    private string Text =>
        _picture is not { } picture ? "Measuring"
        : picture.Fps < 2 ? $"{picture.Width} × {picture.Height} · Still"
        : $"{picture.Width} × {picture.Height} · {picture.Fps} fps";

    protected override void OnInitialized()
    {
        // Read Four Times A Second Over The Last Second
        _clock = new Timer(_ => InvokeAsync(ReadAsync), null, 250, 250);
    }

    private async Task ReadAsync()
    {
        var wasSlow = _picture?.Slow == true;
        _picture = await Controlling.ReadPictureAsync() ?? _picture;
        if (wasSlow && _picture?.Slow != true)
        {
            _leaving = true;
            _ = Task.Delay(150)
                .ContinueWith(
                    _ =>
                        InvokeAsync(() =>
                        {
                            _leaving = false;
                            StateHasChanged();
                        }),
                    TaskScheduler.Default
                );
        }

        StateHasChanged();
    }

    public void Dispose()
    {
        _clock?.Dispose();
        GC.SuppressFinalize(this);
    }
}
