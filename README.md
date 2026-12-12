# LetsControl

![Demo](Demo/Demo.webp)

## Features
- Lets someone you trust see your screen, and control it only if you allow it
- Connects with one 9 digit code, nothing to sign up for, nothing left running afterwards
- Asks you every time, and takes control back at any moment
- Lets up to four helpers watch at once, one of them in control
- Goes straight between the two PCs, encrypted end to end, at your screen's own resolution
- Shares your PC's sound too when you want
- Installs itself on the first run, keeps itself up to date and shows what changed

## Quick start
1. Both people download the exe from the [latest release](https://github.com/poolfullofmilk/LetsControl/releases/latest) and run it once, LetsControl is in the Start menu after
2. The one who needs help reads out the code under Allow Control
3. The helper types it under Take Control, the other says yes

## ⚠️ Important
- Only say yes if you asked them for help yourself
- Made for Windows 11, apps running as administrator cannot be controlled
- Windows may warn on the first run since the app is not signed: More info, then Run anyway

## Technical details
- .NET 11, WPF, Blazor and MudBlazor in one self-contained exe, with WebRTC inside WebView2
- Updates are checked against GitHub's checksum and the author's signature before they run
- MIT, see [LICENSE.txt](LICENSE.txt) and [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
