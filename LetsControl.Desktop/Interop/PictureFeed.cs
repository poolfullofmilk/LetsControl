using System.Diagnostics;
using System.Windows.Threading;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;
using LetsControl.Services.Picture;
using Microsoft.Web.WebView2.Core;
using NLog;

namespace LetsControl.Desktop.Interop;

public sealed unsafe class PictureFeed(
    Func<CoreWebView2?> browser,
    Dispatcher dispatcher,
    Action lost
) : IDisposable
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    // Three Slots, Each A Busy Byte Then The NV12 Picture
    private const int Slots = 3;
    private const int HeaderSize = 64;

    // A Slot Never Freed Counts As Free After This
    private static readonly long s_stuck = Stopwatch.Frequency / 2;

    private readonly Lock _lock = new();
    private CoreWebView2SharedBuffer[] _buffers = [];
    private nint[] _slots = [];
    private long[] _givenAt = [];
    private ScreenCapture? _capture;
    private ScreenBounds _screen;
    private bool _running;
    private int _width;
    private int _height;
    private int _next;
    private int _filling = -1;
    private int _rate;
    private bool _allocating;
    private readonly Queue<long> _restarts = [];

    // A Still Screen Is Told To Sharpen, Three Times At Most
    private const int StillTells = 3;
    private DispatcherTimer? _still;
    private int _stillTold;

    public void Run(ScreenBounds screen)
    {
        if (_running && screen == _screen)
        {
            return;
        }

        _screen = screen;
        _rate = PictureRate.For(screen.RefreshRate);
        try
        {
            // The Device Lasts, Pause And Switch Only Restart The Session
            _capture ??= new ScreenCapture(Take, Given, () => dispatcher.BeginInvoke(Restart));
            _capture.Start(screen, _rate);
            _running = true;
        }
        catch (Exception exception)
        {
            // Nothing To Send, The Session Ends And Says Why
            s_logger.Error($"Failed To Capture {screen.Device}, {exception.GetType().Name}");
            _running = false;
            lost();
        }
    }

    public void Pause()
    {
        // The Slots Stay, The Same Screen Resumes Into Them
        _running = false;
        _capture?.StopCapture();
    }

    public void Stop()
    {
        Pause();
        lock (_lock)
        {
            Release();
        }
    }

    private void Restart()
    {
        if (!_running)
        {
            return;
        }

        // A Driver Reset Or Lost Monitor Restarts, Three A Minute
        var now = Environment.TickCount64;
        while (_restarts.TryPeek(out var first) && now - first > 60_000)
        {
            _restarts.Dequeue();
        }

        _restarts.Enqueue(now);
        s_logger.Warn($"Restarted Capturing {_screen.Device}");
        _capture?.Dispose();
        _capture = null;
        _running = false;
        if (_restarts.Count > 3)
        {
            Stop();
            lost();
            return;
        }

        Run(_screen);
    }

    private nint Take(int width, int height)
    {
        lock (_lock)
        {
            // One Capture Thread, The Last Frame Is Done
            _filling = -1;

            // A New Size Gets New Slots, Frames Wait Meanwhile
            if (width != _width || height != _height)
            {
                if (!_allocating)
                {
                    _allocating = true;
                    dispatcher.BeginInvoke(() => Allocate(width, height));
                }

                return 0;
            }

            // A Slot The Page Has Read, Else The Frame Drops
            var now = Stopwatch.GetTimestamp();
            for (var step = 0; step < Slots; step++)
            {
                var slot = (_next + step) % Slots;
                var bytes = (byte*)_slots[slot];
                if (Volatile.Read(ref *bytes) == 0 || now - _givenAt[slot] > s_stuck)
                {
                    _filling = slot;
                    return (nint)(bytes + HeaderSize);
                }
            }

            return 0;
        }
    }

    private void Given()
    {
        int slot;
        int rate;
        lock (_lock)
        {
            slot = _filling;
            if (slot < 0 || slot >= _slots.Length)
            {
                return;
            }

            Volatile.Write(ref *(byte*)_slots[slot], 1);
            _givenAt[slot] = Stopwatch.GetTimestamp();
            _next = (slot + 1) % Slots;
            _filling = -1;
            rate = _rate;
        }

        // A Plain Message, Lighter Than Running A Script
        dispatcher.BeginInvoke(() =>
        {
            browser()?.PostWebMessageAsString($"frame:{slot}:{rate}");
            Still();
        });
    }

    private void Still()
    {
        // The Page Is Minimised, Its Own Timers Wait A Second
        _stillTold = 0;
        _still ??= new DispatcherTimer(
            TimeSpan.FromMilliseconds(150),
            DispatcherPriority.Normal,
            (_, _) =>
            {
                if (!_running || ++_stillTold > StillTells)
                {
                    _still?.Stop();
                    return;
                }

                browser()?.PostWebMessageAsString("still");
            },
            dispatcher
        );
        _still.Stop();
        _still.Start();
    }

    private void Allocate(int width, int height)
    {
        lock (_lock)
        {
            if (!_running || browser() is not { } page)
            {
                _allocating = false;
                return;
            }

            // A Frame Still Being Written Keeps Its Slots A Moment
            if (_filling >= 0)
            {
                _ = Task.Delay(15)
                    .ContinueWith(
                        _ => dispatcher.BeginInvoke(() => Allocate(width, height)),
                        TaskScheduler.Default
                    );
                return;
            }

            _allocating = false;
            Release();

            // Shared With The Page Once, Reused For Every Frame
            var size = (ulong)(HeaderSize + width * height * 3 / 2);
            var buffers = new List<CoreWebView2SharedBuffer>(Slots);
            try
            {
                for (var slot = 0; slot < Slots; slot++)
                {
                    buffers.Add(page.Environment.CreateSharedBuffer(size));
                    page.PostSharedBufferToScript(
                        buffers[slot],
                        CoreWebView2SharedBufferAccess.ReadWrite,
                        $$"""{"index":{{slot}},"width":{{width}},"height":{{height}}}"""
                    );
                }
            }
            catch (Exception exception)
            {
                // No Memory For The Picture, The Session Ends
                s_logger.Error($"Failed To Share The Picture Slots, {exception.GetType().Name}");
                buffers.ForEach(buffer => buffer.Dispose());
                _running = false;
                dispatcher.BeginInvoke(lost);
                return;
            }

            // Read Here, The Capture Thread May Not Touch The Buffers
            _buffers = [.. buffers];
            _slots = [.. _buffers.Select(buffer => buffer.Buffer)];
            _givenAt = new long[Slots];
            (_width, _height, _next) = (width, height, 0);
            s_logger.Info($"Shared The Picture Slots At {width} x {height}");
        }
    }

    private void Release()
    {
        foreach (var buffer in _buffers)
        {
            buffer.Dispose();
        }

        (_buffers, _slots, _givenAt, _width, _height, _filling) = ([], [], [], 0, 0, -1);
    }

    public void Dispose()
    {
        _still?.Stop();
        Stop();
        _capture?.Dispose();
        _capture = null;
        GC.SuppressFinalize(this);
    }
}
