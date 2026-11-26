# LetsControl, Text And Layout

Every wording, size, colour and look rule, LetsClip's carried over and LetsControl's own picks. Read before touching a page, a component, the stylesheets, the bar or the icon. Part of `CLAUDE.md`, its rules bind the same way. LetsClip's `Docs/Layout.md` is the source; where this file says nothing, LetsClip's rule holds.

## Text

- Labels (buttons, menu items, chips, titles, tooltips) are short Title Case, joining words lower case (a, an, the, and, or, as, at, by, for, in, is, of, on, per, to, with): `Back to Allow Control`, `Waiting for Their Screen`. Sentences (snackbars, hints, notices, the bar's message) are sentence case and never end in a symbol; one sentence a string, so the consent warning joins its two thoughts with a comma and the bar's check reads `Sharing stops in a minute` with its own Keep Sharing button.
- Five sizes like LetsClip (12, 14, 16, 20, 24 px) and one more: the code, 32 px bold with tabular digits and a little letter spacing, read aloud across a desk, the owner's pick A of three on 26 November 2026 (40 px in round 1, 48 px offered).
- Log lines lead with a past tense verb, every word capitalised (`Refused A Wrong Code`, `Ended The Session, bye`); a message a person saw is logged quoted as it was (`Said "They stopped sharing"`). Errors log the exception type, never its message.
- Every string a person reads, by place: the code panel's hint `Read it to the person who helps you, it works once` and its notice `Banks, shops and the police never call to ask for your code`; Take Control's hint `Ask them to open LetsControl and read you their code`, its placeholder `123 456 789` and its notices `Checking the code` and `Waiting for them to say yes`; every snackbar in `Docs/Session.md`, What People Are Told.

## Colour, Shape, Depth

- LetsClip's theme, tokens and overrides (`AppTheme`, `CSS/LetsControl.css`, `CSS/Overrides.css`): `#141414` app bar and title bar, `#202020` page, `#2a2a2a` panels, light blue `#b1d1fe` for everything interactive, amber `#f5b544` for warnings, red `#F64E62` for stopping and for a session that shares this screen.
- Radii 20 px for panels (`--radius-panel`), 15 px for buttons and fields, 10 px for the remote screen (`--radius-inner`), pills for chips. Two shadows: a slight one for chips and filled buttons, the panel one for panels, menus, dialogs, the app bar and the remote screen.
- Nunito, self hosted (`Fonts`, OFL), weights 400, 500 and 700; buttons never uppercased.
- The app icon is a white rounded pointer on LetsClip's `#444444` rounded square (radius 64 of 256), sizes 16 to 256 in `Icon.ico`, the owner's pick A of four on 26 November 2026 (corner brackets like LetsClip's, a screen with a pointer and a pointer with signal arcs were offered).

## Pages

- One column 656 px wide (`.panel-column`, LetsClip's Settings column) on both pages, 24 px between blocks.
- Allow Control (`/`): Your Code (the code, a copy button, the hint), then the warning notice; while offline the panel says `Could not reach the server, check your internet` with Try Again; while live the panel becomes Sharing Your Screen with an Allow Control switch, Sharing For counting each second and a red Stop Sharing. The code row is 72 px tall, so the code, its spinner and Take Control's field share one height.
- Take Control (`/take`): Their Code with an outlined Code field (numbers, 11 characters at most, Enter connects) and Connect, disabled until 9 digits; Cancel while connecting or waiting. While a session runs the navigation hides and the page shows `Their Screen` with a View Only or In Control chip, Full Screen and a red Disconnect, then the remote screen filling the rest.
- The app bar: the name, the More menu (Open Logs Folder, About), and on the right a status chip while a session runs: `Sharing Your Screen` red with LetsClip's record pulse, or `Controlling Their Screen` and `Viewing Their Screen` light blue.
- The navigation panel: Allow Control (`ScreenShare`) and Take Control (`Mouse`), each disabled while the other role is busy.
- The consent dialog (`AllowDialog`): title `Someone Entered Your Code`, the line `Only say yes if you asked this person for help yourself`, the warning notice, then Deny (text), View Only (filled grey, `Visibility`) and Allow Control (filled light blue, `Mouse`); the X means Deny.

## The Remote Screen

- Centred at its own shape inside its room, inner radius, panel shadow, hidden until its first frame and then faded in over 150 ms (`CSS/Session.css`).
- Full Screen is the remote screen alone, black edge to edge, no radius or shadow; the window goes borderless and maximised (`MainWindow.ShowFullScreen`, LetsClip's player code).
- A dropped link shows the `Waiting for Their Screen` glass chip over the frozen picture until it heals or fails.

## The Session Bar And Frame

- Pick C of four on 26 November 2026 (dark like today, red, dark with the time, a size bigger): a `#2A2A2A` pill with a 20 px radius at the top middle of the shared monitor, 12 px from its edge, a deep soft shadow; inside a 10 px red dot, the message in 85% white (`They can see your screen`, `They can control your screen`, or `Sharing stops in a minute` during the 30 minute check), the time shared in 60% white with tabular digits (`4m12s`), a tonal light blue button (Allow Control, Take Back Control or Keep Sharing) and a red Stop Sharing. Segoe UI Variable 14 px, buttons 15 px radius, medium weight.
- The frame: 3 px (in the monitor's own scale) of `#F64E62` round the whole shared monitor, click-through.
- Both are WPF windows of their own on the shared monitor at its own scale, measured once shown and centred again on every size change; a monitor of another scale resizes them right.
