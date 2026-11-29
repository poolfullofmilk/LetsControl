# LetsControl, Research

The research behind every design choice, done on 26 November 2026 before a line was written: three parallel research passes (how remote access tools hurt people, which code check to use in .NET, and how WebRTC screen sharing behaves inside WebView2), each read from primary sources. Kept whole here so nothing has to be looked up twice. Where a pass could not open a primary page it says so. Part of `CLAUDE.md`'s project memory: search it before changing anything the research touched.

## 1. How Remote Access Tools Hurt People

The finding that shaped LetsControl: two things hurt people. Money is lost through social engineering of tools working exactly as designed, and breaches come through extra server side features (admin consoles, extensions, API keys, setup wizards). Broken encryption almost never caused harm. So the safest app has very few features, and before building one it is worth checking whether Quick Assist, Intune Remote Help or Chrome Remote Desktop already do the job (see `Docs/History.md` for why LetsControl was built anyway).

### Incidents And Their Root Causes

- **TeamViewer 2016**: accounts taken over, PayPal and bank accounts drained. TeamViewer blamed password reuse ([Threatpost](https://threatpost.com/teamviewer-denies-hack-blames-password-reuse-for-compromises/118427/)) and then added approval of new devices ([BankInfoSecurity](https://www.bankinfosecurity.com/teamviewer-bolsters-security-after-account-takeovers-a-9171)). The real cause was never established.
- **TeamViewer 2024**: APT29 used one employee's login in corporate IT; TeamViewer says the product environment was untouched ([TeamViewer](https://www.teamviewer.com/en-us/resources/trust-center/statement/)).
- **AnyDesk, February 2024**: production systems breached; AnyDesk revoked its code signing certificates and reset web portal passwords. Press reported stolen source code and signing keys; the root cause was never published ([BleepingComputer](https://www.bleepingcomputer.com/news/security/anydesk-says-hackers-breached-its-production-servers-reset-passwords/)).
- **ScreenConnect CVE-2024-1709 (CVSS 10)**: the setup wizard was guarded by an exact path match, `/SetupWizard.aspx/x` slipped past it and created a new admin, and admin extensions run code as SYSTEM ([Huntress](https://www.huntress.com/blog/a-catastrophe-for-control-understanding-the-screenconnect-authentication-bypass)).
- **ConnectWise 2025**: a suspected nation state breach of a few cloud customers, a link to CVE-2025-3935 unconfirmed ([SecurityWeek](https://www.securityweek.com/connectwise-discloses-suspected-state-sponsored-hack/)); separately a certificate authority revoked ConnectWise's signing certificate over customisation data embedded in signed binaries ([ConnectWise](https://www.connectwise.com/blog/new-era-remote-access-security)), the trick attackers had used to ship signed clients pre-pointed at their own servers ([Help Net](https://www.helpnetsecurity.com/2025/06/11/connectwise-is-rotating-code-signing-certificates-what-happened/)).
- **ScreenConnect CVE-2026-84869** (on CISA's exploited list, September 2026): a malicious guest could push and run files on the technician's PC with no prompt ([ConnectWise](https://connectwise.com/company/trust/security-bulletins/2026-09-08-screenconnect-bulletin)); Huntress counted 688,000 such requests across 42 managed service provider servers ([Huntress](https://www.huntress.com/blog/cve-2026-84869-screenconnect-technician-exploitation)). The helper's PC is attack surface too.
- **SimpleHelp 2025**: an unauthenticated path traversal leaked the server configuration, whose secrets sat under a hard coded key; a technician could make themselves admin and admin upload gave remote code execution ([Horizon3](https://www.horizon3.ai/attack-research/disclosures/critical-vulnerabilities-in-simplehelp-remote-support-software/)); ransomware reached a utility billing vendor's customers this way ([CISA AA25-163A](https://www.cisa.gov/news-events/cybersecurity-advisories/aa25-163a)).
- **SimpleHelp 2026, CVE-2026-48558 (CVSS 10, exploited)**: login tokens accepted without checking their signature ([CVE](https://www.cve.org/CVERecord?id=CVE-2026-48558)).
- **BeyondTrust, December 2024**: a zero day in a third party application led to theft of an infrastructure API key, which reset passwords on 17 SaaS tenants including the US Treasury ([CybersecurityNews](https://cybersecuritynews.com/beyondtrust-zero-day-breach/), [TechTarget](https://www.techtarget.com/cybersecurity/news/366617509/Treasury-Department-breached-through-BeyondTrust-service)). The chain is from press reports, the primary page returned 403.
- **BeyondTrust CVE-2026-1731**: the same `remoteVersion` input, evaluated by bash, gave remote code execution without login ([Unit 42](https://unit42.paloaltonetworks.com/beyondtrust-cve-2026-1731/)), later used by ransomware ([BleepingComputer](https://www.bleepingcomputer.com/news/security/cisa-beyondtrust-rce-flaw-now-exploited-in-ransomware-attacks/)).
- **Others**: RustDesk 1.2.3 installed a test code signing certificate as a trusted root (CVE-2024-25140, disputed, [NVD](https://nvd.nist.gov/vuln/detail/CVE-2024-25140)); Splashtop's installer let a local user gain SYSTEM (CVE-2024-42050, [Tenable](https://www.tenable.com/cve/CVE-2024-42050)); HopToDesk: nothing beyond scam abuse ([HopToDesk](https://help.hoptodesk.com/abuse)); 2026: a fake remote management vendor, "TrustConnect", sold an extended validation signed remote access trojan ([The Register](https://www.theregister.com/2026/02/19/rmm_rat_trustconnect/)).

### Client Side Bugs And Their Lessons

| Bug | What happened | LetsControl's answer |
|---|---|---|
| TeamViewer CVE-2020-13699 | An unquoted URI handler let a website start TeamViewer with the attacker's arguments, leaking Windows password hashes ([CVE](https://www.cve.org/CVERecord?id=CVE-2020-13699), [Help Net](https://www.helpnetsecurity.com/2020/08/06/cve-2020-13699/)); RustDesk repeated it in CVE-2026-30797 (disputed, [CVE](https://www.cve.org/CVERecord?id=CVE-2026-30797)) | No URI handler |
| TeamViewer CVE-2019-18988 | One AES key protected stored passwords in every install ([NVD](https://nvd.nist.gov/vuln/detail/CVE-2019-18988)) | No stored secrets at all |
| TeamViewer CVE-2024-7479 and 7481 | A SYSTEM service installed VPN and printer drivers with a flawed signature check ([TeamViewer](https://www.teamviewer.com/en/resources/trust-center/security-bulletins/tv-2024-1006/)) | No service, no driver |
| TeamViewer 2017 "switch sides" | Permissions were enforced in the viewer, so injected code took control ([SecurityAffairs](https://securityaffairs.com/66397/hacking/team-viewer-bug.html)) | The sharer enforces control (`Sharing.OnInput`) |
| CVE-2024-52940 | Direct mode leaked the public IP address to anyone knowing the ID ([CVE](https://www.cve.org/CVERecord?id=CVE-2024-52940)) | Addresses are exchanged only after the code is proven and the sharer said yes |
| RustDesk CVE-2026-30789 | A rogue relay can crack the password proof offline ([CVE](https://www.cve.org/CVERecord?id=CVE-2026-30789)) | J-PAKE: the relay gets one live guess and nothing to crack |
| ScreenConnect CVE-2026-84869 | A guest ran files on the technician's PC | No file transfer; the helper only receives video and two message kinds |

### Abuse Patterns

- **FBI IC3 2025**: technical and customer support fraud drew 47,794 complaints and $2.13 billion in losses (2024: $1.46 billion, 2023: $0.92 billion); victims aged 60 and over lost $1.04 billion ([IC3](https://www.ic3.gov/AnnualReport/Reports/2025_IC3Report.pdf)).
- **CISA AA23-025A**: help desk phishing pushed portable AnyDesk or ScreenConnect, which need no install or admin rights and pass application control; the victim opened their bank, the scammers edited the shown balance to fake an over refund and demanded the "excess" back ([CISA](https://www.cisa.gov/news-events/cybersecurity-advisories/aa23-025a)).
- **"Phantom hacker"**: a fake tech support caller installs remote access, then a fake bank and a fake government official move the victim's savings ([IC3 PSA](https://www.ic3.gov/PSA/2023/PSA230929)).
- **Storm-1811**: email flooding, then calls posing as IT, got victims to enter a Quick Assist code and hand over control; Black Basta ransomware followed. The code proves nothing about who the helper is. Microsoft added scam warnings and recommends Remote Help, where both sides sign in ([Microsoft](https://www.microsoft.com/en-us/security/blog/2024/05/15/threat-actors-misusing-quick-assist-in-social-engineering-attacks-leading-to-ransomware/), [Learn](https://learn.microsoft.com/en-us/intune/remote-help/)).
- **Hiding the screen**: scammers blur the victim's screen while making transfers ([Action Fraud](https://www.actionfraud.police.uk/remoteaccessscam), primary page returned 403); TeamViewer's black screen also blocks the victim's own keyboard and mouse ([TeamViewer](https://www.teamviewer.com/en-ca/global/support/knowledge-base/teamviewer-remote/security/teamviewer-black-screen)); transfers from the victim's own device look normal to the bank ([urlscan](https://urlscan.io/blog/2026/03/25/LiveSupportScams/)).
- **Persistence**: portable tools can keep long term access as a local user service ([CISA guide](https://www.cisa.gov/resources-tools/resources/guide-securing-remote-access-software)); remote management tools have been rising as the first payload in email attacks since 2024 ([Proofpoint](https://www.proofpoint.com/us/blog/threat-insight/remote-monitoring-and-management-rmm-tooling-increasingly-attackers-first-choice)).

### Design Recommendations, And What LetsControl Did

W marks a recommendation found in an agency or vendor document, I an inference from the incidents.

| Recommendation | Source | In LetsControl |
|---|---|---|
| The sharer starts each session and consents each time, no unattended mode | I | Yes |
| View only by default, control a separate grant the sharer can take back | W, [CISA guide](https://www.cisa.gov/resources-tools/resources/guide-securing-remote-access-software) | Three explicit buttons: Deny, View Only, Allow Control; take back any time |
| An indicator that cannot be hidden, a one click stop, no black screen, no input lock | I; TeamViewer says invisible control is impossible ([TeamViewer](https://www.teamviewer.com/en/global/support/knowledge-base/teamviewer-remote/security/teamviewer-and-scamming/)) | Red frame and bar on the shared screen, Stop Sharing in the bar, the page and the app bar chip; the sharer's own input always works |
| Single use codes, re-confirmation every 30 minutes, the helper's identity at approval | W, [Google](https://support.google.com/chrome/answer/1649523) | Single use codes, 30 minute check; identity not shown on purpose (unverified names are a scam vector), the dialog warns instead |
| A PAKE instead of a plain password | W, [Chromium](https://chromium.googlesource.com/chromium/src.git/+/main/remoting/protocol/spake2_authenticator.h), [Magic Wormhole](https://magic-wormhole.readthedocs.io/en/latest/attacks.html) | J-PAKE |
| Burn the code on a failed attempt, rate limit lookups | I | Both |
| The relay cannot decrypt | I | Keys come from the code; the relay sees sealed bytes |
| No accounts, admin console, API keys, extensions or server side secrets; warn bluntly at consent ("Did you contact them?") | I, W ([Microsoft](https://www.microsoft.com/en-us/security/blog/2024/05/15/threat-actors-misusing-quick-assist-in-social-engineering-attacks-leading-to-ransomware/)) | None of them; "Only say yes if you asked this person for help yourself" |
| No admin rights, no service, driver, URI handler or stored passwords | W (CISA), I | None of them |
| File transfer off by default, confirmed per file both ways | I | Not built |
| Keep configuration out of signed binaries, signed updates, keys in an HSM, a rehearsed revocation | W ([ConnectWise](https://www.connectwise.com/blog/new-era-remote-access-security)), I | Later (`Docs/Release.md`) |
| Session logs that are hard to delete, threat modelling, fuzzing of network input | W (CISA guide) | Logs of each step; threat model in `Docs/Security.md` |
| Let admins block it: publish the signer and hashes, a policy off switch | I | Later |

## 2. The Code Check (PAKE) In .NET

Recommendation taken: **J-PAKE from BouncyCastle**. It is symmetric like a shared code, comes from a maintained library, and has key confirmation built in, so no crypto maths is written by hand.

### What BouncyCastle C# Ships (Read From Its Source)

- Latest stable `BouncyCastle.Cryptography` is 2.7.0 (30 July 2026); 2.8.0-beta.349 came out on 3 November 2026; the repository has 1.9k stars and was pushed on 18 November 2026 ([NuGet](https://www.nuget.org/packages/BouncyCastle.Cryptography)).
- J-PAKE lives in `Org.BouncyCastle.Crypto.Agreement.JPake`: `JPakeParticipant`, `JPakePrimeOrderGroup`, `JPakePrimeOrderGroups` (`SUN_JCE_1024`, `NIST_2048`, `NIST_3072` the default), `JPakeRound1Payload`, `JPakeRound2Payload`, `JPakeRound3Payload`, `JPakeUtilities`. Prime field groups only; the elliptic curve variant exists only in the Java library ([source](https://github.com/bcgit/bc-csharp/tree/master/crypto/src/crypto/agreement/jpake)).
- SRP-6a lives in `Org.BouncyCastle.Crypto.Agreement.Srp`: `Srp6Client`, `Srp6Server`, `Srp6VerifierGenerator`, `Srp6StandardGroups.rfc5054_1024` to `rfc5054_8192` ([source](https://github.com/bcgit/bc-csharp/tree/master/crypto/src/crypto/agreement/srp)).

The call sequence LetsControl uses (`Session/SecureChannel.cs`):

```csharp
var participant = new JPakeParticipant(role, code.ToCharArray(), JPakePrimeOrderGroups.NIST_3072); // SHA-256
Send(participant.CreateRound1PayloadToSend());        // id, Gx1, Gx2, KnowledgeProofForX1, KnowledgeProofForX2 (each BigInteger[2])
participant.ValidateRound1PayloadReceived(Receive1());
Send(participant.CreateRound2PayloadToSend());        // id, A, KnowledgeProofForX2s
participant.ValidateRound2PayloadReceived(Receive2()); // does not detect a wrong code
var keyingMaterial = participant.CalculateKeyingMaterial();
Send(participant.CreateRound3PayloadToSend(keyingMaterial)); // id, MacTag
participant.ValidateRound3PayloadReceived(Receive3(), keyingMaterial); // a wrong code throws here
```

Caveats, all handled:
- Participant ids must differ and stay the same in every round (fixed "sharer" and "helper").
- Encode every `BigInteger` signed (`ToByteArray()` and `new BigInteger(byte[])`): `MacTag` is `new BigInteger(hmac)` and is negative about half the time, so the unsigned form would make key confirmation fail at random.
- The password becomes its UTF-8 bytes read as an integer modulo q, unhashed; fine for digits.
- The keying material must go through a KDF (HKDF-SHA256 here). Round 3 is called optional but it is the only step that detects a wrong code.
- A participant is single use and not thread safe; calls out of order throw `InvalidOperationException`.
- Side channel hardening (blinded exponents, fixed time arithmetic) landed on master on 16 and 17 November 2026, after 2.7.0 and the 2.8 beta; released builds still exponentiate secrets in variable time. Low risk across a network relay; take 2.8 when it ships.
- Sizes, calculated not measured: about 1.6 KB, 0.8 KB and 33 bytes for the three rounds with `NIST_3072`.

### Other PAKEs In .NET

No maintained standalone SPAKE2 (RFC 9382), CPace or SPAKE2+ package exists. NuGet only has Dp9ik 0.4.2, a niche SPAKE2-EE package for 9front with about 650 downloads. Implementations live inside apps: PeterWaher/IoTGateway (SPAKE2+ for Matter, hand written P-256), SmartHomeOS/MatterDotNet, Uotan-Dev/UotanStudio (SPAKE2 for ADB pairing), wheatley2056/brim (Magic Wormhole compatible SPAKE2 on libsodium), Sendspin/sendspin-dotnet (CPace). None audited. NSec and Geralt expose no point arithmetic.

### What The BCL Added

| Version | Cryptography added |
|---|---|
| .NET 9 | `CryptographicOperations.HashData`, KMAC, `X509CertificateLoader`, OpenSSL providers, Windows CNG virtualisation based security keys |
| .NET 10 | `MLKem`, `MLDsa`, `SlhDsa`, `CompositeMLDsa` (the last three experimental), AES-KWP |
| .NET 11 | `X25519DiffieHellman` (`X25519DiffieHellmanCng` on Windows), AES-KW, experimental `CompositeMLKem` and `Hpke`; no Ed25519 |

No PAKE and no point addition or hash to curve in the BCL. CPace over X25519 would need a hand written Elligator 2 map; not recommended.

### Short Codes (The Magic Wormhole Model)

Magic Wormhole's room number (nameplate) is public and only routes; the secret is 2 words, 16 bits; codes are single use, so an attacker, the server included, gets one guess per code, 1 in 65,536, and a wrong guess shows a scary error and closes the mailbox: about 32,000 visible failures before reaching even odds ([welcome](https://magic-wormhole.readthedocs.io/en/latest/welcome.html), [attacks](https://magic-wormhole.readthedocs.io/en/latest/attacks.html), [protocol](https://magic-wormhole.readthedocs.io/en/latest/client-protocol.html)). LetsControl's 6 secret digits are 19.9 bits (7 would be 23.3). A relay in the middle can attack both sides, so it gets at most 2 guesses per code: at most 2 in a million, about 16 times better than Wormhole's default. The maths holds only if one PAKE run is allowed per code, any failure burns the code visibly, there is no automatic retry, a room takes at most two peers, codes expire, and digits come from `RandomNumberGenerator.GetInt32`: all true in LetsControl.

### The Three Options Weighed

- **J-PAKE (taken)**: Informational RFC 8236 from the Independent stream, not the CFRG, and it did not reach round 2 of CFRG's 2019 PAKE selection (CPace did and is `draft-irtf-cfrg-cpace-21`, [cfrg/pake-selection](https://github.com/cfrg/pake-selection)); bigger and slower than an elliptic curve PAKE; pitfalls listed above.
- **SRP-6a (second)**: the host would build a salt and verifier from the code and play server, half a round trip shorter; but SRP protects stored verifiers, worthless for a throwaway code; lopsided roles; BouncyCastle's own M1 = H(A|B|S) and K = H(S); not one of CFRG's 8 candidates.
- **Hand written SPAKE2 on BouncyCastle's `ECPoint`**: smallest messages and RFC 9382 test vectors, but every pitfall is yours (point validation and the point at infinity, the M and N constants, transcript encoding with 8 byte little endian lengths, the key schedule, constant time comparison); BouncyCastle's EC multiplication is not documented as constant time; mistakes fail silently with both sides agreeing on a weak key.

The pass's own challenge, taken: the PAKE proves "this person has the code", not "this is a legitimate technician". The real threat is a scammer persuading a user to read their code aloud, so the saved effort went into the consent dialog and an always visible session indicator. It also asked to confirm that the WebRTC stack rejects a DTLS certificate that does not match the SDP's fingerprint: Chromium does, as the WebRTC rules require.

Unverified by that pass: message sizes (calculated), CPU cost, whether 2.8.0 final includes the hardening, how CNG's X25519 handles arbitrary points.

## 3. WebRTC Screen Sharing In WebView2

### WebView2 And `getDisplayMedia`

- Supported, with Edge's own picker drawn as a child dialog inside the WebView2 bounds, clipped when the control is small ([#2184](https://github.com/MicrosoftEdge/WebView2Feedback/issues/2184)); since runtime 134 unusable if the parent window is under 600 px tall ([#5173](https://github.com/MicrosoftEdge/WebView2Feedback/issues/5173)), hence LetsControl's 600 px minimum height.
- The picker's window list includes the host's own windows; a deadlock when closing the picker was reported on runtime 155 ([#5763](https://github.com/MicrosoftEdge/WebView2Feedback/issues/5763), open); a 2021 issue reports only the primary monitor listed ([#1850](https://github.com/MicrosoftEdge/WebView2Feedback/issues/1850), not checked on current runtimes).
- `ScreenCaptureStarting`: stable from SDK 1.0.2903.40; `Cancel`, `Handled`, `OriginalSourceFrameInfo`, `GetDeferral()`; it allows, cancels or defers, it cannot choose the source ([Microsoft](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2screencapturestartingeventargs)).
- `--auto-select-desktop-capture-source`: a Chromium test switch doing a case sensitive substring match against every picker entry, windows and tabs included, first match wins ([chrome_switches.h](https://raw.githubusercontent.com/chromium/chromium/main/chrome/common/chrome_switches.h), [desktop_media_list_controller.cc](https://raw.githubusercontent.com/chromium/chromium/main/chrome/browser/ui/views/desktop_capture/desktop_media_list_controller.cc)). One monitor is named "Entire screen", several "Screen 1", "Screen 2" by list position ([native_desktop_media_list.cc](https://chromium.googlesource.com/chromium/src/+/main/chrome/browser/media/webrtc/native_desktop_media_list.cc)), translated on Dutch or French Windows (`CoreWebView2EnvironmentOptions.Language = "en-US"` controls browser dialogs, [Microsoft](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2environmentoptions.language)). `--auto-select-screen-capture-source` picks some screen, uncontrolled. Neither switch is on Microsoft's WebView2 flag list and flags are not for production; an elevated host ignores flags from `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS` but honours `AdditionalBrowserArguments` set in code ([flags](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/webview-features-flags)). Two public projects pass the switch to WebView2 ([Linger](https://github.com/itsMattGuenther/Linger/blob/HEAD/client/scripts/windows-screen-check.mjs) with "Entire screen", [UEFN-Ducky](https://github.com/UEFN-Ducky/UEFN-Ducky/blob/HEAD/native_launcher/crates/window/src/config.rs) with `=creen`).
- Measured in LetsControl's own probe on this laptop (runtime 158.0.4370.33, one monitor): the switch picked the screen with no picker, `ScreenCaptureStarting` fired, the track read `screen:0:0`, 1920 x 1080, `displaySurface: monitor`, `cursor: always`, 60 fps when asked, `screenPixelRatio` 1.25; codecs offered VP8, H.264 (42001f, 42e01f, 4d001f, 640033), AV1, VP9 profiles 0 and 2. `navigator.mediaDevices` is missing on a page loaded with `NavigateToString` (not a secure context); BlazorWebView's `https://0.0.0.1` is secure.

### Mapping The Captured Monitor

`track.label` is `screen:<id>:<window_id>`, and a Chromium comment says this leaks internal state and may change ([devices_util](https://raw.githubusercontent.com/chromium/chromium/main/chrome/browser/media/webrtc/desktop_capture_devices_util.cc), [desktop_media_id.cc](https://raw.githubusercontent.com/chromium/chromium/main/content/public/browser/desktop_media_id.cc)). On Windows `<id>` is the `EnumDisplayDevicesW` index of an active display, gaps possible, `-1` the whole virtual desktop ([screen_capture_utils.cc](https://webrtc.googlesource.com/src/+/HEAD/modules/desktop_capture/win/screen_capture_utils.cc)); the Windows Graphics Capture path converts that index to an HMONITOR ([wgc_capture_source.cc](https://webrtc.googlesource.com/src/+/HEAD/modules/desktop_capture/win/wgc_capture_source.cc)). Not an HMONITOR, not a DXGI output index, not `EnumDisplayMonitors` order; the picker lists screens in DXGI order, so "Screen N" is not id N−1 ([screen_capturer_win_directx.cc](https://webrtc.googlesource.com/src/+/HEAD/modules/desktop_capture/win/screen_capturer_win_directx.cc)). `getSettings()` gives `displaySurface` and the size but no identity, `getScreenDetails()` nothing that links to the track ([MDN](https://developer.mozilla.org/docs/Web/API/ScreenDetailed)). Hence LetsControl's C# mapping: `EnumDisplayDevices(null, id).DeviceName` to `MONITORINFOEX.szDevice`, its `rcMonitor`, checked against the track's size, Per Monitor V2 aware, injected with `MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK` ([MOUSEINPUT](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-mouseinput)). An earlier guess at DXGI order was replaced by this.

### Encoding And Latency

- `contentHint` "detail" or "text" force WebRTC's screen sharing mode, "motion" turns it off ([rtp_sender.cc](https://webrtc.googlesource.com/src/+/HEAD/pc/rtp_sender.cc)); screen sharing mode turns on AV1's screen content tools, 25% or more smaller frames on slides ([webrtcHacks](https://webrtchacks.com/the-hidden-av1-gift-in-google-meet/)).
- Left unset, `degradationPreference` follows the hint: "detail" keeps resolution and drops frame rate under pressure, "motion" the opposite ([webrtc_video_engine.cc](https://webrtc.googlesource.com/src/+/HEAD/media/engine/webrtc_video_engine.cc), [W3C](https://www.w3.org/TR/mst-content-hint/)). The pass suggested "maintain-framerate" for remote control; LetsControl keeps "maintain-resolution" so text stays readable (`Docs/History.md`). Chrome and Edge 144 added "maintain-framerate-and-resolution", which turns the browser's own adaptation off but may drop frames ([blink-dev](https://groups.google.com/a/chromium.org/g/blink-dev/c/FUlvv_Lmk-s), [caniuse](https://caniuse.com/mdn-api_rtcrtpsender_setparameters_parameters_degradationpreference_parameter_maintain-framerate-and-resolution_value)).
- Always set `maxBitrate`: without it one stream above 960 x 540 is capped at 2.5 Mbps and text blurs ([encoder_stream_factory.cc](https://webrtc.googlesource.com/src/+/HEAD/video/config/encoder_stream_factory.cc)); also `maxFramerate`; keep `scaleResolutionDownBy` 1 except on 4K ([MDN](https://developer.mozilla.org/en-US/docs/Web/API/RTCRtpSender/setParameters)).
- `jitterBufferTarget` (Chrome 123+, `playoutDelayHint` before) is a hint within the browser's adaptive range: it can add delay but not go below the minimum, so it stays unset ([MDN](https://developer.mozilla.org/en-US/docs/Web/API/RTCRtpReceiver/jitterBufferTarget), [intent](https://groups.google.com/a/chromium.org/g/blink-dev/c/bReU8otUmdk)); video only, since audio and video sync would make both share the larger delay.
- Codecs on Windows Chromium: hardware AV1 encoding for WebRTC is off by default, AV1 runs in software ([webrtc_features.cc](https://raw.githubusercontent.com/chromium/chromium/main/media/webrtc/webrtc_features.cc)); H.264 through Media Foundation is the hardware path, and an August 2026 change caps its screen share quantiser at 35, dropping frame rate instead of quality ([Android Authority](https://www.androidauthority.com/google-chrome-edge-screen-sharing-improvement-3693721/)); Edge offers no H.265 in WebRTC ([Microsoft Q&A](https://learn.microsoft.com/en-ca/answers/questions/5880331/h-265-(hevc)-not-published-sent-via-webrtc-chrome)); read `encoderImplementation` and `powerEfficientEncoder` from `getStats()` while capturing ([webrtc-stats](https://w3c.github.io/webrtc-stats/)). Whether VP9 is hardware encoded on Windows is unknown.
- `setCodecPreferences()` with a reordered `getCapabilities('video').codecs` before the offer or answer; the sender follows the remote side's preferences, so the helper sets it too ([MDN](https://developer.mozilla.org/en-US/docs/Web/API/RTCRtpTransceiver/setCodecPreferences)).
- The picture, checked in LetsControl's own WebView2 (Edge 158) on 28 November 2026:
  - `VideoEncoderConfig.contentHint` shipped in Chrome 121 with the values `motion`, `text` and `detail`, and took over the AV1 screen content tools a separate `forceScreenContentTools` was meant to switch ([intent to ship](https://groups.google.com/a/chromium.org/g/blink-dev/c/0115er4HA7Q), [AV1 screen content intent](https://groups.google.com/a/chromium.org/g/blink-dev/c/BLAW7YO17jE/m/JTlF3HirBgAJ), [Chromium change](https://chromium.googlesource.com/chromium/src/+/bfda23bf51cbb241b79518eefee92a532cbce167)). Measured: `text` halves software AV1's bitrate and CPU on text, changes nothing on the GPU's encoder.
  - Changing a WebCodecs encoder's bitrate with `configure()` forces a whole frame each time (1.3 MB at 1440 x 2560), so a steady bitrate comes from the per frame quantizer instead.
  - The GPU's H.264 through WebCodecs is supported up to a frame rate of 60 and refused above it at every size; told 60, it encodes 100 a second.
  - `RTCDataChannelInit.priority` (the [WebRTC Priority Control API](https://www.w3.org/TR/webrtc-priority), [MDN](https://developer.mozilla.org/en-US/docs/Web/API/RTCDataChannel/priority)) is only being prototyped in Chromium ([intent to prototype](https://groups.google.com/a/chromium.org/g/blink-dev/c/qv7tEKGuYPg)); `priority` reads undefined here.
  - WebView2's `TextureStream`, a host's D3D textures as a page's `MediaStreamTrack`, is a staging API only ([API review](https://github.com/MicrosoftEdge/WebView2Feedback/blob/main/specs/APIReview_TextureStream.md)), so frames reach the page through shared buffers.
  - Windows Graphics Capture rounds `MinUpdateInterval` up to whole refreshes: 8.3 ms on a 240 Hz monitor gave 94 frames a second, 4.2 ms 162 and 1 ms 240.
- Checked in LetsControl's own WebView2 (Edge 158) on 28 November 2026, numbers in `Docs/Classic.md`, Measured:
  - A screen capture track delivers I420 frames (limited range, BT.601), so colour is at half resolution before any encoder.
  - Sending offers only 4:2:0 profiles (AV1 profile 0, VP9 profiles 0 and 2, H.264 up to High); 4:4:4 profiles are receive only.
  - WebCodecs reports hardware AV1 and H.265 encoders on the RX 9070 XT, but WebRTC keeps libaom and offers no H.265 with every feature switch tried. That matches the webrtc_features.cc note above.
  - Chromium reads `x-google-start-bitrate` and `x-google-max-bitrate` from a codec's `fmtp` line in the remote description: added to the helper's answer, they start the encoder at 10 Mbps instead of ramping up from a few hundred kilobits.
  - A full colour picture would need a native capture, a 4:4:4 encoder (WebCodecs accepts `av01.1`, but the track is already I420) and LetsControl's own transport, losing WebRTC's congestion control and loss recovery. Weighed and left.

### A Hidden Or Minimised Host Window

A child WebView2 never learns its window was minimised; Microsoft advises `IsVisible=false` on minimise, which throttles the page, so the sharer must not do that ([Microsoft](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/win32/icorewebview2controller)). Hidden pages run timers once a second; the once a minute throttling is skipped while WebRTC is in use ([Chrome](https://developer.chrome.com/blog/timer-throttling-in-chrome-88)). One anecdote saw a minimised CEF app stall RTP for 15 to 60 s ([discuss-webrtc](https://groups.google.com/g/discuss-webrtc/c/9yxjg86Ixng)). Measured in LetsControl: the sharer's window minimises when a session goes live and the helper kept receiving 29 fps.

### NAT Traversal And TURN

- 22% of conferences needed TURN in callstats.io data of 2015 and 2016, no newer public figure ([webrtcHacks](https://webrtchacks.com/usage-stats/)); locked down OT networks will need it more often, so offer TURN over TLS on port 443.
- coturn time limited credentials: `use-auth-secret`, `static-auth-secret=<secret>`, a realm ([man page](https://man.archlinux.org/man/turnserver.1)); username `<unix expiry>:<user>`, password `base64(HMAC-SHA1(secret, username))`; in C# `Convert.ToBase64String(HMACSHA1.HashData(secret, Encoding.UTF8.GetBytes(username)))` (what the relay does).

| Managed TURN | Price | Notes |
|---|---|---|
| Cloudflare Realtime TURN | 1,000 GB a month free (shared with their SFU), then $0.05/GB out ([pricing](https://developers.cloudflare.com/realtime/pricing/)) | Credentials from a server side API, at most 48 h; UDP/TCP 3478, 80, 443 and TLS 5349, 443 ([FAQ](https://developers.cloudflare.com/realtime/turn/faq/), [credentials](https://developers.cloudflare.com/realtime/turn/generate-credentials/)) |
| Twilio | $0.40 to $0.80/GB ([Twilio](https://www.twilio.com/en-us/stun-turn/pricing)) | |
| Metered Open Relay | 20 GB a month free ([Metered](https://www.metered.ca/tools/openrelay/)) | |

### How Others Do It

Chrome Remote Desktop uses WebRTC; on Windows a SYSTEM daemon, a low privilege network process and a SYSTEM desktop process in the user's session do the capture ([remoting/GEMINI.md](https://chromium.googlesource.com/chromium/src/+/f303bc03a281b55dbd066185f79daa61dd8ba8d1/remoting/GEMINI.md)); signalling goes through Google's FTL ([ftl_signal_strategy.cc](https://github.com/chromium/chromium/blob/main/remoting/signaling/ftl_signal_strategy.cc)); PIN login is SPAKE2 with an HMAC-SHA256 check and pairing allows reconnects without the PIN ([spake2_authenticator.cc](https://chromium.googlesource.com/chromium/src.git/+/main/remoting/protocol/spake2_authenticator.cc)). RustDesk's hbbs (ports 21115 and 21116) hands out IDs and brokers hole punched connections, hbbr relays over TCP 21117 ([docs](https://rustdesk.com/docs/en/self-host/)); the peer's Ed25519 key is signed by the server's, then a key exchange sets up a NaCl secretbox key ([client.rs](https://github.com/rustdesk/rustdesk/blob/HEAD/src/client.rs), [tcp.rs](https://github.com/rustdesk/hbb_common/blob/HEAD/src/tcp.rs)); without that signed key RustDesk carries on unencrypted, and direct IP mode is unencrypted ([FAQ](https://github.com/rustdesk/rustdesk/wiki/FAQ)); newer versions tie a WebRTC transport's DTLS fingerprint to the same identity ([webrtc.rs](https://github.com/rustdesk/hbb_common/blob/HEAD/src/webrtc.rs)).

### What The Pass Challenged

- Elevated windows and UAC: `SendInput` silently fails into elevated windows ([Microsoft](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)) and UAC prompts run on a secure desktop only SYSTEM can reach ([Microsoft](https://docs.microsoft.com/en-us/windows/security/threat-protection/security-policy-settings/user-account-control-switch-to-the-secure-desktop-when-prompting-for-elevation)); that is why Chrome Remote Desktop runs SYSTEM processes. LetsControl accepts this limit (no service, by design).
- Unattended access needs test only flags or the prerelease TextureStream API ([Microsoft](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2texturestream)); LetsControl has none on purpose.
- Build or adopt: for plain remote access to OT PCs a self hosted RustDesk could run this week; build only for what it cannot do.

### Round 11, The App's Own Screen, Cursor And Sound

- The monitor list and names: LetsClip's way, `QueryDisplayConfig` for the active paths and `DisplayConfigGetDeviceInfo` for each source's GDI name and each target's friendly name, the refresh rate from the path's own fraction ([QueryDisplayConfig](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig), [DisplayConfigGetDeviceInfo](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-displayconfiggetdeviceinfo)).
- The cursor left out of the capture (`IsCursorCaptureEnabled`, [Microsoft](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscapturesession.iscursorcaptureenabled)) and read with `GetCursorInfo` and `GetIconInfo` ([GetCursorInfo](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getcursorinfo), [DrawIconEx](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-drawiconex)), drawn twice to find its transparency, as remote desktop tools do; shown on the helper's side as a CSS cursor with its hotspot ([MDN](https://developer.mozilla.org/en-US/docs/Web/CSS/cursor)).
- Sound: WASAPI loopback of the default speakers ([Loopback Recording](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording)), handed to the page as samples, written into a `MediaStreamTrackGenerator` as `AudioData` ([MDN](https://developer.mozilla.org/en-US/docs/Web/API/AudioData)) and sent as Opus; stereo and 128 kbps through the Opus format parameters `stereo`, `sprop-stereo` and `maxaveragebitrate` ([RFC 7587](https://www.rfc-editor.org/rfc/rfc7587#section-6.1)).
- Plain messages both ways (`PostWebMessageAsString`, `chrome.webview.postMessage`) and releasing shared buffers from script (`chrome.webview.releaseBuffer`) ([WebView2 script API](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/javascript/webview)); Blazor's own messages carry the `__bwv:` prefix and both its sides ignore everything else (read in `blazor.webview.js` 11.0).
- Packet loss could not be made on this PC: Windows has no built in way to drop UDP packets, and tools that do (clumsy) install the WinDivert driver ([WinDivert](https://reqrypt.org/windivert.html)), which a test round does not install unattended.
