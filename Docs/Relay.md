# LetsControl, The Relay

The relay's endpoints and rules, its settings, where it runs on Azure and how to deploy it, and TURN for later. Read before touching `LetsControl.Relay` or `AppInfo.DefaultServer`. Part of `CLAUDE.md`, its rules bind the same way.

## What It Does

- One file, `LetsControl.Relay/Program.cs`, ASP.NET Core minimal API on .NET 11. It pairs two apps by a 3 digit room over WebSockets and passes their sealed binary messages along. It never sees the code's secret digits, so it can neither read nor change a session, and once a session runs it only carries late ICE candidates.
- `GET /` answers `LetsControl Relay` (App Service's Always On pings it).
- `/host` (30 a minute per address): accepts a WebSocket, picks a free room 100 to 999 at random (64 tries, else closes `Busy`; ponytail ceiling of 900 rooms at once, add a digit if ever full), sends `{room, ice}`, and closes `Expired` after 30 minutes unpaired. The expiry timer takes the room itself, so a join can never race the close.
- `/join/{room}` (10 a minute per address): 404 unless the room exists and was never joined (one join ever, so one guess per code); sends the viewer `{ice, peer:true}` first, then the host `{peer:true}`, so no two sends to one socket ever overlap.
- Forwarding: binary only, 64 KB at most (`MessageTooBig` closes), text or anything before pairing ends the link. Either side leaving closes the other with `Ended`. A forwarded message is sent without the sender's abort token: before 26 November 2026 a sharer saying Deny and leaving at once could cancel its own last message, and the helper read `They closed LetsControl before answering` about half the time.
- WebSocket keep alive every 20 s (the app also pings every 20 s), well under Azure's 4 minute idle limit.
- ICE: `Ice:Urls` (any of `stun:`, `turn:`, `turns:`) go to both apps; with `Ice:TurnSecret` set, `turn` URLs get a coturn time limited username `<unix expiry>:<room>` (12 h) and password `base64(HMAC-SHA1(secret, username))`.
- Logging: counts only, `Opened A Room, 3 Open` and `Closed A Room, 2 Open`, never a room, code or address.

## Settings

| Setting | Value | Why |
|---|---|---|
| `Ice__Urls__0`, `Ice__Urls__1` | `stun:stun.cloudflare.com:3478`, `stun:stun.l.google.com:19302` | Public STUN finds each PC's public address; covers most networks |
| `Ice__TurnSecret` | Unset | No TURN yet |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `true` | Behind App Service's front end, so rate limits see the client's address, not the proxy's |
| `appsettings.json` | Logging, `AllowedHosts`, empty `Ice` | No `Urls`: App Service tells the app its port, and a fixed `Urls` there would fight it. Locally pass `--urls http://localhost:5080` |

## On Azure

| What | Value |
|---|---|
| App Service | `LetsControl`, `https://letscontrol.azurewebsites.net`, the app reaches `wss://letscontrol.azurewebsites.net` (`AppInfo.DefaultServer`) |
| Plan | `LetsWatch`, B1 Linux, Belgium Central, shared with LetsWatch and `kakerank`; a second app on it costs nothing more |
| Resource group | `LetsWatch` |
| Stack | `dotnet|11`, startup command `dotnet LetsControl.Relay.dll` |
| Switches | WebSockets on, Always On, HTTPS only, FTPS off, ARR affinity off, container logs to the file system |

- Deploy: `dotnet publish LetsControl.Relay -c Release -o <folder>`, zip the folder's contents, then `az webapp deploy -g LetsWatch -n LetsControl --src-path <zip> --type zip`. The site restarts in about 30 s; live sessions carry on, waiting codes get a new one.
- Check it: `https://letscontrol.azurewebsites.net/` answers `LetsControl Relay`; a host and a join paired, forwarded both ways and refused a second join on 26 November 2026. Container logs: `https://letscontrol.scm.azurewebsites.net/api/logs/docker` with an Azure token.
- History of the name: first `letscontrol-relay`, then `letscontrol`, then `LetsControl` the same day, the owner's ask (`Docs/History.md`). App Service cannot rename an app; a new one with the same settings replaced it, keeping the address.
- The owner's rule: one App Service for LetsControl in the `LetsWatch` group and nothing else on Azure; a temporary test VM goes in the same group only while needed and is deleted right after.

## TURN, Later

About one network in five (strict company firewalls, mobile carriers, OT networks) blocks the direct path, and App Service cannot run TURN (UDP). The owner chose STUN only on 26 November 2026; the two options they were shown:

- **Cloudflare Realtime TURN**: 1,000 GB a month free, then $0.05/GB; no server to maintain; TLS on 443. Needs a Cloudflare account and a TURN key; the relay would fetch short lived credentials from Cloudflare's API in place of the coturn HMAC (a small change in `IceFor`), and drop `:53` URLs, which browsers time out on.
- **A small VM with coturn**: about 10 euro a month with its address, a server to keep patched, `use-auth-secret` with `static-auth-secret` and the same secret as `Ice:TurnSecret`, `turn:` and `turns:` URLs with TURN over TLS on 443 for locked down networks.
- Test once forced with `iceTransportPolicy: "relay"` before calling it done.
