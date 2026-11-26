// Every Path A Session Can Take, Checked On Both Sides
import { connect } from "./cdp.mjs";
import { execFileSync } from "node:child_process";
const folder = process.argv[2];
const sharer = await connect(9301);
const helper = await connect(9302);
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const ps = (script) => execFileSync("powershell", ["-NoProfile", "-Command", `Add-Type -Namespace W -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v); [DllImport("user32.dll")] public static extern bool GetCursorPos(out System.Drawing.Point p); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int k);' -ReferencedAssemblies System.Drawing; [W.U]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null; ${script}`]).toString().trim();
const cursor = () => ps(`$p = New-Object System.Drawing.Point; [W.U]::GetCursorPos([ref]$p) | Out-Null; "$($p.X),$($p.Y)"`);
const toasts = async (page) => page.evaluate(`[...document.querySelectorAll(".mud-snackbar")].map((each) => each.innerText.trim()).join(" | ")`);
const code = () => sharer.until(`document.querySelector(".session-code")?.textContent.trim()`);
const results = [];
const check = (name, ok, detail = "") => results.push(`${ok ? "PASS" : "FAIL"} ${name}${detail ? " (" + detail + ")" : ""}`);
const enter = async (text) => {
    await helper.until(`!!document.querySelector("input") && !document.querySelector("input").disabled`);
    await helper.evaluate(`(() => { const input = document.querySelector("input"); input.focus(); input.select(); })()`);
    await helper.send("Input.insertText", { text });
    await wait(150);
    await helper.clickText("button", "Connect");
};
const asked = () => sharer.until(`[...document.querySelectorAll(".mud-dialog button")].some((each) => each.textContent.includes("Allow Control"))`, 30);
const live = () => helper.until(`document.getElementById("remote-screen")?.videoWidth > 0`, 40);
const pointAt = async (fx, fy) => {
    const box = await helper.evaluate(`(() => { const r = document.getElementById("remote-screen").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; })()`);
    await helper.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: box.x + box.w * fx, y: box.y + box.h * fy });
    await wait(400);
};
const home = cursor();

// 1. A Wrong Code Burns The Real One On Both Sides
let first = await code();
if (!(await helper.evaluate(`location.pathname`)).endsWith("take")) await helper.clickText("a.mud-nav-link", "Take Control");
const wrong = first.replace(/ /g, "").slice(0, 8) + ((Number(first.at(-1)) + 1) % 10);
await enter(wrong);
await helper.until(`document.querySelector(".mud-snackbar")?.innerText.includes("Wrong code")`, 30);
const second = await sharer.until(`(() => { const shown = document.querySelector(".session-code")?.textContent.trim(); return shown && shown !== ${JSON.stringify(first)} ? shown : null; })()`, 30);
check("wrong code refused", true, `${await toasts(helper)} / ${await toasts(sharer)}`);
await sharer.shot(`${folder}/s1-wrong-sharer.png`);

// 2. Deny Tells The Helper, The Sharer Gets A New Code
await enter(second);
await asked();
await sharer.clickText(".mud-dialog button", "Deny");
await helper.until(`document.querySelector(".mud-snackbar")?.innerText.includes("chose not to")`, 30);
const third = await sharer.until(`(() => { const shown = document.querySelector(".session-code")?.textContent.trim(); return shown && shown !== ${JSON.stringify(second)} ? shown : null; })()`, 30);
check("deny", true, await toasts(helper));

// 3. View Only: The Helper's Pointer Moves Nothing
await enter(third);
await asked();
await sharer.clickText(".mud-dialog button", "View Only");
await live();
await wait(1500);
const chip = await helper.evaluate(`document.querySelector(".header-row .mud-chip")?.innerText.trim()`);
const beforeView = cursor();
await pointAt(0.3, 0.3);
check("view only blocks input", cursor() === beforeView && chip === "View Only", `chip ${chip}, cursor ${beforeView} -> ${cursor()}`);
const notices = ps(`Get-Process msedgewebview2 | ForEach-Object { $_.MainWindowTitle } | Where-Object { $_ -like '*sharing your screen*' }`);
check("chromium notice hidden", notices === "", notices);
await helper.shot(`${folder}/s3-viewonly-helper.png`);

// 4. Control Given From The Sharer's Page Reaches The Helper And Works
await sharer.evaluate(`document.querySelector(".mud-switch input").click()`);
await helper.until(`document.querySelector(".header-row .mud-chip")?.innerText.trim() === "In Control"`, 10);
// A Corner Away From The Helper's Own Window, Which On One PC Would Echo The Move Back
await pointAt(0.02, 0.98);
check("control given moves the cursor", cursor() === "38,1057", cursor());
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
const fourth = await sharer.until(`(() => { const shown = document.querySelector(".session-code")?.textContent.trim(); return shown && shown !== ${JSON.stringify(third)} ? shown : null; })()`, 15);
check("helper disconnect", true, `${await toasts(helper)} / ${await toasts(sharer)}`);

// 7. The Sharer Stops
await enter(fourth);
await asked();
await sharer.clickText(".mud-dialog button", "Allow Control");
await live();
await wait(1000);
await sharer.clickText("button", "Stop Sharing");
await helper.until(`document.querySelector(".mud-snackbar")?.innerText.includes("stopped sharing")`, 15);
check("sharer stop", true, await toasts(helper));
await sharer.until(`!!document.querySelector(".session-code")`, 15);
await sharer.shot(`${folder}/s7-after-sharer.png`);
await helper.shot(`${folder}/s7-after-helper.png`);

const [hx, hy] = home.split(",");
ps(`[W.U]::SetCursorPos(${hx}, ${hy}) | Out-Null`);
console.log(results.join("\n"));
sharer.close();
helper.close();
