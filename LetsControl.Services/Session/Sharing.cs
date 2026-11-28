using System.Diagnostics;
using System.Globalization;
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

    // A Lost Connection Gets This Long To Come Back
    private static readonly TimeSpan s_resumeLimit = TimeSpan.FromSeconds(30);

    // Your Own Mouse Holds Theirs Back This Long
    private static readonly TimeSpan s_yourTurn = TimeSpan.FromSeconds(1);

    // A Request For Control Shows On The Bar This Long
    private static readonly TimeSpan s_askShown = TimeSpan.FromMinutes(1);

    // Every Half Hour The Sharer Confirms, Like Chrome Remote Desktop
    private static readonly TimeSpan s_checkEvery = CheckTime(TimeSpan.FromMinutes(30));
    private static readonly TimeSpan s_checkAnswerTime = CheckTime(TimeSpan.FromMinutes(1));

    private Task _running = Task.CompletedTask;
    private IJSRuntime? _page;
    private CancellationToken _stop;
    private Peer? _peer;
    private TaskCompletionSource<ShareAnswer>? _answer;
    private TaskCompletionSource<string>? _ended;
    private TaskCompletionSource? _connected;
    private TaskCompletionSource? _retry;
    private TaskCompletionSource? _kept;
    private string? _notice;
    private bool _locked;
    private bool _onDefault = true;
    private bool _resuming;
    private bool _partnerLeft;
    private bool _switching;
    private long _yoursUntil;
    private long _askedAt;

    public ShareState State { get; private set; }

    public string? Code { get; private set; }

    public bool ControlAllowed { get; private set; }

    public bool AskingToKeep { get; private set; }

    // No Frames Leave While Paused, Whatever The Helper's Page Does
    public bool Paused { get; private set; }

    // The Picture's Link Dropped And Has Not Come Back Yet
    public bool Reconnecting { get; private set; }

    public bool AskedForControl =>
        _askedAt != 0 && !ControlAllowed && Stopwatch.GetElapsedTime(_askedAt) < s_askShown;

    // When Sharing Started, On The Stopwatch's Clock
    public long LiveSince { get; private set; }

    // The Monitor Being Shared, In Screen Pixels
    public ScreenBounds Screen { get; private set; }

    // Raised After Every Change Of State, Code Or Control
    public event Action? Changed;

    // A Line For The Snackbar, Shown By The Layout
    public event Action<string, NoticeLevel>? Said;

    // The Pixel The Helper's Pointer Will Reach, Clicking Or Not
    public event Action<int, int, bool>? Pointing;

    // Where The Helper Points While Only Watching
    public event Action<int, int>? PointerShown;

    public event Action? PointerHidden;

    // Captures Only Between The Sharer's Yes And The Session Starting
    public bool MayCapture =>
        (State == ShareState.Starting && _ended?.Task.IsCompleted != true) || _switching;

    public bool IsBusy => State is ShareState.Starting or ShareState.Live;

    private bool IsYourTurn => Stopwatch.GetTimestamp() < _yoursUntil;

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
            await SayGoodbyeAsync(null);
            _ended?.TrySetResult("stopped");
        }
    }

    public async Task LeaveAsync()
    {
        // The Page Gone Mid Session, Their App Still Hears Goodbye
        if (IsBusy && _peer is { } peer)
        {
            await TellQuietlyAsync(peer, new { kind = "bye" });
        }
    }

    public async Task SetControlAsync(bool allowed)
    {
        if (State != ShareState.Live || allowed == ControlAllowed)
        {
            return;
        }

        ControlAllowed = allowed;
        _askedAt = 0;
        PointerHidden?.Invoke();
        if (!allowed)
        {
            InputInjector.ReleaseAll();
        }

        s_logger.Info(allowed ? "Allowed Control" : "Took Back Control");
        await CallAsync("letsControl.setControl", allowed);
        Changed?.Invoke();
    }

    public async Task SetPausedAsync(bool paused)
    {
        if (State != ShareState.Live || paused == Paused)
        {
            return;
        }

        // Paused Here First, So Nothing They Send Lands Meanwhile
        Paused = paused;
        if (paused)
        {
            InputInjector.ReleaseAll();
            PointerHidden?.Invoke();
        }

        s_logger.Info(paused ? "Paused Sharing" : "Resumed Sharing");
        await CallAsync("letsControl.setPaused", paused);
        Changed?.Invoke();
    }

    public async Task SwitchScreenAsync()
    {
        if (State != ShareState.Live || _switching || _page is null)
        {
            return;
        }

        // Chromium's Picker Again, The Old Screen Stays Until Then
        _switching = true;
        try
        {
            if (
                await _page.InvokeAsync<SharedScreen?>("letsControl.switchScreen", _stop) is
                { } shared
            )
            {
                InputInjector.ReleaseAll();
                if (!Map(shared))
                {
                    await StopAsync();
                }
            }
        }
        catch (JSException exception)
        {
            s_logger.Error(exception, "Failed To Switch Screens");
            Say("Could not share your screen, try again", NoticeLevel.Error);
        }
        finally
        {
            _switching = false;
        }
    }

    public async Task RemapAsync()
    {
        // The Screen Changed Size Or Place, So Clicks Follow It
        if (State != ShareState.Live || _page is null)
        {
            return;
        }

        try
        {
            if (await _page.InvokeAsync<SharedScreen?>("letsControl.size", _stop) is { } shared)
            {
                InputInjector.ReleaseAll();
                if (!Map(shared))
                {
                    await StopAsync();
                }
            }
        }
        catch (JSException exception)
        {
            s_logger.Error(exception, "Failed To Measure The Screen");
        }
    }

    public void OnSharerInput()
    {
        // Your Own Mouse Always Comes First
        var now = Stopwatch.GetTimestamp();
        if (now >= _yoursUntil)
        {
            InputInjector.ReleaseAll();
        }

        _yoursUntil = now + (long)(s_yourTurn.TotalSeconds * Stopwatch.Frequency);
    }

    public async Task SetLockedAsync(bool locked)
    {
        _locked = locked;
        await TellNoticeAsync();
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
        if (Reconnecting)
        {
            Reconnecting = false;
            Changed?.Invoke();
            _ = TellStateAgainAsync();
        }
    }

    [JSInvokable]
    public void OnDropped()
    {
        // Their Link Went Quiet, Nothing They Held Stays Down
        if (State == ShareState.Live)
        {
            InputInjector.ReleaseAll();
            SetReconnecting();
        }
    }

    [JSInvokable]
    public void OnFailed()
    {
        SetReconnecting();

        // Their Relay Link Closed First, So Their App Is Gone
        if (_partnerLeft)
        {
            _ended?.TrySetResult("lost");
            return;
        }

        _ = ResumeAsync();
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
        if (State != ShareState.Live)
        {
            return;
        }

        RemoteInput? input;
        try
        {
            input = JsonSerializer.Deserialize<RemoteInput>(message, s_json);
        }
        catch (JsonException)
        {
            // Not Input, Ignored
            return;
        }

        switch (input)
        {
            case null:
                return;
            case { Kind: "ask" }:
                Ask();
                return;
            case { Kind: "point" }:
                Point(input);
                return;
        }

        if (!ControlAllowed || Paused || IsYourTurn)
        {
            return;
        }

        if (input is { Kind: "text", Text: { } text })
        {
            InputInjector.Type(text);
            s_logger.Info($"Typed {Math.Min(text.Length, InputInjector.MostText)} Characters");
            return;
        }

        if (input.Kind is "move" or "down" or "up")
        {
            var (x, y) = InputInjector.PixelOf(Screen, input.X, input.Y);
            Pointing?.Invoke(x, y, input.Kind is not "move");
        }

        InputInjector.Apply(input, Screen);
    }

    private void Point(RemoteInput input)
    {
        // Shown Only While They Watch, Their Own Pointer Moves Otherwise
        if (ControlAllowed || Paused || input.Hidden)
        {
            PointerHidden?.Invoke();
            return;
        }

        var (x, y) = InputInjector.PixelOf(Screen, input.X, input.Y);
        PointerShown?.Invoke(x, y);
    }

    private void Ask()
    {
        if (ControlAllowed || AskedForControl)
        {
            return;
        }

        s_logger.Info("Was Asked For Control");
        _askedAt = Stopwatch.GetTimestamp();
        Changed?.Invoke();
        _ = ForgetAskAsync(_askedAt);
    }

    private async Task ForgetAskAsync(long askedAt)
    {
        // The Bar Stops Asking After A While, Unanswered
        await Task.Delay(s_askShown);
        if (_askedAt == askedAt)
        {
            Changed?.Invoke();
        }
    }

    private async Task ServeUntilStoppedAsync(IJSRuntime page, CancellationToken stop)
    {
        (_page, _stop) = (page, stop);
        using var self = DotNetObjectReference.Create(this);
        while (!stop.IsCancellationRequested)
        {
            var failed = false;
            var outdated = false;
            try
            {
                await ServeAsync(self, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // The Page Closed
            }
            catch (OutdatedException)
            {
                // Only A Newer LetsControl Shares Again
                s_logger.Warn("Needs A Newer Version");
                outdated = true;
            }
            catch (Exception exception)
            {
                // Relay Unreachable, Or Anything Unexpected: Logged, Then Retried
                failed = true;
                if (Peer.IsNetworkFailure(exception))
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

            if (outdated)
            {
                Set(ShareState.Outdated);
                await Task.Delay(Timeout.Infinite, stop)
                    .ContinueWith(_ => { }, TaskScheduler.Default);
                break;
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
        try
        {
            await ShareAsync(self, peer, stop);
        }
        finally
        {
            // A Resumed Link Replaced The First, It Closes Too
            if (_peer is { } resumed && resumed != peer)
            {
                await resumed.DisposeAsync();
            }
        }
    }

    private async Task ShareAsync(
        DotNetObjectReference<Sharing> self,
        Peer peer,
        CancellationToken stop
    )
    {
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
        catch (Exception exception) when (exception is WrongCodeException or TimeoutException)
        {
            // One Guess Per Code, A Guesser Never Gets A Second
            s_logger.Warn(
                exception is TimeoutException ? "Refused A Silent Join" : "Refused A Wrong Code"
            );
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

        // They Left While A Screen Was Picked, Nothing Is Sent
        if (_ended.Task.IsCompleted)
        {
            if (_ended.Task is not { IsCompletedSuccessfully: true, Result: "stopped" })
            {
                Say("They left before the session started", NoticeLevel.Warning);
            }

            return;
        }

        if (shared is null || !Map(shared))
        {
            Say("Nothing was shared", NoticeLevel.Info);
            return;
        }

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
        LiveSince = Stopwatch.GetTimestamp();
        Set(ShareState.Live);
        _ = WatchDesktopAsync(_ended.Task, stop);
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

    private bool Map(SharedScreen shared)
    {
        // Chromium's Screen Found Among Windows' Monitors, Clicks Land There
        var screen = ScreenMap.Find(shared.Id, shared.Width, shared.Height);
        if (AppInfo.TestSwitch("LETSCONTROL_ONLY_SCREEN") is { } only && screen.Device != only)
        {
            // Tests On A Shared PC Never Draw On Another Screen
            s_logger.Warn($"Refused To Share {screen.Device}");
            return false;
        }

        Screen = screen;
        s_logger.Info($"Shared {shared.Id} At {shared.Width} x {shared.Height}, {Screen}");
        Changed?.Invoke();
        return true;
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
            await TellNoticeAsync();
            var checking = await Task.WhenAny(
                _kept.Task,
                ended,
                Task.Delay(s_checkAnswerTime, stop)
            );
            AskingToKeep = false;
            Changed?.Invoke();
            await TellNoticeAsync();
            stop.ThrowIfCancellationRequested();
            if (checking == ended)
            {
                return await ended;
            }

            if (checking != _kept.Task)
            {
                await SayGoodbyeAsync("unanswered");
                return "unanswered";
            }
        }
    }

    private async Task WatchDesktopAsync(Task ended, CancellationToken stop)
    {
        // Each Second, Whether A Prompt Or Lock Screen Took Over
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stop) && !ended.IsCompleted)
            {
                _onDefault = InputDesktop.IsDefault();
                await TellNoticeAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // The Page Closed
        }
    }

    private async Task TellNoticeAsync()
    {
        // The Helper Learns Why Their Picture Stopped
        var notice =
            State != ShareState.Live ? null
            : _locked ? "locked"
            : !_onDefault ? "prompt"
            : AskingToKeep ? "asking"
            : null;
        if (notice != _notice)
        {
            _notice = notice;
            await CallAsync("letsControl.setNotice", notice);
        }
    }

    private void SetReconnecting()
    {
        if (State == ShareState.Live && !Reconnecting)
        {
            s_logger.Info("Lost The Picture's Link, Reconnecting");
            Reconnecting = true;
            Changed?.Invoke();
        }
    }

    private async Task TellStateAgainAsync()
    {
        // Back Again, Their Chips Hear Control And Pause Again
        s_logger.Info("Got The Picture's Link Back");
        await CallAsync("letsControl.setControl", ControlAllowed);
        await CallAsync("letsControl.setNotice", _notice);
    }

    private async Task ResumeAsync()
    {
        if (
            _resuming
            || State != ShareState.Live
            || _ended is not { } ended
            || _peer is not { } old
        )
        {
            return;
        }

        // The Other Side Resumes Too, Its Link May Seem Fine
        _resuming = true;
        try
        {
            s_logger.Info("Lost The Connection, Resuming");
            await TellQuietlyAsync(old, new { kind = "resume" });
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop);
            limit.CancelAfter(s_resumeLimit);
            await RejoinAsync(ended, limit.Token);

            // Working Again Within The Limit, However It Healed, Or Lost
            while (
                !ended.Task.IsCompleted
                && !limit.IsCancellationRequested
                && !await IsConnectedAsync()
            )
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), limit.Token)
                    .ContinueWith(_ => { }, TaskScheduler.Default);
            }

            if (ended.Task.IsCompleted)
            {
                return;
            }

            if (await IsConnectedAsync())
            {
                s_logger.Info("Resumed The Session");
                return;
            }

            ended.TrySetResult("lost");
        }
        catch (Exception exception)
        {
            // Anything Unexpected Ends It, Never A Session Left Hanging
            s_logger.Error(exception, "Failed To Resume");
            ended.TrySetResult("lost");
        }
        finally
        {
            _resuming = false;
        }
    }

    private async Task<bool> IsConnectedAsync()
    {
        try
        {
            return _page is not null && await _page.InvokeAsync<bool>("letsControl.connected");
        }
        catch (Exception exception)
            when (exception is JSException or JSDisconnectedException or TaskCanceledException)
        {
            return false;
        }
    }

    private async Task SayGoodbyeAsync(string? reason)
    {
        // Over The Picture's Link And The Relay, Whichever Still Works
        await CallAsync("letsControl.stop", reason);
        if (_peer is { } peer)
        {
            await TellQuietlyAsync(peer, new { kind = "bye", reason });
        }
    }

    private static async Task TellQuietlyAsync(Peer peer, object message)
    {
        // The Link May Be Dead, Then Nothing Is Lost
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await peer.SendAsync(message, limit.Token);
        }
        catch (Exception exception)
            when (Peer.IsNetworkFailure(exception) || exception is ObjectDisposedException)
        {
            s_logger.Debug($"Failed To Tell Them, {exception.GetType().Name}");
        }
    }

    private async Task RejoinAsync(TaskCompletionSource<string> ended, CancellationToken limit)
    {
        // Back On The Relay, Then A Fresh Path Through ICE
        while (!limit.IsCancellationRequested && !ended.Task.IsCompleted && _peer is { } old)
        {
            try
            {
                var resumed = await old.ResumeAsync(
                    UserSettings.Load().ServerUri,
                    isSharer: true,
                    limit
                );
                // Ended Or Replaced Meanwhile, The Late Link Just Closes
                if (ended.Task.IsCompleted || _peer != old)
                {
                    await resumed.DisposeAsync();
                    return;
                }

                // Their Old Link Closing Now Means Nothing
                _peer = resumed;
                _partnerLeft = false;
                await old.DisposeAsync();
                _ = ForwardSignalsAsync(resumed, ended, _stop);
                await CallAsync("letsControl.restart");
                return;
            }
            catch (Exception exception) when (Peer.IsNetworkFailure(exception))
            {
                s_logger.Debug($"Failed To Resume, {exception.GetType().Name}");
                await Task.Delay(TimeSpan.FromSeconds(2), limit)
                    .ContinueWith(_ => { }, TaskScheduler.Default);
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
                var kind = message.GetProperty("kind").GetString();
                if (kind == "signal" && message.GetProperty("data").GetString() is { } signal)
                {
                    await CallAsync("letsControl.signal", signal);
                }
                else if (kind == "resume")
                {
                    _ = ResumeAsync();
                }
                else if (kind == "bye")
                {
                    ended.TrySetResult("bye");
                }
            }
        }
        catch (Exception exception)
        {
            // Gone Before It Runs, Or The Relay Restarting Mid Session
            s_logger.Debug($"Stopped Forwarding Signals, {exception.GetType().Name}");
            if (peer == _peer && exception is RelayClosedException { PartnerLeft: true })
            {
                _partnerLeft = true;
            }

            if (State != ShareState.Live)
            {
                // A Picker Still Open Captures Nothing Once They Left
                ended.TrySetResult("left");
                if (State == ShareState.Starting)
                {
                    await CallAsync("letsControl.stop");
                }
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
        PointerHidden?.Invoke();
        _peer = null;
        Code = null;
        ControlAllowed = false;
        AskingToKeep = false;
        Paused = false;
        Reconnecting = false;
        LiveSince = 0;
        _askedAt = 0;
        _notice = null;
        _onDefault = true;
        _partnerLeft = false;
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
        // Tests Shorten The Half Hour Check To Seconds
        return int.TryParse(
            AppInfo.TestSwitch("LETSCONTROL_CHECK_SECONDS"),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var seconds
        )
            ? TimeSpan.FromSeconds(seconds)
            : normal;
    }
}
