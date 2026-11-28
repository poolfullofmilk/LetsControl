// Records The Demo, Run After Set-Stage.ps1
import { connect } from "../cdp.mjs";
import { execFileSync, spawn } from "node:child_process";
import fs from "node:fs";

const [mode, folder] = process.argv.slice(2);
const here = new URL(".", import.meta.url).pathname.slice(1);
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const pointer = (...args) => execFileSync("powershell", ["-NoProfile", "-File", `${here}Move-Pointer.ps1`, ...args]).toString().trim();
const events = { start: 0 };
// The Helper's Pointer In Its Page's Pixels
const hand = [];
const point = (x, y) => hand.push({ t: Date.now() / 1000, x, y });
const glide = async (from, to, steps, ms) => {
    for (let step = 1; step <= steps; step++) {
        point(from.x + ((to.x - from.x) * step) / steps, from.y + ((to.y - from.y) * step) / steps);
        await wait(ms);
    }
};
const centre = (page, selector, text) => page.evaluate(`(() => { const hit = [...document.querySelectorAll(${JSON.stringify(selector)})].find((each) => each.textContent.includes(${JSON.stringify(text)})); const r = hit.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; })()`);
const mark = (name) => (events[name] = Date.now() / 1000);

const sharer = await connect(9301);
const helper = await connect(9302);
pointer("-Park", "-X", "300", "-Y", "950");

// The Helper Opens Take Control Before Anything Is Recorded
if (!(await helper.evaluate("location.pathname")).endsWith("take")) await helper.clickText("a.mud-nav-link", "Take Control");
await helper.until(`!!document.querySelector("input")`);
const code = await sharer.until(`document.querySelector(".session-code")?.textContent.trim()`);

// The Night Light Switch And The Screen, In Screen Pixels
let target = { x: 570, y: 491 };
let screen = { width: 1920, height: 1080 };
try {
    const stage = await (await fetch("http://localhost:9303/json")).json();
    const socket = new WebSocket(stage.find((each) => each.type === "page").webSocketDebuggerUrl);
    await new Promise((resolve) => (socket.onopen = resolve));
    const reply = await new Promise((resolve) => {
        socket.onmessage = ({ data }) => resolve(JSON.parse(data));
        socket.send(JSON.stringify({ id: 1, method: "Runtime.evaluate", params: { expression: `(() => { const r = document.getElementById("switch").getBoundingClientRect(); return { x: (r.left + r.width / 2) * devicePixelRatio, y: (r.top + r.height / 2) * devicePixelRatio, width: Math.round(screen.width * devicePixelRatio), height: Math.round(screen.height * devicePixelRatio) }; })()`, returnByValue: true } }));
    });
    const { width, height, ...spot } = reply.result.result.value;
    [target, screen] = [spot, { width, height }];
    socket.close();
} catch {
    console.log("stage not reachable over the protocol, using the measured place");
}
console.log("switch at", JSON.stringify(target), "screen", JSON.stringify(screen));

// Both Passes Film The Screen, Pass One With The Bar
let grabber = null;
const right = [];
if (mode !== "inspect") grabber = spawn("python", [`${here}grab.py`, `${folder}/left`], { stdio: "inherit" });
if (mode === "record") {
    fs.mkdirSync(`${folder}/right`, { recursive: true });
    helper.on("Page.screencastFrame", ({ data, sessionId }) => {
        const name = `${String(right.length).padStart(5, "0")}.jpg`;
        fs.writeFileSync(`${folder}/right/${name}`, Buffer.from(data, "base64"));
        right.push({ t: Date.now() / 1000, file: name });
        helper.send("Page.screencastFrameAck", { sessionId });
    });
    await helper.send("Page.startScreencast", { format: "jpeg", quality: 90, everyNthFrame: 1 });
}
await wait(1500);
mark("start");
const field = await centre(helper, "input", "");
point(field.x - 40, field.y + 160);
await wait(1200);
await glide({ x: field.x - 40, y: field.y + 160 }, { x: field.x - 60, y: field.y }, 8, 40);

// 1. The Helper Types The Code The Sharer Reads Out
await helper.evaluate(`document.querySelector("input").focus()`);
for (const character of code) {
    await helper.send("Input.insertText", { text: character });
    await wait(80);
}
await wait(400);
const connectButton = await centre(helper, "button", "Connect");
await glide({ x: field.x - 60, y: field.y }, connectButton, 10, 35);
await wait(250);
await helper.clickText("button", "Connect");

// 2. The Sharer Is Asked, Reads, And Allows Control
await sharer.until(`[...document.querySelectorAll(".mud-dialog button")].some((each) => each.textContent.includes("Allow Control"))`, 30);
await wait(1400);
if (mode === "record") {
    // The Sharer's Own Hand Clicks Allow Control
    const origin = await sharer.evaluate(`({ x: screenX, y: screenY, scale: devicePixelRatio })`);
    const allow = await centre(sharer, ".mud-dialog button", "Allow Control");
    pointer("-X", String(Math.round((origin.x + allow.x) * origin.scale)), "-Y", String(Math.round((origin.y + allow.y) * origin.scale)), "-Click");
} else {
    await sharer.clickText(".mud-dialog button", "Allow Control");
}

// 3. Live On Both Sides
await helper.until(`document.getElementById("remote-screen")?.hasAttribute("data-ready")`, 40);
await sharer.until(`[...document.querySelectorAll(".mud-chip")].some((each) => each.innerText.includes("Sharing Your Screen"))`, 20);
mark("live");
await wait(1800);
if (mode === "inspect") {
    console.log("bar", pointer("-Bar"));
    execFileSync("python", [`${here}peek.py`, `${folder}/live.png`]);
    process.exit(0);
}

// 4. The Helper Moves To The Switch, Night Light On
const box = await helper.evaluate(`(() => { const r = document.getElementById("remote-screen").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; })()`);
const at = (fx, fy) => ({ x: box.x + box.w * fx, y: box.y + box.h * fy });
const [fromX, fromY, toX, toY] = [0.62, 0.62, target.x / (screen.width - 1), target.y / (screen.height - 1)];
for (let step = 1; step <= 16; step++) {
    const spot = at(fromX + ((toX - fromX) * step) / 16, fromY + ((toY - fromY) * step) / 16);
    point(spot.x, spot.y);
    await helper.send("Input.dispatchMouseEvent", { type: "mouseMoved", ...spot });
    await wait(55);
}
await wait(350);
const click = at(toX, toY);
await helper.send("Input.dispatchMouseEvent", { type: "mousePressed", button: "left", clickCount: 1, ...click });
await wait(90);
await helper.send("Input.dispatchMouseEvent", { type: "mouseReleased", button: "left", clickCount: 1, ...click });
await wait(2200);

if (mode === "bar") {
    // Bar And Frame Photographed Once Over The Stage
    const [barLeft, barTop, barRight, barBottom] = pointer("-Bar").split(",").map(Number);
    execFileSync("python", [`${here}peek.py`, `${folder}/live.png`]);
    fs.writeFileSync(`${folder}/bar.json`, JSON.stringify({ left: barLeft, top: barTop, right: barRight, bottom: barBottom }));

    // Longer Than Pass Two, So Every Frame Has A Bar
    await wait(3000);
    await sharer.evaluate(`[...document.querySelectorAll("button")].find((each) => each.innerText.includes("Stop Sharing"))?.click()`);
} else {
    // 5. The Sharer Stops From The Bar, Found By Automation
    const bar = JSON.parse(execFileSync("powershell", ["-NoProfile", "-File", `${here}../Read-Bar.ps1`]).toString());
    const stop = bar.buttons.find((each) => each.name === "Stop Sharing");
    pointer("-X", String(stop.x), "-Y", String(stop.y), "-Click");
    mark("stopped");
}
await sharer.until(`!!document.querySelector(".session-code")`, 20);
await helper.until(`!document.getElementById("remote-screen")`, 20);
mark("end");
await wait(2600);
mark("finish");

if (mode === "record") {
    await helper.send("Page.stopScreencast");
    fs.writeFileSync(`${folder}/right.jsonl`, right.map((each) => JSON.stringify(each)).join("\n"));
}
const viewport = await helper.evaluate(`innerWidth`);
const scale = await sharer.evaluate("devicePixelRatio");
fs.writeFileSync(`${folder}/events.json`, JSON.stringify({ ...events, target, hand, viewport, screen, scale }));
fs.writeFileSync(`${folder}/left/stop`, "");
await new Promise((resolve) => grabber.on("exit", resolve));
console.log(JSON.stringify(events));
sharer.close();
helper.close();
