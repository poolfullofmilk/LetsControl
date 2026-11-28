// The Relay's Rules, Checked Without A Screen Or A Window
import { spawn } from "node:child_process";
import http from "node:http";
import path from "node:path";

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname.slice(1)), "..");
const [configuration = "Debug"] = process.argv.slice(2);
const dll = path.join(root, "LetsControl.Relay", "bin", configuration, "net11.0", "LetsControl.Relay.dll");
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const results = [];
const check = (name, ok, detail = "") => {
    const line = `${ok ? "PASS" : "FAIL"} ${name}${detail ? ` (${detail})` : ""}`;
    results.push(line);
    console.log(line);
};

// A Relay Of Its Own On A Spare Port
const start = async (port, extra = []) => {
    const log = [];
    const relay = spawn("dotnet", [dll, "--urls", `http://localhost:${port}`, ...extra], { windowsHide: true });
    relay.stdout.on("data", (data) => log.push(...String(data).split(/\r?\n/)));
    for (let tries = 0; tries < 100; tries++) {
        if (await fetch(`http://localhost:${port}/`).then((reply) => reply.ok, () => false)) return { relay, log };
        await wait(100);
    }

    throw new Error("relay did not start");
};

// An App's Socket: Messages Queued Until Read, Its Close Awaited
const connect = (port, route, version = "1.0.0") =>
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

// The Upgrade's Answer Alone, 101 Or Why Not
const status = (port, route, headers = {}) =>
    new Promise((resolve) => {
        const request = http.request({
            port,
            path: `/${route}`,
            headers: { Connection: "Upgrade", Upgrade: "websocket", "Sec-WebSocket-Version": "13", "Sec-WebSocket-Key": "dGhlIHNhbXBsZSBub25jZQ==", ...headers },
        });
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
const closedSoon = (side, ms = 8000) => Promise.race([side.closed.then(() => true), wait(ms).then(() => false)]);
const pair = async (port) => {
    const host = await connect(port, "host");
    const hello = JSON.parse(await host.next());
    const viewer = await connect(port, `join/${hello.room}`);
    const joined = JSON.parse(await viewer.next());
    const told = JSON.parse(await host.next());
    return { host, viewer, hello, joined, told };
};
const bytes = (data) => [...new Uint8Array(data)].join(",");

const { relay, log } = await start(5081);
try {
    const home = await fetch("http://localhost:5081/").then((reply) => reply.text());
    check("home page", home === "LetsControl Relay", home);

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

    // Browsers Always Send An Origin, So Pages Cannot Use It
    const fromPage = await status(5081, "host", { Origin: "https://example.com", "LetsControl-Version": "1.0.0" });
    check("browsers refused", fromPage === 403, `with an origin ${fromPage}`);

    // Ten Connections An Address, The Eleventh Turned Away
    const hosts = [];
    for (let index = 0; index < 10; index++) hosts.push(await connect(5081, "host"));
    const eleventh = await status(5081, "host", { "LetsControl-Version": "1.0.0" });
    for (const each of hosts) each.socket.close();
    await Promise.all(hosts.map((each) => each.closed));
    await wait(300);
    const afterwards = await status(5081, "host", { "LetsControl-Version": "1.0.0" });
    check("connections per address", eleventh === 429 && afterwards === 101, `eleventh ${eleventh}, after closing ${afterwards}`);

    // Signaling Is Small, A Pipe For Data Is Cut Off
    const piped = await pair(5081);
    let received = 0;
    piped.viewer.socket.onmessage = ({ data }) => (received += data.byteLength);
    for (let index = 0; index < 5; index++) piped.host.socket.send(new Uint8Array(60 * 1024));
    const cut = (await closedSoon(piped.host)) && (await closedSoon(piped.viewer));
    check("forwarding capped", cut && received <= 256 * 1024, `${Math.round(received / 1024)} KB passed before both closed`);
    const large = await pair(5081);
    large.host.socket.send(new Uint8Array(70 * 1024));
    check("one message over 64 KB cut off", (await closedSoon(large.host)) && (await closedSoon(large.viewer)));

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
    const short = await status(5081, "resume/abc", { "LetsControl-Version": "1.0.0" });
    const upper = await status(5081, `resume/${"AB".repeat(32)}`, { "LetsControl-Version": "1.0.0" });
    check("resume refuses other ids", short === 404 && upper === 404, `short ${short}, upper case ${upper}`);
} finally {
    relay.kill();
}

// Every Older App Updates First, However Small The Change
const gated = await start(5082, ["--Update:Latest=1.0.1"]);
try {
    const answers = {};
    for (const version of [null, "1.0.0", "1.0", "1.0.1", "1.0.1.0", "2.0"]) {
        answers[version ?? "none"] = await status(5082, "host", version ? { "LetsControl-Version": version } : {});
    }
    check(
        "versions below the newest refused",
        answers.none === 426 && answers["1.0.0"] === 426 && answers["1.0"] === 426 && answers["1.0.1"] === 101 && answers["1.0.1.0"] === 101 && answers["2.0"] === 101,
        JSON.stringify(answers)
    );

    // Ten Joins A Minute From One Address, Then 429
    const joins = [];
    for (let index = 0; index < 11; index++) joins.push(await status(5082, "join/100", { "LetsControl-Version": "1.0.1" }));
    check("joins limited per minute", joins.slice(0, 10).every((each) => each === 404) && joins[10] === 429, joins.join(" "));
} finally {
    gated.relay.kill();
}

console.log(`${results.filter((each) => each.startsWith("PASS")).length} of ${results.length} passed`);
process.exit(results.every((each) => each.startsWith("PASS")) ? 0 : 1);
