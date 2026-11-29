// One Peer Connection, Sharing This Screen Or Showing Another
(() => {
    const picture = window.letsControlPicture;
    let app = null;
    let connection = null;
    let channel = null;
    let pointer = null;
    let sending = null;
    let receiving = null;
    let ended = true;
    let control = false;
    let paused = false;
    let notice = null;
    let lost = false;
    let slow = false;
    let actual = false;
    let presented = false;
    let signals = Promise.resolve();
    let detachInput = () => {};
    let pressKey = () => {};
    let sent = 0;
    let newest = 0;
    let counted = null;
    let watch = null;
    let below = 0;
    let above = 0;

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
    const notices = ["locked", "prompt", "asking", "mouse"];
    const status = () => say({ kind: "status", paused, notice, slow, sound });

    // Their Speakers' Sound, Off Until The Sharer Turns It On
    let sound = false;
    let soundWriter = null;
    let soundTime = 0;
    let speaker = null;
    let muted = false;
    let held = false;

    // The Helper's Chip: A Dropped Link, A Pause, Or Why
    const show = () => {
        const box = document.getElementById("remote-screen")?.parentElement;
        if (!box) return;
        box.toggleAttribute("data-paused", paused);
        const state = lost ? "lost" : paused ? "paused" : notice;
        if (state) box.dataset.notice = state;
        else delete box.dataset.notice;
        drawCursor();

        // Paused Or Reconnecting, Their Own Keys Stay Theirs
        if (receiving && held !== (paused || lost)) tell("OnHeld", (held = paused || lost));
    };

    // One Of Their Pixels Per Screen Pixel, Or Fitted
    const fit = () => {
        const video = document.getElementById("remote-screen");
        if (!video) return;
        video.parentElement.toggleAttribute("data-actual", actual);
        video.style.width = actual && video.videoWidth ? `${video.videoWidth / devicePixelRatio}px` : "";
        drawCursor();
    };
    addEventListener("resize", fit);

    const end = (reason) => {
        if (ended) return;
        ended = true;
        clearInterval(watch);
        detachInput();
        sending?.close();
        soundWriter?.close().catch(() => {});
        speaker?.pause();
        [soundWriter, speaker, sound] = [null, null, false];
        receiving?.close();
        channel?.close();
        pointer?.close();
        connection?.close();
        const video = document.getElementById("remote-screen");
        if (video) video.srcObject = null;
        [connection, channel, pointer, sending, receiving, watch] = [null, null, null, null, null, null];
        [paused, notice, lost, slow] = [false, null, false, false];
        tell("OnEnded", reason);
    };

    // Opus In Stereo At 128 Kbps, For A Video's Sound
    const stereo = (sdp) => {
        const opus = /a=rtpmap:(\d+) opus\/48000\/2/.exec(sdp)?.[1];
        return opus ? sdp.replace(new RegExp(`a=fmtp:${opus} ([^\r\n]*)`), `a=fmtp:${opus} $1;stereo=1;sprop-stereo=1;maxaveragebitrate=128000`) : sdp;
    };
    const describe = async () => {
        const description = connection.signalingState === "have-remote-offer" ? await connection.createAnswer() : await connection.createOffer();
        await connection.setLocalDescription({ type: description.type, sdp: stereo(description.sdp) });
    };

    const open = (dotnet, ice) => {
        [app, ended, control, paused, notice, lost, slow, held, presented, signals, sent, newest, counted, below, above] = [dotnet, false, false, false, null, false, false, false, false, Promise.resolve(), 0, 0, null, 0, 0];
        [cursor, cursorNewest, soundTime, muted] = [{ shown: false }, 0, 0, false];
        delivered.clear();
        connection = new RTCPeerConnection({ iceServers: JSON.parse(ice), bundlePolicy: "max-bundle" });
        connection.onicecandidate = ({ candidate }) => candidate && signal({ candidate: candidate.toJSON() });
        connection.onconnectionstatechange = () => {
            const state = connection?.connectionState;
            if (state === "connected") tell("OnConnected");
            // Quiet Links Let Go Of Keys, Failed Ones Resume
            if (state === "disconnected" && sending) tell("OnDropped");
            if (state === "failed") tell("OnFailed");
            if (state === "closed") end("lost");
            lost = state === "disconnected" || state === "failed";
            show();
        };
    };

    // Three Slow Seconds Show, Three Fine Ones Clear It
    const watchLink = () => {
        // A Lost Link Is Not A Slow One
        if (paused || lost || !sending) return;
        const pressed = sending.pressed();
        below = pressed ? below + 1 : 0;
        above = pressed ? 0 : above + 1;
        if (slow ? above < 3 : below < 3) return;
        slow = !slow;
        status();
    };

    // Their Input To The App As A Plain Message
    const forward = (data) => window.chrome?.webview?.postMessage(`input:${data}`);
    let windowStart = 0;
    let windowCount = 0;
    let movesStart = 0;
    let movesCount = 0;
    let refreshedAt = 0;

    // No Late Move Undoes A Newer One, No Flood Lands
    const receive = ({ data }) => {
        const message = parse(data);
        if (!message) return;
        if (message.kind === "bye") return void end("bye");
        const now = performance.now();
        if (message.kind === "refresh") {
            if (now - refreshedAt < 1000) return;
            refreshedAt = now;
            return void sending?.refresh();
        }
        if (Number.isFinite(message.n)) {
            if ((message.kind === "move" || message.kind === "point") && message.n < newest) return;
            newest = Math.max(newest, message.n);
        }

        // Moves At Most 500 A Second, Hidden Pages Delay Timers
        if (message.kind === "move" || message.kind === "point") {
            if (now - movesStart > 1000) [movesStart, movesCount] = [now, 0];
            if (++movesCount <= 500) forward(data);
            return;
        }

        // Everything Else At Most 200 A Second
        if (now - windowStart > 1000) [windowStart, windowCount] = [now, 0];
        if (++windowCount <= 200) forward(data);
    };

    // Their Cursor, Sent Apart From The Picture, Drawn Here
    const shapes = new Map();
    const delivered = new Set();
    let cursor = { shown: false };
    let cursorSent = 0;
    let cursorNewest = 0;
    let ownMovedAt = 0;
    const drawCursor = () => {
        const video = document.getElementById("remote-screen");
        const image = document.querySelector(".remote-cursor");
        if (!video || !image) return;
        const box = video.parentElement;
        const shape = shapes.get(cursor.shape);
        // In Control Their Own Moving Pointer Is The Cursor
        const own = control && performance.now() - ownMovedAt < 300;
        box.style.cursor = control && shape ? `url(${shape.url}) ${shape.x} ${shape.y}, default` : "";
        if (!cursor.shown || !shape || !video.videoWidth || own || paused || lost) return void (image.hidden = true);
        const bounds = video.getBoundingClientRect();
        const ratio = video.videoWidth / video.videoHeight;
        const [width, height] = bounds.width / bounds.height > ratio ? [bounds.height * ratio, bounds.height] : [bounds.width, bounds.width / ratio];
        const outer = box.getBoundingClientRect();
        const scale = width / video.videoWidth;
        const left = bounds.left + (bounds.width - width) / 2 - outer.left + box.scrollLeft;
        const top = bounds.top + (bounds.height - height) / 2 - outer.top + box.scrollTop;
        if (image.getAttribute("src") !== shape.url) image.src = shape.url;
        image.style.width = `${shape.width * scale}px`;
        image.style.left = `${left + cursor.x * width - shape.x * scale}px`;
        image.style.top = `${top + cursor.y * height - shape.y * scale}px`;
        image.hidden = false;
    };
    const hearCursor = (message) => {
        if (message?.kind === "shape" && typeof message.url === "string" && message.url.startsWith("data:image/png;base64,")) {
            shapes.set(message.id, message);
            return void drawCursor();
        }
        if (message?.kind !== "cursor" || !(message.n > cursorNewest)) return;
        cursorNewest = message.n;
        cursor = { x: Number(message.x) || 0, y: Number(message.y) || 0, shape: message.shape, shown: message.shown === true };
        drawCursor();
    };

    // The Page Draws Its Video A Moment Later, So Wait
    const present = (shown) => {
        const video = document.getElementById("remote-screen");
        if (ended) return;
        if (!video) return void requestAnimationFrame(() => present(shown));
        if (presented) return void (video.srcObject = shown);
        presented = true;
        video.addEventListener("loadeddata", () => video.toggleAttribute("data-ready", true), { once: true });
        video.addEventListener("resize", fit);
        video.srcObject = shown;
        attachInput(video);
        show();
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
                ownMovedAt = performance.now();
                drawCursor();
                setTimeout(drawCursor, 320);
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

    // Sharer: The App's Frames Arrive As Plain Messages
    window.chrome?.webview?.addEventListener("message", ({ data }) => {
        if (typeof data !== "string") return;
        if (data.startsWith("sound:")) {
            if (!sending || paused || !sound || !soundWriter) return;
            const [, rate, encoded] = data.split(":");
            const samples = new Float32Array(Uint8Array.fromBase64(encoded).buffer);
            const frames = samples.length / 2;
            const heard = new AudioData({ format: "f32", sampleRate: Number(rate), numberOfChannels: 2, numberOfFrames: frames, timestamp: soundTime, data: samples });
            soundTime += (frames * 1_000_000) / Number(rate);
            soundWriter.write(heard).catch(() => heard.close());
            return;
        }
        if (data === "still") return void (paused || sending?.still());
        if (data.startsWith("frame:")) {
            const [, index, rate] = data.split(":").map(Number);
            return void sending?.frame(index, rate, paused);
        }

        // Sharer: Each Shape Once, Before The First Move Wearing It
        if (data.startsWith("shape:")) {
            const shape = parse(data.slice(6));
            if (shape) shapes.set(shape.id, { kind: "shape", ...shape });
            return;
        }
        if (!data.startsWith("cursor:") || !sending || paused) return;
        const moved = parse(data.slice(7));
        if (!moved) return;
        if (moved.shown && shapes.has(moved.shape) && !delivered.has(moved.shape) && channel?.readyState === "open") {
            say(shapes.get(moved.shape));
            delivered.add(moved.shape);
        }
        move({ kind: "cursor", ...moved, n: ++cursorSent });
    });

    window.letsControl = {
        // Sharer: The App Captures, The Page Offers It Once Allowed
        share: async (dotnet, ice, width, height) => {
            open(dotnet, ice);
            sending = await picture.send(connection, width, height, () => tell("OnPictureLost"));
            if (!sending) {
                end("stopped");
                return false;
            }

            sending.channel.onclose = () => end("closed");
            // A Sound Track Rides Along, Silent Until Turned On
            const generator = new MediaStreamTrackGenerator({ kind: "audio" });
            soundWriter = generator.writable.getWriter();
            connection.addTransceiver(generator, { direction: "sendonly" });
            channel = connection.createDataChannel("input");
            pointer = connection.createDataChannel("pointer", { ordered: false, maxRetransmits: 0 });
            channel.onmessage = receive;
            pointer.onmessage = receive;
            channel.onclose = () => end("closed");
            await describe();
            signal({ description: connection.localDescription.toJSON() });
            watch = setInterval(watchLink, 1000);
            return true;
        },

        // Sharer: Paused Encodes Nothing, The Last Frame Stays
        setPaused: (value) => {
            paused = value;
            sending?.hold(value);
            status();
        },

        // Sharer: Sound On Or Off, Said To The Helper
        setSound: (value) => {
            sound = value;
            status();
        },

        // Helper: Their Sound Muted Or Heard
        muteSound: (value) => {
            muted = value;
            if (speaker) speaker.muted = value;
        },

        // Sharer: Why The Picture Froze, Prompt, Lock Screen Or Check
        setNotice: (value) => {
            notice = value;
            status();
        },

        // Sharer: A Fresh Path After The Network Changed
        restart: async () => {
            try {
                connection?.restartIce();
                if (connection) await describe();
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
            // Their Sound Plays Here, Muted At A Press
            connection.ontrack = ({ track }) => {
                if (track.kind !== "audio") return;
                speaker = new Audio();
                speaker.srcObject = new MediaStream([track]);
                speaker.muted = muted;
                speaker.play().catch(() => {});
            };
            connection.ondatachannel = ({ channel: opened }) => {
                if (opened.label === "pointer") {
                    pointer = opened;
                    pointer.onmessage = ({ data }) => hearCursor(parse(data));
                    return;
                }
                if (opened.label === "picture") {
                    receiving = picture.receive(opened, present, () => say({ kind: "refresh" }));
                    opened.onclose = () => end("closed");
                    return;
                }

                channel = opened;
                channel.onmessage = ({ data }) => {
                    const message = parse(data);
                    if (message?.kind === "bye") end(message.reason === "unanswered" ? "unanswered" : "bye");
                    if (message?.kind === "control") tell("OnControl", (control = message.allowed === true));
                    hearCursor(message);
                    if (message?.kind === "status") {
                        paused = message.paused === true;
                        notice = notices.includes(message.notice) ? message.notice : null;
                        slow = message.slow === true;
                        if (sound !== (message.sound === true)) tell("OnSound", (sound = message.sound === true));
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
                        await connection.setRemoteDescription(description);
                        if (description.type === "offer") {
                            await describe();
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
        ask: () => {
            say({ kind: "ask" });
            document.querySelector(".remote")?.focus();
        },

        // Helper: Actual Size Or Fitted, Their Choice Alone
        actualSize: (value) => {
            actual = value;
            fit();
            document.querySelector(".remote")?.focus();
        },

        // Goodbye With Its Reason, Then The Session Ends Here
        stop: (reason) => {
            say(reason ? { kind: "bye", reason } : { kind: "bye" });
            end("stopped");
        },

        // Helper: Their Picture's Size, And Frames Shown Since Last Asked
        picture: () => {
            const video = document.getElementById("remote-screen");
            if (!connection || !video?.videoWidth) return null;
            // Frames Over The Last Second, Read Four Times A Second
            const now = { time: performance.now(), frames: receiving?.frames() ?? 0 };
            counted = [...(counted ?? []).filter((each) => now.time - each.time <= 1000 && each.frames <= now.frames), now];
            const first = counted[0];
            if (now.time - first.time < 500) return null;
            const fps = Math.round(((now.frames - first.frames) * 1000) / (now.time - first.time));
            return { width: video.videoWidth, height: video.videoHeight, fps, slow };
        },

        // Codec, Encoder, Frames, Bitrate And Round Trip, For Tests
        stats: async () => {
            if (!connection) return null;
            const all = [...(await connection.getStats()).values()];
            const pair = all.find((each) => each.type === "candidate-pair" && each.nominated && each.state === "succeeded");
            const local = all.find((each) => each.id === pair?.localCandidateId);
            const shown = document.getElementById("remote-screen");
            const helper = receiving ? { width: shown?.videoWidth, height: shown?.videoHeight } : {};
            const audio = all.find((each) => (each.type === "inbound-rtp" || each.type === "outbound-rtp") && each.kind === "audio");
            helper.soundBytes = audio?.bytesReceived ?? audio?.bytesSent ?? 0;
            return { ...(sending?.stats() ?? receiving?.stats()), ...helper, roundTrip: pair?.currentRoundTripTime, route: local?.candidateType, address: local?.address };
        },

        // Helper: Full Screen, Esc Held Leaves, Said A Moment
        fullScreen: () => {
            const box = document.getElementById("remote-screen")?.parentElement;
            box?.requestFullscreen()
                .then(() => {
                    navigator.keyboard?.lock?.().catch(() => {});
                    box.focus();
                    box.dataset.hint = "Hold Esc to Leave Full Screen";
                    setTimeout(() => delete box.dataset.hint, 3000);
                })
                .catch(() => {});
        },

        // Helper: The Keyboard Back On Their Picture After A Button
        focus: () => document.querySelector(".remote")?.focus(),
    };
})();
