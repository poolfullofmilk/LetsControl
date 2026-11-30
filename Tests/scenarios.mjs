// Every Path A Session Can Take, Checked On Both Sides
import { connect } from "./cdp.mjs";
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";

const [folder, sharerAddress = 9301, helperAddress = 9302] = process.argv.slice(2);
fs.mkdirSync(folder, { recursive: true });
const sharer = await connect(sharerAddress);
const helper = await connect(helperAddress);
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const ps = (script) =>
    execFileSync(
        "powershell",
        [
            "-NoProfile",
            "-Command",
            `Add-Type -Namespace W -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v); [DllImport("user32.dll")] public static extern bool GetCursorPos(out System.Drawing.Point p); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int k);' -ReferencedAssemblies System.Drawing; [W.U]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null; ${script}`,
        ],
        { windowsHide: true }
    )
        .toString()
        .trim();
const cursor = () => ps(`$p = New-Object System.Drawing.Point; [W.U]::GetCursorPos([ref]$p) | Out-Null; "$($p.X),$($p.Y)"`);
const toasts = async (page) => page.evaluate(`[...document.querySelectorAll(".mud-snackbar")].map((each) => each.innerText.trim()).join(" | ")`);
const code = () => sharer.until(`document.querySelector(".session-code")?.textContent.trim()`);
const newCode = (old) => sharer.until(`(() => { const shown = document.querySelector(".session-code")?.textContent.trim(); return shown && shown !== ${JSON.stringify(old)} ? shown : null; })()`, 30);
const results = [];
const check = (name, ok, detail = "") => results.push(`${ok ? "PASS" : "FAIL"} ${name}${detail ? " (" + detail + ")" : ""}`);
const enter = async (text) => {
    await helper.until(`!!document.querySelector("input") && !document.querySelector("input").disabled`);
    await helper.evaluate(`(() => { const input = document.querySelector("input"); input.focus(); input.select(); })()`);
    await helper.send("Input.insertText", { text });
    await wait(150);
    await helper.clickText("button", "Connect");
};
// The Question Ignores Clicks Half A Second, So Wait
const asked = () => sharer.until(`[...document.querySelectorAll(".mud-dialog button")].some((each) => each.textContent.includes("Allow Control"))`, 30).then(() => wait(600));
const live = () => helper.until(`document.getElementById("remote-screen")?.hasAttribute("data-ready")`, 40);
const pointAt = async (shareX, shareY) => {
    const box = await helper.evaluate(`(() => { const r = document.getElementById("remote-screen").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; })()`);
    await helper.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: box.x + box.w * shareX, y: box.y + box.h * shareY });
    await wait(500);
};

// The Monitor The Sharer Shares, From Its Log
const sharedScreen = () => {
    const logs = path.join(os.tmpdir(), "LetsControl Tests", "sandbox-a", "LocalAppData", "LetsControl Debug", "Logs");
    const newest = fs.readdirSync(logs).sort().at(-1);
    const line = fs.readFileSync(path.join(logs, newest), "utf8").split(/\r?\n/).filter((each) => each.includes("Shared Screen:")).at(-1);
    const [, left, top, width, height] = line.match(/Left = (-?\d+), Top = (-?\d+), Width = (\d+), Height = (\d+)/).map(Number);
    return { line: line.slice(line.indexOf("Shared")), left, top, width, height };
};
// Spots Clear Of The Helper's Window, So No Pointer Echoes
const helperWindow = async () => {
    const [left, top, width, height] = await helper.evaluate(`[screenX, screenY, outerWidth, outerHeight].map((each) => Math.round(each * devicePixelRatio))`);
    return { left, top, right: left + width, bottom: top + height };
};
const clear = (screen, avoid, shareX, shareY) => {
    const [x, y] = [screen.left + shareX * (screen.width - 1), screen.top + shareY * (screen.height - 1)];
    return x < avoid.left - 10 || x > avoid.right + 10 || y < avoid.top - 10 || y > avoid.bottom + 10;
};
const near = (spot, screen, shareX, shareY) => {
    const [x, y] = spot.split(",").map(Number);
    const [wantX, wantY] = [screen.left + shareX * (screen.width - 1), screen.top + shareY * (screen.height - 1)];
    return Math.abs(x - wantX) <= 2 && Math.abs(y - wantY) <= 2;
};
const home = cursor();
const goHome = () => {
    const [homeX, homeY] = home.split(",");
    ps(`[W.U]::SetCursorPos(${homeX}, ${homeY}) | Out-Null`);
};

// 1. A Wrong Code Burns The Real One
const first = await code();
if (!(await helper.evaluate(`location.pathname`)).endsWith("take")) await helper.clickText("a.mud-nav-link", "Take Control");
const wrong = first.replace(/ /g, "").slice(0, 8) + ((Number(first.at(-1)) + 1) % 10);
await enter(wrong);
await helper.until(`document.querySelector(".mud-snackbar")?.innerText.includes("Wrong code")`, 30);
const second = await newCode(first);
check("wrong code refused", true, `${await toasts(helper)} / ${await toasts(sharer)}`);
await sharer.shot(`${folder}/s1-wrong-sharer.png`);

// 2. Deny Tells The Helper, A New Code Follows
await enter(second);
await asked();
await sharer.clickText(".mud-dialog button", "Deny");
await helper.until(`document.querySelector(".mud-snackbar")?.innerText.includes("chose not to")`, 30);
const third = await newCode(second);
check("deny", true, await toasts(helper));

// 3. View Only: The Helper's Pointer Moves Nothing
const started = Date.now();
await enter(third);
await asked();
const askedAfter = Date.now() - started;
const emphasis = await sharer.evaluate(`[...document.querySelectorAll(".mud-dialog button")].map((each) => each.innerText.trim() + (each.className.includes("filled-info") ? " coloured" : "")).join(", ")`);
await sharer.clickText(".mud-dialog button", "View Only");
const answered = Date.now();
await live();
const liveAfter = Date.now() - answered;
await wait(1500);
const screen = sharedScreen();
check("screen mapped", screen.width > 0, screen.line);
const chip = await helper.evaluate(`document.querySelector(".header-row .mud-chip")?.innerText.trim()`);
const beforeView = cursor();
await pointAt(0.3, 0.3);
check("view only blocks input", cursor() === beforeView && chip === "View Only", `chip ${chip}, cursor ${beforeView} -> ${cursor()}`);
check("view only is the coloured choice", emphasis.includes("View Only coloured") && !emphasis.includes("Allow Control coloured"), emphasis);
check("code to live", true, `asked ${askedAfter} ms after Connect, picture ${liveAfter} ms after the answer`);
await wait(3000);
check("sharer stats", true, JSON.stringify(await sharer.evaluate("letsControl.stats()")));
check("helper stats", true, JSON.stringify(await helper.evaluate("letsControl.stats()")));
await helper.shot(`${folder}/s3-viewonly-helper.png`);

// 4. Control Given From The Sharer's Page Works
await sharer.evaluate(`document.querySelector(".mud-switch input").click()`);
await helper.until(`document.querySelector(".header-row .mud-chip")?.innerText.trim() === "In Control"`, 10);
const avoid = await helperWindow();
const spots = [[0.02, 0.98], [0.25, 0.25], [0.75, 0.5], [0.5, 0.9], [0.3, 0.75], [0.9, 0.1], [0.1, 0.5]].filter(([shareX, shareY]) => clear(screen, avoid, shareX, shareY)).slice(0, 4);
for (const [shareX, shareY] of spots) {
    // Your Own Mouse Holds Theirs A Second, Then Try Again
    let spot = "0,0";
    for (let attempt = 0; attempt < 4 && !near(spot, screen, shareX, shareY); attempt++) {
        if (attempt > 0) await wait(1200);
        await pointAt(shareX, shareY);
        spot = cursor();
    }
    check(`pointer at ${shareX},${shareY}`, near(spot, screen, shareX, shareY), spot);
}
await helper.evaluate(`document.querySelector(".remote").focus()`);
await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", code: "ShiftLeft", key: "Shift", windowsVirtualKeyCode: 16 });
await wait(300);
const shiftHeld = ps(`[W.U]::GetAsyncKeyState(16)`);
await helper.send("Input.dispatchKeyEvent", { type: "keyUp", code: "ShiftLeft", key: "Shift", windowsVirtualKeyCode: 16 });
await wait(300);
const shiftLet = ps(`[W.U]::GetAsyncKeyState(16)`);
check("keys reach the sharer", Number(shiftHeld) < 0 && Number(shiftLet) >= 0, `held ${shiftHeld}, let go ${shiftLet}`);
await helper.shot(`${folder}/s4-control-helper.png`);

// 5. Taken Back, The Pointer Stops Again
await sharer.evaluate(`document.querySelector(".mud-switch input").click()`);
await helper.until(`document.querySelector(".header-row .mud-chip")?.innerText.trim() === "View Only"`, 10);
const beforeBack = cursor();
await pointAt(0.6, 0.6);
check("control taken back", cursor() === beforeBack, `${beforeBack} -> ${cursor()}`);

// 6. The Helper Disconnects, Both Sides Know At Once
await helper.evaluate(`[...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Disconnect").click()`);
const fourth = await newCode(third);
const sharerTold = await sharer.until(`[...document.querySelectorAll(".mud-snackbar")].some((each) => each.innerText.includes("They disconnected"))`, 10).then(() => true, () => false);
check("helper disconnect", !!fourth && sharerTold, `${await toasts(helper)} / ${await toasts(sharer)}`);

// 7. The Sharer Stops
await enter(fourth);
await asked();
await sharer.clickText(".mud-dialog button", "Allow Control");
await live();
await wait(1000);
await sharer.clickText("button", "Stop Sharing");
const helperTold = await helper.until(`[...document.querySelectorAll(".mud-snackbar")].some((each) => each.innerText.includes("They stopped sharing"))`, 15).then(() => true, () => false);
check("sharer stop", helperTold, await toasts(helper));
await sharer.until(`!!document.querySelector(".session-code")`, 15);
await sharer.shot(`${folder}/s7-after-sharer.png`);
await helper.shot(`${folder}/s7-after-helper.png`);

goHome();
console.log(results.join("\n"));
sharer.close();
helper.close();
