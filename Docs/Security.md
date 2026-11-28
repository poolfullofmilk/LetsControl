# LetsControl, Security

What LetsControl protects, from whom, every defence and the line of code that enforces it, and what it does not protect. Read before touching the session, the relay, the browser settings or anything a person consents to. Part of `CLAUDE.md`, its rules bind the same way. The research behind it, with sources, is `Docs/Research.md`.

## What Is At Stake

- The sharer's screen and input, first; second, who talks to whom and when.
- The real harm with remote support tools is a scammer with a persuaded victim (FBI IC3 2025: tech support fraud $2.13 billion, $1.04 billion of it from people over 60), and breaches through extra server side features (admin consoles, extensions, API keys, setup wizards); broken encryption almost never. So LetsControl keeps its features few and its consent simple and clear, without a wall of warnings (the owner's word of 27 November 2026: `Don't hammer the scam stuff so hard, keep it simple and short`).

## Adversaries

- A scammer the sharer was talked into reading the code to.
- Someone guessing codes, or flooding the relay.
- A web page turning its visitors' browsers against the relay.
- A malicious or breached relay (or, later, TURN server).
- A network attacker between the PCs or between a PC and the relay.
- A malicious helper page or peer sending crafted signaling or input.

## Defences

- **The sharer starts every session and says yes every time.** No unattended access, no accounts, no saved partners, no service, no driver, no URI handler, no start with Windows, no tray: nothing listens while LetsControl is closed, and closing it ends every session (`App`, `ShutdownMode=OnMainWindowClose`).
- **Explicit consent with three choices**: Deny, View Only, Allow Control (`AllowDialog`); the X means Deny; unanswered for 2 minutes means Deny. One line says `Only say yes if you asked them for help`. The answers ignore clicks for the dialog's first half second (Deny never waits), like Chromium's own prompts, since the helper chooses when it opens and a click already under way would otherwise answer it.
- **No names in the dialog**: the helper's identity is not verified, and a typed name like "Microsoft Support" would be a scam tool.
- **The sharer enforces control**, not the helper: `Sharing.OnInput` injects only while live, allowed, not paused and not within a second of the sharer's own mouse, whatever the helper's page claims (TeamViewer's 2017 "switch sides" bug enforced it in the viewer). Taking control back, pausing, the sharer's own mouse and a dropped link all release every held key and button (`InputInjector.ReleaseAll`).
- **Your own mouse comes first**: every input LetsControl sends carries a marker (`InputInjector.Marker`), and the bar reads raw mouse input; a move or click without it is the sharer's, and holds the helper's input back for a second, so the sharer can always reach Take Back Control or Stop Sharing.
- **The bar is the sharer's alone**: a click carrying the marker never presses its buttons (`SessionBar.IgnoreTheirs`), so the helper cannot press Keep Sharing, Resume, Allow Control or Stop Sharing even blind; for the instant one of their clicks lands on it the bar lets it through to what lies beneath, and is solid for every touch and click of the sharer's.
- **Pause cannot be undone by the helper**: the sharer's page replaces the video track with nothing before saying so (`replaceTrack(null)`), so no frame leaves the PC, and the helper's input is dropped meanwhile; only the bar's Resume or the page's switch resumes it, and neither takes the helper's clicks. Tested with forged messages and a marked click on Resume on 27 November 2026.
- **Always visible**: a red frame round the shared monitor and a bar at its top with the time, Pause, Allow Control or Take Back Control and Stop Sharing; both topmost, never focused, click-through for the frame, raised again every second, and kept out of every capture (`SetWindowDisplayAffinity` `WDA_EXCLUDEFROMCAPTURE`) so they never cover what the helper sees. The app bar shows `Sharing Your Screen` in red and the taskbar button turns red, seen from every monitor. No black screen and no input lock exist: the sharer's own mouse and keyboard always work.
- **A check every 30 minutes**: unanswered within a minute, sharing stops (Chrome Remote Desktop does the same). The helper sees that it is being asked, and cannot answer it.
- **Codes**: 6 secret digits from `RandomNumberGenerator` behind a public 3 digit room; single use (the relay allows one join per room ever); a wrong code, or a join that never proves one, burns the code on both sides and warns the sharer; 30 minute expiry; join attempts rate limited to 10 a minute per address, hosts to 30.
- **J-PAKE, not a password check**: both sides prove they hold the code without sending it; the relay learns nothing and gets one live guess per code, never an offline one (RustDesk's CVE-2026-30789 was a rogue relay cracking a password proof offline). Attacking both sides, a relay gets at most 2 guesses in a million per code, about 16 times better than Magic Wormhole's default.
- **Sealed signaling**: every message after the handshake is AES-GCM with keys from the code, a key each way and a counter nonce that refuses replays, drops and reordering (`SecureChannel`). The WebRTC offer and answer carry the DTLS fingerprints inside that seal, so the relay cannot swap them and sit in the middle of the media; Chromium refuses a DTLS certificate that does not match its fingerprint.
- **Resume without a new secret on the wire**: after a network change both apps meet on the relay by an id derived from the session's key, and seal under fresh keys from that key and both sides' random halves (`SecureChannel.Resumed`); the relay can refuse a resume, never join or read one.
- **End to end media**: video and input travel peer to peer over DTLS-SRTP and SCTP; the relay never sees them. A future TURN server would only forward encrypted packets.
- **Addresses only after consent**: ICE candidates (IP addresses) are exchanged only after the code is proven and the sharer said yes (CVE-2024-52940 leaked addresses to anyone knowing an ID). They carry the real local address, Chromium's mDNS names turned off, since only the two apps ever see them.
- **A locked down browser** (`MainWindow.SetUpBrowser`): browser keys, zoom, pinch zoom, context menus, status bar, autofill and password saving off; new windows refused; every permission request denied and logged (`Refused The Page ...`); the screen capture itself refused in C# unless the sharer just said yes or pressed Switch Screen (`ScreenCaptureStarting` cancelled unless `Sharing.MayCapture`),; a helper who leaves while the picker is open gets nothing either, since the page drops the picked screen (`stopping`): `ScreenCaptureStarting` fires as the picker opens, before the pick.
- **A relay that cannot be turned into a weapon or a pipe** (`LetsControl.Relay/Program.cs`): a request carrying an `Origin` header, which browsers always send and the app never does, is refused, so no web page can make its visitors burn codes; ten connections per address at most, so one address can no longer hold all 900 rooms; a room's number is freed the moment it pairs or expires; an app that never answers a close is cut off after 5 s and one that stops answering pings after 20 s; 64 KB per message and 256 KB per connection, so a paired couple cannot pipe data through the owner's App Service; IPv6 addresses count by their /64.
- **Every older version is refused**: with `Update:Latest` set the relay answers an app below it 426 and the app shows the update panel; the owner's rule of 27 November 2026 is that every release raises it, however small.
- **TLS to the relay** beyond this PC and its LAN (`Peer.IsNearby`, else `InsecureServerException`): the code seals everything, TLS still hides who talks to whom.
- **Small attack surface for the helper too**: the helper only receives video and three message kinds, no files (ScreenConnect's CVE-2026-84869 let a guest run files on the technician's PC). Type Text sends keystrokes, never the helper's clipboard, and the sharer's clipboard never leaves their PC.
- **Nothing to steal**: no stored secrets, keys or passwords anywhere (TeamViewer's CVE-2019-18988 was one shared AES key in every install); the relay keeps rooms in memory and logs counts only, never a room, a code or an address. Typed text is logged as a count, never its characters.
- **Logs explain**: each client logs every step and every message a person saw (`Said "..."`), never the code's secret digits.

## Known Limits

- A sharer who is talked into saying yes is still at risk; the dialog's one line and the visible bar are the defence.
- The helper's identity is not verified, on purpose (see above).
- Apps running as administrator and Windows' secure desktop (UAC prompts) cannot be controlled: `SendInput` is refused there and there is no SYSTEM service, by design. The helper is told when a prompt or the lock screen is up.
- The relay sees room numbers, IP addresses, timing and message sizes. With 900 rooms and ten connections per address, about 90 addresses could still fill every room, and joins can burn waiting codes; a larger room space (a tenth digit) is the answer if that ever happens.
- The `azurewebsites.net` name is claimable by anyone once its App Service is deleted: never delete `LetsControl` while released copies exist (`Docs/Relay.md`). J-PAKE keeps sessions safe from a stranger's relay, but it could still refuse or watch them.
- BouncyCastle 2.7.0 exponentiates secrets in variable time; hardening landed on its master on 16 and 17 November 2026, after 2.7.0 and the 2.8 beta. Low risk across a network relay; take 2.8 when it ships.
- `--auto-select-desktop-capture-source` is a Chromium test switch, used to share a lone monitor without a picker; it is a substring match on the picker's entries, so it names `Entire screen`, which only a lone monitor is called. Several monitors get Chromium's own picker.
- The exe is not signed: Windows SmartScreen warns on the first run. Code signing is set aside for its cost, the owner's word of 27 November 2026.
- No admin off switch (policy key) and no published signer or hashes yet, for organisations that want to block it.
