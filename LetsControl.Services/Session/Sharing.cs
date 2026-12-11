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

    // Each Helper Costs The Sharer's Upload, So Four At Most
    public const int MostHelpers = 4;

    private readonly List<Helper> _helpers = [];
    private Task _running = Task.CompletedTask;
    private IJSRuntime? _page;
    private DotNetObjectReference<Sharing>? _self;
    private CancellationToken _stop;
    private TaskCompletionSource<ShareAnswer>? _answer;
    private TaskCompletionSource<string>? _ended;
    private TaskCompletionSource? _retry;
    private TaskCompletionSource? _kept;
    private CancellationTokenSource? _inviting;
    private string? _notice;
    private bool _locked;
    private bool _onDefault = true;
    private bool _heldBack;
    private long _yoursUntil;
    private long _theirsAt;
    private int _numbered;

    public ShareState State { get; private set; }

    public string? Code { get; private set; }

    // The Code For Another Helper, While One Is Invited
    public string? InviteCode { get; private set; }

    public IReadOnlyList<Helper> Helpers => _helpers;

    // One Helper At Most Controls The Screen
    public bool ControlAllowed => _helpers.Any(helper => helper.ControlAllowed);

    public bool AskingToKeep { get; private set; }

    // Counts Each Consent Question, So No Answer Reaches Another
    public int Question { get; private set; }

    // The Consent Dialog Is Up, For Any Helper
    public bool IsAsking => _answer is { Task.IsCompleted: false };

    // No Frames Leave While Paused, Whatever A Helper's Page Does
    public bool Paused { get; private set; }

    // Their Speakers Heard Too, Off Until Turned On Each Session
    public bool SoundShared { get; private set; }

    // A Helper's Picture Link Dropped, Not Back Yet
    public bool Reconnecting => _helpers.Any(helper => helper.Reconnecting);

    public bool AskedForControl => AskingHelper is not null;

    public bool Inviting => _inviting is not null;

    public bool CanInvite => State == ShareState.Live && !Inviting && _helpers.Count < MostHelpers;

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

    // Where A Watching Helper Points
    public event Action<int, int>? PointerShown;

    public event Action? PointerHidden;

    // The Monitor To Share, Picked In The App And Remembered
    public static ScreenBounds Chosen => ScreenMap.Named(UserSettings.Load().Screen);

    public bool IsBusy => State is ShareState.Starting or ShareState.Live;

    private bool IsYourTurn => Stopwatch.GetTimestamp() < _yoursUntil;

    // A Helper's Input Landed Last, Not The Sharer's Own Mouse
    public bool TheirsCameLast =>
        _theirsAt != 0 && Stopwatch.GetElapsedTime(_theirsAt) < s_yourTurn && !IsYourTurn;

    // The Newest Request For Control Still Showing
    private Helper? AskingHelper =>
        _helpers
            .Where(helper =>
                helper.AskedAt != 0
                && !helper.ControlAllowed
                && Stopwatch.GetElapsedTime(helper.AskedAt) < s_askShown
            )
            .MaxBy(helper => helper.AskedAt);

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

    public void Invite()
    {
        if (CanInvite)
        {
            _ = InviteAsync();
        }
    }

    public void CancelInvite()
    {
        _inviting?.Cancel();
    }

    public async Task CaptureLostAsync()
    {
        if (!IsBusy)
        {
            return;
        }

        // Goodbye Over The Relay, Then The Session Ends With Why
        s_logger.Error("Lost The Screen Capture");
        foreach (var helper in _helpers.ToList())
        {
            await helper.Peer.TellQuietlyAsync(new { kind = "bye" });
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
        // Page Gone Mid Session, Every Helper Still Hears Goodbye
        if (IsBusy)
        {
            foreach (var helper in _helpers.ToList())
            {
                await helper.Peer.TellQuietlyAsync(new { kind = "bye" });
            }
        }
    }

    public async Task SetControlAsync(bool allowed)
    {
        // From The Bar: To Whoever Asked, Else The First
        if (!allowed)
        {
            foreach (var helper in _helpers.Where(helper => helper.ControlAllowed).ToList())
            {
                await SetControlAsync(helper, false);
            }

            return;
        }

        if ((AskingHelper ?? _helpers.FirstOrDefault()) is { } chosen)
        {
            await SetControlAsync(chosen, true);
        }
    }

    public async Task SetControlAsync(Helper helper, bool allowed)
    {
        if (
            State != ShareState.Live
            || !_helpers.Contains(helper)
            || allowed == helper.ControlAllowed
        )
        {
            return;
        }

        // Given To One, Taken From Any Other
        if (allowed)
        {
            foreach (var other in _helpers.Where(other => other.ControlAllowed).ToList())
            {
                other.ControlAllowed = false;
                s_logger.Info($"Took Back Control From Helper {other.Number}");
                await CallAsync("letsControl.setControl", other.Number, false);
            }
        }

        helper.ControlAllowed = allowed;
        helper.AskedAt = 0;
        PointerHidden?.Invoke();
        InputInjector.ReleaseAll();
        s_logger.Info(
            allowed
                ? $"Allowed Control To Helper {helper.Number}"
                : $"Took Back Control From Helper {helper.Number}"
        );
        await CallAsync("letsControl.setControl", helper.Number, allowed);
        Changed?.Invoke();
    }

    public async Task RemoveAsync(Helper helper)
    {
        // The Sharer Lets One Helper Go, The Others Watch On
        if (!_helpers.Contains(helper) || _helpers.Count < 2)
        {
            return;
        }

        s_logger.Info($"Removed Helper {helper.Number}");
        helper.Ended.TrySetResult("removed");
        await CallAsync("letsControl.drop", helper.Number, null);
        await helper.Peer.TellQuietlyAsync(new { kind = "bye" });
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
    public Task OnSignal(int number, string signal)
    {
        return HelperNumbered(number)?.Peer.SendAsync(new { kind = "signal", data = signal })
            ?? Task.CompletedTask;
    }

    [JSInvokable]
    public void OnConnected(int number)
    {
        if (HelperNumbered(number) is not { } helper)
        {
            return;
        }

        helper.Connected.TrySetResult();
        if (helper.Reconnecting)
        {
            helper.Reconnecting = false;
            Changed?.Invoke();
            _ = TellStateAgainAsync(helper);
        }
    }

    [JSInvokable]
    public void OnDropped(int number)
    {
        // Their Link Went Quiet, Nothing They Held Stays Down
        if (State == ShareState.Live && HelperNumbered(number) is { } helper)
        {
            if (helper.ControlAllowed)
            {
                InputInjector.ReleaseAll();
            }

            SetReconnecting(helper);
        }
    }

    [JSInvokable]
    public void OnFailed(int number)
    {
        if (HelperNumbered(number) is not { } helper)
        {
            return;
        }

        SetReconnecting(helper);

        // Their Relay Link Closed First, So Their App Is Gone
        if (helper.PartnerLeft)
        {
            helper.Ended.TrySetResult("lost");
            return;
        }

        _ = ResumeAsync(helper);
    }

    [JSInvokable]
    public void OnEnded(int number, string reason)
    {
        HelperNumbered(number)?.Ended.TrySetResult(reason);
    }

    [JSInvokable]
    public Task OnPictureLost()
    {
        return CaptureLostAsync();
    }

    public void OnInput(string message)
    {
        // The Sharer Decides, Whatever A Helper's Page Claims
        var colon = message.IndexOf(':');
        if (
            State != ShareState.Live
            || colon <= 0
            || !int.TryParse(
                message[..colon],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var number
            )
            || HelperNumbered(number) is not { } helper
        )
        {
            return;
        }

        RemoteInput? input;
        try
        {
            input = JsonSerializer.Deserialize<RemoteInput>(message[(colon + 1)..], s_json);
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
                Ask(helper);
                return;
            case { Kind: "point" }:
                Point(helper, input);
                return;
        }

        // Nothing Sent While The Link Was Down Lands Late
        if (!helper.ControlAllowed || Paused || helper.Reconnecting)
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
        if (input.Kind is "move" or "down" or "up")
        {
            var (x, y) = InputInjector.PixelOf(Screen, input.X, input.Y);
            Pointing?.Invoke(x, y, input.Kind is not "move");
        }

        InputInjector.Apply(input, Screen);
    }

    private Helper? HelperNumbered(int number)
    {
        return _helpers.FirstOrDefault(helper => helper.Number == number);
    }

    private void Point(Helper helper, RemoteInput input)
    {
        // Shown Only While They Watch, A Controlling Pointer Moves Itself
        if (helper.ControlAllowed || Paused || input.Hidden)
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

    private void Ask(Helper helper)
    {
        if (helper.ControlAllowed || AskingHelper == helper)
        {
            return;
        }

        s_logger.Info($"Was Asked For Control By Helper {helper.Number}");
        helper.AskedAt = Stopwatch.GetTimestamp();
        Changed?.Invoke();
        _ = ForgetAskAsync(helper, helper.AskedAt);
    }

    private async Task ForgetAskAsync(Helper helper, long askedAt)
    {
        // The Bar Stops Asking After A While, Unanswered
        await Task.Delay(s_askShown);
        if (helper.AskedAt == askedAt)
        {
            Changed?.Invoke();
        }
    }

    private async Task ServeUntilStoppedAsync(IJSRuntime page, CancellationToken stop)
    {
        (_page, _stop) = (page, stop);
        using var self = DotNetObjectReference.Create(this);
        _self = self;
        while (!stop.IsCancellationRequested)
        {
            var failed = false;
            var outdated = false;
            try
            {
                await ServeAsync(stop);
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

        _self = null;
        Set(ShareState.Off);
    }

    private async Task ServeAsync(CancellationToken stop)
    {
        Set(ShareState.Connecting);
        await using var peer = await Peer.HostAsync(UserSettings.Load().ServerUri, stop);
        try
        {
            await ShareAsync(peer, stop);
        }
        finally
        {
            // Over At Once, Nothing Lands While The Links Close
            var links = _helpers.Select(helper => helper.Peer).ToList();
            await EndAsync();

            // Every Helper's Link Closes, Resumed Ones Too
            foreach (var link in links.Where(link => link != peer))
            {
                await link.DisposeAsync();
            }
        }
    }

    private async Task ShareAsync(Peer peer, CancellationToken stop)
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

        if (!await ProvedAsync(peer, Code, stop))
        {
            return;
        }

        var helper = new Helper(++_numbered, peer);
        _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = ForwardSignalsAsync(helper);
        var answer = await AskAsync(helper, stop);
        if (answer == ShareAnswer.Deny)
        {
            if (!helper.Ended.Task.IsCompleted)
            {
                await peer.SendAsync(new { kind = "answer", allowed = false }, stop);
            }

            return;
        }

        Set(ShareState.Starting);

        // The Chosen Monitor, Captured While It Connects
        var chosen = Chosen;
        if (chosen.Width <= 0)
        {
            Say("Could not share your screen, try again", NoticeLevel.Error);
            return;
        }

        Map(chosen);
        if (!await AcceptAsync(helper, answer))
        {
            return;
        }

        // Connected Within Half A Minute, Or Not At All
        var connecting = await Task.WhenAny(
            helper.Connected.Task,
            helper.Ended.Task,
            _ended.Task,
            Task.Delay(s_connectLimit, stop)
        );
        stop.ThrowIfCancellationRequested();
        if (connecting != helper.Connected.Task)
        {
            // Closing The Window Meanwhile Needs No Message
            if (_ended.Task is not { IsCompletedSuccessfully: true, Result: "stopped" })
            {
                Say(
                    helper.Ended.Task.IsCompleted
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
        _ = WatchHelperAsync(helper);
        _ = WatchDesktopAsync(_ended.Task, stop);
        var reason = await WatchAsync(stop);
        s_logger.Info($"Ended The Session, {reason}");
        var (text, level) = reason switch
        {
            "stopped" or "removed" => ("You stopped sharing", NoticeLevel.Info),
            "capture" => ("Could not capture your screen, try again", NoticeLevel.Error),
            "unanswered" => ("Sharing stopped, nobody said to keep going", NoticeLevel.Info),
            "lost" => ("Lost the connection, check the internet on both PCs", NoticeLevel.Warning),
            _ => ("They disconnected", NoticeLevel.Info),
        };
        Say(text, level);
    }

    private async Task<bool> ProvedAsync(Peer peer, string code, CancellationToken stop)
    {
        try
        {
            await peer.VerifyAsync(code, isSharer: true, stop);
            return true;
        }
        catch (Exception exception)
            when (exception is WrongCodeException or TimeoutException or RelayClosedException)
        {
            // One Guess Per Code, Leaving Mid Proof Counts Too
            s_logger.Warn(
                exception switch
                {
                    TimeoutException => "Refused A Silent Join",
                    RelayClosedException => "Refused A Join That Left Mid Proof",
                    _ => "Refused A Wrong Code",
                }
            );
            Say("Someone entered a wrong code, so you have a new one", NoticeLevel.Warning);
            return false;
        }
    }

    private async Task<bool> AcceptAsync(Helper helper, ShareAnswer answer)
    {
        // Control Given To A Newcomer Leaves Any Other
        if (answer == ShareAnswer.Control)
        {
            foreach (var other in _helpers.Where(other => other.ControlAllowed).ToList())
            {
                other.ControlAllowed = false;
                InputInjector.ReleaseAll();
                await CallAsync("letsControl.setControl", other.Number, false);
            }
        }

        helper.ControlAllowed = answer == ShareAnswer.Control;
        await helper.Peer.SendAsync(
            new
            {
                kind = "answer",
                allowed = true,
                control = helper.ControlAllowed,
            },
            _stop
        );
        s_logger.Info(
            helper.ControlAllowed
                ? $"Allowed A Helper To Control, Helper {helper.Number}"
                : $"Allowed A Helper To View, Helper {helper.Number}"
        );
        _helpers.Add(helper);
        Changed?.Invoke();
        bool offered;
        try
        {
            offered = await _page!.InvokeAsync<bool>(
                "letsControl.share",
                _stop,
                _self,
                helper.Number,
                AppInfo.IceServers,
                Screen.Width & ~1,
                Screen.Height & ~1
            );
        }
        catch (JSException exception)
        {
            // The Page Could Not Offer, A Code Follows
            s_logger.Error(exception, "Failed To Share");
            Say("Could not share your screen, try again", NoticeLevel.Error);
            _helpers.Remove(helper);
            return false;
        }

        if (!offered)
        {
            // No Encoder On This PC Takes The Screen's Size
            s_logger.Error("Found No Video Encoder");
            Say("This PC cannot send its screen, update its graphics driver", NoticeLevel.Error);
            _helpers.Remove(helper);
            return false;
        }

        return true;
    }

    private async Task InviteAsync()
    {
        // Another Helper Joins On A Fresh Code, Asked Too
        using var inviting = CancellationTokenSource.CreateLinkedTokenSource(_stop);
        _inviting = inviting;
        Changed?.Invoke();
        var token = inviting.Token;
        s_logger.Info("Invited Another Helper");
        try
        {
            while (!token.IsCancellationRequested && State == ShareState.Live)
            {
                var peer = await Peer.HostAsync(UserSettings.Load().ServerUri, token);
                var kept = false;
                try
                {
                    var code = SessionCode.Create(peer.Room);
                    InviteCode = code;
                    Changed?.Invoke();
                    try
                    {
                        await peer.WaitForHelperAsync(token);
                    }
                    catch (RelayClosedException)
                    {
                        // The Code Expired, A Fresh One Follows
                        continue;
                    }

                    if (!await ProvedAsync(peer, code, token))
                    {
                        continue;
                    }

                    InviteCode = null;
                    var helper = new Helper(++_numbered, peer);
                    _ = ForwardSignalsAsync(helper);
                    var answer = await AskAsync(helper, _stop);
                    if (answer == ShareAnswer.Deny || State != ShareState.Live)
                    {
                        if (!helper.Ended.Task.IsCompleted)
                        {
                            await peer.SendAsync(new { kind = "answer", allowed = false }, _stop);
                        }

                        return;
                    }

                    kept = await AcceptAsync(helper, answer);
                    if (kept)
                    {
                        _ = JoinAsync(helper);
                    }

                    return;
                }
                finally
                {
                    if (!kept)
                    {
                        await peer.DisposeAsync();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Cancelled, Or The Session Or Page Ended
        }
        catch (Exception exception) when (Peer.IsNetworkFailure(exception))
        {
            s_logger.Warn($"Failed To Invite, {exception.GetBaseException().GetType().Name}");
            Say("Could not reach the server, check your internet", NoticeLevel.Error);
        }
        finally
        {
            if (_inviting == inviting)
            {
                _inviting = null;
            }

            InviteCode = null;
            Changed?.Invoke();
        }
    }

    private async Task JoinAsync(Helper helper)
    {
        // Connected Within Half A Minute, Then Watched Like The First
        var connecting = await Task.WhenAny(
            helper.Connected.Task,
            helper.Ended.Task,
            Task.Delay(s_connectLimit, _stop)
        );
        if (connecting != helper.Connected.Task && !helper.Ended.Task.IsCompleted)
        {
            Say("Could not connect to the new helper, ask them to try again", NoticeLevel.Warning);
            helper.Ended.TrySetResult("removed");
            await CallAsync("letsControl.drop", helper.Number, null);
        }

        await WatchHelperAsync(helper);
    }

    private async Task WatchHelperAsync(Helper helper)
    {
        // One Helper Leaving Ends The Session Only When Last
        var reason = await helper.Ended.Task;
        if (!_helpers.Remove(helper))
        {
            return;
        }

        if (helper.ControlAllowed)
        {
            InputInjector.ReleaseAll();
        }

        PointerHidden?.Invoke();
        await CallAsync("letsControl.drop", helper.Number, null);
        await helper.Peer.DisposeAsync();
        if (_helpers.Count == 0)
        {
            _ended?.TrySetResult(reason);
            return;
        }

        s_logger.Info($"Lost Helper {helper.Number}, {reason}");
        if (reason is not ("stopped" or "removed") && _ended is { Task.IsCompleted: false })
        {
            Say(
                reason == "lost"
                    ? $"Lost the connection to Helper {helper.Number}"
                    : $"Helper {helper.Number} disconnected",
                reason == "lost" ? NoticeLevel.Warning : NoticeLevel.Info
            );
        }

        Changed?.Invoke();
    }

    private void Map(ScreenBounds screen)
    {
        // Capture And Clicks Land On This Monitor
        Screen = screen;
        s_logger.Info($"Shared Screen: {Screen}");
        Changed?.Invoke();
    }

    private async Task<ShareAnswer> AskAsync(Helper helper, CancellationToken stop)
    {
        // The Page Asks, The Window Comes Forward For It
        _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Question++;
        if (State == ShareState.Waiting)
        {
            Set(ShareState.Asking);
        }
        else
        {
            Changed?.Invoke();
        }

        var answered = await Task.WhenAny(
            _answer.Task,
            helper.Ended.Task,
            _ended?.Task ?? Task.Delay(Timeout.Infinite, stop),
            Task.Delay(s_askLimit, stop)
        );
        if (answered == helper.Ended.Task)
        {
            Say("They left before you answered", NoticeLevel.Info);
        }

        _answer.TrySetResult(ShareAnswer.Deny);
        var answer = await _answer.Task;
        Changed?.Invoke();
        return answer;
    }

    private async Task<string> WatchAsync(CancellationToken stop)
    {
        // Every Helper Gone Or Stopped, Or Keep Sharing Left Unanswered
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
        // Every Helper Learns Why Their Picture Stopped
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

    private void SetReconnecting(Helper helper)
    {
        if (State == ShareState.Live && !helper.Reconnecting)
        {
            s_logger.Info($"Lost The Picture's Link, Reconnecting, Helper {helper.Number}");
            helper.Reconnecting = true;
            Changed?.Invoke();
        }
    }

    private async Task TellStateAgainAsync(Helper helper)
    {
        // Back Again, Their Chips Hear Control And Pause Again
        s_logger.Info($"Got The Picture's Link Back, Helper {helper.Number}");
        await CallAsync("letsControl.setControl", helper.Number, helper.ControlAllowed);
        await CallAsync("letsControl.setNotice", _notice);
    }

    private async Task ResumeAsync(Helper helper)
    {
        if (helper.Resuming || State != ShareState.Live || !_helpers.Contains(helper))
        {
            return;
        }

        // The Other Side Resumes Too, Its Link May Seem Fine
        helper.Resuming = true;
        try
        {
            s_logger.Info($"Lost The Connection, Resuming, Helper {helper.Number}");
            await helper.Peer.TellQuietlyAsync(new { kind = "resume" });
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop);
            limit.CancelAfter(s_resumeLimit);
            await RejoinAsync(helper, limit.Token);

            // Working Again Within The Limit, However It Healed, Or Lost
            while (
                !helper.Ended.Task.IsCompleted
                && !limit.IsCancellationRequested
                && !await _page.IsConnectedAsync(helper.Number)
            )
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), limit.Token)
                    .ContinueWith(_ => { }, TaskScheduler.Default);
            }

            if (helper.Ended.Task.IsCompleted)
            {
                return;
            }

            if (await _page.IsConnectedAsync(helper.Number))
            {
                s_logger.Info($"Resumed The Session, Helper {helper.Number}");
                return;
            }

            helper.Ended.TrySetResult("lost");
        }
        catch (Exception exception)
        {
            // Anything Unexpected Ends It, Never A Session Left Hanging
            s_logger.Error(exception, "Failed To Resume");
            helper.Ended.TrySetResult("lost");
        }
        finally
        {
            helper.Resuming = false;
        }
    }

    private async Task SayGoodbyeAsync(string? reason)
    {
        // Over The Picture's Link And The Relay, Whichever Still Works
        var helpers = _helpers.ToList();
        await CallAsync("letsControl.stop", reason);
        foreach (var helper in helpers)
        {
            await helper.Peer.TellQuietlyAsync(new { kind = "bye", reason });
        }
    }

    private async Task RejoinAsync(Helper helper, CancellationToken limit)
    {
        // Back On The Relay, Then A Fresh Path Through ICE
        while (!limit.IsCancellationRequested && !helper.Ended.Task.IsCompleted)
        {
            var old = helper.Peer;
            try
            {
                var resumed = await old.ResumeAsync(
                    UserSettings.Load().ServerUri,
                    isSharer: true,
                    limit
                );
                // Ended Or Replaced Meanwhile, The Late Link Just Closes
                if (helper.Ended.Task.IsCompleted || helper.Peer != old)
                {
                    await resumed.DisposeAsync();
                    return;
                }

                // Their Old Link Closing Now Means Nothing
                helper.Peer = resumed;
                helper.PartnerLeft = false;
                await old.DisposeAsync();
                _ = ForwardSignalsAsync(helper);
                await CallAsync("letsControl.restart", helper.Number);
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

    private async Task ForwardSignalsAsync(Helper helper)
    {
        // What A Helper's Page Sends Reaches This Page In Order
        var peer = helper.Peer;
        try
        {
            while (true)
            {
                var message = await peer.ReceiveAsync(_stop);
                var kind = message.GetProperty("kind").GetString();
                if (kind == "signal" && message.GetProperty("data").GetString() is { } signal)
                {
                    await CallAsync("letsControl.signalTo", helper.Number, signal);
                }
                else if (kind == "resume")
                {
                    _ = ResumeAsync(helper);
                }
                else if (kind == "bye")
                {
                    helper.Ended.TrySetResult("bye");
                }
            }
        }
        catch (Exception exception)
        {
            // Gone Before It Runs, Or The Relay Restarting Mid Session
            s_logger.Debug($"Stopped Forwarding Signals, {exception.GetType().Name}");
            if (peer == helper.Peer && exception is RelayClosedException { PartnerLeft: true })
            {
                helper.PartnerLeft = true;
            }

            // A Message That Fails Its Seal Ends That Helper
            if (peer == helper.Peer && exception is CryptographicException)
            {
                s_logger.Warn("Refused A Changed Message");
                helper.Ended.TrySetResult("lost");
            }

            // Gone Before It Started, Nothing More Is Sent
            if (!helper.Connected.Task.IsCompleted)
            {
                helper.Ended.TrySetResult("left");
            }
        }
    }

    private async Task EndAsync()
    {
        // Everything Let Go And Reset Before Anything Can Fail
        var wasBusy = IsBusy;
        InputInjector.ReleaseAll();
        PointerHidden?.Invoke();
        _inviting?.Cancel();
        _helpers.Clear();
        _theirsAt = 0;
        _numbered = 0;
        Code = null;
        InviteCode = null;
        AskingToKeep = false;
        Paused = false;
        SoundShared = false;
        Screen = default;
        LiveSince = 0;
        _notice = null;
        _onDefault = true;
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
