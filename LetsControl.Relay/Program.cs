using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;

// Pairs Two Apps By Room, Never Seeing The Secret Digits
var builder = WebApplication.CreateBuilder(args);

// Request Lines Name Rooms And Ids, So Never Logged
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.WebHost.ConfigureKestrel(options =>
{
    // Nothing Here Reads A Body Or Names Its Server
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 0;
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // A Join Guesses A Room, So Each Address Gets Few
    options.AddPolicy("join", context => PerAddress(context, 10));
    options.AddPolicy("host", context => PerAddress(context, 30));
    options.AddPolicy("resume", context => PerAddress(context, 30));
});

var app = builder.Build();
var relay = new Relay(app.Configuration, app.Logger);

// Pinged Every 20 S, A Silent App Is Dropped
app.UseWebSockets(
    new WebSocketOptions
    {
        KeepAliveInterval = TimeSpan.FromSeconds(20),
        KeepAliveTimeout = TimeSpan.FromSeconds(20),
    }
);
app.UseRateLimiter();
app.MapGet("/", () => "LetsControl Relay");
app.Map("/host", relay.HostAsync).RequireRateLimiting("host");
app.Map("/join/{room}", relay.JoinAsync).RequireRateLimiting("join");
app.Map("/resume/{id}/{role?}", relay.ResumeAsync).RequireRateLimiting("resume");
app.Run();

static RateLimitPartition<string> PerAddress(HttpContext context, int perMinute)
{
    // Refused Anyway, So A Web Page Spends Nobody's Budget
    if (!context.WebSockets.IsWebSocketRequest || context.Request.Headers.Origin.Count > 0)
    {
        return RateLimitPartition.GetNoLimiter("Refused");
    }

    // Sliding, So No Window's Edge Lets Twice As Many Through
    return RateLimitPartition.GetSlidingWindowLimiter(
        Relay.AddressOf(context),
        _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = perMinute,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6,
        }
    );
}

internal sealed class Relay
{
    // A Code Waits This Long, Then The App Shows Another
    private static readonly TimeSpan s_waitLimit = TimeSpan.FromMinutes(30);

    // The First App Back Waits This Long For The Other
    private static readonly TimeSpan s_resumeWait = TimeSpan.FromMinutes(1);

    // Taken As It Gave Up, Pairing Ends In Moments
    private static readonly TimeSpan s_pairingLimit = TimeSpan.FromSeconds(10);

    // An App That Never Answers A Close Is Cut Off
    private static readonly TimeSpan s_closeGrace = TimeSpan.FromSeconds(5);

    // TURN Passwords Last A Working Day, Longer Than Any Session
    private static readonly TimeSpan s_turnLifetime = TimeSpan.FromHours(12);

    private static readonly byte[] s_peerMessage = JsonSerializer.SerializeToUtf8Bytes(
        new PeerMessage(true),
        RelayJson.Default.PeerMessage
    );

    // Signaling Is A Few Kilobytes, Nothing Bigger Passes
    private const int MaxMessage = 64 * 1024;

    // A Session's Signaling Is Tens Of Kilobytes, A Pipe Closes
    private const int MostForwarded = 256 * 1024;

    // Ponytail: Ten Connections An Address, Raise For Shared Offices
    private const int MostConnections = 10;

    private readonly IConfiguration _configuration;
    private readonly ILogger _logger;
    private readonly string[] _iceUrls;
    private readonly byte[]? _turnSecret;
    private readonly IceServer[] _plainIce;
    private readonly int _mostOpen;
    private readonly ConcurrentDictionary<string, Room> _rooms = new();
    private readonly Dictionary<string, Resuming> _resumes = [];
    private readonly Dictionary<string, int> _heldBy = [];
    private int _open;

    public Relay(IConfiguration configuration, ILogger logger)
    {
        _configuration = configuration;
        _logger = logger;
        _iceUrls =
        [
            .. configuration
                .GetSection("Ice:Urls")
                .GetChildren()
                .Select(child => child.Value)
                .OfType<string>(),
        ];
        _turnSecret = configuration["Ice:TurnSecret"] is { Length: > 0 } secret
            ? Encoding.UTF8.GetBytes(secret)
            : null;

        // Without TURN The List Never Changes, So Built Once
        _plainIce = [.. _iceUrls.Select(url => new IceServer(url))];

        // Under B1's 350 WebSockets, So The Relay Refuses Cleanly
        _mostOpen = int.TryParse(configuration["Limits:Connections"], out var most) ? most : 300;
    }

    public static string AddressOf(HttpContext context)
    {
        // A Tunnel Hands Out A Whole /48, So Prefixes Count
        var address = context.Connection.RemoteIpAddress;
        if (address is null)
        {
            return "";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? Convert.ToHexString(address.GetAddressBytes(), 0, 6)
            : address.ToString();
    }

    public async Task HostAsync(HttpContext context)
    {
        var address = AddressOf(context);
        if (RefusalOf(context, address, true) is { } refusal)
        {
            context.Response.StatusCode = refusal;
            return;
        }

        var room = new Room();
        try
        {
            using var host = await context.WebSockets.AcceptWebSocketAsync();
            room.Host = host;
            if (Allocate(room) is not { } id)
            {
                await host.CloseOutputAsync(
                    WebSocketCloseStatus.EndpointUnavailable,
                    "Busy",
                    default
                );
                return;
            }

            LogRooms("Opened");
            await SendAsync(
                host,
                JsonSerializer.SerializeToUtf8Bytes(
                    new HostMessage(id, IceFor()),
                    RelayJson.Default.HostMessage
                )
            );

            // Unpaired After The Limit, The Code Expires
            using var expiry = new Timer(
                _ =>
                {
                    // Taken Here, So A Join Never Races The Close
                    if (Take(room))
                    {
                        _ = EndAsync(host, "Expired");
                    }
                },
                null,
                s_waitLimit,
                Timeout.InfiniteTimeSpan
            );

            // The Host's Messages Go To Its Viewer, Once One Joined
            await ForwardAsync(host, () => room.Viewer, context.RequestAborted);
        }
        catch (Exception exception) when (IsDisconnect(exception))
        {
            // A Closed Laptop Or A Lost Network, Nothing To Report
        }
        finally
        {
            if (Take(room))
            {
                LogRooms("Closed");
            }

            await EndAsync(room.Viewer);
            Release(address);
        }
    }

    public async Task JoinAsync(HttpContext context, string room)
    {
        var address = AddressOf(context);
        if (RefusalOf(context, address, true) is { } refusal)
        {
            context.Response.StatusCode = refusal;
            return;
        }

        // One Join Per Room Ever, So One Guess Per Code
        if (!_rooms.TryGetValue(room, out var waiting) || !Take(waiting))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            Release(address);
            return;
        }

        LogRooms("Paired");
        try
        {
            using var viewer = await context.WebSockets.AcceptWebSocketAsync();

            // The Viewer Hears First, So No Two Sends Ever Overlap
            await SendAsync(
                viewer,
                JsonSerializer.SerializeToUtf8Bytes(
                    new JoinMessage(IceFor(), true),
                    RelayJson.Default.JoinMessage
                )
            );
            waiting.Viewer = viewer;
            await SendAsync(waiting.Host!, s_peerMessage);
            await ForwardAsync(viewer, () => waiting.Host, context.RequestAborted);
        }
        catch (Exception exception) when (IsDisconnect(exception))
        {
            // A Closed Laptop Or A Lost Network, Nothing To Report
        }
        finally
        {
            await EndAsync(waiting.Host);
            Release(address);
        }
    }

    public async Task ResumeAsync(HttpContext context, string id, string? role)
    {
        // Both Apps Come Back With An Id Only They Know
        if (
            id.Length != 64
            || !id.All(char.IsAsciiHexDigitLower)
            || role is not (null or "sharer" or "helper")
        )
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        // Sides Pair Only With The Other, Older Apps With Anyone
        var ownKey = role is null ? id : $"{id}/{role}";
        var partnerKey = role switch
        {
            "sharer" => $"{id}/helper",
            "helper" => $"{id}/sharer",
            _ => id,
        };

        // A Running Session Resumes Across A Release
        var address = AddressOf(context);
        if (RefusalOf(context, address, false) is { } refusal)
        {
            context.Response.StatusCode = refusal;
            return;
        }

        WebSocket? other = null;
        try
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            var mine = new Resuming(socket);
            if (Meet(ownKey, partnerKey, mine) is { } first)
            {
                other = first.Socket;
                try
                {
                    // The Second Back Tells Both, So Sends Never Overlap
                    await SendAsync(socket, s_peerMessage);
                    await SendAsync(other, s_peerMessage);
                    first.Partner.TrySetResult(socket);
                }
                catch
                {
                    // Never Leave The First Waiting For A Failed Pairing
                    first.Partner.TrySetCanceled();
                    throw;
                }

                _logger.LogInformation("Resumed A Session");
            }
            else
            {
                var waited = await Task.WhenAny(
                    mine.Partner.Task,
                    Task.Delay(s_resumeWait, context.RequestAborted)
                );
                if (waited != mine.Partner.Task && Forget(ownKey, mine))
                {
                    return;
                }

                // Taken Meanwhile, The Other Side's Sends Finish Soon
                other = await mine.Partner.Task.WaitAsync(s_pairingLimit);
            }

            await ForwardAsync(socket, () => other, context.RequestAborted);
        }
        catch (Exception exception) when (IsDisconnect(exception))
        {
            // A Closed Laptop Or A Lost Network, Nothing To Report
        }
        finally
        {
            await EndAsync(other);
            Release(address);
        }
    }

    private Resuming? Meet(string ownKey, string partnerKey, Resuming mine)
    {
        // One Step, So Two Sides Arriving At Once Always Meet
        lock (_resumes)
        {
            if (_resumes.Remove(partnerKey, out var first))
            {
                return first;
            }

            // A Newer Try From One Side Replaces Its Stale One
            if (_resumes.Remove(ownKey, out var stale))
            {
                stale.Partner.TrySetCanceled();
            }

            _resumes[ownKey] = mine;
            return null;
        }
    }

    private bool Forget(string ownKey, Resuming mine)
    {
        // Still Waiting Alone, Neither Taken Nor Replaced Meanwhile
        lock (_resumes)
        {
            return _resumes.TryGetValue(ownKey, out var waiting)
                && waiting == mine
                && _resumes.Remove(ownKey);
        }
    }

    private int? RefusalOf(HttpContext context, string address, bool gated)
    {
        // Browsers Always Send An Origin, The App Never Does
        if (!context.WebSockets.IsWebSocketRequest)
        {
            return StatusCodes.Status400BadRequest;
        }

        if (context.Request.Headers.Origin.Count > 0)
        {
            return StatusCodes.Status403Forbidden;
        }

        // Read Each Time, So A Newly Deployed Setting Applies
        if (
            gated
            && Version.TryParse(_configuration["Update:Latest"], out var latest)
            && !(
                Version.TryParse(context.Request.Headers["LetsControl-Version"], out var version)
                && Normal(version) >= Normal(latest)
            )
        )
        {
            return StatusCodes.Status426UpgradeRequired;
        }

        return Hold(address);
    }

    private int? Hold(string address)
    {
        lock (_heldBy)
        {
            if (_open >= _mostOpen)
            {
                return StatusCodes.Status503ServiceUnavailable;
            }

            // A Few Connections Per Address, So None Fills Every Room
            var held = _heldBy.GetValueOrDefault(address);
            if (held >= MostConnections)
            {
                return StatusCodes.Status429TooManyRequests;
            }

            _heldBy[address] = held + 1;
            _open++;
            return null;
        }
    }

    private void Release(string address)
    {
        lock (_heldBy)
        {
            if (_heldBy.TryGetValue(address, out var held))
            {
                _open--;
                if (held > 1)
                {
                    _heldBy[address] = held - 1;
                }
                else
                {
                    _heldBy.Remove(address);
                }
            }
        }
    }

    private bool Take(Room room)
    {
        // Paired, Expired Or Gone, Its Number Is Free Again
        if (Interlocked.Exchange(ref room.Taken, 1) != 0)
        {
            return false;
        }

        if (room.Id is { } id)
        {
            _rooms.TryRemove(new KeyValuePair<string, Room>(id, room));
        }

        return true;
    }

    private void LogRooms(string change)
    {
        // Counts Only, Never A Room Or An Address
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("{Change} A Room, {Count} Waiting", change, _rooms.Count);
        }
    }

    private string? Allocate(Room room)
    {
        // Ponytail: 900 Rooms, Add A Digit If Ever Full
        for (var attempt = 0; attempt < 64; attempt++)
        {
            var id = RandomNumberGenerator
                .GetInt32(100, 1000)
                .ToString(CultureInfo.InvariantCulture);
            room.Id = id;
            if (_rooms.TryAdd(id, room))
            {
                return id;
            }
        }

        room.Id = null;
        return null;
    }

    private IceServer[] IceFor()
    {
        if (_turnSecret is null)
        {
            return _plainIce;
        }

        // Signed Short Lived TURN Passwords, Named At Random
        var expiry = DateTimeOffset.UtcNow.Add(s_turnLifetime).ToUnixTimeSeconds();
        var username = $"{expiry}:{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}";
        var password = Convert.ToBase64String(
            HMACSHA1.HashData(_turnSecret, Encoding.UTF8.GetBytes(username))
        );
        return
        [
            .. _iceUrls.Select(url =>
                url.StartsWith("turn", StringComparison.OrdinalIgnoreCase)
                    ? new IceServer(url, username, password)
                    : new IceServer(url)
            ),
        ];
    }

    private static async Task ForwardAsync(
        WebSocket from,
        Func<WebSocket?> to,
        CancellationToken cancellation
    )
    {
        var forwarded = 0;
        while (true)
        {
            // Waits Without A Buffer, So An Idle Link Holds None
            var result = await from.ReceiveAsync(Memory<byte>.Empty, cancellation);
            var buffer = ArrayPool<byte>.Shared.Rent(MaxMessage);
            try
            {
                var length = 0;
                while (!result.EndOfMessage)
                {
                    if (length == MaxMessage)
                    {
                        // Too Big To Be Signaling, Cut Off Without A Send
                        from.Abort();
                        return;
                    }

                    result = await from.ReceiveAsync(
                        buffer.AsMemory(length, MaxMessage - length),
                        cancellation
                    );
                    length += result.Count;
                }

                // Answered, So The App's Own Close Completes Cleanly
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    if (from.State == WebSocketState.CloseReceived)
                    {
                        await from.CloseOutputAsync(
                            WebSocketCloseStatus.NormalClosure,
                            null,
                            default
                        );
                    }

                    return;
                }

                // Apps Only Send Sealed Binary Messages, And Only Once Paired
                if (
                    result.MessageType != WebSocketMessageType.Binary
                    || to() is not { State: WebSocketState.Open } peer
                )
                {
                    return;
                }

                // A Relay For Signaling, Never A Free Pipe For Data
                forwarded += length;
                if (forwarded > MostForwarded)
                {
                    from.Abort();
                    return;
                }

                // Never The Sender's Token, Its Last Word Still Arrives
                await peer.SendAsync(
                    buffer.AsMemory(0, length),
                    WebSocketMessageType.Binary,
                    true,
                    default
                );
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    private static async Task SendAsync(WebSocket socket, byte[] message)
    {
        await socket.SendAsync(message, WebSocketMessageType.Text, true, default);
    }

    private static async Task EndAsync(WebSocket? socket, string reason = "Ended")
    {
        // Either Side Leaving Ends The Session For Both
        if (socket is not { State: WebSocketState.Open or WebSocketState.CloseReceived })
        {
            return;
        }

        try
        {
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, reason, default);
            _ = AbortLaterAsync(socket);
        }
        catch (Exception exception) when (IsDisconnect(exception))
        {
            // Already Gone
        }
    }

    private static async Task AbortLaterAsync(WebSocket socket)
    {
        await Task.Delay(s_closeGrace);
        if (socket.State != WebSocketState.Closed)
        {
            socket.Abort();
        }
    }

    private static Version Normal(Version version)
    {
        // 1.0 And 1.0.0 Are The Same Release
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
    }

    private static bool IsDisconnect(Exception exception)
    {
        return exception
            is WebSocketException
                or IOException
                or OperationCanceledException
                or ObjectDisposedException
                or TimeoutException;
    }

    private sealed class Room
    {
        public WebSocket? Host;

        public volatile WebSocket? Viewer;

        public string? Id;

        public int Taken;
    }

    private sealed record Resuming(WebSocket Socket)
    {
        public TaskCompletionSource<WebSocket> Partner { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

internal sealed record IceServer(string Urls, string? Username = null, string? Credential = null);

internal sealed record HostMessage(string Room, IceServer[] Ice);

internal sealed record JoinMessage(IceServer[] Ice, bool Peer);

internal sealed record PeerMessage(bool Peer);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
)]
[JsonSerializable(typeof(HostMessage))]
[JsonSerializable(typeof(JoinMessage))]
[JsonSerializable(typeof(PeerMessage))]
internal sealed partial class RelayJson : JsonSerializerContext;
