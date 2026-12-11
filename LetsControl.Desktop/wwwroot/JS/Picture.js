// The Picture: Our Capture, The GPU's Encoder, A Channel
window.letsControlPicture = (() => {
    // The App's Frames, Each Slot A Busy Byte Then NV12
    const slots = [];
    const release = (slot) => slot && window.chrome?.webview?.releaseBuffer?.(slot.buffer);
    window.chrome?.webview?.addEventListener("sharedbufferreceived", (event) => {
        const { index, width, height } = event.additionalData ?? {};
        const buffer = event.getBuffer();
        release(slots[index]);
        slots[index] = { buffer, bytes: new Uint8Array(buffer), width, height };
    });

    // GPU AV1, GPU H.264, Software AV1; Unpaced Follows The Monitor
    const encoders = [
        { codec: "av01.0.12M.08", hardwareAcceleration: "prefer-hardware", framerate: null, pace: null, waiting: 1, finest: 10, sharpest: 6, start: 24, coarsest: 56 },
        { codec: "avc1.640034", hardwareAcceleration: "prefer-hardware", framerate: 60, pace: null, waiting: 1, finest: 14, sharpest: 10, start: 26, coarsest: 48, avc: { format: "annexb" } },
        { codec: "av01.0.12M.08", hardwareAcceleration: "prefer-software", framerate: 60, pace: 60, waiting: 0, finest: 10, sharpest: 6, start: 24, coarsest: 56 },
    ];
    const settingsFor = (choice, width, height, rate) => ({
        codec: choice.codec,
        hardwareAcceleration: choice.hardwareAcceleration,
        width,
        height,
        framerate: choice.framerate ?? rate,
        latencyMode: "realtime",
        bitrateMode: "quantizer",
        // Screen Tools Halve Software AV1's Bitrate And CPU
        contentHint: "text",
        ...(choice.avc ? { avc: choice.avc } : {}),
    });
    const firstSupported = async (from, width, height, rate) => {
        for (let index = from; index < encoders.length; index++) {
            const answer = await VideoEncoder.isConfigSupported(settingsFor(encoders[index], width, height, rate)).catch(() => null);
            if (answer?.supported) return index;
        }
        return -1;
    };

    // Bitrate Follows The Link: 20 Mbps First, 2 To 100
    const startRate = 20_000_000;
    const leastRate = 2_000_000;
    const mostRate = 100_000_000;

    // A Fallen Back Encoder Retries The Better One After This
    const retryFirst = 10_000;

    // Sharer: Encoded Once, Sent Whole And In Order To Every Helper
    const send = async (width, height, lost) => {
        const first = await firstSupported(0, width, height, 100);
        if (first < 0) return null;
        const channels = new Set();
        const open = () => [...channels].filter((each) => each.readyState === "open");
        // The Slowest Helper's Line Is The One That Counts
        const backlog = () => Math.max(0, ...open().map((each) => each.bufferedAmount));
        const state = {
            index: first,
            best: first,
            encoder: null,
            width: 0,
            height: 0,
            rate: 100,
            quantizer: encoders[first].start,
            keyNext: true,
            target: startRate,
            carried: startRate,
            queueMs: 0,
            ratio: 1,
            encodeMs: 0,
            started: new Map(),
            sharpening: new Set(),
            interval: 1000 / 100,
            lastFrame: 0,
            due: 0,
            linkSkipped: 0,
            windowStart: performance.now(),
            windowLeft: 0,
            windowWait: 0,
            windowCount: 0,
            windowSkips: 0,
            congested: false,
            channelBacklog: 0,
            frames: 0,
            bytes: 0,
            skipped: 0,
            counted: 0,
            switching: false,
            closed: false,
            held: false,
            last: null,
            sharp: true,
            fellBack: 0,
            retryAfter: retryFirst,
            failures: 0,
        };
        const choice = () => encoders[state.index];
        const pace = () => choice().pace ?? state.rate;

        // A Header, Then The Frame In 64 KB Pieces
        const output = (chunk) => {
            const sending = open();
            if (state.closed || !sending.length) return;
            const bytes = new Uint8Array(chunk.byteLength);
            chunk.copyTo(bytes);
            const header = JSON.stringify({ codec: choice().codec, key: chunk.type === "key", t: chunk.timestamp, size: bytes.length });
            for (const channel of sending) {
                channel.send(header);
                for (let at = 0; at < bytes.length; at += 65536) channel.send(bytes.subarray(at, Math.min(bytes.length, at + 65536)));
            }
            state.bytes += bytes.length;
            state.frames++;
            state.failures = 0;
            const took = performance.now() - (state.started.get(chunk.timestamp) ?? performance.now());
            state.started.delete(chunk.timestamp);
            // A Sharpening Frame Is Big On Purpose, It Steers Nothing
            if (state.sharpening.delete(chunk.timestamp) || chunk.type === "key") return;
            state.encodeMs = state.encodeMs * 0.8 + took * 0.2;

            // Each Frame's Size Against Its Share Steers Quality
            const budget = state.target / 8 / Math.min(pace(), 1000 / state.interval);
            state.ratio = state.ratio * 0.7 + (bytes.length / budget) * 0.3;
            const { finest, coarsest } = choice();
            // A Lagging CPU Encoder Gets Coarser, GPU Time Is Fixed
            const software = choice().hardwareAcceleration === "prefer-software";
            const behind = software && state.encodeMs > state.interval * 1.5;
            if (state.ratio > 1.15 || behind) state.quantizer = Math.min(coarsest, state.quantizer + (behind ? 1 : Math.min(3, Math.ceil(Math.log2(state.ratio) * 2))));
            else if (state.ratio < 0.7 && (!software || state.encodeMs < state.interval)) state.quantizer = Math.max(finest, state.quantizer - 1);
        };

        // A Failed Encoder Gives Way, The Last Ends It
        const failed = async () => {
            if (state.closed || state.switching) return;
            [state.encoder, state.switching] = [null, true];
            const next = await firstSupported(state.index + 1, state.width, state.height, state.rate);
            // Closed Meanwhile, The Session Already Ended
            if (state.closed) return;
            if (next >= 0) [state.index, state.quantizer, state.fellBack] = [next, encoders[next].start, performance.now()];
            else if (++state.failures >= 2) {
                state.closed = true;
                return void lost();
            }
            [state.keyNext, state.switching] = [true, false];
        };

        // Back On The Better Encoder, Then Twice As Long
        const retry = () => {
            if (state.index === state.best || state.switching || performance.now() - state.fellBack < state.retryAfter) return;
            if (state.encoder && state.encoder.state !== "closed") state.encoder.close();
            [state.encoder, state.index, state.quantizer, state.keyNext] = [null, state.best, encoders[state.best].start, true];
            state.retryAfter *= 2;
        };

        const encoderFor = (width, height) => {
            if (state.encoder && state.encoder.state !== "closed" && state.width === width && state.height === height) return state.encoder;
            if (state.encoder && state.encoder.state !== "closed") state.encoder.close();
            state.encoder = new VideoEncoder({ output, error: failed });
            state.encoder.configure(settingsFor(choice(), width, height, state.rate));
            [state.width, state.height, state.keyNext] = [width, height, true];
            return state.encoder;
        };

        // Time Waiting In Line, Against Fixed Limits, Steers Bitrate
        const steer = (now, wait) => {
            state.windowWait += wait;
            state.windowCount++;
            if (now - state.windowStart < 250) return;
            const left = state.bytes - state.channelBacklog;
            const carried = ((left - state.windowLeft) * 8 * 1000) / (now - state.windowStart);
            const waited = state.windowWait / state.windowCount;
            state.congested = state.windowSkips > 0 || waited > 20;
            // A Frozen Link Carries Nothing, Its Rate Waits
            if (carried > leastRate / 2) state.carried = state.carried * 0.7 + carried * 0.3;
            if (state.congested && carried > leastRate / 2) state.target = Math.max(leastRate, Math.min(state.target, state.carried * 0.9));
            // A Clear Line Climbs, Never Far Above What Passed
            else if (waited < 8) state.target = Math.min(mostRate, state.target * 1.15, Math.max(startRate, state.carried * 1.5));
            [state.windowStart, state.windowLeft, state.windowWait, state.windowCount, state.windowSkips, state.queueMs] = [now, left, 0, 0, 0, Math.round(waited)];
        };

        // A Frame Into The Encoder At A Quantizer
        const submit = (frame, quantizer, sharpening) => {
            const encoder = encoderFor(frame.codedWidth, frame.codedHeight);
            state.started.set(frame.timestamp, performance.now());
            if (sharpening) state.sharpening.add(frame.timestamp);
            encoder.encode(frame, { keyFrame: state.keyNext, ...(choice().avc ? { avc: { quantizer } } : { av1: { quantizer } }) });
            state.keyNext = false;
        };

        // Still A Moment, The Last Frame Again At Its Sharpest
        const sharpen = () => {
            const { finest, sharpest } = choice();
            if (state.closed || state.held || state.sharp || state.switching || !state.last || state.congested || !open().length) return;
            // Busy, The App's Next Still Message Tries Again
            if (backlog() > 0 || (state.encoder && state.encoder.encodeQueueSize > 0)) return;
            state.sharp = true;
            // A Slow Link Gets A Smaller Step, No Long Wait
            const quantizer = state.target >= startRate ? sharpest : Math.max(finest, Math.round(state.quantizer) - 12);
            if (quantizer >= Math.round(state.quantizer)) return;
            const again = new VideoFrame(state.last, { timestamp: Math.round(performance.now() * 1000) });
            try {
                submit(again, quantizer, true);
            } finally {
                again.close();
            }
        };

        const encode = (slot) => {
            const now = performance.now();
            state.channelBacklog = backlog();
            const wait = (state.channelBacklog * 8 * 1000) / Math.max(leastRate, state.carried);
            steer(now, wait);
            retry();

            // Over 50 Milliseconds Waiting Skips This Frame
            if (state.switching) return void state.skipped++;
            const encoder = encoderFor(slot.width, slot.height);
            const queued = wait > 50;
            if (queued || encoder.encodeQueueSize > choice().waiting) {
                state.skipped++;
                if (queued) [state.windowSkips, state.linkSkipped] = [state.windowSkips + 1, state.linkSkipped + 1];
                return;
            }

            // An Even Pace, The Monitor's Own Or The Software Encoder's
            const interval = 1000 / pace();
            if (now < state.due - interval / 4) return;
            state.due = (now - state.due > interval ? now : state.due) + interval;
            if (state.lastFrame) state.interval = state.interval * 0.9 + Math.min(100, now - state.lastFrame) * 0.1;
            state.lastFrame = now;

            const frame = new VideoFrame(slot.bytes.subarray(64, 64 + (slot.width * slot.height * 3) / 2), {
                format: "NV12",
                codedWidth: slot.width,
                codedHeight: slot.height,
                timestamp: Math.round(now * 1000),
                colorSpace: { matrix: "bt709", primaries: "bt709", transfer: "bt709", fullRange: false },
            });
            try {
                submit(frame, Math.round(state.quantizer), false);
            } catch (error) {
                frame.close();
                throw error;
            }

            // The Newest Frame Stays For Sharpening, Its Copy Is Ours
            state.last?.close();
            [state.last, state.sharp] = [frame, false];
        };

        return {
            // A Helper's Own Channel, A Whole Frame Once It Opens
            add: (connection) => {
                const channel = connection.createDataChannel("picture");
                channel.addEventListener("open", () => (state.keyNext = true));
                channels.add(channel);
                return channel;
            },

            remove: (channel) => {
                channels.delete(channel);
                channel.close();
            },

            // A Converted Frame Waits In Its Slot, Then Frees It
            frame: (index, rate, paused) => {
                const slot = slots[index];
                if (!slot) return;
                try {
                    if (rate > 0) state.rate = rate;
                    if (!paused && !state.closed && open().length && slot.bytes.length >= 64 + (slot.width * slot.height * 3) / 2) encode(slot);
                } finally {
                    slot.bytes[0] = 0;
                }
            },

            // Paused, Not Even A Sharpening Frame Leaves
            hold: (paused) => (state.held = paused),

            // The App Saw No Change For A Moment
            still: () => sharpen(),

            // The Helper Lost Its Place, A Whole Frame Next
            refresh: () => (state.keyNext = true),

            // Slow: Frames Skipped Or The Link Under 5 Mbps
            pressed: () => {
                const skipped = state.linkSkipped - state.counted;
                state.counted = state.linkSkipped;
                return skipped > 10 || state.target < 5_000_000;
            },

            stats: () => ({
                codec: choice().codec,
                encoder: `webcodecs ${choice().hardwareAcceleration}`,
                hardware: choice().hardwareAcceleration === "prefer-hardware",
                width: state.width,
                height: state.height,
                rate: pace(),
                frames: state.frames,
                bytes: state.bytes,
                quantizer: Math.round(state.quantizer),
                target: Math.round(state.target),
                carried: Math.round(state.carried),
                queueMs: state.queueMs,
                skipped: state.skipped,
                limitation: state.congested ? "bandwidth" : "none",
            }),

            close: () => {
                state.closed = true;
                for (const channel of channels) channel.close();
                channels.clear();
                state.last?.close();
                state.last = null;
                if (state.encoder && state.encoder.state !== "closed") state.encoder.close();

                // The Session Over, Its Slots Go Back To The App
                for (const slot of slots) release(slot);
                slots.length = 0;
            },
        };
    };

    // Helper: Frames Decoded Into A Track The Video Shows
    const mostFrame = 32 * 1024 * 1024;
    const receive = (opened, present, refresh) => {
        opened.binaryType = "arraybuffer";
        const generator = new MediaStreamTrackGenerator({ kind: "video" });
        const writer = generator.writable.getWriter();
        const state = { decoder: null, codec: null, frames: 0, bytes: 0, waiting: true, askedAt: 0, closed: false };

        // Asked Again Each Second, A Refused Ask Never Strands It
        const ask = () => {
            state.askedAt = performance.now();
            refresh();
        };
        let [header, whole, length] = [null, null, 0];

        // A Lost Decoder Asks For A Whole Frame, Then Waits
        const restart = () => {
            if (state.decoder && state.decoder.state !== "closed") state.decoder.close();
            [state.decoder, state.waiting] = [null, true];
            ask();
        };
        const decoderFor = (codec) => {
            if (state.decoder && state.decoder.state !== "closed" && state.codec === codec) return state.decoder;
            if (state.decoder && state.decoder.state !== "closed") state.decoder.close();
            state.decoder = new VideoDecoder({
                output: (frame) => {
                    state.frames++;
                    // The Screen Shows The Newest, Never A Backlog
                    if (state.closed || writer.desiredSize <= 0) return void frame.close();
                    writer.write(frame).catch(() => frame.close());
                },
                error: restart,
            });
            // Without It The Decoder Holds 50 Milliseconds Of Frames
            state.decoder.configure({ codec, optimizeForLatency: true });
            state.codec = codec;
            return state.decoder;
        };

        present(new MediaStream([generator]));
        opened.onmessage = ({ data }) => {
            if (state.closed) return;
            if (typeof data === "string") {
                try {
                    header = JSON.parse(data);
                    // A Frame Over 32 MB Is No Frame
                    if (!Number.isSafeInteger(header?.size) || header.size <= 0 || header.size > mostFrame) throw new RangeError();
                    [whole, length] = [new Uint8Array(header.size), 0];
                } catch {
                    [header, whole] = [null, null];
                }
                return;
            }

            state.bytes += data.byteLength;
            if (!header || length + data.byteLength > whole.length) return void ([header, whole] = [null, null]);
            whole.set(new Uint8Array(data), length);
            length += data.byteLength;
            if (length < header.size) return;

            const { key, codec, t } = header;
            const chunk = whole;
            [header, whole, length] = [null, null, 0];
            if (state.waiting && !key) {
                if (performance.now() - state.askedAt > 1000) ask();
                return;
            }
            try {
                const decoder = decoderFor(codec);
                // A Slow Decoder Skips To A Whole Frame
                if (!key && decoder.decodeQueueSize > 3) {
                    state.waiting = true;
                    return void ask();
                }

                decoder.decode(new EncodedVideoChunk({ type: key ? "key" : "delta", timestamp: t, data: chunk }));
                state.waiting = false;
            } catch {
                restart();
            }
        };

        return {
            frames: () => state.frames,
            stats: () => ({ codec: state.codec, frames: state.frames, bytes: state.bytes, queue: state.decoder?.decodeQueueSize ?? 0, waiting: state.waiting }),
            close: () => {
                state.closed = true;
                if (state.decoder && state.decoder.state !== "closed") state.decoder.close();
                generator.stop();
            },
        };
    };

    return { send, receive };
})();
