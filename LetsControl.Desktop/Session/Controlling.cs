using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using LetsControl.Desktop.Helpers;
using LetsControl.Desktop.Interop;
using Microsoft.JSInterop;
using MudBlazor;
using NLog;

namespace LetsControl.Desktop.Session;

public enum ControlState
{
    Off,
    Connecting,
    Waiting,
    Starting,
    Live,
}

// The Helper's Side: Their Code, Their Yes, Then Their Screen Until Someone Stops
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
    public event Action<string, Severity>? Said;

    public bool IsBusy => State is ControlState.Starting or ControlState.Live;

    public async Task ConnectAsync(IJSRuntime page, string typed)
    {
        if (State != ControlState.Off)
        {
            return;
        }

        if (SessionCode.RoomOf(typed) is not { } room)
        {
            Said?.Invoke("Enter all 9 digits of their code", Severity.Warning);
            return;
        }

        _page = page;
        _stop = new CancellationTokenSource();
        var stop = _stop.Token;
        using var self = DotNetObjectReference.Create(this);
        try
        {
            Set(ControlState.Connecting);
            await using var peer = await Peer.JoinAsync(UserSettings.Load().ServerUri, room, stop);
            await peer.VerifyAsync(SessionCode.Digits(typed), isSharer: false, stop);

            // Their Yes Or No, However Long They Think
            Set(ControlState.Waiting);
            var answer = await peer.ReceiveAsync(stop);
            if (
                answer.GetProperty("t").GetString() != "answer"
                || !answer.GetProperty("allowed").GetBoolean()
            )
            {
                Said?.Invoke("They chose not to share their screen", Severity.Info);
                return;
            }

            ControlAllowed = answer.GetProperty("control").GetBoolean();
            _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _peer = peer;
            Set(ControlState.Starting);
            await page.InvokeVoidAsync("letsControl.view", stop, self, peer.IceServers, ControlAllowed);
            var signals = ForwardSignalsAsync(peer, _ended, stop);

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
                        ? "They stopped before the session started"
                        : "Could not connect, check the internet on both PCs",
                    Severity.Warning
                );
                return;
            }

            // Live, The Relay Steps Out And The Two PCs Talk Directly
            Set(ControlState.Live);
            _peer = null;
            await peer.DisposeAsync();
            await signals;
            s_logger.Info(ControlAllowed ? "Controlling A Screen" : "Viewing A Screen");
            var reason = await _ended.Task.WaitAsync(stop);
            s_logger.Info($"Session Ended, {reason}");
            Said?.Invoke(reason == "stopped" ? "You disconnected" : "They stopped sharing", Severity.Info);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Cancelled Or Disconnected By The Helper
        }
        catch (NoRoomException)
        {
            Said?.Invoke("Nobody is waiting with this code, ask them to read it again", Severity.Warning);
        }
        catch (WrongCodeException)
        {
            // Their App Burns That Code And Shows A New One
            s_logger.Warn("Entered A Wrong Code");
            Said?.Invoke("Wrong code, ask them for the new one on their screen", Severity.Warning);
        }
        catch (RelayClosedException)
        {
            Said?.Invoke("They closed LetsControl before answering", Severity.Info);
        }
        catch (Exception exception) when (IsOffline(exception))
        {
            s_logger.Warn($"Relay Unreachable, {exception.GetType().Name}: {exception.Message}");
            Said?.Invoke("Could not reach the server, check your internet", Severity.Error);
        }
        catch (Exception exception)
        {
            // Anything Unexpected Is Logged, The Page Goes Back To The Code
            s_logger.Error(exception, "Failed To View");
            Said?.Invoke("Could not show their screen, try again", Severity.Error);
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
    }

    public async Task StopAsync()
    {
        if (IsBusy && _page is not null)
        {
            // Goodbye Goes Out Before The Session Ends
            await _page.CallAsync("letsControl.stop");
        }

        _stop?.Cancel();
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
    public void OnControl(bool allowed)
    {
        if (State != ControlState.Live || allowed == ControlAllowed)
        {
            return;
        }

        ControlAllowed = allowed;
        Said?.Invoke(
            allowed ? "They gave you control" : "They took back control",
            Severity.Info
        );
        Changed?.Invoke();
    }

    public Task FullScreenAsync()
    {
        return _page?.CallAsync("letsControl.fullScreen") ?? Task.CompletedTask;
    }

    private async Task ForwardSignalsAsync(
        Peer peer,
        TaskCompletionSource<string> ended,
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
                    message.GetProperty("t").GetString() == "signal"
                    && message.GetProperty("d").GetString() is { } signal
                    && _page is not null
                )
                {
                    await _page.CallAsync("letsControl.signal", signal);
                }
            }
        }
        catch (Exception exception)
        {
            // Whatever Stopped It, Before The Session Runs The Sharer Is Gone
            s_logger.Debug($"Stopped Forwarding Signals, {exception.GetType().Name}");
            if (State != ControlState.Live)
            {
                ended.TrySetResult("left");
            }
        }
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
                or System.Security.Cryptography.CryptographicException;
    }
}
