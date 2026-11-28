using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;

// Pairs Two Apps By Room, Never Seeing The Secret Digits
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // A Join Guesses A Room, So Each Address Gets Few
    options.AddPolicy("join", context => PerAddress(context, 10));
    options.AddPolicy("host", context => PerAddress(context, 30));
});

var app = builder.Build();
var ice = app.Configuration.GetSection("Ice");
var relay = new Relay(
    ice.GetSection("Urls").Get<string[]>() ?? [],
    ice["TurnSecret"] is { Length: > 0 } secret ? Encoding.UTF8.GetBytes(secret) : null,
    Version.TryParse(app.Configuration["Update:Latest"], out var latest) ? latest : null,
    app.Logger
);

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
app.Map("/resume/{id}", relay.ResumeAsync).RequireRateLimiting("join");
app.Run();

static RateLimitPartition<string> PerAddress(HttpContext context, int perMinute)
{
    return RateLimitPartition.GetFixedWindowLimiter(
        Relay.AddressOf(context),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = perMinute,
            Window = TimeSpan.FromMinutes(1),
        }
    );
}

internal sealed class Relay(string[] iceUrls, byte[]? turnSecret, Version? latest, ILogger logger)
{
    // A Code Waits This Long, Then The App Shows Another
    private static readonly TimeSpan s_waitLimit = TimeSpan.FromMinutes(30);

    // The First App Back Waits This Long For The Other
    private static readonly TimeSpan s_resumeWait = TimeSpan.FromMinutes(1);

    // An App That Never Answers A Close Is Cut Off
    private static readonly TimeSpan s_closeGrace = TimeSpan.FromSeconds(5);

    // Signaling Is A Few Kilobytes, Nothing Bigger Passes
    private const int MaxMessage = 64 * 1024;

    // A Session's Signaling Is Tens Of Kilobytes, A Pipe Closes
    private const int MostForwarded = 256 * 1024;

    // Ponytail: Ten Connections An Address, Raise For Shared Offices
    private const int MostConnections = 10;

    // TURN Passwords Last A Working Day, Longer Than Any Session
    private static readonly TimeSpan s_turnLifetime = TimeSpan.FromHours(12);

    private readonly ConcurrentDictionary<string, Room> _rooms = new();
    private readonly ConcurrentDictionary<string, Resuming> _resumes = new();
    private readonly Dictionary<string, int> _heldBy = [];

    public static string AddressOf(HttpContext context)
    {
        // An IPv6 Home Owns A Whole /64, So Prefixes Count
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
            ? Convert.ToHexString(address.GetAddressBytes(), 0, 8)
            : address.ToString();
    }

    public async Task HostAsync(HttpContext context)
    {
        var address = AddressOf(context);
        if (RefusalOf(context, address) is { } refusal)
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
            await SendAsync(host, new { room = id, ice = IceFor(id) });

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
        if (RefusalOf(context, address) is { } refusal)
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
            await SendAsync(viewer, new { ice = IceFor(room), peer = true });
            waiting.Viewer = viewer;
            await SendAsync(waiting.Host!, new { peer = true });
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

    public async Task ResumeAsync(HttpContext context, string id)
    {
        // Both Apps Come Back With An Id Only They Know
        if (id.Length != 64 || !id.All(char.IsAsciiHexDigitLower))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var address = AddressOf(context);
        if (RefusalOf(context, address) is { } refusal)
        {
            context.Response.StatusCode = refusal;
            return;
        }

        WebSocket? other = null;
        try
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            if (_resumes.TryRemove(id, out var first))
            {
                // The Second Back Tells Both, So Sends Never Overlap
                await SendAsync(socket, new { peer = true });
                await SendAsync(first.Socket, new { peer = true });
                first.Partner.TrySetResult(socket);
                other = first.Socket;
                logger.LogInformation("Resumed A Session");
            }
            else
            {
                var mine = new Resuming(socket);
                if (!_resumes.TryAdd(id, mine))
                {
                    return;
                }

                var waited = await Task.WhenAny(
                    mine.Partner.Task,
                    Task.Delay(s_resumeWait, context.RequestAborted)
                );
                if (
                    waited != mine.Partner.Task
                    && _resumes.TryRemove(new KeyValuePair<string, Resuming>(id, mine))
                )
                {
                    return;
                }

                other = await mine.Partner.Task;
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

    private int? RefusalOf(HttpContext context, string address)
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

        // Every Older App Updates First, However Small The Change
        if (
            latest is not null
            && !(
                Version.TryParse(context.Request.Headers["LetsControl-Version"], out var version)
                && Normal(version) >= Normal(latest)
            )
        )
        {
            return StatusCodes.Status426UpgradeRequired;
        }

        return Hold(address) ? null : StatusCodes.Status429TooManyRequests;
    }

    private bool Hold(string address)
    {
        // A Few Connections Per Address, So None Fills Every Room
        lock (_heldBy)
        {
            var held = _heldBy.GetValueOrDefault(address);
            if (held >= MostConnections)
            {
                return false;
            }

            _heldBy[address] = held + 1;
            return true;
        }
    }

    private void Release(string address)
    {
        lock (_heldBy)
        {
            if (_heldBy.TryGetValue(address, out var held))
            {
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
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("{Change} A Room, {Count} Waiting", change, _rooms.Count);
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

    private object[] IceFor(string room)
    {
        // A Shared Secret Signs Short Lived TURN Passwords, No List
        var username = $"{DateTimeOffset.UtcNow.Add(s_turnLifetime).ToUnixTimeSeconds()}:{room}";
        var password = turnSecret is null
            ? null
            : Convert.ToBase64String(
                HMACSHA1.HashData(turnSecret, Encoding.UTF8.GetBytes(username))
            );
        return
        [
            .. iceUrls.Select(url =>
                url.StartsWith("turn", StringComparison.OrdinalIgnoreCase) && password is not null
                    ? (object)
                        new
                        {
                            urls = url,
                            username,
                            credential = password,
                        }
                    : new { urls = url }
            ),
        ];
    }

    private static async Task ForwardAsync(
        WebSocket from,
        Func<WebSocket?> to,
        CancellationToken cancellation
    )
    {
        var buffer = new byte[MaxMessage];
        var forwarded = 0;
        while (true)
        {
            var length = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (length == buffer.Length)
                {
                    // Too Big To Be Signaling, Cut Off Without A Send
                    from.Abort();
                    return;
                }

                result = await from.ReceiveAsync(buffer.AsMemory(length), cancellation);
                length += result.Count;
            } while (!result.EndOfMessage && result.MessageType != WebSocketMessageType.Close);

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
    }

    private static async Task SendAsync(WebSocket socket, object message)
    {
        await socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(message),
            WebSocketMessageType.Text,
            true,
            default
        );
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
                or ObjectDisposedException;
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
