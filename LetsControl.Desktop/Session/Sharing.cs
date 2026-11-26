using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using System.Windows;
using LetsControl.Desktop.Helpers;
using LetsControl.Desktop.Interop;
using Microsoft.JSInterop;
using MudBlazor;
using NLog;

namespace LetsControl.Desktop.Session;

public enum ShareState
{
    Off,
    Connecting,
    Offline,
    Waiting,
    Asking,
    Starting,
    Live,
}

public enum ShareAnswer
{
    Deny,
    ViewOnly,
    Control,
}

// The Screen The Page Captured, As Chromium Names And Sizes It
public sealed record SharedScreen(string Id, int Width, int Height);

// The Sharer's Side: A Code, Their Yes, Then The Screen Until Someone Stops
public sealed class Sharing
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    // Unanswered, The Question Says No By Itself
    private static readonly TimeSpan s_askLimit = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_connectLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_retryAfter = TimeSpan.FromSeconds(10);

    // Every Half Hour The Sharer Says Whether To Go On, Like Chrome Remote Desktop
    private static readonly TimeSpan s_checkEvery = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_checkAnswerTime = TimeSpan.FromMinutes(1);

    private Task _running = Task.CompletedTask;
    private IJSRuntime? _page;
    private Peer? _peer;
    private ScreenBounds _screen;
    private SessionBar? _bar;
    private TaskCompletionSource<ShareAnswer>? _answer;
    private TaskCompletionSource<string>? _ended;
    private TaskCompletionSource? _connected;
    private TaskCompletionSource? _retry;
    private TaskCompletionSource? _kept;

    public ShareState State { get; private set; }

    public string? Code { get; private set; }

    public bool ControlAllowed { get; private set; }

    public DateTimeOffset? LiveSince { get; private set; }

    // Raised After Every Change Of State, Code Or Control
    public event Action? Changed;

    // A Line For The Snackbar, Shown By The Layout
    public event Action<string, Severity>? Said;

    // Captures Only Between The Sharer's Yes And The Session Starting
    public bool MayCapture => State == ShareState.Starting;

    public bool IsBusy => State is ShareState.Starting or ShareState.Live;

    public async Task RunAsync(IJSRuntime page, CancellationToken stop)
    {
        // Runs While Allow Control Is Open, A Fresh Code After Every Session;
        // Left And Opened Again Quickly, The New Run Waits For The Old One To Finish
        var previous = _running;
        var running = new TaskCompletionSource();
        _running = running.Task;
        await previous;
        try
        {
            await ServeUntilStoppedAsync(page, stop);
        }
        finally
        {
            running.SetResult();
        }
    }

    private async Task ServeUntilStoppedAsync(IJSRuntime page, CancellationToken stop)
    {
        _page = page;
        using var self = DotNetObjectReference.Create(this);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await ServeAsync(self, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // The Page Closed
            }
            catch (Exception exception)
            {
                // The Relay Unreachable, Or Anything Unexpected: Logged, Then Tried Again
                if (IsOffline(exception))
                {
                    s_logger.Warn($"Relay Unreachable, {exception.GetType().Name}: {exception.Message}");
                }
                else
                {
                    s_logger.Error(exception, "Failed To Share");
                }

                Code = null;
                Set(ShareState.Offline);
                _retry = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await Task.WhenAny(_retry.Task, Task.Delay(s_retryAfter, stop));
            }
            finally
            {
                await EndAsync();
            }
        }

        Code = null;
        Set(ShareState.Off);
    }

    public void Answer(ShareAnswer answer)
    {
        _answer?.TrySetResult(answer);
    }

    public void TryAgain()
    {
        _retry?.TrySetResult();
    }

    public void KeepSharing()
    {
        _kept?.TrySetResult();
    }

    public async Task StopAsync()
    {
        _answer?.TrySetResult(ShareAnswer.Deny);
        if (IsBusy)
        {
            // Goodbye Goes Out Before The Session Ends
            await CallAsync("letsControl.stop");
            _ended?.TrySetResult("stopped");
        }
    }

    public async Task SetControlAsync(bool allowed)
    {
        if (State != ShareState.Live || allowed == ControlAllowed)
        {
            return;
        }

        ControlAllowed = allowed;
        if (!allowed)
        {
            InputInjector.ReleaseAll();
        }

        s_logger.Info(allowed ? "Allowed Control" : "Took Back Control");
        await CallAsync("letsControl.setControl", allowed);
        Notify();
    }

    [JSInvokable]
    public Task OnSignal(string signal)
    {
        return _peer?.SendAsync(new { t = "signal", d = signal }) ?? Task.CompletedTask;
    }

    [JSInvokable]
    public void OnConnected()
    {
        _connected?.TrySetResult();
    }

    [JSInvokable]
    public void OnEnded(string reason)
    {
        _ended?.TrySetResult(reason);
    }

    [JSInvokable]
    public void OnWindowPicked()
    {
        Said?.Invoke("Pick a whole screen so they can help you", Severity.Warning);
    }

    [JSInvokable]
    public void OnInput(string message)
    {
        // The Sharer Decides, Whatever The Helper's Page Claims
        if (State != ShareState.Live || !ControlAllowed)
        {
            return;
        }

        try
        {
            if (JsonSerializer.Deserialize<RemoteInput>(message, s_json) is { } input)
            {
                InputInjector.Apply(input, _screen);
            }
        }
        catch (JsonException)
        {
            // Not Input, Ignored
        }
    }

    private async Task ServeAsync(DotNetObjectReference<Sharing> self, CancellationToken stop)
    {
        Set(ShareState.Connecting);
        await using var peer = await Peer.HostAsync(UserSettings.Load().ServerUri, stop);
        Code = SessionCode.Create(peer.Room);
        Set(ShareState.Waiting);
        try
        {
            await peer.WaitForHelperAsync(stop);
            await peer.VerifyAsync(Code, isSharer: true, stop);
        }
        catch (RelayClosedException)
        {
            // The Code Expired, Or Its Helper Left Before Proving It, A New One Follows
            return;
        }
        catch (WrongCodeException)
        {
            // One Guess Per Code, So Someone Guessing Never Gets A Second
            s_logger.Warn("Someone Entered A Wrong Code");
            Said?.Invoke("Someone entered a wrong code, so you have a new one", Severity.Warning);
            return;
        }

        _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var signals = ForwardSignalsAsync(peer, _ended, stop);
        var answer = await AskAsync(stop);
        if (answer == ShareAnswer.Deny)
        {
            if (!_ended.Task.IsCompleted)
            {
                await peer.SendAsync(new { t = "answer", allowed = false }, stop);
            }

            return;
        }

        ControlAllowed = answer == ShareAnswer.Control;
        await peer.SendAsync(new { t = "answer", allowed = true, control = ControlAllowed }, stop);
        s_logger.Info(ControlAllowed ? "Allowed A Helper To Control" : "Allowed A Helper To View");
        _peer = peer;
        _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Set(ShareState.Starting);
        SharedScreen? shared;
        try
        {
            shared = await _page!.InvokeAsync<SharedScreen?>(
                "letsControl.share",
                stop,
                self,
                peer.IceServers
            );
        }
        catch (JSException exception)
        {
            // The Page Could Not Capture Or Offer, A Fresh Code Follows
            s_logger.Error(exception, "Failed To Share");
            Said?.Invoke("Could not share your screen, try again", Severity.Error);
            return;
        }

        if (shared is null)
        {
            Said?.Invoke("Nothing was shared", Severity.Info);
            return;
        }

        _screen = ScreenMap.Find(shared.Id, shared.Width, shared.Height);
        s_logger.Info($"Sharing {shared.Id} At {shared.Width} x {shared.Height}, {_screen.Device}");

        // Connected Within Half A Minute, Or Not At All
        var connecting = await Task.WhenAny(
            _connected.Task,
            _ended.Task,
            Task.Delay(s_connectLimit, stop)
        );
        if (connecting != _connected.Task)
        {
            Said?.Invoke(
                _ended.Task.IsCompleted
                    ? "They left before the session started"
                    : "Could not connect, check the internet on both PCs",
                Severity.Warning
            );
            return;
        }

        // Live, The Relay Steps Out And The Two PCs Talk Directly
        LiveSince = DateTimeOffset.Now;
        Set(ShareState.Live);
        _peer = null;
        await peer.DisposeAsync();
        await signals;
        ShowBar();
        var reason = await WatchAsync(stop);
        s_logger.Info($"Session Ended, {reason}");
        Said?.Invoke(
            reason switch
            {
                "stopped" => "You stopped sharing",
                "unanswered" => "Sharing stopped, nobody said to keep going",
                _ => "The session ended",
            },
            Severity.Info
        );
    }

    private async Task<ShareAnswer> AskAsync(CancellationToken stop)
    {
        // The Page Shows The Question, The Window Comes Forward For It
        _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Set(ShareState.Asking);
        (Application.Current.MainWindow as MainWindow)?.ShowInFront();
        var answered = await Task.WhenAny(_answer.Task, _ended!.Task, Task.Delay(s_askLimit, stop));
        if (answered == _ended.Task)
        {
            Said?.Invoke("They left before you answered", Severity.Info);
        }

        _answer.TrySetResult(ShareAnswer.Deny);
        return await _answer.Task;
    }

    private async Task<string> WatchAsync(CancellationToken stop)
    {
        // Ends On A Stop From Either Side, Or Half An Hour Without A Keep Sharing
        var ended = _ended!.Task;
        while (true)
        {
            if (await Task.WhenAny(ended, Task.Delay(s_checkEvery, stop)) == ended)
            {
                return await ended;
            }

            _kept = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _bar?.AskToKeep();
            var checking = await Task.WhenAny(_kept.Task, ended, Task.Delay(s_checkAnswerTime, stop));
            _bar?.StopAsking();
            if (checking == ended)
            {
                return await ended;
            }

            if (checking != _kept.Task)
            {
                await CallAsync("letsControl.stop");
                return "unanswered";
            }
        }
    }

    private async Task ForwardSignalsAsync(
        Peer peer,
        TaskCompletionSource<string> ended,
        CancellationToken stop
    )
    {
        // What The Helper's Page Sends Reaches This Page In Order
        try
        {
            while (true)
            {
                var message = await peer.ReceiveAsync(stop);
                if (
                    message.GetProperty("t").GetString() == "signal"
                    && message.GetProperty("d").GetString() is { } signal
                )
                {
                    await CallAsync("letsControl.signal", signal);
                }
            }
        }
        catch (Exception exception)
        {
            // Whatever Stopped It, Before The Session Runs The Helper Is Gone
            s_logger.Debug($"Stopped Forwarding Signals, {exception.GetType().Name}");
            if (State != ShareState.Live)
            {
                ended.TrySetResult("left");
            }
        }
    }

    private async Task EndAsync()
    {
        var wasLive = State == ShareState.Live;
        if (IsBusy)
        {
            await CallAsync("letsControl.stop");
        }

        InputInjector.ReleaseAll();
        _bar?.Close();
        _bar = null;
        _peer = null;
        ControlAllowed = false;
        LiveSince = null;
        if (wasLive)
        {
            (Application.Current.MainWindow as MainWindow)?.ShowInFront();
        }
    }

    private void ShowBar()
    {
        // A Frame And A Bar On The Shared Screen, Out Of The Picture The Helper Sees
        _bar = new SessionBar(_screen, StopAsync, SetControlAsync, KeepSharing);
        _bar.Update(ControlAllowed);
        if (Application.Current.MainWindow is MainWindow window)
        {
            SessionBar.HideBrowserNotice(window.BrowserProcessId);
            window.WindowState = WindowState.Minimized;
        }
    }

    private async Task CallAsync(string function, params object?[] arguments)
    {
        if (_page is not null)
        {
            await _page.CallAsync(function, arguments);
        }
    }

    private void Set(ShareState state)
    {
        State = state;
        Notify();
    }

    private void Notify()
    {
        _bar?.Update(ControlAllowed);
        Changed?.Invoke();
    }

    private static bool IsOffline(Exception exception)
    {
        return exception
            is WebSocketException
                or HttpRequestException
                or IOException
                or InvalidDataException
                or JsonException
                or KeyNotFoundException
                or RelayClosedException
                or InsecureServerException
                or OperationCanceledException;
    }
}
