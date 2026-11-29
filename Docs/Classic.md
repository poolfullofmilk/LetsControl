# LetsControl, Classic Sharing

The way LetsControl sent the picture until 28 November 2026: Chromium inside WebView2 captured the screen, encoded it in software and sent it as WebRTC video. Since that day the app captures and encodes the picture itself (`Docs/Session.md`, The Picture), the owner's word: `I don't want the old one involved at all if possible, but document in a seperate, super detailed file just in case we ever need to switch`. It stayed a few hours behind a More menu item, then was removed whole: `Remove the fallback thing, just keep the now, new, default one. Delete all old code related to it if unused, be thorough and do this cleanly`. This file is its record, nothing in the app uses it.

## Bringing It Back

- Its whole code last lived in commit `b1afb1e` (`Add Full Resolution Demo`), the release v1.0.2: `wwwroot/JS/Session.js` held the capture, the sender, the codec order, the answer's start bitrate and the slow check below, and `Sharing.RemapAsync` asked the page for the size (`letsControl.size`). `git show b1afb1e:LetsControl.Desktop/wwwroot/JS/Session.js` prints it.
- Its sender would sit beside `Picture.js` as the sharer's `sending` object: `share` keeps Chromium's track and adds it to a `sendonly` transceiver instead of stopping it; Pause and Switch Screen `replaceTrack`; the helper shows an `ontrack` stream; the helper's answer sets the same codec order.

## Capture

- `getDisplayMedia({ video: { displaySurface: "monitor", frameRate: 120 }, audio: false, selfBrowserSurface: "exclude", surfaceSwitching: "exclude", monitorTypeSurfaces: "include" })`, still used by the picture today to name the screen. One monitor shares without a picker (`--auto-select-desktop-capture-source="Entire screen"`), several show Chromium's own. A window or tab picked is refused and asked again, three times at most, with `Pick a whole screen so they can help you`.
- `ScreenCaptureStarting` refuses a capture unless the sharer just said yes or pressed Switch Screen (`Sharing.MayCapture`); it fires as the picker opens, so a helper leaving during the pick is the page's to catch (`stopping`).
- `contentHint = "detail"` turns on WebRTC's screen content coding.
- The frame rate: WebView2 never captures more than 60 a second, whatever the monitor (measured on 26 November 2026 on a 2560 x 1440 240 Hz monitor, with Windows Graphics Capture and DXGI alike). Asking for exactly 60 paces the capture at 60 and misses frames (57.4 average); asking for 120 lets it run at its ceiling, a steady 59.9 to 60.0. Asking nothing gives Chromium's default 30. Trials: 30/30 gave 29.3; 60/60 57.4; 120/120 59.8 to 60.0; 120/61 58.3; 120/30.5 30.0; with Windows Graphics Capture off (`--disable-features=AllowWgcScreenCapturer`) 240/240 still 59.9.
- The size returned is the first captured frame's (`ImageCapture.grabFrame`, a second at most, else the track's settings): `getSettings` sometimes reported 2560 x 2560, every screen's largest sides, which pointed input at the wrong monitor before 26 November 2026. After Windows changes a screen, `RemapAsync` asks `letsControl.size` again.
- Chromium's capture hands WebRTC I420 frames: half resolution colour, limited range, BT.601. The captured frame itself measured Y 44.2 dB and colour 27.5 dB against the real screen; ClearType's coloured fringes are averaged away before any encoder sees them.

## Sending

- The track goes to a `sendonly` transceiver with its own stream. Codec order AV1, VP9, H.264, VP8 on both sides; the helper's answer decides, so the helper sets the same order (`answering`).
- `degradationPreference = "maintain-resolution"`: text stays sharp, a busy link lowers the frame rate instead. `maintainFramerate` and `balanced` behave the same for a screen capture, since WebRTC never scales one by itself.
- `maxBitrate` 60 Mbps and `maxFramerate` 120 per encoding: Chromium's limiter drops frames whenever its running estimate passes the cap, so a cap of 60 gave 57.4 fps and 61 gave 58.3.
- The sharer adds `x-google-start-bitrate=10000` and `x-google-max-bitrate=60000` to every `fmtp` line of the helper's answer before applying it (`answer`), so the encoder starts at 10 Mbps instead of a few hundred kilobits.
- WebView2 158 sends AV1 with libaom in software. Hardware AV1 is offered to WebCodecs but never to WebRTC, whatever feature switch was tried; H.265 is not offered for WebRTC at all. It sends only AV1 profile 0, VP9 profiles 0 and 2 and H.264 up to High, all 4:2:0.
- Pause replaces the track with nothing (`replaceTrack(null)`) before saying so, so no frame leaves; Resume puts it back. Switch Screen replaces it with the new screen's track, the old one staying until then.
- Slow: each second the sender's `targetBitrate` (the congestion controller's share) is read; under 5 Mbps counts as slow, and three slow seconds show `Slow Network` to the helper, three fine ones clear it.

## Measured

- 26 November 2026, 2560 x 1440 at 240 Hz across two networks: 59.90 and 59.94 fps sent and shown, every 2 s window between 59.4 and 60.4, AV1 at 2.3 Mbps, about half a core. VP9 57 fps at 3.1 Mbps and 56% of a core; H.264 on the RX 9070 XT (`AMDh264Encoder`) 57 fps at 9.8 Mbps and 73%.
- 28 November 2026, 1440 x 2560 portrait at 125%, both copies on one PC:
  - Still dense text: AV1 41.1 dB brightness from the first second, then about 40 kbps; VP9 starts at 34 dB and takes 12 s to reach 41, falling to 3 fps; H.264 on the GPU 42.0 dB but 5 Mbps on a still screen.
  - Scrolling text every frame: with an 8 Mbps cap the quantiser sat at 80 to 100 of 255 and moving text blurred; with a 30 Mbps cap and a 10 Mbps start it reaches 40 within 6 s at 15 to 18 Mbps, 58.6 to 59 fps, 1.2 cores. 40 is libaom's finest step in WebRTC: with caps of 30, 60 and 100 Mbps it used 13, 14 and 17 Mbps, the quantiser 40 every time.
  - Slow links (the encoder capped): 3 Mbps quantiser 120, 1.5 Mbps 160, all at 58 to 60 fps; scaling the picture down by hand made text worse (181 at half size, 208 and 22 fps at two thirds).
  - Against the own picture, each run 10 s on a stage with a time code (`Docs/Verify.md`): scrolling text 60 fps and 90 ms where the own picture gave 100 fps and 35 ms; a panning photo 60 fps, 62 ms and 2.7 cores where it gave 100 fps, 34 ms and 1.1 cores; a still page 57 ms against 33.

## Why It Was Replaced

- 60 frames a second at most, set by WebView2 and out of reach.
- Encoding in software on the CPU: 1.2 to 2.7 cores where the GPU's encoder uses almost none.
- A finest step the page cannot lower, so a fast link never buys more detail.
- About twice the delay: 57 to 90 ms against 33 to 35.
- What it does better: WebRTC's congestion control and loss recovery are years of work, and on slow links it kept 60 fps by blurring where the own picture lowers its frame rate.
