using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using LetsControl.Data.Enums;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;
using LetsControl.Services.Input;
using LetsControl.Services.Storage;
using Microsoft.JSInterop;
using NLog;

namespace LetsControl.Services.Session;

public sealed class Sharing
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    // Names Match Exactly, Like The Page Reads Them
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
    };

    // Unanswered, The Question Says No By Itself
    private static readonly TimeSpan s_askLimit = TestTime(
        "LETSCONTROL_ASK_SECONDS",
        TimeSpan.FromMinutes(2)
    );
    private static readonly TimeSpan s_connectLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_retryAfter = TimeSpan.FromSeconds(10);

    // A Lost Connection Gets This Long To Come Back
    private static readonly TimeSpan s_resumeLimit = TimeSpan.FromSeconds(30);

    // Your Own Mouse Holds Theirs Back This Long
    private static readonly TimeSpan s_yourTurn = TimeSpan.FromSeconds(1);

    // Typed Text Lands Once A Second At Most
    private static readonly TimeSpan s_typeEvery = TimeSpan.FromSeconds(1);

    // A Request For Control Shows On The Bar This Long
    private static readonly TimeSpan s_askShown = TimeSpan.FromMinutes(1);

    // Every Half Hour The Sharer Confirms, Like Chrome Remote Desktop
    private static readonly TimeSpan s_checkEvery = TestTime(
        "LETSCONTROL_CHECK_SECONDS",
        TimeSpan.FromMinutes(30)
    );
    private static readonly TimeSpan s_checkAnswerTime = TestTime(
        "LETSCONTROL_CHECK_SECONDS",
        TimeSpan.FromMinutes(1)
    );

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
    private bool _heldBack;
    private long _yoursUntil;
    private long _theirsAt;
    private long _typedAt;
    private long _askedAt;

    public ShareState State { get; private set; }

    public string? Code { get; private set; }

    public bool ControlAllowed { get; private set; }

    public bool AskingToKeep { get; private set; }

    // Counts Each Consent Question, So No Answer Reaches Another
    public int Question { get; private set; }

    // No Frames Leave While Paused, Whatever The Helper's Page Does
    public bool Paused { get; private set; }

    // Their Speakers Heard Too, Off Until Turned On Each Session
    public bool SoundShared { get; private set; }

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

    // The Monitor To Share, Picked In The App And Remembered
    public static ScreenBounds Chosen => ScreenMap.Named(UserSettings.Load().Screen);

    public bool IsBusy => State is ShareState.Starting or ShareState.Live;

    private bool IsYourTurn => Stopwatch.GetTimestamp() < _yoursUntil;

    // The Helper's Input Landed Last, Not The Sharer's Own Mouse
    public bool TheirsCameLast =>
        _theirsAt != 0 && Stopwatch.GetElapsedTime(_theirsAt) < s_yourTurn && !IsYourTurn;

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

    public async Task CaptureLostAsync()
    {
        if (!IsBusy)
        {
            return;
        }

        // Goodbye Over The Relay, Then The Session Ends With Why
        s_logger.Error("Lost The Screen Capture");
        if (_peer is { } peer)
        {
            await peer.TellQuietlyAsync(new { kind = "bye" });
        }

        _ended?.TrySetResult("capture");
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
            await peer.TellQuietlyAsync(new { kind = "bye" });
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

    public async Task SetSoundAsync(bool shared)
    {
        if (State != ShareState.Live || shared == SoundShared)
        {
            return;
        }

        SoundShared = shared;
        s_logger.Info(shared ? "Shared Sound" : "Stopped Sharing Sound");
        await CallAsync("letsControl.setSound", shared);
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

    public void Choose(ScreenBounds screen)
    {
        // Kept For Next Time, And Shared At Once While Live
        (UserSettings.Load() with { Screen = screen.Device }).Save();
        s_logger.Info($"Chose {screen.Device}");
        if (State == ShareState.Live && screen.Device != Screen.Device)
        {
            InputInjector.ReleaseAll();
            Map(screen);
        }

        Changed?.Invoke();
    }

    public void Remap()
    {
        // Screen Moved Or Resized, Capture And Clicks Follow
        if (!IsBusy || Screen.Width <= 0)
        {
            return;
        }

        InputInjector.ReleaseAll();

        // Unplugged, Sharing Never Moves To Another Screen Unasked
        if (
            ScreenMap.All().FirstOrDefault(screen => screen.Device == Screen.Device)
            is not { Width: > 0 } found
        )
        {
            s_logger.Warn("Lost The Shared Screen");
            _ = CaptureLostAsync();
            return;
        }

        Map(found);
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
    public Task OnPictureLost()
    {
        return CaptureLostAsync();
    }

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

        // Nothing Sent While The Link Was Down Lands Late
        if (!ControlAllowed || Paused || Reconnecting)
        {
            return;
        }

        // The Sharer's Own Mouse Holds Them Back, Told So
        if (IsYourTurn)
        {
            _ = HoldBackAsync();
            return;
        }

        if (InputInjector.ReachesThisApp(input, Screen))
        {
            s_logger.Warn($"Refused Their {input.Kind} On LetsControl Itself");
            return;
        }

        _theirsAt = Stopwatch.GetTimestamp();
        if (input is { Kind: "text", Text: { } text })
        {
            // A Flood Of Text Never Ties Up The Window
            if (_typedAt != 0 && Stopwatch.GetElapsedTime(_typedAt) < s_typeEvery)
            {
                s_logger.Warn("Refused Their Text Too Soon");
                return;
            }

            _typedAt = _theirsAt;
            InputInjector.Type(text);
            s_logger.Info($"Typed {InputInjector.Shortened(text).Length} Characters");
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

    private async Task HoldBackAsync()
    {
        if (_heldBack)
        {
            return;
        }

        _heldBack = true;
        await TellNoticeAsync();

        // Cleared Once The Sharer Let Go Of Their Mouse
        while (IsYourTurn && State == ShareState.Live)
        {
            await Task.Delay(s_yourTurn);
        }

        _heldBack = false;
        await TellNoticeAsync();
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
            // Over At Once, Nothing Lands While The Links Close
            var resumed = _peer;
            await EndAsync();

            // A Resumed Link Replaced The First, It Closes Too
            if (resumed is not null && resumed != peer)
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
        }
        catch (RelayClosedException)
        {
            // The Code Expired Before Anyone Joined
            return;
        }

        try
        {
            await peer.VerifyAsync(Code, isSharer: true, stop);
        }
        catch (Exception exception)
            when (exception is WrongCodeException or TimeoutException or RelayClosedException)
        {
            // One Guess Per Code, Leaving Mid Proof Counts
            s_logger.Warn(
                exception switch
                {
                    TimeoutException => "Refused A Silent Join",
                    RelayClosedException => "Refused A Join That Left Mid Proof",
                    _ => "Refused A Wrong Code",
                }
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

        // The Chosen Monitor, Captured While It Connects
        var chosen = Chosen;
        if (chosen.Width <= 0)
        {
            Say("Could not share your screen, try again", NoticeLevel.Error);
            return;
        }

        Map(chosen);
        bool offered;
        try
        {
            offered = await _page!.InvokeAsync<bool>(
                "letsControl.share",
                stop,
                self,
                AppInfo.IceServers,
                chosen.Width & ~1,
                chosen.Height & ~1
            );
        }
        catch (JSException exception)
        {
            // The Page Could Not Offer, A Code Follows
            s_logger.Error(exception, "Failed To Share");
            Say("Could not share your screen, try again", NoticeLevel.Error);
            return;
        }

        if (!offered)
        {
            // No Encoder On This PC Takes The Screen's Size
            s_logger.Error("Found No Video Encoder");
            Say("This PC cannot send its screen, update its graphics driver", NoticeLevel.Error);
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
            "capture" => ("Could not capture your screen, try again", NoticeLevel.Error),
            "unanswered" => ("Sharing stopped, nobody said to keep going", NoticeLevel.Info),
            "lost" => ("Lost the connection, check the internet on both PCs", NoticeLevel.Warning),
            _ => ("They disconnected", NoticeLevel.Info),
        };
        Say(text, level);
    }

    private void Map(ScreenBounds screen)
    {
        // Capture And Clicks Land On This Monitor
        Screen = screen;
        s_logger.Info($"Shared Screen: {Screen}");
        Changed?.Invoke();
    }

    private async Task<ShareAnswer> AskAsync(CancellationToken stop)
    {
        // The Page Asks, The Window Comes Forward For It
        _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Question++;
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
            : _heldBack ? "mouse"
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
            await old.TellQuietlyAsync(new { kind = "resume" });
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop);
            limit.CancelAfter(s_resumeLimit);
            await RejoinAsync(ended, limit.Token);

            // Working Again Within The Limit, However It Healed, Or Lost
            while (
                !ended.Task.IsCompleted
                && !limit.IsCancellationRequested
                && !await _page.IsConnectedAsync()
            )
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), limit.Token)
                    .ContinueWith(_ => { }, TaskScheduler.Default);
            }

            if (ended.Task.IsCompleted)
            {
                return;
            }

            if (await _page.IsConnectedAsync())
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

    private async Task SayGoodbyeAsync(string? reason)
    {
        // Over The Picture's Link And The Relay, Whichever Still Works
        await CallAsync("letsControl.stop", reason);
        if (_peer is { } peer)
        {
            await peer.TellQuietlyAsync(new { kind = "bye", reason });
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

            // A Message That Fails Its Seal Ends The Session
            if (peer == _peer && exception is CryptographicException)
            {
                s_logger.Warn("Refused A Changed Message");
                ended.TrySetResult("lost");
            }

            if (State != ShareState.Live)
            {
                // Gone Before It Started, Nothing More Is Sent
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
        // Everything Let Go And Reset Before Anything Can Fail
        var wasBusy = IsBusy;
        InputInjector.ReleaseAll();
        PointerHidden?.Invoke();
        _peer = null;
        _resuming = false;
        _theirsAt = 0;
        _typedAt = 0;
        Code = null;
        ControlAllowed = false;
        AskingToKeep = false;
        Paused = false;
        SoundShared = false;
        Reconnecting = false;
        Screen = default;
        LiveSince = 0;
        _askedAt = 0;
        _notice = null;
        _onDefault = true;
        _partnerLeft = false;
        _heldBack = false;
        Set(ShareState.Connecting);
        if (wasBusy)
        {
            await CallAsync("letsControl.stop");
        }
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

    private static TimeSpan TestTime(string name, TimeSpan normal)
    {
        // Tests Shorten The Long Waits To Seconds
        return int.TryParse(
            AppInfo.TestSwitch(name),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var seconds
        )
            ? TimeSpan.FromSeconds(seconds)
            : normal;
    }
}
