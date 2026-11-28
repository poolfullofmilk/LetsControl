// One Peer Connection, Sharing This Screen Or Showing Another
(() => {
    let app = null;
    let connection = null;
    let channel = null;
    let pointer = null;
    let stream = null;
    let track = null;
    let sender = null;
    let ended = true;
    let stopping = false;
    let control = false;
    let paused = false;
    let notice = null;
    let lost = false;
    let actual = false;
    let signals = Promise.resolve();
    let detachInput = () => {};
    let pressKey = () => {};
    let sent = 0;
    let newest = 0;
    let counted = null;

    // Sharpest For Screens First, The Helper's Answer Decides
    const codecOrder = ["video/AV1", "video/VP9", "video/H264", "video/VP8"];
    const prefer = (transceiver, codecs) =>
        transceiver.setCodecPreferences(codecOrder.flatMap((type) => codecs.filter((codec) => codec.mimeType === type)).concat(codecs.filter((codec) => !codecOrder.includes(codec.mimeType))));

    // Busy Text Stays Sharp: 30 Mbps Most, 10 To Start
    const mostBitrate = 30_000_000;
    const startBitrate = 10_000_000;
    const quickStart = (description) =>
        track && description.type === "answer"
            ? { type: description.type, sdp: description.sdp.replace(/^(a=fmtp:\d+ (?!apt=)[^\r\n]*)/gm, `$1;x-google-start-bitrate=${startBitrate / 1000};x-google-max-bitrate=${mostBitrate / 1000}`) }
            : description;

    const tell = (method, ...values) => app?.invokeMethodAsync(method, ...values).catch(() => {});
    const signal = (message) => tell("OnSignal", JSON.stringify(message));
    const say = (message) => channel?.readyState === "open" && channel.send(JSON.stringify(message));

    // Moves Ride A Channel That Never Waits For Lost Ones
    const move = (message) => (pointer?.readyState === "open" ? pointer.send(JSON.stringify(message)) : say(message));
    const parse = (data) => {
        try {
            return JSON.parse(data);
        } catch {
            return null;
        }
    };
    const notices = ["locked", "prompt", "asking"];

    // The Helper's Chip: A Dropped Link, A Pause, Or Why
    const show = () => {
        const box = document.getElementById("remote-screen")?.parentElement;
        if (!box) return;
        box.toggleAttribute("data-paused", paused);
        const state = lost ? "lost" : paused ? "paused" : notice;
        if (state) box.dataset.notice = state;
        else delete box.dataset.notice;
    };

    // One Of Their Pixels Per Screen Pixel, Or Fitted
    const fit = () => {
        const video = document.getElementById("remote-screen");
        if (!video) return;
        video.parentElement.toggleAttribute("data-actual", actual);
        video.style.width = actual && video.videoWidth ? `${video.videoWidth / devicePixelRatio}px` : "";
    };
    addEventListener("resize", fit);

    const end = (reason) => {
        if (ended) return;
        ended = true;
        detachInput();
        stream?.getTracks().forEach((each) => each.stop());
        track?.stop();
        channel?.close();
        pointer?.close();
        connection?.close();
        const video = document.getElementById("remote-screen");
        if (video) video.srcObject = null;
        [connection, channel, pointer, stream, track, sender] = [null, null, null, null, null, null];
        [paused, notice, lost] = [false, null, false];
        tell("OnEnded", reason);
    };

    const open = (dotnet, ice) => {
        [app, ended, control, paused, notice, lost, signals, sent, newest, counted] = [dotnet, false, false, false, null, false, Promise.resolve(), 0, 0, null];
        connection = new RTCPeerConnection({ iceServers: JSON.parse(ice), bundlePolicy: "max-bundle" });
        connection.onicecandidate = ({ candidate }) => candidate && signal({ candidate: candidate.toJSON() });
        connection.onconnectionstatechange = () => {
            const state = connection?.connectionState;
            if (state === "connected") tell("OnConnected");
            // Quiet Links Let Go Of Keys, Failed Ones Resume
            if (state === "disconnected" && track) tell("OnDropped");
            if (state === "failed") tell("OnFailed");
            if (state === "closed") end("lost");
            lost = state === "disconnected" || state === "failed";
            show();
        };
    };

    // A Window Picked Asks Again, Three Times At Most
    const capture = async () => {
        for (let attempt = 0; attempt < 3; attempt++) {
            let picked;
            try {
                // Asked For 120, Capture Holds A Steady 60, Its Ceiling
                const captured = await navigator.mediaDevices.getDisplayMedia({
                    video: { displaySurface: "monitor", frameRate: 120 },
                    audio: false,
                    selfBrowserSurface: "exclude",
                    surfaceSwitching: "exclude",
                    monitorTypeSurfaces: "include",
                });
                picked = captured.getVideoTracks()[0];
            } catch {
                return null;
            }

            // Windows Move Under The Pointer, So Only Whole Screens
            if (picked.getSettings().displaySurface === "monitor") {
                picked.contentHint = "detail";
                return picked;
            }

            picked.stop();
            tell("OnWindowPicked");
        }

        return null;
    };

    // Settings May Report Every Screen's Largest Sides, Frames Never
    const sizeOf = async (shared) => {
        const settings = shared.getSettings();
        const late = new Promise((resolve) => setTimeout(resolve, 1000, null));
        const frame = await Promise.race([new ImageCapture(shared).grabFrame().catch(() => null), late]);
        const size = frame ? { width: frame.width, height: frame.height } : { width: settings.width, height: settings.height };
        frame?.close();
        return { id: shared.label, ...size };
    };

    // A Late Move Never Undoes A Newer One Or Click
    const receive = ({ data }) => {
        const message = parse(data);
        if (!message) return;
        if (message.kind === "bye") return void end("bye");
        if (Number.isFinite(message.n)) {
            if ((message.kind === "move" || message.kind === "point") && message.n < newest) return;
            newest = Math.max(newest, message.n);
        }

        tell("OnInput", data);
    };

    // The Helper's Pointer And Keys, Sent Only When Allowed
    const attachInput = (video) => {
        const box = video.parentElement;
        const held = new Set();
        let last = { x: 0.5, y: 0.5 };
        let moved = null;
        let frame = 0;
        const allowed = () => control && !paused;
        const numbered = (message) => ({ ...message, n: ++sent });
        const place = (event) => {
            // The Picture Keeps Its Shape, Bars Beside It Are Edges
            const bounds = video.getBoundingClientRect();
            const ratio = video.videoWidth / video.videoHeight || bounds.width / bounds.height;
            const [width, height] = bounds.width / bounds.height > ratio ? [bounds.height * ratio, bounds.height] : [bounds.width, bounds.width / ratio];
            const clamp = (value) => Math.min(1, Math.max(0, value));
            return (last = {
                x: clamp((event.clientX - bounds.left - (bounds.width - width) / 2) / width),
                y: clamp((event.clientY - bounds.top - (bounds.height - height) / 2) / height),
            });
        };
        // Scrollbars Of Actual Size Scroll Here, They Click Nothing There
        const onScrollbar = (event) => event.target === box && (event.offsetX >= box.clientWidth || event.offsetY >= box.clientHeight);
        const flush = () => {
            frame = 0;
            // Watching Only, Their Pointer Shows There As A Dot
            if (moved && !paused) move(numbered({ kind: control ? "move" : "point", ...moved }));
            moved = null;
        };
        const release = () => {
            for (const key of held) say(/^b\d$/.test(key) ? numbered({ kind: "up", button: Number(key[1]), ...last }) : { kind: "key", code: key, down: false });
            held.clear();
        };
        // The Page's Keys And Those Caught Before Windows, One Path
        pressKey = (code, down) => {
            if (down && allowed()) {
                held.add(code);
                say({ kind: "key", code, down: true });
            } else if (!down && held.delete(code)) {
                say({ kind: "key", code, down: false });
            }
        };
        const listeners = {
            pointermove: (event) => {
                if (onScrollbar(event)) return;
                moved = place(event);
                frame ||= requestAnimationFrame(flush);
            },
            pointerleave: () => !control && move(numbered({ kind: "point", hidden: true })),
            pointerdown: (event) => {
                box.focus();
                if (!allowed() || onScrollbar(event)) return;
                box.setPointerCapture(event.pointerId);
                held.add(`b${event.button}`);
                say(numbered({ kind: "down", button: event.button, ...place(event) }));
                event.preventDefault();
            },
            pointerup: (event) => {
                if (held.delete(`b${event.button}`)) say(numbered({ kind: "up", button: event.button, ...place(event) }));
            },
            wheel: (event) => {
                // Watching Only, The Wheel Scrolls Actual Size Here
                if (!allowed()) return;
                // Whole Notches Are 120, Pixels Scroll As Windows Counts Them
                const scale = event.deltaMode === 1 ? 40 : 1.2;
                say({ kind: "wheel", deltaX: event.deltaX * scale, deltaY: -event.deltaY * scale });
                event.preventDefault();
            },
            keydown: (event) => {
                event.preventDefault();
                // Outside Full Screen The Windows Key Opens Their Own Start
                if (!event.code.startsWith("Meta") || document.fullscreenElement) pressKey(event.code, true);
            },
            keyup: (event) => {
                event.preventDefault();
                pressKey(event.code, false);
            },
            contextmenu: (event) => event.preventDefault(),
            // The App Catches Every Key While Their Picture Has Focus
            focus: () => tell("OnFocus", true),
            // Leaving Releases Everything Held, Buttons Where The Pointer Was
            blur: () => {
                release();
                tell("OnFocus", false);
            },
        };
        for (const [type, listener] of Object.entries(listeners)) box.addEventListener(type, listener, { passive: false });
        box.focus();
        detachInput = () => {
            cancelAnimationFrame(frame);
            for (const [type, listener] of Object.entries(listeners)) box.removeEventListener(type, listener);
            pressKey = () => {};
            detachInput = () => {};
        };
    };

    window.letsControl = {
        // Sharer: A Whole Screen, Offered To The Helper Once Allowed
        share: async (dotnet, ice) => {
            [app, stopping] = [dotnet, false];
            const picked = await capture();
            // Gone While The Picker Was Open, Nothing Leaves
            if (!picked || stopping) {
                picked?.stop();
                return null;
            }

            open(dotnet, ice);
            track = picked;
            stream = new MediaStream([track]);
            track.onended = () => end("stopped");
            const transceiver = connection.addTransceiver(track, { direction: "sendonly", streams: [stream] });
            sender = transceiver.sender;
            prefer(transceiver, RTCRtpSender.getCapabilities("video").codecs);
            channel = connection.createDataChannel("input");
            pointer = connection.createDataChannel("pointer", { ordered: false, maxRetransmits: 0 });
            channel.onmessage = receive;
            pointer.onmessage = receive;
            channel.onclose = () => end("closed");
            await connection.setLocalDescription();
            signal({ description: connection.localDescription.toJSON() });

            // Text Stays Sharp, A Busy Link Lowers The Frame Rate
            const parameters = sender.getParameters();
            parameters.degradationPreference = "maintain-resolution";
            // A Cap Of 60 Drops Frames, Capture Stops There Anyway
            for (const encoding of parameters.encodings) Object.assign(encoding, { maxBitrate: mostBitrate, maxFramerate: 120 });
            await sender.setParameters(parameters).catch(() => {});
            return sizeOf(track);
        },

        // Sharer: Another Screen Through The Picker, Old One Until Then
        switchScreen: async () => {
            const picked = await capture();
            if (!picked || !track) {
                picked?.stop();
                return null;
            }

            const old = track;
            old.onended = null;
            track = picked;
            track.onended = () => end("stopped");
            // Paused Stays Paused, The New Screen Waits Unsent
            if (!paused) await sender.replaceTrack(track);
            old.stop();
            return sizeOf(track);
        },

        // Sharer: The Shared Screen's Size Now, After Windows Changed It
        size: () => (track ? sizeOf(track) : null),

        // Sharer: No Frame Leaves Once Paused, The Last One Stays
        setPaused: async (value) => {
            paused = value;
            try {
                await sender?.replaceTrack(value ? null : track);
            } catch {
                return void end("stopped");
            }

            say({ kind: "status", paused, notice });
        },

        // Sharer: Why The Picture Froze, Prompt, Lock Screen Or Check
        setNotice: (value) => {
            notice = value;
            say({ kind: "status", paused, notice });
        },

        // Sharer: A Fresh Path After The Network Changed
        restart: async () => {
            try {
                connection?.restartIce();
                await connection?.setLocalDescription();
                if (connection) signal({ description: connection.localDescription.toJSON() });
            } catch {
                // The Next Failure Tries Again
            }
        },

        // Both: Whether Their Picture Flows Now, After A Resume
        connected: () => connection?.connectionState === "connected",

        // Helper: The Offered Screen, Shown As Soon As It Arrives
        view: (dotnet, ice, allowed) => {
            open(dotnet, ice);
            control = allowed;
            connection.ontrack = ({ streams, track: received }) => {
                // The Page Draws Its Video A Moment Later, So Wait
                const attach = () => {
                    const video = document.getElementById("remote-screen");
                    if (ended) return;
                    if (!video) return void requestAnimationFrame(attach);
                    video.addEventListener("loadeddata", () => video.toggleAttribute("data-ready", true), { once: true });
                    video.addEventListener("resize", fit);
                    video.srcObject = streams[0] ?? new MediaStream([received]);
                    attachInput(video);
                    show();
                };
                attach();
            };
            connection.ondatachannel = ({ channel: opened }) => {
                if (opened.label === "pointer") return void (pointer = opened);
                channel = opened;
                channel.onmessage = ({ data }) => {
                    const message = parse(data);
                    if (message?.kind === "bye") end(message.reason === "unanswered" ? "unanswered" : "bye");
                    if (message?.kind === "control") tell("OnControl", (control = message.allowed === true));
                    if (message?.kind === "status") {
                        paused = message.paused === true;
                        notice = notices.includes(message.notice) ? message.notice : null;
                        show();
                    }
                };
                channel.onclose = () => end("closed");
            };
        },

        // Signals Apply In Order, An Answer Never Before Its Offer
        signal: (json) => {
            signals = signals
                .then(async () => {
                    const { description, candidate } = JSON.parse(json);
                    if (!connection) return;
                    if (description) {
                        await connection.setRemoteDescription(quickStart(description));
                        if (description.type === "offer") {
                            for (const transceiver of connection.getTransceivers()) prefer(transceiver, RTCRtpReceiver.getCapabilities("video").codecs);
                            await connection.setLocalDescription();
                            signal({ description: connection.localDescription.toJSON() });
                        }
                    } else if (candidate) {
                        await connection.addIceCandidate(candidate);
                    }
                })
                .catch(() => end("lost"));
        },

        // Sharer: Tells The Helper Whether Their Input Counts Now
        setControl: (allowed) => say({ kind: "control", allowed }),

        // Helper: Typed On Their PC As Characters, Whatever Their Layout
        typeText: (text) => control && !paused && say({ kind: "text", text }),

        // Helper: A Key The App Caught Before Windows Could
        key: (code, down) => pressKey(code, down),

        // Helper: Asks For Control On The Sharer's Bar
        ask: () => say({ kind: "ask" }),

        // Helper: Actual Size Or Fitted, Their Choice Alone
        actualSize: (value) => {
            actual = value;
            fit();
        },

        // Goodbye With Its Reason, Then The Session Ends Here
        stop: (reason) => {
            stopping = true;
            say(reason ? { kind: "bye", reason } : { kind: "bye" });
            end("stopped");
        },

        // Helper: Their Picture's Size, And Frames Shown Since Last Asked
        picture: async () => {
            const video = document.getElementById("remote-screen");
            if (!connection || !video?.videoWidth) return null;
            const inbound = [...(await connection.getStats()).values()].find((each) => each.type === "inbound-rtp" && each.kind === "video");
            const now = { time: performance.now(), frames: inbound?.framesDecoded ?? 0 };
            const fps = counted && now.frames >= counted.frames ? Math.round(((now.frames - counted.frames) * 1000) / (now.time - counted.time)) : 0;
            counted = now;
            return { width: video.videoWidth, height: video.videoHeight, fps };
        },

        // Codec, Encoder, Frames, Bitrate And Round Trip, For Tests
        stats: async () => {
            if (!connection) return null;
            const all = [...(await connection.getStats()).values()];
            const video = all.find((each) => (each.type === "outbound-rtp" || each.type === "inbound-rtp") && each.kind === "video");
            const codec = all.find((each) => each.id === video?.codecId);
            const pair = all.find((each) => each.type === "candidate-pair" && each.nominated && each.state === "succeeded");
            const local = all.find((each) => each.id === pair?.localCandidateId);
            return {
                codec: codec?.mimeType,
                encoder: video?.encoderImplementation,
                decoder: video?.decoderImplementation,
                hardware: video?.powerEfficientEncoder ?? video?.powerEfficientDecoder,
                width: video?.frameWidth,
                height: video?.frameHeight,
                fps: video?.framesPerSecond,
                frames: video?.framesEncoded ?? video?.framesDecoded,
                bytes: video?.bytesSent ?? video?.bytesReceived,
                limitation: video?.qualityLimitationReason,
                roundTrip: pair?.currentRoundTripTime,
                route: local?.candidateType,
                address: local?.address,
            };
        },

        fullScreen: () =>
            document
                .getElementById("remote-screen")
                ?.parentElement?.requestFullscreen()
                .then(() => navigator.keyboard?.lock?.().catch(() => {}))
                .catch(() => {}),
    };
})();
