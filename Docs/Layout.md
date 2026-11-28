# LetsControl, Text And Layout

Every wording, size, colour and look rule, LetsClip's carried over and LetsControl's own picks. Read before touching a page, a component, the stylesheets, the bar or the icon. Part of `CLAUDE.md`, its rules bind the same way. LetsClip's `Docs/Layout.md` is the source; where this file says nothing, LetsClip's rule holds.

## Text

- Labels (buttons, menu items, chips, titles, tooltips) are short Title Case, joining words lower case (a, an, the, and, or, as, at, by, for, in, is, of, on, per, to, with): `Back to Allow Control`, `Waiting for Their Screen`, `Ask for Control`, `Fit to Window`. Sentences (snackbars, hints, notices, the bar's message) are sentence case and never end in a symbol; one sentence a string, so the bar's check reads `Sharing stops in a minute` with its own Keep Sharing button.
- English only, the owner's word of 27 November 2026.
- Five sizes like LetsClip (12, 14, 16, 20, 24 px) and one more: the code, 32 px bold with tabular digits and a little letter spacing, read aloud across a desk, the owner's pick A of three on 26 November 2026 (40 px in round 1, 48 px offered).
- Log lines lead with a past tense verb, every word capitalised (`Refused A Wrong Code`, `Ended The Session, bye`); a message a person saw is logged quoted as it was (`Said "They stopped sharing"`). Errors log the exception type, never its message.
- Few words about scams, the owner's ask of 27 November 2026 (`Don't hammer the scam stuff so hard, keep it simple and short`): the consent dialog's one line and nothing on the pages. Every string a person reads, by place: the code panel's hint `Read it to the person who helps you`; the dialog's `Only say yes if you asked them for help`; Take Control's hint `Ask them to open LetsControl and read you their code`, its placeholder `123 456 789` and its notices `Checking the code` and `Waiting for them to say yes`; the update panel's `This version is out of date, get the new one to keep going`; every snackbar and chip in `Docs/Session.md`, What People Are Told.

## Colour, Shape, Depth

- LetsClip's theme, tokens and overrides (`AppTheme`, `CSS/LetsControl.css`, `CSS/Overrides.css`): `#141414` app bar and title bar, `#202020` page, `#2a2a2a` panels, light blue `#b1d1fe` for everything interactive and for the helper, amber `#f5b544` for warnings, red `#F64E62` for stopping and for a session that shares this screen.
- Radii 20 px for panels (`--radius-panel`), 15 px for buttons and fields, 10 px for the remote screen (`--radius-inner`), pills for chips. Two shadows: a slight one for chips and filled buttons, the panel one for panels, menus, dialogs, the app bar and the remote screen.
- Nunito, self hosted (`Fonts`, OFL), weights 400, 500 and 700; buttons never uppercased.
- The app icon is a white rounded pointer on LetsClip's `#444444` rounded square (radius 64 of 256), sizes 16 to 256 in `Icon.ico`, the owner's pick A of four on 26 November 2026 (corner brackets like LetsClip's, a screen with a pointer and a pointer with signal arcs were offered).
- Notices (`Notice`, a `MudAlert`) are as wide as their words, never the whole column, the owner's ask of 27 November 2026; their icon 16 px from the left, their text centred beside it like LetsClip's.

## Motion

- LetsClip's 150 ms crossfade everywhere (`--fade`): pages, dialogs, menus, snackbars, a notice arriving (`appear`), a panel swapped for another (`fade-in` on the Offline, Live and update panels and on the code row once the code arrives), the remote screen's first frame, its chips (`appear`) and the pause blur. In WPF the same 150 ms: the bar and frame fade in when sharing starts, the bar fades to half under the helper's pointer, the helper's dot fades in and out.
- Nothing flashes on a quick step: spinners stay hidden for their first 300 ms, and so does `Checking the code` (`delayed`).
- When Windows shows no animations, neither does LetsControl (`prefers-reduced-motion`).

## Pages

- One column 656 px wide (`.panel-column`, LetsClip's Settings column) on both pages, 24 px between blocks.
- Allow Control (`/`): Your Code (the code, a copy button, the hint); while offline the panel says `Could not reach the server, check your internet` with Try Again; with an outdated version the update panel (`UpdatePanel`, `Update LetsControl`, the sentence and Get the New Version, which opens the releases page); while live the panel becomes Sharing Your Screen with an Allow Control switch, a Pause Sharing switch, Sharing For counting each second, then Switch Screen (light blue, only with two or more monitors) and a red Stop Sharing. The code row is 72 px tall, so the code, its spinner and Take Control's field share one height.
- Take Control (`/take`): Their Code with an outlined Code field (numbers, 20 characters at most, Enter connects) and Connect, disabled until 9 digits; Cancel while connecting or waiting; the update panel in its place when outdated. While a session runs the navigation hides and the page shows `Their Screen` with a View Only or In Control chip, then on the right Ask for Control (`PanTool`, while viewing, waiting 10 s after a press) or the Keys menu (`Keyboard`, while in control: Type Text, then Windows Key, Alt+Tab and Alt+F4), Actual Size (`ZoomIn`) or Fit to Window (`FitScreen`), Full Screen and a red Disconnect, then the remote screen filling the rest.
- Type Text (`TypeTextDialog`): a four line outlined Text field, 2000 characters at most, then Cancel and Type (light blue, `Keyboard`, disabled while empty).
- The app bar: the name, the More menu (Open Logs Folder, About), and on the right a status chip while a session runs: `Sharing Your Screen` red with LetsClip's record pulse, or `Controlling Their Screen` and `Viewing Their Screen` light blue.
- The navigation panel: Allow Control (`ScreenShare`) and Take Control (`Mouse`), each disabled while the other role is busy.
- The consent dialog (`AllowDialog`): title `Someone Entered Your Code`, the one line, then Deny (text), View Only (filled grey, `Visibility`) and Allow Control (filled light blue, `Mouse`); the X means Deny.

## The Remote Screen

- Centred at its own shape inside its room, inner radius, panel shadow, hidden until its first frame and then faded in over 150 ms (`CSS/Session.css`).
- Actual Size shows one of their pixels per screen pixel, centred when smaller and scrolled with thin scrollbars when bigger; while only watching the wheel scrolls it, in control the wheel and keys go to their PC and the scrollbars pan.
- Full Screen is the remote screen alone, black edge to edge, no radius or shadow; the window goes borderless and maximised (`MainWindow.ShowFullScreen`, LetsClip's player code).
- Why the picture stopped shows in one glass chip over it (`data-notice`): `Waiting for Their Screen` for a dropped link, `Paused`, `Waiting for Them to Unlock`, `Waiting for a Windows Prompt` and `Waiting for Them to Keep Sharing`. Paused also blurs their last picture (20 px, clipped to its corners, its shadow gone), as the owner asked: `it should simply show "Paused" for the other user with a blurry, frozen background`.

## The Session Bar, Frame And Dot

- Pick C of four on 26 November 2026 (dark like today, red, dark with the time, a size bigger): a `#2A2A2A` pill with a 20 px radius at the top middle of the shared monitor, 12 px from its edge, a deep soft shadow; inside a 10 px red dot, then the helper's mode as the same chip they see on their side (`View Only` with `Visibility`, `In Control` with `Mouse`, MudBlazor's Rounded icons at 18 px, 12 px text in 85% white on 12% white, 24 px tall, a pill), the owner's ask of 27 November 2026 in place of `They can see your screen` and `They can control your screen` (`I think that is just way cleaner`); a passing word beside it in 85% white only while it holds (`Sharing is paused`, `They are asking for control`, or `Sharing stops in a minute` during the 30 minute check), then the time shared in 60% white with tabular digits (`4m12s`), tonal light blue buttons (Pause or Resume, then Allow Control, Take Back Control or Keep Sharing) and a red Stop Sharing, 8 px apart. Segoe UI Variable 14 px, buttons 15 px radius, medium weight.
- The frame: 3 px (in the monitor's own scale) of `#F64E62` round the whole shared monitor, click-through.
- The helper's dot while they only watch: an 18 px light blue disc with a 2 px white ring and a soft dark glow, centred on the pixel they point at, fading in, and out after 3 s at rest or when their pointer leaves the picture.
- All three are WPF windows of their own on the shared monitor at its own scale, measured once shown and centred again on every size change, and moved with the screen when Windows changes it or Switch Screen picks another; a monitor of another scale resizes them right.
- The taskbar button turns red while sharing (`TaskbarItemInfo`, an error progress at full), seen on every monitor's taskbar.
