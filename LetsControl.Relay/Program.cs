using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;

// The Relay Pairs Two Apps By Room And Passes Their Sealed Messages Along.
// It Never Sees The Code's Secret Digits, So It Cannot Read Or Change A Session.
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Joining Is A Guess At A Room, So Each Address Gets Few
    options.AddPolicy("join", context => PerAddress(context, 10));
    options.AddPolicy("host", context => PerAddress(context, 30));
});

var app = builder.Build();
var ice = app.Configuration.GetSection("Ice");
var relay = new Relay(
    ice.GetSection("Urls").Get<string[]>() ?? [],
    ice["TurnSecret"] is { Length: > 0 } secret ? Encoding.UTF8.GetBytes(secret) : null,
    app.Logger
);

app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.UseRateLimiter();
app.MapGet("/", () => "LetsControl Relay");
app.Map("/host", relay.HostAsync).RequireRateLimiting("host");
app.Map("/join/{room}", relay.JoinAsync).RequireRateLimiting("join");
app.Run();

static RateLimitPartition<string> PerAddress(HttpContext context, int perMinute)
{
    return RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = perMinute,
            Window = TimeSpan.FromMinutes(1),
        }
    );
}

internal sealed class Relay(string[] iceUrls, byte[]? turnSecret, ILogger logger)
{
    // A Code Waits This Long For Its Helper, Then The App Shows A New One
    private static readonly TimeSpan s_waitLimit = TimeSpan.FromMinutes(30);

    // Signaling Is A Few Kilobytes, Nothing Bigger Passes
    private const int MaxMessage = 64 * 1024;

    // TURN Passwords Last A Working Day, Sessions Run Longer Than Codes Wait
    private static readonly TimeSpan s_turnLifetime = TimeSpan.FromHours(12);

    private readonly ConcurrentDictionary<string, Room> _rooms = new();

    public async Task HostAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var host = await context.WebSockets.AcceptWebSocketAsync();
        var room = new Room(host);
        if (Allocate(room) is not { } id)
        {
            await host.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, "Busy", default);
            return;
        }

        try
        {
            logger.LogInformation("Opened A Room, {Count} Open", _rooms.Count);
            await SendAsync(host, new { room = id, ice = IceFor(id) });

            // Unpaired After The Limit, The Code Expires
            using var expiry = new Timer(
                _ =>
                {
                    if (room.Viewer is null)
                    {
                        _ = host.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Expired", default);
                    }
                },
                null,
                s_waitLimit,
                Timeout.InfiniteTimeSpan
            );

            // Everything The Host Sends Goes To Its Viewer, Nothing Before One Joins
            await ForwardAsync(host, () => room.Viewer, context.RequestAborted);
        }
        catch (Exception exception) when (IsDisconnect(exception))
        {
            // A Closed Laptop Or A Lost Network, Nothing To Report
        }
        finally
        {
            _rooms.TryRemove(new KeyValuePair<string, Room>(id, room));
            await EndAsync(room.Viewer);
            logger.LogInformation("Closed A Room, {Count} Open", _rooms.Count);
        }
    }

    public async Task JoinAsync(HttpContext context, string room)
    {
        // A Room Takes One Join Ever, So A Code Allows One Guess
        if (
            !context.WebSockets.IsWebSocketRequest
            || !_rooms.TryGetValue(room, out var waiting)
            || Interlocked.Exchange(ref waiting.Taken, 1) == 1
        )
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        using var viewer = await context.WebSockets.AcceptWebSocketAsync();
        try
        {
            // The Viewer Hears First, So No Two Sends Ever Overlap
            await SendAsync(viewer, new { ice = IceFor(room), peer = true });
            waiting.Viewer = viewer;
            await SendAsync(waiting.Host, new { peer = true });
            await ForwardAsync(viewer, () => waiting.Host, context.RequestAborted);
        }
        catch (Exception exception) when (IsDisconnect(exception))
        {
            // A Closed Laptop Or A Lost Network, Nothing To Report
        }
        finally
        {
            await EndAsync(waiting.Host);
        }
    }

    private string? Allocate(Room room)
    {
        // Ponytail: 900 Rooms, Add A Digit If One Relay Ever Holds That Many
        for (var attempt = 0; attempt < 64; attempt++)
        {
            var id = RandomNumberGenerator.GetInt32(100, 1000).ToString(CultureInfo.InvariantCulture);
            if (_rooms.TryAdd(id, room))
            {
                return id;
            }
        }

        return null;
    }

    private object[] IceFor(string room)
    {
        // TURN's Shared Secret Signs Short Lived Passwords, The Relay Keeps No List
        var username =
            $"{DateTimeOffset.UtcNow.Add(s_turnLifetime).ToUnixTimeSeconds()}:{room}";
        var password =
            turnSecret is null
                ? null
                : Convert.ToBase64String(
                    HMACSHA1.HashData(turnSecret, Encoding.UTF8.GetBytes(username))
                );
        return
        [
            .. iceUrls.Select(url =>
                url.StartsWith("turn", StringComparison.OrdinalIgnoreCase) && password is not null
                    ? (object)new { urls = url, username, credential = password }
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
        while (true)
        {
            var length = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (length == buffer.Length)
                {
                    // Too Big To Be Signaling
                    await from.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, null, default);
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

            await peer.SendAsync(
                buffer.AsMemory(0, length),
                WebSocketMessageType.Binary,
                true,
                cancellation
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

    private static async Task EndAsync(WebSocket? socket)
    {
        // Either Side Leaving Ends The Session For Both
        if (socket is { State: WebSocketState.Open or WebSocketState.CloseReceived })
        {
            try
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Ended", default);
            }
            catch (Exception exception) when (IsDisconnect(exception))
            {
                // Already Gone
            }
        }
    }

    private static bool IsDisconnect(Exception exception)
    {
        return exception
            is WebSocketException
                or IOException
                or OperationCanceledException
                or ObjectDisposedException;
    }

    private sealed class Room(WebSocket host)
    {
        public WebSocket Host { get; } = host;

        public volatile WebSocket? Viewer;

        public int Taken;
    }
}
