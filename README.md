# LetsControl

![Demo](Demo/Demo.webp)

[Watch it at full resolution](Demo/Demo-Full.webp)

## Features
- Someone you trust sees your screen, and controls it only if you allow it
- One 9 digit code you read out, nothing to sign up for, nothing left running afterwards
- You pick the screen to share before anyone joins, each monitor outlined with its name while you choose
- You say yes every time: View Only or Allow Control, and you can take control back at any moment
- When someone enters your code, a card at the top of your screen says so, even with LetsControl behind other windows
- A red frame and a bar with the time show while your screen is shared, with Pause and Stop Sharing one click away; its arrow tucks it into the corner
- While they only watch, a dot shows where they point; with control every key goes to your PC, the Windows key and Alt+Tab included, and they can type text in one go
- A changed network or a short drop does not end the session, it picks up again by itself
- Fast and sharp: the two PCs talk directly, at your screen's own resolution and up to 100 frames a second whenever anything moves, both shown on the helper's side; a still screen turns sharp and the cursor is drawn on the helper's side, so it never blurs or lags
- Share your PC's sound as well when you want, for a video or a call, off until you turn it on

## Quick start
1. Both people download the exe from [Releases](https://github.com/poolfullofmilk/LetsControl/releases/latest) and open it
2. The one who needs help reads out the code under Allow Control
3. The helper types it under Take Control, the other says yes

## ⚠️ Important
- Only say yes if you asked them for help yourself
- Each new release replaces the old one: an older copy tells you to download the newest
- Each release lists the exe's SHA-256, so you can check a download with `Get-FileHash` in PowerShell
- LetsControl does not run as administrator, start it normally
- Apps running as administrator and Windows' own security prompts cannot be controlled, by design
- Made for Windows 11; Windows may warn on the first run since the app is not signed: More info, then Run anyway

## Technical details
- .NET 11, WPF, Blazor and MudBlazor in one self-contained exe, with WebRTC inside WebView2
- The code is checked with J-PAKE, so the relay server can neither read nor take over a session
- Your screen is captured by the app itself and encoded on the graphics card in AV1, sound in Opus; video, sound and input go straight between the two PCs, encrypted end to end
- MIT licensed, see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
