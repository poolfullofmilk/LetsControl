// The Relay's Rules, Checked Without A Screen Or A Window
import { spawn } from "node:child_process";
import { createHmac } from "node:crypto";
import { readFileSync } from "node:fs";
import http from "node:http";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const [configuration = "Debug"] = process.argv.slice(2);
const folder = path.join(root, "LetsControl.Relay", "bin", configuration, "net11.0");
const dll = path.join(folder, "LetsControl.Relay.dll");

// The Version The Relay's Own Settings Let In
const latest = JSON.parse(readFileSync(path.join(folder, "appsettings.json"), "utf8")).Update.Latest;
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const results = [];
const check = (name, ok, detail = "") => {
    const line = `${ok ? "PASS" : "FAIL"} ${name}${detail ? ` (${detail})` : ""}`;
    results.push(line);
    console.log(line);
};

// A Relay On A Spare Port, Run In Its Folder
const relays = [];
const start = async (port, extra = []) => {
    const log = [];
    const relay = spawn("dotnet", [dll, "--urls", `http://localhost:${port}`, ...extra], { cwd: folder, windowsHide: true });
    relays.push(relay);
    relay.stdout.on("data", (data) => log.push(...String(data).split(/\r?\n/)));
    for (let tries = 0; tries < 100; tries++) {
        if (await fetch(`http://localhost:${port}/`).then((reply) => reply.ok, () => false)) return log;
        await wait(100);
    }

    throw new Error("relay did not start");
};

// An App's Socket: Messages Queued Until Read, Its Close Awaited
const connect = (port, route, version = latest) =>
    new Promise((resolve, reject) => {
        const socket = new WebSocket(`ws://localhost:${port}/${route}`, { headers: { "LetsControl-Version": version } });
        socket.binaryType = "arraybuffer";
        const inbox = [];
        const readers = [];
        const closed = new Promise((done) => socket.addEventListener("close", (event) => done(event)));
        socket.onmessage = ({ data }) => (readers.length ? readers.shift()(data) : inbox.push(data));
        socket.onopen = () =>
            resolve({
                socket,
                closed,
                next: (ms = 3000) =>
                    inbox.length
                        ? Promise.resolve(inbox.shift())
                        : new Promise((done, fail) => {
                              readers.push(done);
                              setTimeout(() => fail(new Error("no message")), ms);
                          }),
            });
        socket.onerror = () => reject(new Error(`refused ${route}`));
    });

// The Upgrade's Answer Alone, A Null Header Left Out
const upgrade = { Connection: "Upgrade", Upgrade: "websocket", "Sec-WebSocket-Version": "13", "Sec-WebSocket-Key": "dGhlIHNhbXBsZSBub25jZQ==" };
const status = (port, route, headers = {}) =>
    new Promise((resolve) => {
        const sent = Object.entries({ ...upgrade, "LetsControl-Version": latest, ...headers }).filter(([, value]) => value !== null);
        const request = http.request({ port, path: `/${route}`, headers: Object.fromEntries(sent) });
        request.on("upgrade", (_, socket) => {
            socket.destroy();
            resolve(101);
        });
        request.on("response", (response) => {
            response.resume();
            resolve(response.statusCode);
        });
        request.on("error", () => resolve(0));
        request.end();
    });

// A Bare Socket That Reads Frames But Never Answers
const bare = (port, route) =>
    new Promise((resolve) => {
        const request = http.request({ port, path: `/${route}`, headers: { ...upgrade, "LetsControl-Version": latest } });
        request.on("upgrade", (_, socket, head) => {
            const side = { socket, received: head, ended: new Promise((done) => socket.on("close", () => done(Date.now()))) };
            socket.on("error", () => {});
            socket.on("data", (chunk) => (side.received = Buffer.concat([side.received, chunk])));
            resolve(side);
        });
        request.end();
    });
const frames = (received) => {
    const found = [];
    for (let offset = 0; offset + 2 <= received.length; offset += 2 + (received[offset + 1] & 0x7f)) {
        found.push({ opcode: received[offset] & 0x0f, text: received.subarray(offset + 2, offset + 2 + (received[offset + 1] & 0x7f)).toString() });
    }

    return found;
};
const closedSoon = (side, ms = 8000) => Promise.race([side.closed.then(() => true), wait(ms).then(() => false)]);
const nothingFor = (side, ms) => side.next(ms).then(() => false, () => true);
const pair = async (port) => {
    const host = await connect(port, "host");
    const hello = JSON.parse(await host.next());
    const viewer = await connect(port, `join/${hello.room}`);
    const joined = JSON.parse(await viewer.next());
    const told = JSON.parse(await host.next());
    return { host, viewer, hello, joined, told };
};
const bytes = (data) => [...new Uint8Array(data)].join(",");

try {
    const [log] = await Promise.all([start(5081), start(5082, ["--Update:Latest=1.0.1"]), start(5083, ["--Limits:Connections=3", "--Ice:Urls:0=stun:stun.example.com", "--Ice:Urls:1=turn:turn.example.com", "--Ice:TurnSecret=secret"])]);
    const home = await fetch("http://localhost:5081/").then((reply) => reply.text());
    check("home page", home === "LetsControl Relay", home);
    const older = await status(5081, "join/100", { "LetsControl-Version": "0.0.1" });
    const current = await status(5081, "join/100");
    check("newest version read from appsettings.json", older === 426 && current === 404, `${latest}, 0.0.1 ${older}, ${latest} ${current}`);

    // Paired, Then Sealed Bytes Pass Both Ways Untouched
    const first = await pair(5081);
    first.host.socket.send(new Uint8Array([1, 2, 3]));
    const there = bytes(await first.viewer.next());
    first.viewer.socket.send(new Uint8Array([4, 5]));
    const back = bytes(await first.host.next());
    check(
        "host and join pair",
        /^\d{3}$/.test(first.hello.room) && Array.isArray(first.hello.ice) && first.joined.peer === true && first.told.peer === true && there === "1,2,3" && back === "4,5",
        `room ${first.hello.room}, forwarded ${there} and ${back}`
    );
    await wait(300);
    check("room freed once paired", log.some((line) => line.includes("Paired A Room, 0 Waiting")), log.filter((line) => line.includes("Room")).join(" / "));
    const again = await status(5081, `join/${first.hello.room}`);
    check("one join per room", again === 404, `second join ${again}`);
    first.host.socket.send("text after pairing");
    check("text after pairing ends both", (await closedSoon(first.host)) && (await closedSoon(first.viewer)));

    // The App's Own Close Is Answered, The Other Told Ended
    const closing = await pair(5081);
    closing.viewer.socket.close(1000);
    const answered = await Promise.race([closing.viewer.closed, wait(3000).then(() => ({}))]);
    const told = await Promise.race([closing.host.closed, wait(3000).then(() => ({}))]);
    check("a close answered", answered.wasClean === true && answered.code === 1000 && told.reason === "Ended", `clean ${answered.wasClean}, code ${answered.code}, other ${told.reason}`);

    // Browsers Always Send An Origin, So Pages Cannot Use It
    const fromPage = await status(5081, "host", { Origin: "https://example.com" });
    check("browsers refused", fromPage === 403, `with an origin ${fromPage}`);

    // Ten Connections An Address, The Eleventh Turned Away
    const hosts = [];
    for (let index = 0; index < 10; index++) hosts.push(await connect(5081, "host"));
    const eleventh = await status(5081, "host");
    for (const each of hosts) each.socket.close();
    await Promise.all(hosts.map((each) => each.closed));
    await wait(300);
    const afterwards = await status(5081, "host");
    check("connections per address", eleventh === 429 && afterwards === 101, `eleventh ${eleventh}, after closing ${afterwards}`);

    // Signaling Is Small, A Pipe For Data Is Cut Off
    const piped = await pair(5081);
    let received = 0;
    piped.viewer.socket.onmessage = ({ data }) => (received += data.byteLength);
    for (let index = 0; index < 5; index++) piped.host.socket.send(new Uint8Array(60 * 1024));
    const cut = (await closedSoon(piped.host)) && (await closedSoon(piped.viewer));
    check("forwarding capped", cut && received <= 256 * 1024, `${Math.round(received / 1024)} KB passed before both closed`);
    const large = await pair(5081);
    large.host.socket.send(new Uint8Array(64 * 1024));
    const whole = (await large.viewer.next()).byteLength;
    large.host.socket.send(new Uint8Array(64 * 1024 + 1));
    check("64 KB passes, a byte more cut off", whole === 64 * 1024 && (await closedSoon(large.host)) && (await closedSoon(large.viewer)), `${whole} bytes passed`);

    // Back After A Network Change, By An Id Both Know
    const id = "ab".repeat(32);
    const left = await connect(5081, `resume/${id}`);
    const right = await connect(5081, `resume/${id}`);
    const metLeft = JSON.parse(await left.next());
    const metRight = JSON.parse(await right.next());
    left.socket.send(new Uint8Array([7, 7]));
    const resumed = bytes(await right.next());
    check("resume pairs two by id", metLeft.peer === true && metRight.peer === true && resumed === "7,7", `forwarded ${resumed}`);
    left.socket.close();
    check("either leaving ends a resume", await closedSoon(right));
    const short = await status(5081, "resume/abc");
    const upper = await status(5081, `resume/${"AB".repeat(32)}`);
    const unknown = await status(5081, `resume/${id}/viewer`);
    check("resume refuses other ids and sides", short === 404 && upper === 404 && unknown === 404, `short ${short}, upper case ${upper}, side ${unknown}`);

    // A Sharer Pairs Only With A Helper, Stale Tries Replaced
    const sided = "cd".repeat(32);
    const stale = await connect(5081, `resume/${sided}/sharer`);
    await wait(100);
    const fresh = await connect(5081, `resume/${sided}/sharer`);
    const staleDropped = (await closedSoon(stale, 3000)) && (await nothingFor(stale, 10));
    const helper = await connect(5081, `resume/${sided}/helper`);
    const metFresh = JSON.parse(await fresh.next());
    const metHelper = JSON.parse(await helper.next());
    helper.socket.send(new Uint8Array([9]));
    const sidedBytes = bytes(await fresh.next());
    check("resume pairs a sharer only with a helper", staleDropped && metFresh.peer === true && metHelper.peer === true && sidedBytes === "9", `stale dropped ${staleDropped}, forwarded ${sidedBytes}`);
    helper.socket.close();
    await closedSoon(fresh);

    // A Partner Gone At Once Never Leaves The First Waiting
    const lone = "ef".repeat(32);
    const waiter = await connect(5081, `resume/${lone}`);
    await wait(100);
    const gone = await bare(5081, `resume/${lone}`);
    gone.socket.destroy();
    check("a resume whose partner died frees the first", await closedSoon(waiter, 3000));

    // Both Sides Back At Once Still Meet, Four Times Over
    const together = await Promise.all(
        ["01", "23", "45", "67"].flatMap((pairId) => ["sharer", "helper"].map((side) => connect(5081, `resume/${pairId.repeat(32)}/${side}`)))
    );
    const met = await Promise.all(together.map((side) => side.next().then((data) => JSON.parse(data).peer === true, () => false)));
    for (const side of together) side.socket.close();
    await Promise.all(together.map((side) => closedSoon(side)));
    check("resumes arriving at once always meet", met.every(Boolean), `${met.filter(Boolean).length} of ${met.length} met`);

    // A Close Never Answered Is Cut Off After 5 S
    const silent = await bare(5081, "host");
    while (frames(silent.received).length < 1) await wait(20);
    const silentViewer = await connect(5081, `join/${JSON.parse(frames(silent.received)[0].text).room}`);
    await silentViewer.next();
    silentViewer.socket.close();
    while (!frames(silent.received).some((frame) => frame.opcode === 8)) await wait(20);
    const closeSent = Date.now();
    const grace = (await silent.ended) - closeSent;
    check("an unanswered close cut off after 5 s", grace > 4000 && grace < 7000, `${grace} ms`);

    // Every Older App Updates First, However Small The Change
    const answers = {};
    for (const version of [null, "1.0.0", "1.0", "1.0.1", "1.0.1.0", "2.0"]) {
        answers[version ?? "none"] = await status(5082, "host", { "LetsControl-Version": version });
    }
    check(
        "versions below the newest refused",
        answers.none === 426 && answers["1.0.0"] === 426 && answers["1.0"] === 426 && answers["1.0.1"] === 101 && answers["1.0.1.0"] === 101 && answers["2.0"] === 101,
        JSON.stringify(answers)
    );

    // A Running Session Resumes Across A Release
    const oldResume = await status(5082, `resume/${"12".repeat(32)}`, { "LetsControl-Version": "1.0.0" });
    const sidedResume = await status(5082, `resume/${"34".repeat(32)}/helper`, { "LetsControl-Version": null });
    check("resume passes the version gate", oldResume === 101 && sidedResume === 101, `1.0.0 ${oldResume}, no version ${sidedResume}`);

    // Refused Requests Spend Nothing, Then Ten Joins A Minute
    const refused = [];
    for (let index = 0; index < 10; index++) refused.push(await fetch("http://localhost:5082/join/100").then((reply) => reply.status));
    for (let index = 0; index < 10; index++) refused.push(await status(5082, "join/100", { Origin: "https://example.com", "LetsControl-Version": "1.0.1" }));
    const joins = [];
    for (let index = 0; index < 11; index++) joins.push(await status(5082, "join/100", { "LetsControl-Version": "1.0.1" }));
    check("refused requests spend no joins", refused.slice(0, 10).every((each) => each === 400) && refused.slice(10).every((each) => each === 403), refused.join(" "));
    check("joins limited per minute", joins.slice(0, 10).every((each) => each === 404) && joins[10] === 429, joins.join(" "));
    const resumeAfter = await status(5082, `resume/${"56".repeat(32)}`, { "LetsControl-Version": "1.0.1" });
    check("resume has its own limit", resumeAfter === 101, `after the joins ran out ${resumeAfter}`);

    // A Cap On Every Connection, So The Relay Refuses Cleanly
    const capped = [];
    for (let index = 0; index < 3; index++) capped.push(await connect(5083, "host"));
    const fourth = await status(5083, "host");

    // TURN Passwords Signed For 12 H, Named At Random
    const [stun, turn] = JSON.parse(await capped[0].next()).ice;
    const [expiry, random] = turn.username.split(":");
    const hours = (expiry - Date.now() / 1000) / 3600;
    const signed = createHmac("sha1", "secret").update(turn.username).digest("base64");
    check(
        "turn credentials",
        stun.urls === "stun:stun.example.com" && !stun.username && turn.urls === "turn:turn.example.com" && /^[0-9a-f]{32}$/.test(random) && hours > 11.9 && hours <= 12 && turn.credential === signed,
        `${turn.username}, ${hours.toFixed(2)} h`
    );
    capped[0].socket.close();
    await capped[0].closed;
    await wait(300);
    const fifth = await status(5083, "host");
    for (const each of capped) each.socket.close();
    check("connections capped in all", fourth === 503 && fifth === 101, `fourth ${fourth}, after one closed ${fifth}`);
} catch (error) {
    check("ran to the end", false, error.message);
} finally {
    for (const relay of relays) relay.kill();
}

console.log(`${results.filter((each) => each.startsWith("PASS")).length} of ${results.length} passed`);
process.exit(results.every((each) => each.startsWith("PASS")) ? 0 : 1);
