using System.Security.Cryptography;
using System.Text.Json;
using LetsControl.Data.Enums;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;
using LetsControl.Services.Storage;
using Microsoft.JSInterop;
using NLog;

namespace LetsControl.Services.Session;

public sealed class Controlling
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();
    private static readonly TimeSpan s_connectLimit = TimeSpan.FromSeconds(30);

    // A Lost Connection Gets This Long To Come Back
    private static readonly TimeSpan s_resumeLimit = TimeSpan.FromSeconds(30);

    // One Request For Control, Then A Pause Before Another
    private static readonly TimeSpan s_askAgain = TimeSpan.FromSeconds(10);

    private IJSRuntime? _page;
    private Peer? _peer;
    private CancellationTokenSource? _stop;
    private TaskCompletionSource<string>? _ended;
    private TaskCompletionSource? _connected;
    private bool _resuming;
    private bool _partnerLeft;

    public ControlState State { get; private set; }

    public bool ControlAllowed { get; private set; }

    // Their Screen At One Pixel Each, Scrolled, Instead Of Fitted
    public bool ActualSize { get; private set; }

    public bool Asked { get; private set; }

    // Their Picture Has The Keyboard In The Helper's Window
    public bool RemoteFocused { get; private set; }

    // Their Sound Arrives, Heard Unless Muted Here
    public bool SoundShared { get; private set; }

    public bool SoundMuted { get; private set; }

    // Paused Or Reconnecting, Nothing They Press Would Land
    public bool Held { get; private set; }

    // Every Key Goes To Them, Windows And Alt Tab Included
    public bool KeysCaptured =>
        State == ControlState.Live && ControlAllowed && RemoteFocused && !Held;

    public event Action? Changed;

    // A Line For The Snackbar, Shown By The Layout
    public event Action<string, NoticeLevel>? Said;

    public bool IsBusy => State is ControlState.Starting or ControlState.Live;

    public async Task<bool> ConnectAsync(IJSRuntime page, string typed)
    {
        if (State != ControlState.Off)
        {
            return false;
        }

        if (SessionCode.RoomOf(typed) is not { } room)
        {
            Say("Enter all 9 digits of their code", NoticeLevel.Warning);
            return false;
        }

        _page = page;
        var stopping = new CancellationTokenSource();
        _stop = stopping;
        var stop = stopping.Token;
        using var self = DotNetObjectReference.Create(this);
        var used = false;
        Peer? joined = null;
        try
        {
            Set(ControlState.Connecting);
            var peer = await Peer.JoinAsync(UserSettings.Load().ServerUri, room, stop);
            joined = peer;

            // Joined, The Relay Never Lets Anyone Use This Code Again
            used = true;
            await peer.VerifyAsync(SessionCode.Digits(typed), isSharer: false, stop);

            // Their Yes Or No, However Long They Think
            Set(ControlState.Waiting);
            var answer = await peer.ReceiveAsync(stop);
            if (
                answer.GetProperty("kind").GetString() != "answer"
                || !answer.GetProperty("allowed").GetBoolean()
            )
            {
                Say("They chose not to share their screen", NoticeLevel.Info);
                return true;
            }

            ControlAllowed = answer.GetProperty("control").GetBoolean();
            _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var offered = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            _peer = peer;
            Set(ControlState.Starting);
            await page.InvokeVoidAsync(
                "letsControl.view",
                stop,
                self,
                AppInfo.IceServers,
                ControlAllowed
            );
            _ = ForwardSignalsAsync(peer, _ended, offered, stop);

            // Their Offer, Then Connected, Within Half A Minute
            var limit = Task.Delay(s_connectLimit, stop);
            await Task.WhenAny(offered.Task, _ended.Task, limit);
            stop.ThrowIfCancellationRequested();
            var connecting = await Task.WhenAny(_connected.Task, _ended.Task, limit);
            if (connecting != _connected.Task)
            {
                // Disconnect Pressed Meanwhile Needs No Message
                if (
                    !stop.IsCancellationRequested
                    && _ended.Task is not { IsCompletedSuccessfully: true, Result: "stopped" }
                )
                {
                    Say(
                        _ended.Task.IsCompleted
                            ? "They stopped before the session started"
                            : "Could not connect, check the internet on both PCs",
                        NoticeLevel.Warning
                    );
                }

                return true;
            }

            // The Relay Link Stays Open, Late Candidates Still Pass
            Set(ControlState.Live);
            s_logger.Info(
                ControlAllowed ? "Started Controlling A Screen" : "Started Viewing A Screen"
            );
            var reason = await _ended.Task.WaitAsync(stop);
            s_logger.Info($"Ended The Session, {reason}");

            // Your Own Disconnect Needs No Message
            var (text, level) = reason switch
            {
                "stopped" => ((string?)null, NoticeLevel.Info),
                "lost" => (
                    "Lost the connection, check the internet on both PCs",
                    NoticeLevel.Warning
                ),
                "unanswered" => ("Sharing stopped, nobody said to keep going", NoticeLevel.Info),
                _ => ("They stopped sharing", NoticeLevel.Info),
            };
            if (text is not null)
            {
                Say(text, level);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Cancelled Or Disconnected By The Helper
        }
        catch (NoRoomException)
        {
            Say("Nobody is waiting with this code, ask them to read it again", NoticeLevel.Warning);
        }
        catch (TooManyTriesException)
        {
            Say("Too many tries, wait a minute and try again", NoticeLevel.Warning);
        }
        catch (OutdatedException)
        {
            // The Page Shows How To Get The Newest
            s_logger.Warn("Needs A Newer Version");
        }
        catch (WrongCodeException)
        {
            // Their App Burns That Code And Shows A New One
            s_logger.Warn("Entered A Wrong Code");
            Say("Wrong code, ask them for the new one on their screen", NoticeLevel.Warning);
        }
        catch (TimeoutException)
        {
            Say("Could not connect, check the internet on both PCs", NoticeLevel.Warning);
        }
        catch (RelayClosedException)
        {
            Say("They closed LetsControl before answering", NoticeLevel.Info);
        }
        catch (Exception exception) when (Peer.IsNetworkFailure(exception))
        {
            s_logger.Warn(
                $"Failed To Reach The Relay, {exception.GetBaseException().GetType().Name}"
            );
            Say("Could not reach the server, check your internet", NoticeLevel.Error);
        }
        catch (Exception exception)
        {
            // Anything Unexpected Is Logged, The Page Returns To The Code
            s_logger.Error(exception, "Failed To View");
            Say("Could not show their screen, try again", NoticeLevel.Error);
        }
        finally
        {
            // Over At Once, Keys Return Before Links Close
            var wasBusy = IsBusy;
            var resumed = _peer;
            _peer = null;
            ControlAllowed = false;
            ActualSize = false;
            Asked = false;
            RemoteFocused = false;
            Held = false;
            SoundShared = false;
            SoundMuted = false;
            _partnerLeft = false;
            _resuming = false;
            Set(ControlState.Off);
            if (wasBusy)
            {
                await page.CallAsync("letsControl.stop");
            }

            // A Resumed Link Replaced The First, Both Close
            if (resumed is not null)
            {
                await resumed.DisposeAsync();
            }

            if (joined is not null)
            {
                await joined.DisposeAsync();
            }

            stopping.Dispose();
            if (_stop == stopping)
            {
                _stop = null;
            }
        }

        return used;
    }

    public async Task StopAsync()
    {
        if (IsBusy && _page is not null)
        {
            // Goodbye Over The Picture's Link And The Relay, Then Stopped
            await _page.CallAsync("letsControl.stop");
            if (_peer is { } peer)
            {
                await peer.TellQuietlyAsync(new { kind = "bye" });
            }

            _ended?.TrySetResult("stopped");
            return;
        }

        _stop?.Cancel();
    }

    public Task FullScreenAsync()
    {
        return _page?.CallAsync("letsControl.fullScreen") ?? Task.CompletedTask;
    }

    public Task FocusPictureAsync()
    {
        return _page?.CallAsync("letsControl.focus") ?? Task.CompletedTask;
    }

    public async Task SetActualSizeAsync(bool actualSize)
    {
        ActualSize = actualSize;
        await (_page?.CallAsync("letsControl.actualSize", actualSize) ?? Task.CompletedTask);
        Changed?.Invoke();
    }

    public Task TypeAsync(string text)
    {
        // Their PC Types It, Whatever Keyboard Layout Either Has
        return _page?.CallAsync("letsControl.typeText", text) ?? Task.CompletedTask;
    }

    public Task SendKeyAsync(string code, bool down)
    {
        // A Key Windows Would Catch, Caught First And Sent Over
        return _page?.CallAsync("letsControl.key", code, down) ?? Task.CompletedTask;
    }

    public async Task<PictureInfo?> ReadPictureAsync()
    {
        try
        {
            return State == ControlState.Live && _page is not null
                ? await _page.InvokeAsync<PictureInfo?>("letsControl.picture")
                : null;
        }
        catch (Exception exception)
            when (exception is JSException or JSDisconnectedException or TaskCanceledException)
        {
            // Read Again Next Second
            return null;
        }
    }

    [JSInvokable]
    public void OnFocus(bool focused)
    {
        if (focused != RemoteFocused)
        {
            RemoteFocused = focused;
            Changed?.Invoke();
        }
    }

    [JSInvokable]
    public void OnSound(bool shared)
    {
        SoundShared = shared;
        Changed?.Invoke();
    }

    public async Task SetMutedAsync(bool muted)
    {
        SoundMuted = muted;
        await (_page?.CallAsync("letsControl.muteSound", muted) ?? Task.CompletedTask);
        Changed?.Invoke();
    }

    [JSInvokable]
    public void OnHeld(bool held)
    {
        if (held != Held)
        {
            Held = held;
            Changed?.Invoke();
        }
    }

    public async Task AskForControlAsync()
    {
        if (State != ControlState.Live || ControlAllowed || Asked || _page is null)
        {
            return;
        }

        s_logger.Info("Asked For Control");
        Asked = true;
        Changed?.Invoke();
        await _page.CallAsync("letsControl.ask");
        await Task.Delay(s_askAgain);
        Asked = false;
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
    public void OnFailed()
    {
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
    public void OnControl(bool allowed)
    {
        if (State != ControlState.Live || allowed == ControlAllowed)
        {
            return;
        }

        ControlAllowed = allowed;
        Say(allowed ? "They gave you control" : "They took back control", NoticeLevel.Info);
        Changed?.Invoke();
    }

    private async Task ResumeAsync()
    {
        if (
            _resuming
            || State != ControlState.Live
            || _ended is not { } ended
            || _stop is not { } stop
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
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            limit.CancelAfter(s_resumeLimit);
            await RejoinAsync(ended, stop.Token, limit.Token);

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

    private async Task RejoinAsync(
        TaskCompletionSource<string> ended,
        CancellationToken stop,
        CancellationToken limit
    )
    {
        // Back On The Relay, Their Page Then Offers New Paths
        while (!limit.IsCancellationRequested && !ended.Task.IsCompleted && _peer is { } old)
        {
            try
            {
                var resumed = await old.ResumeAsync(
                    UserSettings.Load().ServerUri,
                    isSharer: false,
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
                _ = ForwardSignalsAsync(resumed, ended, null, stop);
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
        TaskCompletionSource? offered,
        CancellationToken stop
    )
    {
        // What The Sharer's Page Sends Reaches This Page In Order
        try
        {
            while (true)
            {
                var message = await peer.ReceiveAsync(stop);
                var kind = message.GetProperty("kind").GetString();
                if (
                    kind == "signal"
                    && message.GetProperty("data").GetString() is { } signal
                    && _page is not null
                )
                {
                    offered?.TrySetResult();
                    await _page.CallAsync("letsControl.signal", signal);
                }
                else if (kind == "resume")
                {
                    _ = ResumeAsync();
                }
                else if (kind == "bye")
                {
                    ended.TrySetResult(
                        message.TryGetProperty("reason", out var reason)
                        && reason.ValueKind == JsonValueKind.String
                        && reason.GetString() == "unanswered"
                            ? "unanswered"
                            : "bye"
                    );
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

            if (State != ControlState.Live)
            {
                ended.TrySetResult("left");
            }
        }
    }

    private void Say(string text, NoticeLevel level)
    {
        // What The Person Saw, So A Report Can Be Answered
        s_logger.Info($"Said \"{text}\"");
        Said?.Invoke(text, level);
    }

    private void Set(ControlState state)
    {
        State = state;
        Changed?.Invoke();
    }
}
