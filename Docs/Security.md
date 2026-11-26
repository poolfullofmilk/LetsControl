# LetsControl, Security

What LetsControl protects, from whom, every defence and the line of code that enforces it, and what it does not protect. Read before touching the session, the relay, the browser settings or anything a person consents to. Part of `CLAUDE.md`, its rules bind the same way. The research behind it, with sources, is `Docs/Research.md`.

## What Is At Stake

- The sharer's screen and input, first; second, who talks to whom and when.
- The real harm with remote support tools is a scammer with a persuaded victim (FBI IC3 2025: tech support fraud $2.13 billion, $1.04 billion of it from people over 60), and breaches through extra server side features (admin consoles, extensions, API keys, setup wizards); broken encryption almost never. So LetsControl keeps its features few and its consent loud.

## Adversaries

- A scammer the sharer was talked into reading the code to.
- Someone guessing codes.
- A malicious or breached relay (or, later, TURN server).
- A network attacker between the PCs or between a PC and the relay.
- A malicious helper page or peer sending crafted signaling or input.

## Defences

- **The sharer starts every session and says yes every time.** No unattended access, no accounts, no saved partners, no service, no driver, no URI handler, no start with Windows, no tray: nothing listens while LetsControl is closed, and closing it ends every session (`App`, `ShutdownMode=OnMainWindowClose`).
- **Explicit consent with three equal choices**: Deny, View Only, Allow Control (`AllowDialog`), no default bias; the X means Deny; unanswered for 2 minutes means Deny. The dialog warns `Only say yes if you asked this person for help yourself` and `They will see everything on your screen, and banks, shops and the police never call to ask for this`; the code panel warns `Banks, shops and the police never call to ask for your code`.
- **No names in the dialog**: the helper's identity is not verified, and a typed name like "Microsoft Support" would be a scam tool.
- **The sharer enforces control**, not the helper: `Sharing.OnInput` injects only while live and allowed, whatever the helper's page claims (TeamViewer's 2017 "switch sides" bug enforced it in the viewer). Taking control back releases every held key and button (`InputInjector.ReleaseAll`).
- **Always visible**: a red frame round the shared monitor and a bar at its top with the time, Allow Control or Take Back Control and Stop Sharing; both topmost, never focused, click-through for the frame, raised again every second, and kept out of every capture (`SetWindowDisplayAffinity` `WDA_EXCLUDEFROMCAPTURE`) so they never cover what the helper sees. The app bar shows `Sharing Your Screen` in red. No black screen and no input lock exist: the sharer's own mouse and keyboard always work.
- **A check every 30 minutes**: unanswered within a minute, sharing stops (Chrome Remote Desktop does the same).
- **Codes**: 6 secret digits from `RandomNumberGenerator` behind a public 3 digit room; single use (the relay allows one join per room ever, `Interlocked.Exchange` on `Taken`); a wrong code burns the code on both sides and warns the sharer; 30 minute expiry; join attempts rate limited to 10 a minute per address, hosts to 30.
- **J-PAKE, not a password check**: both sides prove they hold the code without sending it; the relay learns nothing and gets one live guess per code, never an offline one (RustDesk's CVE-2026-30789 was a rogue relay cracking a password proof offline). Attacking both sides, a relay gets at most 2 guesses in a million per code, about 16 times better than Magic Wormhole's default.
- **Sealed signaling**: every message after the handshake is AES-GCM with keys from the code, a key each way and a counter nonce that refuses replays, drops and reordering (`SecureChannel`). The WebRTC offer and answer carry the DTLS fingerprints inside that seal, so the relay cannot swap them and sit in the middle of the media; Chromium refuses a DTLS certificate that does not match its fingerprint.
- **End to end media**: video and input travel peer to peer over DTLS-SRTP and SCTP; the relay never sees them. A future TURN server would only forward encrypted packets.
- **Addresses only after consent**: ICE candidates (IP addresses) are exchanged only after the code is proven and the sharer said yes (CVE-2024-52940 leaked addresses to anyone knowing an ID).
- **A locked down browser** (`MainWindow.SetUpBrowser`): browser keys, zoom, pinch zoom, context menus, status bar, autofill and password saving off; new windows refused; every permission request denied and logged (`Refused The Page ...`); the screen capture itself refused in C# unless the sharer just said yes (`ScreenCaptureStarting` cancelled unless `Sharing.MayCapture`, true only in `Starting`).
- **TLS to the relay** beyond this PC and its LAN (`Peer.IsNearby`, else `InsecureServerException`): the code seals everything, TLS still hides who talks to whom.
- **Small attack surface for the helper too**: the helper only receives video and two message kinds, no files (ScreenConnect's CVE-2026-84869 let a guest run files on the technician's PC).
- **Nothing to steal**: no stored secrets, keys or passwords anywhere (TeamViewer's CVE-2019-18988 was one shared AES key in every install); the relay keeps rooms in memory and logs counts only, never a room, a code or an address.
- **Logs explain**: each client logs every step and every message a person saw (`Said "..."`), never the code's secret digits.

## Known Limits

- A sharer who is talked into saying yes is still at risk; the warnings are the defence.
- The helper's identity is not verified, on purpose (see above).
- Apps running as administrator and Windows' secure desktop (UAC prompts) cannot be controlled: `SendInput` is refused there and there is no SYSTEM service, by design.
- The relay sees room numbers, IP addresses, timing and message sizes, and could deny service by joining rooms; rate limits are the only answer.
- BouncyCastle 2.7.0 exponentiates secrets in variable time; hardening landed on its master on 16 and 17 November 2026, after 2.7.0 and the 2.8 beta. Low risk across a network relay; take 2.8 when it ships.
- `--auto-select-desktop-capture-source` is a Chromium test switch, used to share a lone monitor without a picker; it is a substring match on the picker's entries, so it names `Entire screen`, which only a lone monitor is called. Several monitors get Chromium's own picker.
- The exe is not signed yet: Windows SmartScreen warns on the first run.
- No admin off switch (policy key) and no published signer or hashes yet, for organisations that want to block it.
