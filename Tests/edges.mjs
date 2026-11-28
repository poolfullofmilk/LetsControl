// Edge Cases Beyond The Scenario Test, On A Local Relay
import { connect } from "./cdp.mjs";
import { execFile, execFileSync, spawn } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { promisify } from "node:util";

const tests = path.dirname(new URL(import.meta.url).pathname.slice(1));
const root = path.resolve(tests, "..");
const [folder = path.join(os.tmpdir(), "LetsControl Tests", "edges"), first = "1", last = "99"] = process.argv.slice(2);
const skipped = (process.env.SKIP ?? "").split(",").filter(Boolean).map(Number);
fs.mkdirSync(folder, { recursive: true });
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const run = promisify(execFile);
const results = [];
const check = (name, ok, detail = "") => {
    const line = `${ok ? "PASS" : "FAIL"} ${name}${detail ? ` (${detail})` : ""}`;
    results.push(line);
    console.log(line);
};

// Windows Calls Through Hidden PowerShell, Per Monitor Aware
const prelude = `Add-Type -Namespace E -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v); [DllImport("user32.dll")] public static extern bool GetCursorPos(out System.Drawing.Point p); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int k); [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, System.UIntPtr e); [DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int c); [DllImport("user32.dll")] public static extern bool IsIconic(System.IntPtr h); public delegate bool EnumProc(System.IntPtr w, System.IntPtr s); [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc c, System.IntPtr s); [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr w, out uint p); public struct R { public int Left, Top, Right, Bottom; } [DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr w, out R r); [DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr w); [DllImport("user32.dll")] public static extern System.IntPtr GetWindowLongPtrW(System.IntPtr w, int i); [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(System.IntPtr w, System.Text.StringBuilder s, int n); [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(System.IntPtr w, System.Text.StringBuilder s, int n); [DllImport("user32.dll")] public static extern bool PostMessageW(System.IntPtr w, uint m, System.IntPtr a, System.IntPtr b); [DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow(); [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, System.UIntPtr e); [DllImport("user32.dll")] public static extern System.IntPtr WindowFromPoint(System.Drawing.Point p); [DllImport("user32.dll")] public static extern System.IntPtr GetAncestor(System.IntPtr w, uint f);' -ReferencedAssemblies System.Drawing; [E.U]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null; `;
const ps = (script) => execFileSync("powershell", ["-NoProfile", "-Command", prelude + script], { windowsHide: true }).toString().trim();
const cursor = () => ps(`$p = New-Object System.Drawing.Point; [E.U]::GetCursorPos([ref]$p) | Out-Null; "$($p.X),$($p.Y)"`);
const shiftDown = () => Number(ps(`[E.U]::GetAsyncKeyState(16)`)) < 0;

// Clicks Jump Straight To Their Spot, Never Crossing Another Screen
const click = (x, y) => execFileSync("powershell", ["-NoProfile", "-File", path.join(tests, "Demo", "Move-Pointer.ps1"), "-X", String(x), "-Y", String(y), "-Click", "-Jump"], { windowsHide: true });

// A Click Carrying The Helper's Marker, As If Theirs
const markedClick = (x, y) => ps(`[E.U]::SetCursorPos(${x}, ${y}) | Out-Null; Start-Sleep -Milliseconds 150; [E.U]::mouse_event(2, 0, 0, 0, [System.UIntPtr]::new(0x4C435254)); Start-Sleep -Milliseconds 60; [E.U]::mouse_event(4, 0, 0, 0, [System.UIntPtr]::new(0x4C435254))`);

// The Sharer's Own Hand On The Mouse, Moving Nowhere
const sharerTouch = () => ps(`[E.U]::mouse_event(1, 0, 0, 0, [System.UIntPtr]::Zero)`);

// Small Moves On The Shared Screen, So Its Picture Changes
const jiggle = (screen) => ps(`foreach ($step in 0..9) { [E.U]::SetCursorPos(${screen.left + 300} + $step * 8, ${screen.top + 400}) | Out-Null; Start-Sleep -Milliseconds 60 }`);
const bar = () => JSON.parse(execFileSync("powershell", ["-NoProfile", "-File", path.join(tests, "Read-Bar.ps1")], { windowsHide: true }).toString().trim() || "{}");
const barButton = (name) => (bar().buttons ?? []).find((each) => each.name === name);
const barSays = (text) => (bar().texts ?? []).some((each) => each.name === text);
const barLit = (name) => barButton(name)?.status ?? "";
const card = () => JSON.parse(execFileSync("powershell", ["-NoProfile", "-File", path.join(tests, "Read-Bar.ps1"), "-Title", "LetsControl Question"], { windowsHide: true }).toString().trim() || "{}");

// A Sandbox's App And Renderers, Found By Its Profile
const sandboxProcess = (letter) => ps(`$browser = Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*sandbox-${letter}\\LocalAppData*' -and $_.CommandLine -notlike '*--type=*' } | Select-Object -First 1; if ($browser) { $browser.ParentProcessId }`);
const killApp = (letter) => ps(`Stop-Process -Id ${sandboxProcess(letter)} -Force`);
const closeApp = (letter) => ps(`(Get-Process -Id ${sandboxProcess(letter)}).CloseMainWindow() | Out-Null`);
const killRenderer = (letter) => ps(`Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*sandbox-${letter}\\LocalAppData*' -and $_.CommandLine -like '*--type=renderer*' -and $_.CommandLine -notlike '*--extension-process*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }`);

// Every Window The Sharer's App Owns, Hidden Ones Too
const sharerWindows = () => {
    const found = ps(`$id = ${sandboxProcess("a")}; $script:found = @(); [E.U]::EnumWindows({ param($w, $s) $p = 0; [E.U]::GetWindowThreadProcessId($w, [ref]$p) | Out-Null; if ($p -eq $id) { $r = New-Object E.U+R; [E.U]::GetWindowRect($w, [ref]$r) | Out-Null; $c = New-Object System.Text.StringBuilder 256; [E.U]::GetClassNameW($w, $c, 256) | Out-Null; $t = New-Object System.Text.StringBuilder 256; [E.U]::GetWindowTextW($w, $t, 256) | Out-Null; $script:found += [ordered]@{ handle = [int64]$w; left = $r.Left; top = $r.Top; width = $r.Right - $r.Left; height = $r.Bottom - $r.Top; visible = [E.U]::IsWindowVisible($w); style = [int64][E.U]::GetWindowLongPtrW($w, -20); kind = $c.ToString(); title = $t.ToString() } }; return $true }, [System.IntPtr]::Zero) | Out-Null; ConvertTo-Json @($script:found) -Compress`);
    return found ? [JSON.parse(found)].flat() : [];
};
const dotWindow = () => sharerWindows().find((each) => each.visible && each.title === "LetsControl Pointer");
const barWindow = () => sharerWindows().find((each) => each.visible && each.title === "LetsControl" && each.width < 1000 && each.height < 300);
const cardWindow = () => sharerWindows().find((each) => each.visible && each.title === "LetsControl Question");

// The Sandbox's Network Frozen A While, Its App Running On
const freeze = (letter, seconds) =>
    run(
        "powershell",
        [
            "-NoProfile",
            "-Command",
            `Add-Type -Namespace N -Name T -MemberDefinition '[DllImport("ntdll.dll")] public static extern int NtSuspendProcess(System.IntPtr h); [DllImport("ntdll.dll")] public static extern int NtResumeProcess(System.IntPtr h);'; $service = Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*sandbox-${letter}\\LocalAppData*' -and $_.CommandLine -like '*network.mojom.NetworkService*' } | Select-Object -First 1; $process = Get-Process -Id $service.ProcessId; [N.T]::NtSuspendProcess($process.Handle) | Out-Null; try { Start-Sleep -Milliseconds ${seconds * 1000} } finally { [N.T]::NtResumeProcess($process.Handle) | Out-Null }; "froze $($service.ProcessId)"`,
        ],
        { windowsHide: true }
    );

// The Local Relay, Stopped And Started At Will
const relayFile = path.join(root, "LetsControl.Relay", "bin", "Debug", "net11.0", "LetsControl.Relay.dll");
let relay = null;
const startRelay = async (extra = []) => {
    relay = spawn("dotnet", [relayFile, "--urls", "http://localhost:5080", ...extra], { stdio: "ignore", windowsHide: true });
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

// Both Copies On The Local Relay, Shared Screen, Over DevTools
let sharer = null;
let helper = null;
const startCopies = async (extra = "") => {
    sharer?.close();
    helper?.close();
    execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", `& '${path.join(tests, "Start-Copies.ps1")}' -NoBuild -SameScreen -Screen '${process.env.SCREEN ?? "Screen 1"}' -Server ws://localhost:5080 ${extra}`], { windowsHide: true });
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

// The Question Ignores Yes Half A Second, Deny Never Waits
const answer = async (button) => {
    if (button !== "Deny") await wait(600);
    return sharer.clickText(".mud-dialog button", button);
};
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
const sharerFrames = () => sharer.evaluate("letsControl.stats().then((each) => each?.frames ?? 0)");
const switchControl = () => sharer.evaluate(`document.querySelectorAll(".mud-switch input")[0].click()`);
const switchPause = () => sharer.evaluate(`document.querySelectorAll(".mud-switch input")[1].click()`);
const chip = () => helper.evaluate(`document.querySelector(".header-row .mud-chip")?.innerText.trim()`);
const chipIs = (text) => helper.until(`document.querySelector(".header-row .mud-chip")?.innerText.trim() === ${JSON.stringify(text)}`, 10).then(() => true, () => false);
const helperButton = (label) => helper.evaluate(`(() => { const button = [...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === ${JSON.stringify(label)}); if (!button) return null; button.click(); return !button.disabled; })()`);
const notice = () => helper.evaluate(`document.querySelector(".remote")?.dataset.notice ?? "none"`);
const logOf = (letter) => {
    const logs = path.join(os.tmpdir(), "LetsControl Tests", `sandbox-${letter}`, "Documents", "LetsControl Debug", "Logs");
    return fs.readFileSync(path.join(logs, fs.readdirSync(logs).sort().at(-1)), "utf8");
};
const sharerLog = () => logOf("a");
const helperLog = () => logOf("b");
const seconds = (start) => ((Date.now() - start) / 1000).toFixed(1);

// The Shared Screen From The Sharer's Log, Spots On It
const sharedScreen = () => {
    const line = sharerLog().split(/\r?\n/).filter((each) => each.includes("Shared screen:")).at(-1);
    const [, left, top, width, height] = line.match(/Left = (-?\d+), Top = (-?\d+), Width = (\d+), Height = (\d+)/).map(Number);
    return { left, top, width, height };
};
const pixelOf = (screen, shareX, shareY) => [Math.round(screen.left + shareX * (screen.width - 1)), Math.round(screen.top + shareY * (screen.height - 1))];
const near = (spot, [x, y], slack = 2) => {
    const [atX, atY] = String(spot).split(",").map(Number);
    return Math.abs(atX - x) <= slack && Math.abs(atY - y) <= slack;
};

// The Helper's Pointer At A Share Of Their Picture
const pointAt = async (shareX, shareY, type = "mouseMoved") => {
    const box = await helper.evaluate(`(() => { const r = document.getElementById("remote-screen").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; })()`);
    await helper.send("Input.dispatchMouseEvent", { type, x: box.x + box.w * shareX, y: box.y + box.h * shareY, button: type === "mouseMoved" ? "none" : "left", clickCount: 1 });
    await wait(500);
};

// What The Helper's Page Would Send, Kept Instead Of Typed
const muzzle = () =>
    helper.evaluate(`(() => { window.__sent = []; window.__send = RTCDataChannel.prototype.send; RTCDataChannel.prototype.send = function (data) { const message = JSON.parse(data); if (message.kind === "key" || message.kind === "text") return void window.__sent.push(message); return window.__send.call(this, data); }; return true; })()`);
const unmuzzle = () => helper.evaluate(`(() => { RTCDataChannel.prototype.send = window.__send; return window.__sent; })()`);

// The Process Holding The Foreground, And The Helper's Window
const foreground = () => ps(`$p = 0; [E.U]::GetWindowThreadProcessId([E.U]::GetForegroundWindow(), [ref]$p) | Out-Null; (Get-Process -Id $p).ProcessName`);
const helperWindow = () => ps(`$r = New-Object E.U+R; [E.U]::GetWindowRect((Get-Process -Id ${sandboxProcess("b")}).MainWindowHandle, [ref]$r) | Out-Null; "$($r.Left),$($r.Top),$($r.Right),$($r.Bottom)"`).split(",").map(Number);

// The Test's Own Text Box, Clear Of The Helper's Window
const typistDone = path.join(folder, "typist.done");
const typistBox = () => {
    const screen = sharedScreen();
    return { left: screen.left + Math.round(screen.width * 0.1), top: screen.top + Math.round(screen.height * 0.2), width: Math.round(screen.width * 0.35), height: Math.round(screen.height * 0.2) };
};
const typist = () => {
    const box = typistBox();
    fs.rmSync(typistDone, { force: true });
    return run("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Catch-Typing.ps1"), "-Left", String(box.left), "-Top", String(box.top), "-Width", String(box.width), "-Height", String(box.height), "-Seconds", "60", "-Done", typistDone], { windowsHide: true });
};
typist.finish = async (typing) => {
    fs.writeFileSync(typistDone, "");
    return JSON.parse((await typing).stdout.trim());
};

// The Helper Clicks Into The Box Through Their Picture
const clickTypist = async () => {
    const screen = sharedScreen();
    const box = typistBox();
    const [shareX, shareY] = [(box.left + box.width / 2 - screen.left) / (screen.width - 1), (box.top + box.height / 2 - screen.top) / (screen.height - 1)];
    await pointAt(shareX, shareY, "mousePressed");
    await pointAt(shareX, shareY, "mouseReleased");
};

// The Title Of The Window Under A Screen Pixel
const windowAt = (x, y) => ps(`$t = New-Object System.Text.StringBuilder 256; [E.U]::GetWindowTextW([E.U]::GetAncestor([E.U]::WindowFromPoint((New-Object System.Drawing.Point(${Math.round(x)}, ${Math.round(y)}))), 2), $t, 256) | Out-Null; $t.ToString()`);

// Forged As If From Their Page, Riding On Ask
const forge = (...messages) =>
    helper.evaluate(`(() => { const send = RTCDataChannel.prototype.send; RTCDataChannel.prototype.send = function (data) { RTCDataChannel.prototype.send = send; send.call(this, data); for (const each of ${JSON.stringify(messages)}) send.call(this, JSON.stringify(each)); }; letsControl.ask(); return true; })()`);

// Nothing Typed Unless The Box Holds The Foreground
const guard = () => {
    const title = ps(`$t = New-Object System.Text.StringBuilder 256; [E.U]::GetWindowTextW([E.U]::GetForegroundWindow(), $t, 256) | Out-Null; $t.ToString()`);
    if (title !== "LetsControl Typing Test") throw new Error(`the test box is not in front (${title}), nothing typed`);
};
const typeText = async (text) => {
    await helperButton("Type Text");
    await helper.until(`!!document.querySelector(".mud-dialog textarea")`, 10);
    await helper.evaluate(`document.querySelector(".mud-dialog textarea").focus()`);
    await helper.send("Input.insertText", { text });
    await wait(400);
    guard();
    await helper.clickText(".mud-dialog button", "Type");
    await wait(1500);
};
const press = async (code) => {
    if (code !== "Escape") guard();
    await helper.evaluate(`document.querySelector(".remote").focus()`);
    await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", code });
    await helper.send("Input.dispatchKeyEvent", { type: "keyUp", code });
    await wait(300);
};
const home = cursor();
const goHome = () => {
    const [x, y] = home.split(",");
    ps(`[E.U]::SetCursorPos(${x}, ${y}) | Out-Null`);
};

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
        jiggle(sharedScreen());
        await wait(5000);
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
        const helperSaw = await notice();
        const keep = (asking.buttons ?? []).find((each) => each.name === "Keep Sharing");
        if (keep) click(keep.x, keep.y);
        await wait(1500);
        const back = barSays("View Only") && !!barButton("Allow Control") && !barLit("Allow Control");
        const helperAfter = await notice();
        check(
            "12 keep sharing asked and kept",
            !!keep && keep.status === "Sharing stops in a minute" && back && helperSaw === "asking" && helperAfter === "none",
            `asked ${JSON.stringify(keep)}, helper saw ${helperSaw} then ${helperAfter}`
        );
    }],
    ["keep sharing unanswered", async () => {
        const start = Date.now();
        const told = await toast(sharer, "Sharing stopped, nobody said to keep going", 30);
        const helperTold = await toast(helper, "Sharing stopped, nobody said to keep going", 10);
        const gone = !bar().window;
        check("13 keep sharing unanswered", told && helperTold && gone, `${seconds(start)} s, bar gone ${gone}, ${await toasts(helper)}`);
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
        await chipIs("In Control");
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
        const helperStart = helperLog().length;
        killRenderer("a");
        await wait(3000);
        await reconnect();
        const fresh = await code(30).then(() => true, () => false);
        const quiet = !sharerLog().slice(logStart).includes("Said ");
        const gone = !bar().window;
        const ended = await helperOff(60);
        const told = helperLog().slice(helperStart).includes('Said "They stopped sharing"');
        check("19 the sharer's page crashes during a session", fresh && quiet && gone && ended && told, `new code ${fresh}, no message ${quiet}, bar gone ${gone}, helper ended within ${seconds(start)} s, told ${told}`);
    }],
    ["the helper's page crashes during a session", async () => {
        await session();
        const start = Date.now();
        const sharerStart = sharerLog().length;
        killRenderer("b");
        await wait(3000);
        await reconnect();
        const back = await helperOff(30);
        const quiet = (await toasts(helper)) === "";
        const ended = await sharer.until(`!!document.querySelector(".session-code")`, 60).then(() => true, () => false);
        const told = sharerLog().slice(sharerStart).includes('Said "They disconnected"');
        check("20 the helper's page crashes during a session", back && quiet && ended && told, `helper back to its code ${back}, no message ${quiet}, sharer ended within ${seconds(start)} s, told ${told}`);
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
        ps(`$env:LETSCONTROL_ROOT = "$env:TEMP\\LetsControl Tests\\sandbox-a"; $env:LETSCONTROL_QUIET = "1"; Start-Process "${path.join(root, "LetsControl.Desktop", "bin", "Debug", "net11.0-windows", "LetsControl.Desktop.exe")}"`);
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
        // Six By Default, More For A Soak
        for (let round = 0; round < Number(process.env.ROUNDS ?? 6); round++) {
            const start = Date.now();
            const ok = await session();
            times.push(ok ? seconds(start) : "failed");
            await helper.evaluate(`[...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Disconnect").click()`);
            await helperOff(15);
            await wait(8000);
        }
        const after = memory();
        check(`26 ${times.length} sessions in a row`, !times.includes("failed"), `seconds to live ${times.join(", ")}, sharer memory ${before} -> ${after} MB`);
    }],
    ["the code copied", async () => {
        // Only With Clipboard History, Which Puts Theirs Back Whole
        if (ps(`(Get-ItemProperty HKCU:\\Software\\Microsoft\\Clipboard -ErrorAction SilentlyContinue).EnableClipboardHistory`) !== "1") return console.log("SKIP 27 the code copied (clipboard history is off)");
        const shown = await code();
        await sharer.evaluate(`[...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Copy Code").click()`);
        await wait(800);
        const copied = ps(`Get-Clipboard -Raw`);
        execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Restore-Clipboard.ps1")], { windowsHide: true });
        check("27 the code copied", copied === shown.replace(/ /g, "") && (await toast(sharer, "Copied", 5)), `${copied}, theirs put back`);
    }],
    ["paused, nothing leaves and nothing they send unpauses", async () => {
        await session("Allow Control");
        await wait(1500);
        const screen = sharedScreen();
        await switchPause();
        const paused = await helper.until(`document.querySelector(".remote")?.dataset.notice === "paused" && document.querySelector(".remote").hasAttribute("data-paused")`, 10).then(() => true, () => false);
        const before = await sharerFrames();
        jiggle(screen);
        await wait(1500);
        const during = await sharerFrames();
        const barPaused = !!barButton("Resume");

        // Their Pointer Does Nothing While Paused
        const start = cursor();
        await pointAt(0.25, 0.25);
        const still = cursor() === start;

        // Neither Fake Messages Nor A Click Of Theirs Resumes It
        await helper.evaluate(`(() => { const send = RTCDataChannel.prototype.send; RTCDataChannel.prototype.send = function (data) { RTCDataChannel.prototype.send = send; send.call(this, data); send.call(this, JSON.stringify({ kind: "status", paused: false })); send.call(this, JSON.stringify({ kind: "setPaused", paused: false })); }; letsControl.ask(); return true; })()`);
        const resume = barButton("Resume");
        if (resume) markedClick(resume.x, resume.y);
        jiggle(screen);
        await wait(1500);
        const after = await sharerFrames();
        const stillPaused = !!barButton("Resume");

        // Resumed From The Sharer's Own Page, Frames Flow Again
        await switchPause();
        const resumed = await helper.until(`!document.querySelector(".remote")?.hasAttribute("data-paused")`, 10).then(() => true, () => false);
        jiggle(screen);
        await wait(1500);
        const flowing = await sharerFrames();
        check(
            "28 paused, nothing leaves and nothing they send unpauses",
            paused && during - before <= 1 && barPaused && still && after - during <= 1 && stillPaused && resumed && flowing > after,
            `frames ${before} -> ${during} -> ${after} paused, ${flowing} resumed, cursor still ${still}, bar ${barPaused}, still paused ${stillPaused}`
        );
        await stopFromPage();
        await helperOff(10);
    }],
    ["their pointer shows while they only watch", async () => {
        await session("View Only");
        await wait(1200);
        const screen = sharedScreen();
        const start = cursor();
        const landed = [];
        for (const [shareX, shareY] of [[0.3, 0.4], [0.6, 0.2]]) {
            await pointAt(shareX, shareY);
            const dot = dotWindow();
            const [x, y] = pixelOf(screen, shareX, shareY);
            landed.push(dot ? `${dot.left + dot.width / 2 - x},${dot.top + dot.height / 2 - y}` : "none");
        }
        const still = cursor() === start;
        const close = landed.every((each) => each !== "none" && each.split(",").every((value) => Math.abs(Number(value)) <= 3));
        check("29 their pointer shows while they only watch", close && still, `dot off by ${landed.join(" and ")}, cursor still ${still}`);
    }],
    ["asking for control shows on the bar", async () => {
        const pressed = await helperButton("Ask for Control");
        await wait(800);
        const asking = barLit("Allow Control") === "They are asking for control";
        const waits = (await helper.evaluate(`[...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Ask for Control")?.disabled`)) === true;
        await switchControl();
        const given = await chipIs("In Control");
        await wait(600);
        const after = barSays("In Control") && !barLit("Take Back Control");
        check("30 asking for control shows on the bar", pressed && asking && waits && given && after, `asked ${asking}, button waits ${waits}, given ${given}`);
    }],
    ["actual size scrolls their whole screen", async () => {
        await switchControl();
        await chipIs("View Only");
        await helperButton("Actual Size");
        await wait(800);
        const sized = await helper.evaluate(`(() => { const video = document.getElementById("remote-screen"); const box = video.parentElement; return { actual: box.hasAttribute("data-actual"), width: Math.round(video.getBoundingClientRect().width), want: Math.round(video.videoWidth / devicePixelRatio), scrolls: box.scrollWidth > box.clientWidth || box.scrollHeight > box.clientHeight, reachable: video.getBoundingClientRect().left >= box.getBoundingClientRect().left - 1 && video.getBoundingClientRect().top >= box.getBoundingClientRect().top - 1 && box.scrollWidth >= Math.round(video.getBoundingClientRect().width) }; })()`);
        await helper.evaluate(`document.querySelector(".remote").scrollTo(160, 90)`);
        await wait(300);

        // Scrolled, The Dot Still Lands Where They Point
        const visible = await helper.evaluate(`(() => { const video = document.getElementById("remote-screen").getBoundingClientRect(); const box = document.querySelector(".remote").getBoundingClientRect(); const x = (Math.max(video.left, box.left) + Math.min(video.right, box.right)) / 2; const y = (Math.max(video.top, box.top) + Math.min(video.bottom, box.bottom)) / 2; return { x, y, shareX: (x - video.left) / video.width, shareY: (y - video.top) / video.height }; })()`);
        await helper.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: visible.x, y: visible.y });
        await wait(500);
        const dot = dotWindow();
        const [x, y] = pixelOf(sharedScreen(), visible.shareX, visible.shareY);
        const lands = !!dot && Math.abs(dot.left + dot.width / 2 - x) <= 4 && Math.abs(dot.top + dot.height / 2 - y) <= 4;
        await helperButton("Fit to Window");
        await wait(600);
        const fitted = await helper.evaluate(`!document.querySelector(".remote").hasAttribute("data-actual") && document.getElementById("remote-screen").style.width === ""`);
        check("31 actual size scrolls their whole screen", sized.actual && Math.abs(sized.width - sized.want) <= 1 && sized.scrolls && sized.reachable && lands && fitted, `${JSON.stringify(sized)}, dot lands ${lands}, fitted again ${fitted}`);
    }],
    ["typed text leaves the helper's page as sent", async () => {
        await switchControl();
        await chipIs("In Control");
        const logStart = sharerLog().length;
        await muzzle();
        await helperButton("Type Text");
        await helper.until(`!!document.querySelector(".mud-dialog textarea")`, 10);
        await helper.evaluate(`document.querySelector(".mud-dialog textarea").focus()`);
        await helper.send("Input.insertText", { text: "Hello there" });
        await wait(400);
        await helper.clickText(".mud-dialog button", "Type");
        await wait(800);
        const sent = await unmuzzle();
        const text = sent.find((each) => each.kind === "text")?.text;
        const typedThere = sharerLog().slice(logStart).includes("Typed ");
        const picture = await helper.until(`[...document.querySelectorAll(".mud-chip")].map((each) => each.innerText.trim()).find((each) => each.includes("×"))`, 5).catch(() => "none");
        check("32 typed text leaves the helper's page as sent", text === "Hello there" && !typedThere && /^\d+ × \d+ · /.test(picture ?? ""), `text ${text}, typed on the sharer ${typedThere}, picture chip ${picture}`);
    }],
    ["a click of theirs never presses the bar", async () => {
        sharerTouch();
        await wait(1200);
        const stop = barButton("Stop Sharing");
        markedClick(stop.x, stop.y);
        await wait(1500);
        const stillLive = !!bar().window && !!(await chip());
        check("33 a click of theirs never presses the bar", stillLive, `still sharing ${stillLive}`);
    }],
    ["the bar lets their click through to what lies beneath", async () => {
        // Under The Bar, The Test's Own Window, Taking No Focus
        const under = barWindow();
        const catching = run("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Catch-Click.ps1"), "-Left", String(under.left), "-Top", String(under.top), "-Width", String(under.width), "-Height", String(under.height), "-Seconds", "10"], { windowsHide: true });
        await wait(2500);
        const screen = sharedScreen();
        const pause = barButton("Pause");
        const [shareX, shareY] = [(pause.x - screen.left) / (screen.width - 1), (pause.y - screen.top) / (screen.height - 1)];
        await pointAt(shareX, shareY);
        const solidUnderTheirPointer = (barWindow()?.style & 0x20) === 0;
        await pointAt(shareX, shareY, "mousePressed");
        await pointAt(shareX, shareY, "mouseReleased");
        const caught = (await catching).stdout.trim();
        const notPaused = !barButton("Resume");
        const solidAfter = (barWindow()?.style & 0x20) === 0;
        check("34 the bar lets their click through to what lies beneath", solidUnderTheirPointer && caught !== "none" && notPaused && solidAfter, `solid while they hover ${solidUnderTheirPointer}, beneath got ${caught}, bar untouched ${notPaused}, solid after ${solidAfter}`);
    }],
    ["your own mouse comes first", async () => {
        const screen = sharedScreen();
        await wait(1200);
        sharerTouch();
        await pointAt(0.25, 0.25);
        const held = !near(cursor(), pixelOf(screen, 0.25, 0.25));
        let landed = false;
        for (let attempt = 0; attempt < 4 && !landed; attempt++) {
            await wait(1300);
            await pointAt(0.25, 0.25);
            landed = near(cursor(), pixelOf(screen, 0.25, 0.25));
        }
        check("35 your own mouse comes first", held && landed, `held back right after yours ${held}, landed a second later ${landed}`);
    }],
    ["a display change moves clicks with it", async () => {
        const before = (sharerLog().match(/Shared screen:/g) ?? []).length;
        const events = sharerWindows().find((each) => each.kind.startsWith(".NET-BroadcastEventWindow"));
        if (events) ps(`[E.U]::PostMessageW([System.IntPtr]${events.handle}, 0x7E, [System.IntPtr]32, [System.IntPtr]((1080 -shl 16) -bor 1920)) | Out-Null`);
        await wait(2500);
        const after = (sharerLog().match(/Shared screen:/g) ?? []).length;
        check("36 a display change moves clicks with it", !!events && after === before + 1, `measured ${before} -> ${after} times`);
    }],
    ["why their picture stopped, said over it", async () => {
        const shown = [];
        for (const each of ["locked", "prompt", "asking", null]) {
            await sharer.evaluate(`letsControl.setNotice(${JSON.stringify(each)})`);
            await wait(400);
            shown.push(await notice());
        }
        const text = await helper.evaluate(`(() => { const box = document.querySelector(".remote"); box.dataset.notice = "locked"; const said = getComputedStyle(box, "::after").content; delete box.dataset.notice; return said; })()`);
        check("37 why their picture stopped, said over it", shown.join() === "locked,prompt,asking,none" && text.includes("Waiting for Them to Unlock"), `${shown.join()} ${text}`);
        await stopFromPage();
        await helperOff(10);
    }],
    ["a silent join gives a new code, never the offline panel", async () => {
        const shown = await code();
        const socket = new WebSocket(`ws://localhost:5080/join/${shown.replace(/ /g, "").slice(0, 3)}`, { headers: { "LetsControl-Version": "1.0.0" } });
        await new Promise((resolve) => (socket.onopen = socket.onerror = resolve));
        const start = Date.now();
        let offline = false;
        let next = null;
        while (Date.now() - start < 45000 && !next) {
            offline ||= await sharer.evaluate(`document.body.innerText.includes("Could not reach the server")`);
            next = await newCode(shown, 1);
        }
        const told = await toast(sharer, "Someone entered a wrong code", 5);
        socket.close();
        check("38 a silent join gives a new code, never the offline panel", !!next && told && !offline, `new code after ${seconds(start)} s, offline panel ${offline}`);
    }],
    ["an outdated copy is told to update", async () => {
        await stopRelay();
        await startRelay(["--Update:Latest=9.9"]);
        await startCopies();
        const sharerTold = await sharer.until(`document.body.innerText.includes("Update LetsControl")`, 30).then(() => true, () => false);
        await helper.clickText("a.mud-nav-link", "Take Control");
        const helperTold = await helper.until(`document.body.innerText.includes("Update LetsControl") && !document.querySelector("input")`, 30).then(() => true, () => false);
        await sharer.shot(`${folder}/39-outdated-sharer.png`);
        await stopRelay();
        await startRelay();
        await startCopies();
        check("39 an outdated copy is told to update", sharerTold && helperTold, `sharer ${sharerTold}, helper ${helperTold}`);
    }],
    ["a frozen network comes back on its own", async () => {
        await session("View Only");
        await wait(2000);
        const screen = sharedScreen();
        const logs = { a: sharerLog().length, b: helperLog().length };
        const start = Date.now();
        const freezing = freeze("a", 24);
        const lost = await helper.until(`document.querySelector(".remote")?.dataset.notice === "lost"`, 30).then(() => true, () => false);

        // The Sharer Knows Meanwhile, Its Bar's Dot Amber
        let barTold = false;
        for (let tries = 0; tries < 10 && !barTold; tries++) {
            barTold = sharerLog().slice(logs.a).includes("Lost The Picture's Link, Reconnecting");
            if (!barTold) await wait(1000);
        }
        await freezing;
        const back = await helper.until(`document.querySelector(".remote") && !document.querySelector(".remote").dataset.notice`, 60).then(() => true, () => false);
        let barBack = false;
        for (let tries = 0; tries < 15 && !barBack; tries++) {
            barBack = sharerLog().slice(logs.a).includes("Got The Picture's Link Back");
            if (!barBack) await wait(1000);
        }
        const framesBefore = await frames();
        jiggle(screen);
        await wait(2000);
        const framesAfter = await frames();
        const resumed = [sharerLog().slice(logs.a), helperLog().slice(logs.b)].map((each) => each.includes("Resumed The Session"));
        const stillLive = await helper.evaluate(`!!document.getElementById("remote-screen")`);
        check("40 a frozen network comes back on its own", lost && barTold && back && barBack && stillLive && framesAfter > framesBefore, `lost ${lost}, bar reconnecting ${barTold}, back ${back} after ${seconds(start)} s, bar back ${barBack}, resumed sharer ${resumed[0]} helper ${resumed[1]}, frames ${framesBefore} -> ${framesAfter}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["a dropped link lets go of held keys", async () => {
        await session("Allow Control");
        await wait(1500);
        await helper.evaluate(`document.querySelector(".remote").focus()`);
        await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", code: "ShiftLeft", key: "Shift", windowsVirtualKeyCode: 16 });
        await wait(500);
        const held = shiftDown();
        const freezing = freeze("b", 9);
        let released = false;
        for (let waited = 0; waited < 16 && !released; waited++) {
            await wait(500);
            released = !shiftDown();
        }
        await freezing;
        await helper.send("Input.dispatchKeyEvent", { type: "keyUp", code: "ShiftLeft", key: "Shift", windowsVirtualKeyCode: 16 });
        const healed = await helper.until(`document.querySelector(".remote") && !document.querySelector(".remote").dataset.notice`, 60).then(() => true, () => false);
        check("41 a dropped link lets go of held keys", held && released && healed, `held ${held}, let go while dropped ${released}, healed ${healed}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["typed text and keys reach a text box on their screen", async () => {
        await session("Allow Control");
        await wait(1500);
        const typing = typist();
        await wait(2500);
        await clickTypist();
        await typeText("Hello there, ünïcödé €\nLine two\tTabbed");
        for (const code of ["KeyX", "Backspace", "KeyY"]) await press(code);
        await wait(800);
        const { text, closed } = await typist.finish(typing);
        const want = "Hello there, ünïcödé €\r\nLine two\tTabbedy";
        check("42 typed text and keys reach a text box on their screen", text === want && !closed, `got ${JSON.stringify(text)}`);
    }],
    ["every key on the helper's keyboard goes to their PC", async () => {
        // A Real Click On Its Title Bar Brings It Forward
        const [left, top] = helperWindow();
        const [titleX, titleY] = [left + 160, top + 28];
        const under = windowAt(titleX, titleY);
        if (under !== "LetsControl") throw new Error(`the helper's title bar is not under the pointer (${under}), nothing pressed`);
        click(titleX, titleY);
        await wait(600);
        await helper.evaluate(`document.querySelector(".remote").focus()`);
        await wait(600);
        await muzzle();

        // Real Keys, Only While The Helper's Window Is In Front
        const helperId = sandboxProcess("b");
        const inFront = () => ps(`$p = 0; [E.U]::GetWindowThreadProcessId([E.U]::GetForegroundWindow(), [ref]$p) | Out-Null; $p`) === String(helperId);
        const keys = { win: [0x5b, 0x5b, 1], alt: [0x12, 0x38, 0], tab: [0x09, 0x0f, 0], f4: [0x73, 0x3e, 0], a: [0x41, 0x1e, 0] };
        for (const chord of [["win"], ["alt", "tab"], ["alt", "f4"], ["a"]]) {
            if (!inFront()) throw new Error("the helper's window is not in front, nothing pressed");
            const downs = chord.map((name) => `[E.U]::keybd_event(${keys[name][0]}, ${keys[name][1]}, ${keys[name][2]}, [System.UIntPtr]::Zero);`);
            const ups = [...chord].reverse().map((name) => `[E.U]::keybd_event(${keys[name][0]}, ${keys[name][1]}, ${keys[name][2] | 2}, [System.UIntPtr]::Zero);`);
            ps(`${downs.join(" ")} Start-Sleep -Milliseconds 60; ${ups.join(" ")}`);
            await wait(600);
        }
        const front = inFront();
        const open = await helper.evaluate(`!!document.getElementById("remote-screen")`);
        const sent = (await unmuzzle()).filter((each) => each.kind === "key").map((each) => `${each.code}${each.down ? "+" : "-"}`).join(" ");
        const want = "MetaLeft+ MetaLeft- AltLeft+ Tab+ Tab- AltLeft- AltLeft+ F4+ F4- AltLeft- KeyA+ KeyA-";
        goHome();
        check("43 every key on the helper's keyboard goes to their PC", sent === want && front && open, `sent ${sent}, helper still in front ${front}, still open ${open}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["a real resolution change moves clicks and the frame with it", async () => {
        await session("Allow Control");
        await wait(1500);
        const before = sharedScreen();

        // Only The Shared Monitor Changes, Smaller In Its Own Shape
        const device = sharerLog().split(/\r?\n/).filter((each) => each.includes("Shared screen:")).at(-1).match(/Device = (\S+),/)[1];
        const smaller = before.width > before.height ? [1920, 1080] : [1080, 1920];
        const measured = [];
        try {
            for (const [width, height] of [smaller, [0, 0]]) {
                const resolution = path.join(tests, "Set-Resolution.ps1");
                execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", resolution, "-Device", device, ...(width ? ["-Width", String(width), "-Height", String(height)] : ["-Reset"])], { windowsHide: true });
                await wait(4000);
                const screen = sharedScreen();
                const frame = sharerWindows().find((each) => each.visible && each.title === "LetsControl Frame");
                const fits = !!frame && frame.left === screen.left && frame.top === screen.top && frame.width === screen.width && frame.height === screen.height;

                // Spots Left Of The Helper's Window, Wherever Windows Moved It
                let lands = true;
                for (const [shareX, shareY] of [[0.15, 0.2], [0.3, 0.6]]) {
                    await pointAt(shareX, shareY);
                    lands &&= near(cursor(), pixelOf(screen, shareX, shareY));
                }
                measured.push({ size: `${screen.width} x ${screen.height}`, fits, lands });
            }
        } finally {
            execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Set-Resolution.ps1"), "-Reset"], { windowsHide: true });
            goHome();
        }
        const ok = measured.length === 2 && measured[0].size === `${smaller[0]} x ${smaller[1]}` && measured[1].size === `${before.width} x ${before.height}` && measured.every((each) => each.fits && each.lands);
        check("44 a real resolution change moves clicks and the frame with it", ok, JSON.stringify(measured));
        await stopFromPage();
        await helperOff(15);
    }],
    ["Alt+F4 in the helper's window keeps it open", async () => {
        await session();
        await wait(1500);

        // A Real Click On Its Title Bar, Then Its Picture
        const [left, top, right, bottom] = helperWindow();
        const results = [];
        for (const [x, y] of [[left + 160, top + 28], [(left + right) / 2, (top + bottom) / 2]]) {
            click(Math.round(x), Math.round(y));
            await wait(600);
            const focused = foreground() === "LetsControl.Desktop";
            ps(`[E.U]::keybd_event(0x12, 0, 0, [System.UIntPtr]::Zero); [E.U]::keybd_event(0x73, 0, 0, [System.UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [E.U]::keybd_event(0x73, 0, 2, [System.UIntPtr]::Zero); [E.U]::keybd_event(0x12, 0, 2, [System.UIntPtr]::Zero)`);
            await wait(2000);
            const open = !!(await helper.evaluate(`!!document.getElementById("remote-screen")`).catch(() => false));
            results.push({ focused, open });
        }
        goHome();
        check("45 Alt+F4 in the helper's window keeps it open", results.every((each) => each.focused && each.open), `title bar ${JSON.stringify(results[0])}, picture ${JSON.stringify(results[1])}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["every mouse button and a double click land as sent", async () => {
        await session("Allow Control");
        await wait(1500);
        const box = typistBox();
        const catching = run("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Catch-Click.ps1"), "-Left", String(box.left), "-Top", String(box.top), "-Width", String(box.width), "-Height", String(box.height), "-Seconds", "12", "-All"], { windowsHide: true });
        await wait(2500);

        // Pressed Only On The Test's Own Window
        const [x, y] = [box.left + box.width / 2, box.top + box.height / 2];
        const under = windowAt(x, y);
        if (under !== "LetsControl Click Test") throw new Error(`the click test is not there (${under}), nothing pressed`);
        const screen = sharedScreen();
        const picture = await helper.evaluate(`(() => { const r = document.getElementById("remote-screen").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; })()`);
        const point = { x: picture.x + (picture.w * (x - screen.left)) / (screen.width - 1), y: picture.y + (picture.h * (y - screen.top)) / (screen.height - 1) };
        const pressAt = async (button, clickCount = 1) => {
            await helper.send("Input.dispatchMouseEvent", { type: "mousePressed", ...point, button, clickCount });
            await helper.send("Input.dispatchMouseEvent", { type: "mouseReleased", ...point, button, clickCount });
        };
        for (const button of ["left", "right", "middle"]) {
            await pressAt(button);
            await wait(800);
        }
        await pressAt("left");
        await wait(60);
        await pressAt("left", 2);
        const presses = (await catching).stdout.trim();
        const kinds = presses.split("; ").map((each) => each.replace(/ \d+,\d+$/, ""));
        const spots = presses.split("; ").map((each) => each.match(/(\d+),(\d+)$/)?.slice(1).map(Number) ?? [0, 0]);
        const centred = spots.every(([atX, atY]) => Math.abs(atX - box.width / 2) <= 2 && Math.abs(atY - box.height / 2) <= 2);
        check("46 every mouse button and a double click land as sent", kinds.join() === "Left,Right,Middle,Left,Left Double" && centred, presses);
    }],
    ["a drag through their picture selects text", async () => {
        const typing = typist();
        await wait(2500);
        await clickTypist();
        const line = "drag across this line of text";
        await typeText(line);

        // From The Line's Start Along Its First Line
        const screen = sharedScreen();
        const box = typistBox();
        const shareOf = (px, py) => [(px - screen.left) / (screen.width - 1), (py - screen.top) / (screen.height - 1)];
        const [startX, startY] = shareOf(box.left + 14, box.top + 58);
        const [endX, endY] = shareOf(box.left + Math.round(box.width * 0.4), box.top + 58);
        await pointAt(startX, startY, "mousePressed");
        for (let step = 1; step <= 5; step++) await pointAt(startX + ((endX - startX) * step) / 5, endY);
        await pointAt(endX, endY, "mouseReleased");
        const { selected } = await typist.finish(typing);
        check("47 a drag through their picture selects text", selected?.length >= 5 && line.includes(selected), `selected ${JSON.stringify(selected)}`);
    }],
    ["nothing they send lands while paused or only watching", async () => {
        const typing = typist();
        await wait(2500);
        await clickTypist();
        guard();
        const forged = [{ kind: "text", text: "sent" }, { kind: "key", code: "KeyQ", down: true }, { kind: "key", code: "KeyQ", down: false }];
        await switchPause();
        await helper.until(`document.querySelector(".remote")?.dataset.notice === "paused"`, 10);
        await forge(...forged);
        await wait(1200);
        await switchPause();
        await wait(800);
        await switchControl();
        await chipIs("View Only");
        await forge(...forged);
        await wait(1200);
        await switchControl();
        await chipIs("In Control");
        await wait(1200);
        await clickTypist();
        await typeText("after");
        const { text } = await typist.finish(typing);
        check("48 nothing they send lands while paused or only watching", text === "after", `the box reads ${JSON.stringify(text)}`);
    }],
    ["typed text stops at 2000 characters", async () => {
        const typing = typist();
        await wait(2500);
        await clickTypist();
        guard();
        await forge({ kind: "text", text: "y".repeat(2500) });
        await wait(5000);
        const { text } = await typist.finish(typing);
        check("49 typed text stops at 2000 characters", text?.length === 2000, `${text?.length} characters arrived`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["a second network drop in one session resumes too", async () => {
        await session();
        await wait(1500);
        const logs = { a: sharerLog().length, b: helperLog().length };
        const backs = [];
        for (const letter of ["a", "b"]) {
            const freezing = freeze(letter, 20);
            const lost = await helper.until(`document.querySelector(".remote")?.dataset.notice === "lost"`, 25).then(() => true, () => false);
            await freezing;
            const back = await helper.until(`document.querySelector(".remote") && !document.querySelector(".remote").dataset.notice`, 45).then(() => true, () => false);
            backs.push(lost && back);
            await wait(2000);
        }
        const resumed = [sharerLog().slice(logs.a), helperLog().slice(logs.b)].map((each) => (each.match(/Resumed The Session/g) ?? []).length);
        const stillLive = await helper.evaluate(`!!document.getElementById("remote-screen")`);
        check("50 a second network drop in one session resumes too", backs.every(Boolean) && stillLive, `sharer frozen then back ${backs[0]}, helper frozen then back ${backs[1]}, resumed sharer ${resumed[0]} helper ${resumed[1]} times`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["closing LetsControl while the picture is down says so at once", async () => {
        await session();
        await wait(1500);
        const freezing = freeze("a", 25);
        const lost = await helper.until(`document.querySelector(".remote")?.dataset.notice === "lost"`, 25).then(() => true, () => false);
        await wait(2000);
        const start = Date.now();
        closeApp("a");
        const told = await toast(helper, "They stopped sharing", 30);
        const took = seconds(start);
        await freezing.catch(() => {});
        check("51 closing LetsControl while the picture is down says so at once", lost && told && Number(took) < 5, `told ${told} ${took} s after the close, ${await toasts(helper)}`);
        await startCopies();
    }],
    ["neither page can be left during a session", async () => {
        await session();
        await wait(1500);
        await sharer.clickText("a.mud-nav-link", "Take Control");
        await wait(1500);
        const sharerStays = (await sharer.evaluate(`location.pathname`)) === "/" && !!barWindow();
        const helperMenu = await helper.evaluate(`document.querySelectorAll("a.mud-nav-link").length`);
        const stillLive = await helper.evaluate(`!!document.getElementById("remote-screen")`);
        check("52 neither page can be left during a session", sharerStays && helperMenu === 0 && stillLive, `sharer stays ${sharerStays}, helper links ${helperMenu}, still live ${stillLive}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["control switched ten times ends where it was left", async () => {
        await session("Allow Control");
        await wait(1500);
        for (let flip = 0; flip < 10; flip++) {
            await switchControl();
            await wait(80);
        }
        const helperSees = await chipIs("In Control");
        await wait(1000);
        const barSees = barSays("In Control") && !barSays("View Only");
        const pageSees = await sharer.evaluate(`document.querySelectorAll(".mud-switch input")[0].checked`);
        check("53 control switched ten times ends where it was left", helperSees && barSees && pageSees, `helper ${helperSees}, bar ${barSees}, switch ${pageSees}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["the helper's window minimised and back shows the picture again", async () => {
        await session();
        await wait(1500);
        const handle = ps(`(Get-Process -Id ${sandboxProcess("b")}).MainWindowHandle`);
        ps(`[E.U]::ShowWindow([System.IntPtr]${handle}, 6) | Out-Null`);
        jiggle(sharedScreen());
        await wait(4000);
        const stillLive = await helper.evaluate(`!!document.getElementById("remote-screen")`);
        ps(`[E.U]::ShowWindow([System.IntPtr]${handle}, 4) | Out-Null`);
        await wait(1500);
        const before = await frames();
        jiggle(sharedScreen());
        await wait(2000);
        const after = await frames();
        goHome();
        check("54 the helper's window minimised and back shows the picture again", stillLive && after > before, `live while minimised ${stillLive}, frames ${before} -> ${after}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["Connect pressed twice joins once", async () => {
        const shown = await code();
        const logStart = helperLog().length;
        await type(shown.replace(/ /g, ""));
        await helper.evaluate(`(() => { const button = [...document.querySelectorAll("button")].find((each) => each.innerText.includes("Connect")); button.click(); button.click(); return true; })()`);
        const reached = await asked();
        await answer("Deny");
        const told = await toast(helper, "They chose not to share their screen");
        await wait(1500);
        const said = await toasts(helper);
        const joins = (helperLog().slice(logStart).match(/Entered A Wrong Code|Nobody is waiting/g) ?? []).length;
        check("55 Connect pressed twice joins once", reached && told && !said.includes("Nobody is waiting") && joins === 0, said);
    }],
    ["Enter in the code field and Connect at once join once", async () => {
        const shown = await code();
        await type(shown.replace(/ /g, ""));
        await helper.evaluate(`(() => { const input = document.querySelector("input"); input.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true })); [...document.querySelectorAll("button")].find((each) => each.innerText.includes("Connect")).click(); return true; })()`);
        const reached = await asked();
        await answer("Deny");
        await toast(helper, "They chose not to share their screen");
        await wait(1500);
        const said = await toasts(helper);
        check("56 Enter in the code field and Connect at once join once", reached && !said.includes("Nobody is waiting"), said);
    }],
    ["the question card calls the sharer", async () => {
        await enter((await code()).replace(/ /g, ""));
        const reached = await asked();
        await wait(800);
        const shown = !!cardWindow();
        await answer("Deny");
        await wait(800);
        const goneOnAnswer = !cardWindow();

        // Asked Again, Open Brings The Window Forward
        await enter((await code()).replace(/ /g, ""));
        await asked();
        await wait(800);
        const open = (card().buttons ?? []).find((each) => each.name === "Open");
        const under = open ? windowAt(open.x, open.y) : "";
        if (under !== "LetsControl Question") throw new Error(`the card is not under the pointer (${under}), nothing clicked`);
        click(open.x, open.y);
        await wait(1000);
        const front = foreground();
        const goneOnOpen = !cardWindow();
        const stillAsked = await asked(2);
        await answer("Deny");
        goHome();
        check("57 the question card calls the sharer", reached && shown && goneOnAnswer && front === "LetsControl.Desktop" && goneOnOpen && stillAsked, `shown ${shown}, gone once answered ${goneOnAnswer}, Open brought ${front} forward, gone ${goneOnOpen}, question still up ${stillAsked}`);
    }],
    ["the bar moves to the corner and back", async () => {
        await session("View Only");
        await wait(1500);
        const screen = sharedScreen();
        const middle = bar().window?.left;
        const move = () => barButton("Move to the Corner") ?? barButton("Move to the Middle");

        // Their Marked Click Never Moves It
        markedClick(move().x, move().y);
        await wait(800);
        const stayed = bar().window?.left === middle;
        click(move().x, move().y);
        await wait(800);
        const cornered = bar().window;
        const saved = () => JSON.parse(fs.readFileSync(path.join(os.tmpdir(), "LetsControl Tests", "sandbox-a", "AppData", "LetsControl Debug", "settings.json"), "utf8")).BarInCorner;
        const savedCorner = saved();
        await stopFromPage();
        await helperOff(15);

        // The Next Session Starts Where It Was Left
        await session("View Only");
        await wait(1500);
        const kept = bar().window?.left === cornered.left;
        click(move().x, move().y);
        await wait(800);
        const back = bar().window?.left === middle && saved() === false;
        goHome();
        check("58 the bar moves to the corner and back", stayed && cornered.left < screen.left + 10 && savedCorner && kept && back, `middle at ${middle}, marked click stayed ${stayed}, corner at ${cornered.left} on a screen from ${screen.left}, saved ${savedCorner}, kept next session ${kept}, back ${back}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["control changed while the link is down reaches the helper", async () => {
        await session("Allow Control");
        await wait(1500);
        const freezing = freeze("b", 9);
        await wait(5000);
        await switchControl();
        await freezing;
        const healed = await helper.until(`document.querySelector(".remote") && !document.querySelector(".remote").dataset.notice`, 60).then(() => true, () => false);
        const told = await chipIs("View Only");
        const said = sharerLog().includes("Got The Picture's Link Back");
        check("59 control changed while the link is down reaches the helper", healed && told, `healed ${healed}, helper reads ${await chip()}, sharer told again ${said}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["nothing moves while texts change", async () => {
        await session("View Only");
        await wait(1000);

        // Where Everything Sits But The Chips That Change Themselves
        const layout = async () => {
            const read = bar();
            const shared = Object.fromEntries((read.buttons ?? []).map((each, index) => [`bar button ${index}`, `${each.x},${each.y}`]));
            for (const text of read.texts ?? []) {
                if (["View Only", "In Control"].includes(text.name)) shared["bar mode left"] = `${Math.round(text.x - text.width / 2)}`;
            }
            const page = await helper.evaluate(`Object.fromEntries([...document.querySelectorAll(".header-row > *, .mud-appbar .mud-icon-button")].filter((each) => !each.matches(".picture-chip, .flex-grow-1") && !each.querySelector(".picture-chip")).map((each, index) => { const r = each.getBoundingClientRect(); return ["page " + (each.getAttribute("aria-label") ?? each.className.split(" ")[0]) + " " + index, Math.round(r.left * 4) / 4 + "," + Math.round(r.top * 4) / 4]; }))`);
            return { window: read.window ? `${read.window.left},${read.window.top},${read.window.width},${read.window.height}` : "none", ...shared, ...page };
        };
        const first = await layout();
        const moved = new Set();
        const seen = new Set();
        const steps = { 4: switchControl, 8: switchPause, 12: switchPause, 16: switchControl, 20: () => helperButton("Ask for Control"), 26: switchControl, 30: switchControl, 34: () => freeze("a", 8) };
        const start = Date.now();
        while (Date.now() - start < 75000) {
            const second = Math.floor((Date.now() - start) / 1000);
            if (steps[second]) {
                const step = steps[second];
                delete steps[second];
                step();
            }
            const now = await layout();
            // Read Through UI Automation, Edges Round Either Way
            for (const [name, place] of Object.entries(now)) if (first[name] !== place && !(name.endsWith("left") && Math.abs(Number(first[name]) - Number(place)) <= 1)) moved.add(`${name} ${first[name]} -> ${place}`);
            for (const text of bar().texts ?? []) seen.add(text.name.replace(/\d+/g, "#"));
            await wait(700);
        }
        check("60 nothing moves while texts change", moved.size === 0, `${moved.size ? [...moved].slice(0, 6).join("; ") : "every position held"}, the bar read ${[...seen].join(" | ")}`);
        await stopFromPage();
        await helperOff(15);
    }],
    ["the bar rises over a window brought to the front", async () => {
        await session("View Only");
        await wait(1500);

        // A Topmost Test Box Over The Bar, Reaching Below It
        const place = bar().window;
        const button = barButton("Stop Sharing");
        const box = { left: place.left, top: place.top, width: place.width, height: place.height + 200 };
        fs.rmSync(typistDone, { force: true });
        const typing = run("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Catch-Typing.ps1"), "-Left", String(box.left), "-Top", String(box.top), "-Width", String(box.width), "-Height", String(box.height), "-Seconds", "40", "-Done", typistDone], { windowsHide: true });
        await wait(2500);
        const [boxX, boxY] = [box.left + 40, box.top + box.height - 40];
        const [helperLeft, helperTop] = helperWindow();
        const results = [];
        for (const pause of [1300, 1650, 1950]) {
            // Each Click Only On The Test's Own Windows
            const under = windowAt(boxX, boxY);
            if (under !== "LetsControl Typing Test") throw new Error(`the test box is not under the pointer (${under}), nothing clicked`);
            click(boxX, boxY);
            await wait(200);
            results.push(windowAt(button.x, button.y));
            if (windowAt(helperLeft + 160, helperTop + 28) === "LetsControl") click(helperLeft + 160, helperTop + 28);
            await wait(pause);
        }
        fs.writeFileSync(typistDone, "");
        await typing.catch(() => null);
        goHome();
        check("61 the bar rises over a window brought to the front", results.every((each) => each === "LetsControl"), `on top 200 ms after each click: ${results.join(", ")}`);
        await stopFromPage();
        await helperOff(15);
    }],
];

try {
    await startRelay();
    await startCopies();
    for (const [index, [name, runCase]] of cases.entries()) {
        const number = index + 1;
        if (number < Number(first) || number > Number(last) || skipped.includes(number)) continue;
        try {
            await runCase();
        } catch (error) {
            check(`${number} ${name}`, false, String(error?.message ?? error).slice(0, 300));
            await startCopies().catch(() => {});
        }
    }
} finally {
    await stopRelay();
    goHome();
}

fs.writeFileSync(path.join(folder, "edges.txt"), results.join("\n"));
console.log(`${results.filter((each) => each.startsWith("PASS")).length} of ${results.length} passed`);
sharer?.close();
helper?.close();
process.exit(0);
