// Edge Cases Beyond The Scenario Test, On A Local Relay
import { connect } from "./cdp.mjs";
import { execFileSync, spawn } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";

const tests = path.dirname(new URL(import.meta.url).pathname.slice(1));
const root = path.resolve(tests, "..");
const [folder = path.join(os.tmpdir(), "LetsControl Tests", "edges"), first = "1"] = process.argv.slice(2);
fs.mkdirSync(folder, { recursive: true });
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const results = [];
const check = (name, ok, detail = "") => {
    const line = `${ok ? "PASS" : "FAIL"} ${name}${detail ? ` (${detail})` : ""}`;
    results.push(line);
    console.log(line);
};

// Windows Calls Through PowerShell, Per Monitor Aware
const prelude = `Add-Type -Namespace E -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v); [DllImport("user32.dll")] public static extern bool GetCursorPos(out System.Drawing.Point p); [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int k); [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, System.UIntPtr e); [DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int c); [DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow(); [DllImport("user32.dll")] public static extern bool IsIconic(System.IntPtr h);' -ReferencedAssemblies System.Drawing; [E.U]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null; `;
const ps = (script) => execFileSync("powershell", ["-NoProfile", "-Command", prelude + script]).toString().trim();
const shiftDown = () => Number(ps(`[E.U]::GetAsyncKeyState(16)`)) < 0;
const click = (x, y) => execFileSync("powershell", ["-NoProfile", "-File", path.join(tests, "Demo", "Move-Pointer.ps1"), "-X", String(x), "-Y", String(y), "-Click"]);
const bar = () => JSON.parse(execFileSync("powershell", ["-NoProfile", "-File", path.join(tests, "Read-Bar.ps1")]).toString().trim() || "{}");
const barButton = (name) => (bar().buttons ?? []).find((each) => each.name === name);

// A Sandbox's App And Renderers, Found By Its Profile
const sandboxProcess = (letter) => ps(`$browser = Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*sandbox-${letter}\\LocalAppData*' -and $_.CommandLine -notlike '*--type=*' } | Select-Object -First 1; if ($browser) { $browser.ParentProcessId }`);
const killApp = (letter) => ps(`Stop-Process -Id ${sandboxProcess(letter)} -Force`);
const closeApp = (letter) => ps(`(Get-Process -Id ${sandboxProcess(letter)}).CloseMainWindow() | Out-Null`);
const killRenderer = (letter) => ps(`Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*sandbox-${letter}\\LocalAppData*' -and $_.CommandLine -like '*--type=renderer*' -and $_.CommandLine -notlike '*--extension-process*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }`);

// The Local Relay, Stopped And Started At Will
const relayFile = path.join(root, "LetsControl.Relay", "bin", "Debug", "net11.0", "LetsControl.Relay.dll");
let relay = null;
const startRelay = async () => {
    relay = spawn("dotnet", [relayFile, "--urls", "http://localhost:5080"], { stdio: "ignore" });
    for (let tries = 0; tries < 50; tries++) {
        if (await fetch("http://localhost:5080/").then((reply) => reply.ok, () => false)) return;
        await wait(200);
    }
    throw new Error("relay did not start");
};
const stopRelay = async () => {
    relay?.kill();
    relay = null;
    await wait(500);
};

// Both Copies On The Local Relay, Driven Over DevTools
let sharer = null;
let helper = null;
const startCopies = async (extra = "") => {
    sharer?.close();
    helper?.close();
    execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", `& '${path.join(tests, "Start-Copies.ps1")}' -NoBuild -Server ws://localhost:5080 ${extra}`]);
    await wait(1500);
    sharer = await connect(9301);
    helper = await connect(9302);
};
const reconnect = async () => {
    for (let tries = 0; tries < 40; tries++) {
        try {
            sharer?.close();
            helper?.close();
            sharer = await connect(9301);
            helper = await connect(9302);
            await sharer.evaluate("1");
            await helper.evaluate("1");
            return;
        } catch {
            await wait(500);
        }
    }
};
const toasts = (page) => page.evaluate(`[...document.querySelectorAll(".mud-snackbar")].map((each) => each.innerText.trim()).join(" | ")`).catch(() => "");
const toast = (page, text, seconds = 15) => page.until(`[...document.querySelectorAll(".mud-snackbar")].some((each) => each.innerText.includes(${JSON.stringify(text)}))`, seconds).then(() => true, () => false);
const code = (seconds = 20) => sharer.until(`document.querySelector(".session-code")?.textContent.trim()`, seconds);
const newCode = (old, seconds = 20) => sharer.until(`(() => { const shown = document.querySelector(".session-code")?.textContent.trim(); return shown && shown !== ${JSON.stringify(old)} ? shown : null; })()`, seconds).catch(() => null);
const toTake = async () => {
    if (!(await helper.evaluate(`location.pathname`)).endsWith("take")) await helper.clickText("a.mud-nav-link", "Take Control");
    await helper.until(`!!document.querySelector("input") && !document.querySelector("input").disabled`, 20);
};
const type = async (text) => {
    await toTake();
    await helper.evaluate(`(() => { const input = document.querySelector("input"); input.focus(); input.select(); })()`);
    await helper.send("Input.insertText", { text });
    await wait(200);
};
const enter = async (text) => {
    await type(text);
    await helper.clickText("button", "Connect");
};
const asked = (seconds = 30) => sharer.until(`[...document.querySelectorAll(".mud-dialog button")].some((each) => each.textContent.includes("Allow Control"))`, seconds).then(() => true, () => false);
const answer = (button) => sharer.clickText(".mud-dialog button", button);
const live = (seconds = 40) => helper.until(`document.getElementById("remote-screen")?.hasAttribute("data-ready")`, seconds).then(() => true, () => false);
const session = async (button = "View Only") => {
    await enter((await code()).replace(/ /g, ""));
    if (!(await asked())) return false;
    await answer(button);
    return live();
};
const stopFromPage = () => sharer.evaluate(`[...document.querySelectorAll("button")].find((each) => each.innerText.includes("Stop Sharing"))?.click() ?? true`);
const helperOff = (seconds = 40) => helper.until(`!document.getElementById("remote-screen") && !!document.querySelector("input") && !document.querySelector("input").disabled`, seconds).then(() => true, () => false);
const frames = () => helper.evaluate("letsControl.stats().then((each) => each?.frames ?? 0)");
const switchControl = () => sharer.evaluate(`document.querySelector(".mud-switch input").click()`);
const chip = () => helper.evaluate(`document.querySelector(".header-row .mud-chip")?.innerText.trim()`);
const sharerLog = () => {
    const logs = path.join(os.tmpdir(), "LetsControl Tests", "sandbox-a", "Documents", "LetsControl Debug", "Logs");
    return fs.readFileSync(path.join(logs, fs.readdirSync(logs).sort().at(-1)), "utf8");
};
const seconds = (start) => ((Date.now() - start) / 1000).toFixed(1);

const cases = [
    ["offline then try again", async () => {
        await stopRelay();
        await startCopies();
        const offline = await sharer.until(`document.body.innerText.includes("Could not reach the server")`, 25).then(() => true, () => false);
        await startRelay();
        const start = Date.now();
        await sharer.clickText("button", "Try Again");
        const shown = await code(10).catch(() => null);
        check("1 offline then try again", offline && !!shown, `offline panel ${offline}, code ${shown} ${seconds(start)} s after Try Again`);
    }],
    ["helper with the relay down", async () => {
        await stopRelay();
        await enter("123456789");
        const told = await toast(helper, "Could not reach the server", 20);
        await startRelay();
        check("2 helper with the relay down", told, await toasts(helper));
    }],
    ["relay restart while waiting", async () => {
        const before = await code(25);
        await stopRelay();
        await wait(1000);
        await startRelay();
        const start = Date.now();
        const after = await newCode(before, 25);
        check("3 relay restart while waiting", !!after, `${before} -> ${after} in ${seconds(start)} s`);
    }],
    ["relay restart during a session", async () => {
        const started = await session();
        await stopRelay();
        const framesBefore = await frames();
        await wait(6000);
        const framesAfter = await frames();
        const sharing = await sharer.evaluate(`document.body.innerText.includes("Sharing Your Screen")`);
        await startRelay();
        await wait(1500);
        await stopFromPage();
        const told = await toast(helper, "They stopped sharing");
        check("4 relay restart during a session", started && sharing && framesAfter > framesBefore && told, `frames ${framesBefore} -> ${framesAfter} with the relay down, still sharing ${sharing}`);
    }],
    ["helper cancels while asked", async () => {
        const shown = await code();
        await enter(shown.replace(/ /g, ""));
        await asked();
        await helper.clickText("button", "Cancel");
        const told = await toast(sharer, "They left before you answered");
        const closed = await sharer.until(`!document.querySelector(".mud-dialog")`, 10).then(() => true, () => false);
        const back = await helperOff(10);
        const next = await newCode(shown);
        check("5 helper cancels while asked", told && closed && back && !!next, `${await toasts(sharer)}, new code ${next}`);
    }],
    ["sharer leaves the page while waiting", async () => {
        const shown = await code();
        await sharer.clickText("a.mud-nav-link", "Take Control");
        await wait(1500);
        await enter(shown.replace(/ /g, ""));
        const told = await toast(helper, "Nobody is waiting with this code");
        await sharer.clickText("a.mud-nav-link", "Allow Control");
        const next = await newCode(shown);
        check("6 sharer leaves the page while waiting", told && !!next, `${await toasts(helper)}, new code ${next}`);
    }],
    ["code with dashes and spaces", async () => {
        const digits = (await code()).replace(/ /g, "");
        await type(`  ${digits.slice(0, 3)}-${digits.slice(3, 6)}-${digits.slice(6)}  `);
        const allowed = await helper.evaluate(`![...document.querySelectorAll("button")].find((each) => each.innerText.includes("Connect")).disabled`);
        await helper.clickText("button", "Connect");
        const reached = await asked();
        await answer("Deny");
        await toast(helper, "chose not to");
        const cleared = await helper.evaluate(`document.querySelector("input").value === ""`);
        check("7 code with dashes and spaces", allowed && reached && cleared, `Connect enabled ${allowed}, asked ${reached}, field cleared ${cleared}`);
    }],
    ["too few digits", async () => {
        await newCode("", 20);
        await type("12345678");
        const disabled = await helper.evaluate(`[...document.querySelectorAll("button")].find((each) => each.innerText.includes("Connect")).disabled`);
        await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", key: "Enter", code: "Enter", windowsVirtualKeyCode: 13 });
        await helper.send("Input.dispatchKeyEvent", { type: "keyUp", key: "Enter", code: "Enter", windowsVirtualKeyCode: 13 });
        const notAsked = !(await asked(3));
        check("8 too few digits", disabled && notAsked, `Connect disabled ${disabled}, nobody asked ${notAsked}`);
    }],
    ["three wrong codes, then the right one", async () => {
        let shown = await code();
        const codes = [shown];
        for (let attempt = 0; attempt < 3; attempt++) {
            const digits = shown.replace(/ /g, "");
            await enter(digits.slice(0, 8) + ((Number(digits.at(-1)) + 1) % 10));
            await toast(helper, "Wrong code", 30);
            shown = await newCode(shown, 30);
            codes.push(shown);
        }
        await enter(shown.replace(/ /g, ""));
        const reached = await asked();
        await answer("Deny");
        await toast(helper, "chose not to");
        check("9 three wrong codes, then the right one", reached && new Set(codes).size === 4, codes.join(", "));
    }],
    ["too many tries", async () => {
        // Burn This Address's Joins, The Next Is Refused
        for (let attempt = 0; attempt < 12; attempt++) {
            await new Promise((resolve) => {
                const socket = new WebSocket("ws://localhost:5080/join/100");
                socket.onerror = socket.onclose = () => resolve();
            });
        }
        await enter("100000000");
        const told = await toast(helper, "Too many tries");
        check("10 too many tries", told, await toasts(helper));
        console.log("waiting a minute for the join limit");
        await wait(62000);
    }],
    ["nobody answers for two minutes", async () => {
        const shown = await code();
        await enter(shown.replace(/ /g, ""));
        await asked();
        const start = Date.now();
        const told = await toast(helper, "They chose not to share their screen", 140);
        const closed = await sharer.until(`!document.querySelector(".mud-dialog")`, 10).then(() => true, () => false);
        check("11 nobody answers for two minutes", told && closed, `${seconds(start)} s`);
    }],
    ["keep sharing asked and kept", async () => {
        await startCopies("-Check 8");
        await session();
        await wait(9500);
        const asking = bar();
        const keep = (asking.buttons ?? []).find((each) => each.name === "Keep Sharing");
        if (keep) click(keep.x, keep.y);
        await wait(1500);
        const after = bar();
        const back = (after.texts ?? []).some((each) => each.name === "They can see your screen");
        check("12 keep sharing asked and kept", !!keep && (asking.texts ?? []).some((each) => each.name === "Sharing stops in a minute") && back, `asked ${JSON.stringify((asking.texts ?? []).map((each) => each.name))}, after ${JSON.stringify((after.texts ?? []).map((each) => each.name))}`);
    }],
    ["keep sharing unanswered", async () => {
        const start = Date.now();
        const told = await toast(sharer, "Sharing stopped, nobody said to keep going", 30);
        const helperTold = await toast(helper, "They stopped sharing", 10);
        const gone = !bar().window;
        check("13 keep sharing unanswered", told && helperTold && gone, `${seconds(start)} s, bar gone ${gone}`);
        await startCopies();
    }],
    ["bar buttons by real clicks", async () => {
        await session();
        await wait(1000);
        const allow = barButton("Allow Control");
        click(allow.x, allow.y);
        const given = await toast(helper, "They gave you control", 10);
        const inControl = (await chip()) === "In Control";
        await wait(500);
        const back = barButton("Take Back Control");
        click(back.x, back.y);
        const taken = await toast(helper, "They took back control", 10);
        const viewOnly = (await chip()) === "View Only";
        const stop = barButton("Stop Sharing");
        click(stop.x, stop.y);
        const stopped = await toast(helper, "They stopped sharing", 10);
        check("14 bar buttons by real clicks", given && inControl && taken && viewOnly && stopped, `given ${given}, taken back ${taken}, stopped ${stopped}`);
    }],
    ["a held key let go when control is taken back", async () => {
        await session("Allow Control");
        await helper.evaluate(`document.querySelector(".remote").focus()`);
        await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", code: "ShiftLeft", key: "Shift", windowsVirtualKeyCode: 16 });
        await wait(400);
        const held = shiftDown();
        await switchControl();
        await wait(600);
        const released = !shiftDown();
        await helper.send("Input.dispatchKeyEvent", { type: "keyUp", code: "ShiftLeft", key: "Shift", windowsVirtualKeyCode: 16 });
        check("15 a held key let go when control is taken back", held && released, `held ${held}, released ${released}`);
    }],
    ["a held key let go when the helper leaves its window", async () => {
        await switchControl();
        await helper.until(`document.querySelector(".header-row .mud-chip")?.innerText.trim() === "In Control"`, 10);
        await helper.evaluate(`document.querySelector(".remote").focus()`);
        await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", code: "ShiftLeft", key: "Shift", windowsVirtualKeyCode: 16 });
        await wait(400);
        const held = shiftDown();
        await helper.evaluate(`document.querySelector(".remote").dispatchEvent(new FocusEvent("blur"))`);
        await wait(600);
        const released = !shiftDown();
        await helper.send("Input.dispatchKeyEvent", { type: "keyUp", code: "ShiftLeft", key: "Shift", windowsVirtualKeyCode: 16 });
        await stopFromPage();
        await helperOff(10);
        check("16 a held key let go when the helper leaves its window", held && released, `held ${held}, released ${released}`);
    }],
    ["the helper's app killed during a session", async () => {
        await session();
        const start = Date.now();
        killApp("b");
        const ended = await sharer.until(`!!document.querySelector(".session-code")`, 60).then(() => true, () => false);
        const gone = !bar().window;
        const told = await toast(sharer, "Lost the connection", 5);
        check("17 the helper's app killed during a session", ended && gone && told, `the sharer ended ${seconds(start)} s later, bar gone ${gone}, ${await toasts(sharer)}`);
        await startCopies();
    }],
    ["the sharer's app killed during a session", async () => {
        await session();
        const start = Date.now();
        killApp("a");
        const ended = await helperOff(60);
        const told = await toast(helper, "Lost the connection", 5);
        check("18 the sharer's app killed during a session", ended && told, `the helper ended ${seconds(start)} s later, ${await toasts(helper)}`);
        await startCopies();
    }],
    ["the sharer's page crashes during a session", async () => {
        await session();
        const start = Date.now();
        // Only What This Case Logged
        const logStart = sharerLog().length;
        killRenderer("a");
        await wait(3000);
        await reconnect();
        const fresh = await code(30).then(() => true, () => false);
        const quiet = !sharerLog().slice(logStart).includes("Said ");
        const gone = !bar().window;
        const ended = await helperOff(60);
        const told = await toast(helper, "Lost the connection", 5);
        check("19 the sharer's page crashes during a session", fresh && quiet && gone && ended && told, `new code ${fresh}, no message ${quiet}, bar gone ${gone}, helper ended ${seconds(start)} s later, ${await toasts(helper)}`);
    }],
    ["the helper's page crashes during a session", async () => {
        await session();
        const start = Date.now();
        killRenderer("b");
        await wait(3000);
        await reconnect();
        const back = await helperOff(30);
        const quiet = (await toasts(helper)) === "";
        const ended = await sharer.until(`!!document.querySelector(".session-code")`, 60).then(() => true, () => false);
        const told = await toast(sharer, "Lost the connection", 5);
        check("20 the helper's page crashes during a session", back && quiet && ended && told, `helper back to its code ${back}, no message ${quiet}, sharer ended ${seconds(start)} s later, ${await toasts(sharer)}`);
    }],
    ["the sharer closes LetsControl during a session", async () => {
        await session();
        const start = Date.now();
        closeApp("a");
        const told = await toast(helper, "They stopped sharing", 10);
        check("21 the sharer closes LetsControl during a session", told, `${seconds(start)} s`);
        await startCopies();
    }],
    ["the helper closes LetsControl during a session", async () => {
        await session();
        const start = Date.now();
        closeApp("b");
        const told = await toast(sharer, "They disconnected", 10);
        check("22 the helper closes LetsControl during a session", told, `${seconds(start)} s`);
        await startCopies();
    }],
    ["the sharer closes LetsControl while asked", async () => {
        await enter((await code()).replace(/ /g, ""));
        await asked();
        closeApp("a");
        const told = await toast(helper, "They closed LetsControl before answering", 15);
        check("23 the sharer closes LetsControl while asked", told, await toasts(helper));
        await startCopies();
    }],
    ["a second start shows the first window", async () => {
        const before = ps(`(Get-Process LetsControl.Desktop).Count`);
        ps(`[E.U]::ShowWindow((Get-Process -Id ${sandboxProcess("a")}).MainWindowHandle, 6) | Out-Null`);
        ps(`$env:LETSCONTROL_ROOT = "$env:TEMP\\LetsControl Tests\\sandbox-a"; Start-Process "${path.join(root, "LetsControl.Desktop", "bin", "Debug", "net11.0-windows", "LetsControl.Desktop.exe")}"`);
        await wait(4000);
        const after = ps(`(Get-Process LetsControl.Desktop).Count`);
        const shown = ps(`[E.U]::IsIconic((Get-Process -Id ${sandboxProcess("a")}).MainWindowHandle)`) === "False";
        check("24 a second start shows the first window", before === after && shown, `copies ${before} -> ${after}, restored ${shown}`);
    }],
    ["the question brings a minimised window forward", async () => {
        ps(`[E.U]::ShowWindow((Get-Process -Id ${sandboxProcess("a")}).MainWindowHandle, 6) | Out-Null`);
        await wait(800);
        await enter((await code()).replace(/ /g, ""));
        await asked();
        await wait(800);
        const restored = ps(`[E.U]::IsIconic((Get-Process -Id ${sandboxProcess("a")}).MainWindowHandle)`) === "False";
        await answer("Deny");
        await toast(helper, "chose not to");
        check("25 the question brings a minimised window forward", restored, `restored ${restored}`);
    }],
    ["six sessions in a row", async () => {
        const memory = () => Number(ps(`[int]((Get-Process -Id ${sandboxProcess("a")}).WorkingSet64 / 1MB)`));
        const before = memory();
        const times = [];
        for (let round = 0; round < 6; round++) {
            const start = Date.now();
            const ok = await session();
            times.push(ok ? seconds(start) : "failed");
            await helper.evaluate(`[...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Disconnect").click()`);
            await helperOff(15);
            await wait(8000);
        }
        const after = memory();
        check("26 six sessions in a row", !times.includes("failed"), `seconds to live ${times.join(", ")}, sharer memory ${before} -> ${after} MB`);
    }],
    ["the code copied", async () => {
        // Only With Clipboard History, Which Puts Theirs Back Whole
        if (ps(`(Get-ItemProperty HKCU:\\Software\\Microsoft\\Clipboard -ErrorAction SilentlyContinue).EnableClipboardHistory`) !== "1") return console.log("SKIP 27 the code copied (clipboard history is off)");
        const shown = await code();
        await sharer.evaluate(`[...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Copy Code").click()`);
        await wait(800);
        const copied = ps(`Get-Clipboard -Raw`);
        execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Restore-Clipboard.ps1")]);
        check("27 the code copied", copied === shown.replace(/ /g, "") && (await toast(sharer, "Copied", 5)), `${copied}, theirs put back`);
    }],
];

await startRelay();
await startCopies();
for (const [index, [name, run]] of cases.entries()) {
    if (index + 1 < Number(first)) continue;
    try {
        await run();
    } catch (error) {
        check(`${index + 1} ${name}`, false, String(error?.message ?? error).slice(0, 300));
        await startCopies().catch(() => {});
    }
}
await stopRelay();
fs.writeFileSync(path.join(folder, "edges.txt"), results.join("\n"));
console.log(`${results.filter((each) => each.startsWith("PASS")).length} of ${results.length} passed`);
sharer?.close();
helper?.close();
process.exit(0);
