using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using LetsControl.Data.Helpers;
using NLog;

namespace LetsControl.Services.Session;

public sealed class NoRoomException() : Exception("No Room");

public sealed class RelayClosedException(string? reason) : Exception($"Relay Closed {reason}")
{
    // The Other App's Link Closed, So The Relay Ended Ours
    public bool PartnerLeft => reason == "Ended";
}

public sealed class InsecureServerException() : Exception("Insecure Server");

public sealed class TooManyTriesException() : Exception("Too Many Tries");

public sealed class OutdatedException() : Exception("Outdated");

public sealed class Peer : IAsyncDisposable
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    // Signaling Is A Few Kilobytes, Like The Relay's Own Limit
    private const int MaxMessage = 64 * 1024;
    private static readonly TimeSpan s_connectLimit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_handshakeLimit = TimeSpan.FromSeconds(30);

    private readonly ClientWebSocket _socket;
    private readonly SemaphoreSlim _sending = new(1, 1);
    private SecureChannel? _channel;
    private Task<ValueWebSocketReceiveResult>? _receiving;
    private bool _disposed;

    private Peer(ClientWebSocket socket)
    {
        _socket = socket;
    }

    // Set Once The Relay Refused This Version, Until LetsControl Closes
    public static bool Outdated { get; private set; }

    public string Room { get; private set; } = "";

    public static async Task<Peer> HostAsync(Uri server, CancellationToken cancellation)
    {
        var peer = await ConnectAsync(server, "host", cancellation);
        try
        {
            // A Room Of Three Or Four Digits, Never More
            var hello = await peer.ReceiveRelayAsync(cancellation);
            peer.Room =
                hello.GetProperty("room").GetString() is { Length: >= 3 and <= 4 } room
                && room.All(char.IsAsciiDigit)
                    ? room
                    : throw new InvalidDataException("Unexpected Room");
            return peer;
        }
        catch
        {
            await peer.DisposeAsync();
            throw;
        }
    }

    public static async Task<Peer> JoinAsync(
        Uri server,
        string room,
        CancellationToken cancellation
    )
    {
        var peer = await ConnectAsync(server, "join/" + room, cancellation);
        try
        {
            _ = await peer.ReceiveRelayAsync(cancellation);
            return peer;
        }
        catch
        {
            await peer.DisposeAsync();
            throw;
        }
    }

    public async Task<Peer> ResumeAsync(Uri server, bool isSharer, CancellationToken cancellation)
    {
        // Back On The Relay By An Id Both Sides Know
        var channel = _channel ?? throw new InvalidOperationException("Not Verified");
        // Each Side Names Itself, Never Meeting Itself
        var role = isSharer ? "sharer" : "helper";
        var peer = await ConnectAsync(server, $"resume/{channel.ResumeId}/{role}", cancellation);
        try
        {
            await peer.WaitForHelperAsync(cancellation);

            // Fresh Keys From Both Sides' Random Halves, Counters At Zero
            var mine = RandomNumberGenerator.GetBytes(32);
            await peer.SendBytesAsync(mine, cancellation);
            var theirs = await peer.ReceiveBytesAsync(cancellation);
            peer._channel = channel.Resumed(isSharer ? [.. mine, .. theirs] : [.. theirs, .. mine]);
            return peer;
        }
        catch
        {
            await peer.DisposeAsync();
            throw;
        }
    }

    public async Task WaitForHelperAsync(CancellationToken cancellation)
    {
        // The Relay Says When Someone Joined The Room
        if (!(await ReceiveRelayAsync(cancellation)).TryGetProperty("peer", out _))
        {
            throw new InvalidDataException("Unexpected Relay Message");
        }
    }

    public async Task VerifyAsync(string code, bool isSharer, CancellationToken cancellation)
    {
        // Off The Window's Thread, The Maths Takes A Moment
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(s_handshakeLimit);
        try
        {
            _channel = await Task.Run(
                () =>
                    SecureChannel.AgreeAsync(
                        code,
                        isSharer,
                        message => SendBytesAsync(message, limit.Token),
                        () => ReceiveBytesAsync(limit.Token)
                    ),
                limit.Token
            );
        }
        catch (Exception exception)
            when (exception is OperationCanceledException or WebSocketException
                && !cancellation.IsCancellationRequested
                && limit.IsCancellationRequested
            )
        {
            // The Other Side Joined But Never Finished Proving The Code
            throw new TimeoutException("Handshake Timed Out", exception);
        }
    }

    public async Task SendAsync(object message, CancellationToken cancellation = default)
    {
        var channel = _channel ?? throw new InvalidOperationException("Not Verified");
        var plain = JsonSerializer.SerializeToUtf8Bytes(message);
        await _sending.WaitAsync(cancellation);
        try
        {
            // Sealed Inside The Lock, So Nonces Leave In Their Order
            await SendBytesAsync(channel.Seal(plain), cancellation);
        }
        finally
        {
            _sending.Release();
        }
    }

    public async Task<JsonElement> ReceiveAsync(CancellationToken cancellation)
    {
        var channel = _channel ?? throw new InvalidOperationException("Not Verified");
        using var document = JsonDocument.Parse(
            channel.Open(await ReceiveBytesAsync(cancellation))
        );
        return document.RootElement.Clone();
    }

    public async Task TellQuietlyAsync(object message)
    {
        // The Link May Be Dead, Then Nothing Is Lost
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await SendAsync(message, limit.Token);
        }
        catch (Exception exception)
            when (IsNetworkFailure(exception) || exception is ObjectDisposedException)
        {
            s_logger.Debug($"Failed To Tell Them, {exception.GetType().Name}");
        }
    }

    public static bool IsNetworkFailure(Exception exception)
    {
        // The Relay Or The Internet, Never A Fault In LetsControl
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
                or TimeoutException
                or OperationCanceledException;
    }

    public async ValueTask DisposeAsync()
    {
        // Disposed Once A Session Runs, And Again As It Ends
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseOutputAsync(
                    WebSocketCloseStatus.NormalClosure,
                    null,
                    limit.Token
                );

                // A Pending Read Makes Disposing Reset, Losing Our Last Words
                await DrainAsync(limit.Token);
            }
        }
        catch (Exception exception)
            when (exception
                    is WebSocketException
                        or OperationCanceledException
                        or IOException
                        or InvalidOperationException
            )
        {
            // Already Gone, Nothing Else To Do
        }

        _socket.Dispose();
        _channel?.Dispose();
        _sending.Dispose();
    }

    private static async Task<Peer> ConnectAsync(
        Uri server,
        string path,
        CancellationToken cancellation
    )
    {
        // Sealed Anyway, TLS Still Hides Who Talks To Whom
        if (server.Scheme != "wss" && !(server.Scheme == "ws" && IsNearby(server)))
        {
            throw new InsecureServerException();
        }

        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

        // A Relay That Stops Answering Pings Counts As Gone
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(20);

        // The Relay Turns Away Every Version But The Newest
        socket.Options.SetRequestHeader("LetsControl-Version", AppInfo.Version.ToString(3));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(s_connectLimit);
        try
        {
            await socket.ConnectAsync(
                new Uri($"{server.AbsoluteUri.TrimEnd('/')}/{path}"),
                limit.Token
            );
            return new Peer(socket);
        }
        catch (WebSocketException) when (socket.HttpStatusCode == HttpStatusCode.NotFound)
        {
            socket.Dispose();
            throw new NoRoomException();
        }
        catch (WebSocketException) when (socket.HttpStatusCode == HttpStatusCode.TooManyRequests)
        {
            // The Relay Allows Few Joins A Minute From One Address
            socket.Dispose();
            throw new TooManyTriesException();
        }
        catch (WebSocketException) when (socket.HttpStatusCode == HttpStatusCode.UpgradeRequired)
        {
            socket.Dispose();
            Outdated = true;
            throw new OutdatedException();
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsNearby(Uri server)
    {
        // This PC Or A Private Address, Like An Office Relay
        if (server.IsLoopback)
        {
            return true;
        }

        if (!IPAddress.TryParse(server.Host, out var address))
        {
            return false;
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? address.IsIPv6UniqueLocal || address.IsIPv6LinkLocal
            : address.GetAddressBytes() is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..];
    }

    private async Task<JsonElement> ReceiveRelayAsync(CancellationToken cancellation)
    {
        // The Relay Speaks Text, The Other App Sealed Binary
        var (type, message) = await ReceiveMessageAsync(cancellation);
        if (type != WebSocketMessageType.Text)
        {
            throw new InvalidDataException("Unexpected Relay Message");
        }

        using var document = JsonDocument.Parse(message);
        return document.RootElement.Clone();
    }

    private async Task<byte[]> ReceiveBytesAsync(CancellationToken cancellation)
    {
        var (type, message) = await ReceiveMessageAsync(cancellation);
        return type == WebSocketMessageType.Binary
            ? message
            : throw new InvalidDataException("Unexpected Relay Message");
    }

    private async Task SendBytesAsync(byte[] message, CancellationToken cancellation)
    {
        await _socket.SendAsync(message, WebSocketMessageType.Binary, true, cancellation);
    }

    private async Task DrainAsync(CancellationToken cancellation)
    {
        // The Relay Read Everything Once It Closes Its End
        var buffer = new byte[256];
        while (_socket.State == WebSocketState.CloseSent)
        {
            if (_receiving is { IsCompleted: false } pending)
            {
                await pending.WaitAsync(cancellation);
            }
            else
            {
                await _socket.ReceiveAsync(buffer, cancellation);
            }
        }
    }

    private async Task<(WebSocketMessageType Type, byte[] Message)> ReceiveMessageAsync(
        CancellationToken cancellation
    )
    {
        var buffer = new byte[MaxMessage];
        var length = 0;
        while (true)
        {
            if (length == buffer.Length)
            {
                throw new InvalidDataException("Message Too Big");
            }

            var receiving = _socket.ReceiveAsync(buffer.AsMemory(length), cancellation).AsTask();
            _receiving = receiving;
            var result = await receiving;
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new RelayClosedException(_socket.CloseStatusDescription);
            }

            length += result.Count;
            if (result.EndOfMessage)
            {
                return (result.MessageType, buffer[..length]);
            }
        }
    }
}
