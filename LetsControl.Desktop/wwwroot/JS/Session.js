// One Peer Connection At A Time, Sharing This Screen Or Showing Another
(() => {
    let app = null;
    let connection = null;
    let channel = null;
    let stream = null;
    let ended = true;
    let control = false;
    let signals = Promise.resolve();
    let detachInput = () => {};

    // Screen Content Reads Sharpest In These, Best First; The Helper's Answer Decides
    const codecOrder = ["video/AV1", "video/VP9", "video/H264", "video/VP8"];
    const prefer = (transceiver, codecs) =>
        transceiver.setCodecPreferences(codecOrder.flatMap((type) => codecs.filter((codec) => codec.mimeType === type)).concat(codecs.filter((codec) => !codecOrder.includes(codec.mimeType))));

    const tell = (method, ...values) => app?.invokeMethodAsync(method, ...values).catch(() => {});
    const signal = (message) => tell("OnSignal", JSON.stringify(message));
    const say = (message) => channel?.readyState === "open" && channel.send(JSON.stringify(message));

    const end = (reason) => {
        if (ended) return;
        ended = true;
        detachInput();
        stream?.getTracks().forEach((track) => track.stop());
        channel?.close();
        connection?.close();
        const video = document.getElementById("remote-screen");
        if (video) video.srcObject = null;
        [connection, channel, stream] = [null, null, null];
        tell("OnEnded", reason);
    };

    const open = (dotnet, ice) => {
        [app, ended, control, signals] = [dotnet, false, false, Promise.resolve()];
        connection = new RTCPeerConnection({ iceServers: JSON.parse(ice), bundlePolicy: "max-bundle" });
        connection.onicecandidate = ({ candidate }) => candidate && signal({ candidate: candidate.toJSON() });
        connection.onconnectionstatechange = () => {
            const state = connection?.connectionState;
            if (state === "connected") tell("OnConnected");
            if (state === "failed" || state === "closed") end("lost");
            // Brief Drops Heal By Themselves, The Helper Sees The Wait
            document.getElementById("remote-screen")?.parentElement?.toggleAttribute("data-lost", state === "disconnected");
        };
    };

    // The Helper's Pointer And Keys, Sent Only While Control Is Allowed
    const attachInput = (video) => {
        const box = video.parentElement;
        const held = new Set();
        let last = { x: 0.5, y: 0.5 };
        let moved = null;
        let frame = 0;
        const send = (message) => control && say(message);
        const place = (event) => {
            // The Picture Keeps Its Shape Inside The Box, Bars Beside It Count As Edges
            const bounds = video.getBoundingClientRect();
            const ratio = video.videoWidth / video.videoHeight || bounds.width / bounds.height;
            const [width, height] = bounds.width / bounds.height > ratio ? [bounds.height * ratio, bounds.height] : [bounds.width, bounds.width / ratio];
            const clamp = (value) => Math.min(1, Math.max(0, value));
            return (last = {
                x: clamp((event.clientX - bounds.left - (bounds.width - width) / 2) / width),
                y: clamp((event.clientY - bounds.top - (bounds.height - height) / 2) / height),
            });
        };
        const flush = () => {
            frame = 0;
            if (moved) send({ t: "m", ...moved });
            moved = null;
        };
        const listeners = {
            pointermove: (event) => {
                moved = place(event);
                frame ||= requestAnimationFrame(flush);
            },
            pointerdown: (event) => {
                box.focus();
                box.setPointerCapture(event.pointerId);
                held.add(`b${event.button}`);
                send({ t: "d", b: event.button, ...place(event) });
                event.preventDefault();
            },
            pointerup: (event) => {
                held.delete(`b${event.button}`);
                send({ t: "u", b: event.button, ...place(event) });
            },
            wheel: (event) => {
                // Whole Notches Are 120, Pixels Scroll As Windows Counts Them
                const scale = event.deltaMode === 1 ? 40 : 1.2;
                send({ t: "w", dx: event.deltaX * scale, dy: -event.deltaY * scale });
                event.preventDefault();
            },
            keydown: (event) => {
                held.add(event.code);
                send({ t: "k", c: event.code, d: true });
                event.preventDefault();
            },
            keyup: (event) => {
                held.delete(event.code);
                send({ t: "k", c: event.code, d: false });
                event.preventDefault();
            },
            contextmenu: (event) => event.preventDefault(),
            // Leaving The Window Lets Go Of Everything Still Held, A Button Where The Pointer Was
            blur: () => {
                for (const key of held) send(/^b\d$/.test(key) ? { t: "u", b: Number(key[1]), ...last } : { t: "k", c: key, d: false });
                held.clear();
            },
        };
        for (const [type, listener] of Object.entries(listeners)) box.addEventListener(type, listener, { passive: false });
        box.focus();
        detachInput = () => {
            cancelAnimationFrame(frame);
            for (const [type, listener] of Object.entries(listeners)) box.removeEventListener(type, listener);
            detachInput = () => {};
        };
    };

    window.letsControl = {
        // Sharer: A Whole Screen, Offered To The Helper Once Allowed
        share: async (dotnet, ice) => {
            // A Window Picked Asks Again, Three Times At Most
            let track = null;
            for (let attempt = 0; !track; attempt++) {
                if (attempt === 3) return null;
                try {
                    stream = await navigator.mediaDevices.getDisplayMedia({
                        video: { displaySurface: "monitor", frameRate: { ideal: 30, max: 30 } },
                        audio: false,
                        selfBrowserSurface: "exclude",
                        surfaceSwitching: "exclude",
                        monitorTypeSurfaces: "include",
                    });
                } catch {
                    return null;
                }

                // A Window Moves Under The Helper's Pointer, So Only Whole Screens
                track = stream.getVideoTracks()[0];
                if (track.getSettings().displaySurface !== "monitor") {
                    stream.getTracks().forEach((each) => each.stop());
                    track = null;
                    tell("OnWindowPicked");
                }
            }

            track.contentHint = "detail";
            open(dotnet, ice);
            track.onended = () => end("stopped");
            const transceiver = connection.addTransceiver(track, { direction: "sendonly", streams: [stream] });
            prefer(transceiver, RTCRtpSender.getCapabilities("video").codecs);
            channel = connection.createDataChannel("input");
            channel.onmessage = ({ data }) => {
                if (JSON.parse(data).t === "bye") end("bye");
                else tell("OnInput", data);
            };
            channel.onclose = () => end("closed");
            await connection.setLocalDescription();
            signal({ description: connection.localDescription.toJSON() });

            // Text Stays Sharp, A Busy Link Lowers The Frame Rate Instead
            const parameters = transceiver.sender.getParameters();
            parameters.degradationPreference = "maintain-resolution";
            for (const encoding of parameters.encodings) Object.assign(encoding, { maxBitrate: 8_000_000, maxFramerate: 30 });
            await transceiver.sender.setParameters(parameters).catch(() => {});

            const settings = track.getSettings();
            return { id: track.label, width: settings.width, height: settings.height };
        },

        // Helper: The Offered Screen, Shown As Soon As It Arrives
        view: (dotnet, ice, allowed) => {
            open(dotnet, ice);
            control = allowed;
            connection.ontrack = ({ streams }) => {
                // The Page Draws Its Video A Moment After Starting, So This Waits For It
                const show = () => {
                    const video = document.getElementById("remote-screen");
                    if (ended) return;
                    if (!video) return void requestAnimationFrame(show);
                    video.addEventListener("loadeddata", () => video.toggleAttribute("data-ready", true), { once: true });
                    video.srcObject = streams[0];
                    attachInput(video);
                };
                show();
            };
            connection.ondatachannel = ({ channel: opened }) => {
                channel = opened;
                channel.onmessage = ({ data }) => {
                    const message = JSON.parse(data);
                    if (message.t === "bye") end("bye");
                    if (message.t === "control") tell("OnControl", (control = message.on === true));
                };
                channel.onclose = () => end("closed");
            };
        },

        // Signals Apply In Their Order, An Answer Never Before Its Offer
        signal: (json) => {
            signals = signals.then(async () => {
                const { description, candidate } = JSON.parse(json);
                if (!connection) return;
                if (description) {
                    await connection.setRemoteDescription(description);
                    if (description.type === "offer") {
                        for (const transceiver of connection.getTransceivers()) prefer(transceiver, RTCRtpReceiver.getCapabilities("video").codecs);
                        await connection.setLocalDescription();
                        signal({ description: connection.localDescription.toJSON() });
                    }
                } else if (candidate) {
                    await connection.addIceCandidate(candidate);
                }
            }).catch(() => end("lost"));
        },

        // Sharer: Tells The Helper Whether Their Input Counts Now
        setControl: (on) => say({ t: "control", on }),

        stop: () => {
            say({ t: "bye" });
            end("stopped");
        },

        // What The Link Does Now, For The Log And Tests: Codec, Encoder, Frames, Bitrate, Round Trip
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
            };
        },

        fullScreen: () => document.getElementById("remote-screen")?.parentElement?.requestFullscreen().then(() => navigator.keyboard?.lock?.().catch(() => {})).catch(() => {}),
    };
})();
