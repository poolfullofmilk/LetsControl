# LetsControl

![Demo](Demo.webp)

## Features
- Someone you trust sees your screen, and controls it only if you allow it
- One 9 digit code you read out, nothing to sign up for, nothing left running afterwards
- You say yes every time: View Only or Allow Control, and you can take control back at any moment
- A red frame and a bar with the time show while your screen is shared, with Stop Sharing one click away
- Fast and sharp: the two PCs talk directly, at your screen's own resolution and 60 frames a second

## Quick start
1. Both people open LetsControl
2. The one who needs help reads out the code under Allow Control
3. The helper types it under Take Control, the other says yes

## ⚠️ Important
- Banks, shops and the police never call to ask for your code: only say yes if you asked for help yourself
- Apps running as administrator and Windows' own security prompts cannot be controlled, by design
- Made for Windows 11; Windows may warn on the first run since the app is not signed: More info, then Run anyway

## Technical details
- .NET 11, WPF, Blazor and MudBlazor in one self-contained exe, with WebRTC inside WebView2
- The code is checked with J-PAKE, so the relay server can neither read nor take over a session
- Video and input go straight between the two PCs, encrypted end to end, in AV1
- MIT licensed, see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
