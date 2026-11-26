using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using LetsControl.Data.Enums;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;
using LetsControl.Services.Input;
using LetsControl.Services.Storage;
using Microsoft.JSInterop;
using NLog;

namespace LetsControl.Services.Session;

public sealed record SharedScreen(string Id, int Width, int Height);

public sealed class Sharing
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    // Unanswered, The Question Says No By Itself
    private static readonly TimeSpan s_askLimit = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_connectLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_retryAfter = TimeSpan.FromSeconds(10);

    // Every Half Hour The Sharer Confirms, Like Chrome Remote Desktop
    private static readonly TimeSpan s_checkEvery = CheckTime(TimeSpan.FromMinutes(30));
    private static readonly TimeSpan s_checkAnswerTime = CheckTime(TimeSpan.FromMinutes(1));

    private Task _running = Task.CompletedTask;
    private IJSRuntime? _page;
    private Peer? _peer;
    private TaskCompletionSource<ShareAnswer>? _answer;
    private TaskCompletionSource<string>? _ended;
    private TaskCompletionSource? _connected;
    private TaskCompletionSource? _retry;
    private TaskCompletionSource? _kept;

    public ShareState State { get; private set; }

    public string? Code { get; private set; }

    public bool ControlAllowed { get; private set; }

    public bool AskingToKeep { get; private set; }

    public DateTimeOffset? LiveSince { get; private set; }

    // The Monitor Being Shared, In Screen Pixels
    public ScreenBounds Screen { get; private set; }

    // Raised After Every Change Of State, Code Or Control
    public event Action? Changed;

    // A Line For The Snackbar, Shown By The Layout
    public event Action<string, NoticeLevel>? Said;

    // Captures Only Between The Sharer's Yes And The Session Starting
    public bool MayCapture => State == ShareState.Starting;

    public bool IsBusy => State is ShareState.Starting or ShareState.Live;

    public async Task RunAsync(IJSRuntime page, CancellationToken stop)
    {
        // Opened Again Quickly, A New Run Waits For The Old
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
        Changed?.Invoke();
    }

    [JSInvokable]
    public Task OnSignal(string signal)
    {
        return _peer?.SendAsync(new { kind = "signal", data = signal }) ?? Task.CompletedTask;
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
        Say("Pick a whole screen so they can help you", NoticeLevel.Warning);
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
                InputInjector.Apply(input, Screen);
            }
        }
        catch (JsonException)
        {
            // Not Input, Ignored
        }
    }

    private async Task ServeUntilStoppedAsync(IJSRuntime page, CancellationToken stop)
    {
        _page = page;
        using var self = DotNetObjectReference.Create(this);
        while (!stop.IsCancellationRequested)
        {
            var failed = false;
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
                // Relay Unreachable, Or Anything Unexpected: Logged, Then Retried
                failed = true;
                if (IsOffline(exception))
                {
                    s_logger.Warn(
                        $"Failed To Reach The Relay, {exception.GetBaseException().GetType().Name}"
                    );
                }
                else
                {
                    s_logger.Error(exception, "Failed To Share");
                }
            }
            finally
            {
                await EndAsync();
            }

            if (failed && !stop.IsCancellationRequested)
            {
                Set(ShareState.Offline);
                _retry = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await Task.WhenAny(_retry.Task, Task.Delay(s_retryAfter, stop));
            }
        }

        Set(ShareState.Off);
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
            // The Code Expired, Or Its Helper Left Before Proving It
            return;
        }
        catch (WrongCodeException)
        {
            // One Guess Per Code, A Guesser Never Gets A Second
            s_logger.Warn("Refused A Wrong Code");
            Say("Someone entered a wrong code, so you have a new one", NoticeLevel.Warning);
            return;
        }

        _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = ForwardSignalsAsync(peer, _ended, stop);
        var answer = await AskAsync(stop);
        if (answer == ShareAnswer.Deny)
        {
            if (!_ended.Task.IsCompleted)
            {
                await peer.SendAsync(new { kind = "answer", allowed = false }, stop);
            }

            return;
        }

        ControlAllowed = answer == ShareAnswer.Control;
        await peer.SendAsync(
            new
            {
                kind = "answer",
                allowed = true,
                control = ControlAllowed,
            },
            stop
        );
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
            // The Page Could Not Capture Or Offer, A Code Follows
            s_logger.Error(exception, "Failed To Share");
            Say("Could not share your screen, try again", NoticeLevel.Error);
            return;
        }

        if (shared is null)
        {
            Say("Nothing was shared", NoticeLevel.Info);
            return;
        }

        Screen = ScreenMap.Find(shared.Id, shared.Width, shared.Height);
        s_logger.Info($"Shared {shared.Id} At {shared.Width} x {shared.Height}, {Screen}");

        // Connected Within Half A Minute, Or Not At All
        var connecting = await Task.WhenAny(
            _connected.Task,
            _ended.Task,
            Task.Delay(s_connectLimit, stop)
        );
        stop.ThrowIfCancellationRequested();
        if (connecting != _connected.Task)
        {
            // Closing The Window Meanwhile Needs No Message
            if (_ended.Task is not { IsCompletedSuccessfully: true, Result: "stopped" })
            {
                Say(
                    _ended.Task.IsCompleted
                        ? "They left before the session started"
                        : "Could not connect, check the internet on both PCs",
                    NoticeLevel.Warning
                );
            }

            return;
        }

        // The Relay Link Stays Open, Late Candidates Still Pass
        LiveSince = DateTimeOffset.Now;
        Set(ShareState.Live);
        var reason = await WatchAsync(stop);
        s_logger.Info($"Ended The Session, {reason}");
        var (text, level) = reason switch
        {
            "stopped" => ("You stopped sharing", NoticeLevel.Info),
            "unanswered" => ("Sharing stopped, nobody said to keep going", NoticeLevel.Info),
            "lost" => ("Lost the connection, check the internet on both PCs", NoticeLevel.Warning),
            _ => ("They disconnected", NoticeLevel.Info),
        };
        Say(text, level);
    }

    private async Task<ShareAnswer> AskAsync(CancellationToken stop)
    {
        // The Page Asks, The Window Comes Forward For It
        _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Set(ShareState.Asking);
        var answered = await Task.WhenAny(_answer.Task, _ended!.Task, Task.Delay(s_askLimit, stop));
        if (answered == _ended.Task)
        {
            Say("They left before you answered", NoticeLevel.Info);
        }

        _answer.TrySetResult(ShareAnswer.Deny);
        return await _answer.Task;
    }

    private async Task<string> WatchAsync(CancellationToken stop)
    {
        // Either Side Stopping, Or Keep Sharing Left Unanswered
        var ended = _ended!.Task;
        while (true)
        {
            // The Page Gone Ends It Quietly, Never As Unanswered
            var waited = await Task.WhenAny(ended, Task.Delay(s_checkEvery, stop));
            stop.ThrowIfCancellationRequested();
            if (waited == ended)
            {
                return await ended;
            }

            _kept = new(TaskCreationOptions.RunContinuationsAsynchronously);
            AskingToKeep = true;
            Changed?.Invoke();
            var checking = await Task.WhenAny(
                _kept.Task,
                ended,
                Task.Delay(s_checkAnswerTime, stop)
            );
            AskingToKeep = false;
            Changed?.Invoke();
            stop.ThrowIfCancellationRequested();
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
                    message.GetProperty("kind").GetString() == "signal"
                    && message.GetProperty("data").GetString() is { } signal
                )
                {
                    await CallAsync("letsControl.signal", signal);
                }
            }
        }
        catch (Exception exception)
        {
            // Gone Before It Runs, Or The Relay Restarting Mid Session
            s_logger.Debug($"Stopped Forwarding Signals, {exception.GetType().Name}");
            if (State != ShareState.Live)
            {
                ended.TrySetResult("left");
            }
        }
    }

    private async Task EndAsync()
    {
        if (IsBusy)
        {
            await CallAsync("letsControl.stop");
        }

        InputInjector.ReleaseAll();
        _peer = null;
        Code = null;
        ControlAllowed = false;
        AskingToKeep = false;
        LiveSince = null;
        Set(ShareState.Connecting);
    }

    private async Task CallAsync(string function, params object?[] arguments)
    {
        if (_page is not null)
        {
            await _page.CallAsync(function, arguments);
        }
    }

    private void Say(string text, NoticeLevel level)
    {
        // What The Person Saw, So A Report Can Be Answered
        s_logger.Info($"Said \"{text}\"");
        Said?.Invoke(text, level);
    }

    private void Set(ShareState state)
    {
        State = state;
        Changed?.Invoke();
    }

    private static TimeSpan CheckTime(TimeSpan normal)
    {
#if DEBUG
        // Tests Shorten The Half Hour Check To Seconds
        if (
            int.TryParse(
                Environment.GetEnvironmentVariable("LETSCONTROL_CHECK_SECONDS"),
                out var seconds
            )
        )
        {
            return TimeSpan.FromSeconds(seconds);
        }
#endif
        return normal;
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
                or TooManyTriesException
                or OperationCanceledException;
    }
}
