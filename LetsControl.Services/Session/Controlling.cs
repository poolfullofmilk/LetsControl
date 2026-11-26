using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using LetsControl.Data.Enums;
using LetsControl.Data.Helpers;
using LetsControl.Services.Storage;
using Microsoft.JSInterop;
using NLog;

namespace LetsControl.Services.Session;

public sealed class Controlling
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();
    private static readonly TimeSpan s_connectLimit = TimeSpan.FromSeconds(30);

    private IJSRuntime? _page;
    private Peer? _peer;
    private CancellationTokenSource? _stop;
    private TaskCompletionSource<string>? _ended;
    private TaskCompletionSource? _connected;

    public ControlState State { get; private set; }

    public bool ControlAllowed { get; private set; }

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
        _stop = new CancellationTokenSource();
        var stop = _stop.Token;
        using var self = DotNetObjectReference.Create(this);
        var used = false;
        try
        {
            Set(ControlState.Connecting);
            await using var peer = await Peer.JoinAsync(UserSettings.Load().ServerUri, room, stop);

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
                peer.IceServers,
                ControlAllowed
            );
            _ = ForwardSignalsAsync(peer, _ended, offered, stop);

            // They May Still Be Picking A Screen, However Long
            await Task.WhenAny(offered.Task, _ended.Task).WaitAsync(stop);

            // Then Connected Within Half A Minute, Or Not At All
            var connecting = await Task.WhenAny(
                _connected.Task,
                _ended.Task,
                Task.Delay(s_connectLimit, stop)
            );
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
            if (reason == "stopped")
            {
                return true;
            }

            var (text, level) =
                reason == "lost"
                    ? ("Lost the connection, check the internet on both PCs", NoticeLevel.Warning)
                    : ("They stopped sharing", NoticeLevel.Info);
            Say(text, level);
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
        catch (WrongCodeException)
        {
            // Their App Burns That Code And Shows A New One
            s_logger.Warn("Entered A Wrong Code");
            Say("Wrong code, ask them for the new one on their screen", NoticeLevel.Warning);
        }
        catch (RelayClosedException)
        {
            Say("They closed LetsControl before answering", NoticeLevel.Info);
        }
        catch (Exception exception) when (IsOffline(exception))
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
            if (IsBusy)
            {
                await page.CallAsync("letsControl.stop");
            }

            _peer = null;
            _stop.Dispose();
            _stop = null;
            ControlAllowed = false;
            Set(ControlState.Off);
        }

        return used;
    }

    public async Task StopAsync()
    {
        if (IsBusy && _page is not null)
        {
            // Goodbye Goes Out, Then The Session Ends As Stopped
            await _page.CallAsync("letsControl.stop");
            _ended?.TrySetResult("stopped");
            return;
        }

        _stop?.Cancel();
    }

    public Task FullScreenAsync()
    {
        return _page?.CallAsync("letsControl.fullScreen") ?? Task.CompletedTask;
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

    private async Task ForwardSignalsAsync(
        Peer peer,
        TaskCompletionSource<string> ended,
        TaskCompletionSource offered,
        CancellationToken stop
    )
    {
        // What The Sharer's Page Sends Reaches This Page In Order
        try
        {
            while (true)
            {
                var message = await peer.ReceiveAsync(stop);
                if (
                    message.GetProperty("kind").GetString() == "signal"
                    && message.GetProperty("data").GetString() is { } signal
                    && _page is not null
                )
                {
                    offered.TrySetResult();
                    await _page.CallAsync("letsControl.signal", signal);
                }
            }
        }
        catch (Exception exception)
        {
            // Gone Before It Runs, Or The Relay Restarting Mid Session
            s_logger.Debug($"Stopped Forwarding Signals, {exception.GetType().Name}");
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

    private static bool IsOffline(Exception exception)
    {
        return exception
            is WebSocketException
                or HttpRequestException
                or IOException
                or InvalidDataException
                or JsonException
                or KeyNotFoundException
                or InvalidOperationException
                or InsecureServerException
                or OperationCanceledException
                or CryptographicException;
    }
}
