// Grouped Edge Cases Beyond The Scenario Test, Local Relay
import { connect } from "./cdp.mjs";
import { execFile, execFileSync, spawn } from "node:child_process";
import { createHash } from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { promisify } from "node:util";

const tests = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(tests, "..");
const work = path.join(os.tmpdir(), "LetsControl Tests");
const [folder = path.join(work, "edges"), first = "1", last = "99"] = process.argv.slice(2);
const skipped = (process.env.SKIP ?? "").split(",").filter(Boolean).map(Number);
fs.mkdirSync(folder, { recursive: true });
fs.mkdirSync(work, { recursive: true });
const wait = (milliseconds) => new Promise((resolve) => setTimeout(resolve, milliseconds));
const run = promisify(execFile);
const passes = (promise) => promise.then(() => true, () => false);
const seconds = (start) => ((Date.now() - start) / 1000).toFixed(1);

// Every Check Numbered Within Its Group, Timed Since The Last
const results = [];
let current = { number: 0, checks: 0, passed: 0, start: Date.now(), last: Date.now() };
const check = (name, ok, detail = "") => {
    current.checks++;
    if (ok) current.passed++;
    const line = `${ok ? "PASS" : "FAIL"} ${current.number}.${current.checks} ${name}${detail ? ` (${detail})` : ""} [${seconds(current.last)} s]`;
    current.last = Date.now();
    results.push(line);
    console.log(line);
};

// A Value Polled Until Truthy Or Out Of Time
const poll = async (read, limit = 10) => {
    const end = Date.now() + limit * 1000;
    for (;;) {
        const value = await read();
        if (value || Date.now() > end) return value;
        await wait(200);
    }
};

// Windows Calls Through Hidden PowerShell, Per Monitor Aware
const definition = `[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v); [DllImport("user32.dll")] public static extern bool GetCursorPos(out System.Drawing.Point p); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int k); [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, System.UIntPtr e); [DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int c); [DllImport("user32.dll")] public static extern bool MoveWindow(System.IntPtr h, int x, int y, int w, int t, bool r); [DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr h, System.IntPtr a, int x, int y, int w, int t, uint f); [DllImport("user32.dll")] public static extern bool IsIconic(System.IntPtr h); public delegate bool EnumProc(System.IntPtr w, System.IntPtr s); [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc c, System.IntPtr s); [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr w, out uint p); public struct R { public int Left, Top, Right, Bottom; } [DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr w, out R r); [DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr w); [DllImport("user32.dll")] public static extern System.IntPtr GetWindowLongPtrW(System.IntPtr w, int i); [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(System.IntPtr w, System.Text.StringBuilder s, int n); [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(System.IntPtr w, System.Text.StringBuilder s, int n); [DllImport("user32.dll")] public static extern bool PostMessageW(System.IntPtr w, uint m, System.IntPtr a, System.IntPtr b); [DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow(); [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, System.UIntPtr e); [DllImport("user32.dll")] public static extern System.IntPtr WindowFromPoint(System.Drawing.Point p); [DllImport("user32.dll")] public static extern System.IntPtr GetAncestor(System.IntPtr w, uint f); [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindowW(string c, string t); [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindowExW(System.IntPtr p, System.IntPtr a, string c, string t); [DllImport("user32.dll")] public static extern System.IntPtr SendMessageW(System.IntPtr w, uint m, System.IntPtr a, System.IntPtr b); [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] public static extern System.IntPtr SendTextW(System.IntPtr w, uint m, System.IntPtr a, System.Text.StringBuilder b); [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] public static extern System.IntPtr SetTextW(System.IntPtr w, uint m, System.IntPtr a, string b);`;
const inline = `Add-Type -Namespace E -Name U -MemberDefinition '${definition}' -ReferencedAssemblies System.Drawing`;
const awareness = `; [E.U]::SetProcessDpiAwarenessContext([System.IntPtr](-4)) | Out-Null; `;

// Compiled Once Into A File, Else Every Call Compiles
const typesFile = path.join(work, `Edges-${createHash("sha1").update(definition).digest("hex").slice(0, 12)}.dll`);
let prelude = inline + awareness;
try {
    if (!fs.existsSync(typesFile)) execFileSync("powershell", ["-NoProfile", "-Command", `${inline} -OutputAssembly '${typesFile}'`], { windowsHide: true });
    const loaded = `Add-Type -AssemblyName System.Drawing; Add-Type -Path '${typesFile}'${awareness}`;
    execFileSync("powershell", ["-NoProfile", "-Command", `${loaded}[E.U]::GetForegroundWindow() | Out-Null`], { windowsHide: true });
    prelude = loaded;
} catch {
    fs.rmSync(typesFile, { force: true });
}
const ps = (script) => execFileSync("powershell", ["-NoProfile", "-Command", prelude + script], { windowsHide: true }).toString().trim();
const cursor = () => ps(`$p = New-Object System.Drawing.Point; [E.U]::GetCursorPos([ref]$p) | Out-Null; "$($p.X),$($p.Y)"`);
const shiftDown = () => Number(ps(`[E.U]::GetAsyncKeyState(16)`)) < 0;

// Clicks Jump Straight To Their Spot, Never Crossing Another Screen
const click = (x, y) => execFileSync("powershell", ["-NoProfile", "-File", path.join(tests, "Demo", "Move-Pointer.ps1"), "-X", String(Math.round(x)), "-Y", String(Math.round(y)), "-Click", "-Jump"], { windowsHide: true });

// The Title Of The Window Under A Screen Pixel
const windowAt = (x, y) => ps(`$t = New-Object System.Text.StringBuilder 256; [E.U]::GetWindowTextW([E.U]::GetAncestor([E.U]::WindowFromPoint((New-Object System.Drawing.Point(${Math.round(x)}, ${Math.round(y)}))), 2), $t, 256) | Out-Null; $t.ToString()`);

// A Real Click Only Where The Test's Own Window Is
const clickOn = (x, y, title) => {
    const under = windowAt(x, y);
    if (under !== title) throw new Error(`${title} is not under the pointer (${under}), nothing clicked`);
    click(x, y);
};
const windowShown = (title) => ps(`[E.U]::IsWindowVisible([E.U]::FindWindowW([NullString]::Value, '${title}'))`) === "True";
const awaitWindow = async (title) => {
    if (!(await poll(() => windowShown(title), 15))) throw new Error(`${title} never showed`);
};

// A Click Carrying The Helper's Marker, As If Theirs
const markedClick = (x, y) => ps(`[E.U]::SetCursorPos(${x}, ${y}) | Out-Null; Start-Sleep -Milliseconds 150; [E.U]::mouse_event(2, 0, 0, 0, [System.UIntPtr]::new(0x4C435254)); Start-Sleep -Milliseconds 60; [E.U]::mouse_event(4, 0, 0, 0, [System.UIntPtr]::new(0x4C435254))`);

// The Sharer's Own Hand On The Mouse, Moving Nowhere
const sharerTouch = () => ps(`[E.U]::mouse_event(1, 0, 0, 0, [System.UIntPtr]::Zero)`);

// A Flashing Box And Moves, The Cursor Alone Sends Nothing
const jiggle = (screen) => {
    run("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Blink.ps1"), "-Left", String(screen.left + 300), "-Top", String(screen.top + 460)], { windowsHide: true }).catch(() => null);
    ps(`foreach ($step in 0..9) { [E.U]::SetCursorPos(${screen.left + 300} + $step * 8, ${screen.top + 400}) | Out-Null; Start-Sleep -Milliseconds 60 }`);
};
const bar = () => JSON.parse(execFileSync("powershell", ["-NoProfile", "-File", path.join(tests, "Read-Bar.ps1")], { windowsHide: true }).toString().trim() || "{}");
const barButton = (name) => (bar().buttons ?? []).find((each) => each.name === name);
const barSays = (text) => (bar().texts ?? []).some((each) => each.name === text);
const barLit = (name) => barButton(name)?.status ?? "";
const card = () => JSON.parse(execFileSync("powershell", ["-NoProfile", "-File", path.join(tests, "Read-Bar.ps1"), "-Title", "LetsControl Question"], { windowsHide: true }).toString().trim() || "{}");

// A Real Click On One Of The Bar's Buttons
const clickBar = (name) => {
    const button = barButton(name);
    if (!button) throw new Error(`the bar has no ${name}`);
    clickOn(button.x, button.y, "LetsControl");
};

// A Sandbox's App And Renderers, Found By Its Profile
const sandboxProcess = (letter) => ps(`$browser = Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*sandbox-${letter}\\LocalAppData*' -and $_.CommandLine -notlike '*--type=*' } | Select-Object -First 1; if ($browser) { $browser.ParentProcessId }`);
const killApp = (letter) => ps(`Stop-Process -Id ${sandboxProcess(letter)} -Force`);
const closeApp = (letter) => ps(`(Get-Process -Id ${sandboxProcess(letter)}).CloseMainWindow() | Out-Null`);
const killRenderer = (letter) => ps(`Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*sandbox-${letter}\\LocalAppData*' -and $_.CommandLine -like '*--type=renderer*' -and $_.CommandLine -notlike '*--extension-process*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }`);
const mainWindow = (letter) => ps(`(Get-Process -Id ${sandboxProcess(letter)}).MainWindowHandle`);
const minimised = (letter) => ps(`[E.U]::IsIconic([System.IntPtr]${mainWindow(letter)})`) === "True";
const minimise = (letter) => ps(`[E.U]::ShowWindow([System.IntPtr]${mainWindow(letter)}, 6) | Out-Null`);
const restore = (letter) => ps(`[E.U]::ShowWindow([System.IntPtr]${mainWindow(letter)}, 9) | Out-Null`);
const windowRect = (letter) => ps(`$r = New-Object E.U+R; [E.U]::GetWindowRect([System.IntPtr]${mainWindow(letter)}, [ref]$r) | Out-Null; "$($r.Left),$($r.Top),$($r.Right),$($r.Bottom)"`).split(",").map(Number);
// Above Every Window Or Back Among Them, Never Taking Focus
const keepOnTop = (letter, onTop) => ps(`[E.U]::SetWindowPos([System.IntPtr]${mainWindow(letter)}, [System.IntPtr](${onTop ? -1 : -2}), 0, 0, 0, 0, 0x13) | Out-Null`);
const moveWindow = (letter, [left, top, right, bottom]) => ps(`[E.U]::MoveWindow([System.IntPtr]${mainWindow(letter)}, ${left}, ${top}, ${right - left}, ${bottom - top}, $true) | Out-Null`);

// Every Window The Sharer's App Owns, Hidden Ones Too
const sharerWindows = () => {
    const found = ps(`$id = ${sandboxProcess("a")}; $script:found = @(); [E.U]::EnumWindows({ param($w, $s) $p = 0; [E.U]::GetWindowThreadProcessId($w, [ref]$p) | Out-Null; if ($p -eq $id) { $r = New-Object E.U+R; [E.U]::GetWindowRect($w, [ref]$r) | Out-Null; $c = New-Object System.Text.StringBuilder 256; [E.U]::GetClassNameW($w, $c, 256) | Out-Null; $t = New-Object System.Text.StringBuilder 256; [E.U]::GetWindowTextW($w, $t, 256) | Out-Null; $script:found += [ordered]@{ handle = [int64]$w; left = $r.Left; top = $r.Top; width = $r.Right - $r.Left; height = $r.Bottom - $r.Top; visible = [E.U]::IsWindowVisible($w); style = [int64][E.U]::GetWindowLongPtrW($w, -20); kind = $c.ToString(); title = $t.ToString() } }; return $true }, [System.IntPtr]::Zero) | Out-Null; ConvertTo-Json @($script:found) -Compress`);
    return found ? [JSON.parse(found)].flat() : [];
};
const dotWindow = () => sharerWindows().find((each) => each.visible && each.title === "LetsControl Pointer");
const barWindow = () => sharerWindows().find((each) => each.visible && each.title === "LetsControl" && each.width < 1000 && each.height < 300);
const cardWindow = () => sharerWindows().find((each) => each.visible && each.title === "LetsControl Question");

// The Sandbox's Network Frozen A While, Thawed Early On Request
const freeze = (letter, limit) => {
    const thawFile = path.join(folder, `thaw-${letter}-${Date.now()}`);
    const freezing = run(
        "powershell",
        [
            "-NoProfile",
            "-Command",
            `Add-Type -Namespace N -Name T -MemberDefinition '[DllImport("ntdll.dll")] public static extern int NtSuspendProcess(System.IntPtr h); [DllImport("ntdll.dll")] public static extern int NtResumeProcess(System.IntPtr h);'; $service = Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*sandbox-${letter}\\LocalAppData*' -and $_.CommandLine -like '*network.mojom.NetworkService*' } | Select-Object -First 1; $process = Get-Process -Id $service.ProcessId; [N.T]::NtSuspendProcess($process.Handle) | Out-Null; $end = (Get-Date).AddSeconds(${limit}); try { while ((Get-Date) -lt $end -and -not (Test-Path '${thawFile}')) { Start-Sleep -Milliseconds 100 } } finally { [N.T]::NtResumeProcess($process.Handle) | Out-Null }; "froze $($service.ProcessId)"`,
        ],
        { windowsHide: true }
    );
    freezing.catch(() => {});
    freezing.thaw = () => fs.writeFileSync(thawFile, "");
    return freezing;
};

// The Relay Allows Ten Joins A Minute, One Kept Spare
let joins = [];
let joinCount = 0;
const joinSlot = async (count = 1) => {
    for (;;) {
        joins = joins.filter((time) => Date.now() - time < 61000);
        if (joins.length + count <= 9) break;
        const waiting = 61000 - (Date.now() - joins[0]);
        console.log(`waiting ${(waiting / 1000).toFixed(0)} s for the join limit`);
        await wait(waiting);
    }
    joins.push(...Array(count).fill(Date.now()));
    joinCount += count;
};

// The Local Relay, Stopped And Started At Will
const relayFile = path.join(root, "LetsControl.Relay", "bin", "Debug", "net11.0", "LetsControl.Relay.dll");
let relay = null;
let relayNormal = false;
const relayUp = () => fetch("http://localhost:5080/").then((reply) => reply.ok, () => false);
const startRelay = async (extra = []) => {
    relay = spawn("dotnet", [relayFile, "--urls", "http://localhost:5080", ...extra], { stdio: "ignore", windowsHide: true });
    joins = [];
    relayNormal = extra.length === 0;
    if (!(await poll(relayUp, 15))) throw new Error("relay did not start");
};
const stopRelay = async () => {
    relay?.kill();
    relay = null;
    relayNormal = false;
    await poll(async () => !(await relayUp()), 5);
};

// Both Copies On The Local Relay, Shared Screen, Over DevTools
let sharer = null;
let helper = null;
let stale = true;
const reconnect = async () => {
    for (let tries = 0; tries < 40; tries++) {
        try {
            sharer?.close();
            helper?.close();
            sharer = await connect(9301);
            helper = await connect(9302);
            await Promise.race([Promise.all([sharer.evaluate("1"), helper.evaluate("1")]), wait(3000).then(() => Promise.reject(new Error("no answer")))]);
            return;
        } catch {
            await wait(500);
        }
    }
    throw new Error("the copies never answered over DevTools");
};
const startCopies = async (extra = "") => {
    sharer?.close();
    helper?.close();
    execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", `& '${path.join(tests, "Start-Copies.ps1")}' -NoBuild -SameScreen -Screen '${process.env.SCREEN ?? "Screen 1"}' -Server ws://localhost:5080 ${extra}`], { windowsHide: true });
    await reconnect();
    stale = false;
};

// Pages, Codes And Sessions Over DevTools
const toasts = (page) => page.evaluate(`[...document.querySelectorAll(".mud-snackbar")].map((each) => each.innerText.trim()).join(" | ")`).catch(() => "");
const toast = (page, text, limit = 15) => passes(page.until(`[...document.querySelectorAll(".mud-snackbar")].some((each) => each.innerText.includes(${JSON.stringify(text)}))`, limit));
const code = (limit = 20) => sharer.until(`document.querySelector(".session-code")?.textContent.trim()`, limit);
const digits = async () => (await code()).replace(/ /g, "");
const newCode = (old, limit = 20) => sharer.until(`(() => { const shown = document.querySelector(".session-code")?.textContent.trim(); return shown && shown !== ${JSON.stringify(old)} ? shown : null; })()`, limit).catch(() => null);
const toTake = async () => {
    if (!(await helper.evaluate(`location.pathname`)).endsWith("take")) await helper.clickText("a.mud-nav-link", "Take Control");
    await helper.until(`location.pathname.endsWith("take")`, 10);
    await helper.until(`!!document.querySelector("input") && !document.querySelector("input").disabled`, 20);
};
const type = async (text) => {
    await toTake();
    await helper.evaluate(`(() => { const input = document.querySelector("input"); input.focus(); input.select(); })()`);
    await helper.send("Input.insertText", { text });
    await helper.until(`document.querySelector("input").value.includes(${JSON.stringify(text.trim().slice(-1))})`, 3).catch(() => null);
};
const connectButton = `[...document.querySelectorAll("button")].find((each) => each.innerText.includes("Connect"))`;
const enter = async (text) => {
    await type(text);
    await joinSlot();
    await helper.until(`!!${connectButton} && !${connectButton}.disabled`, 5).catch(() => null);
    await helper.clickText("button", "Connect");
};
const asked = (limit = 30) => passes(sharer.until(`[...document.querySelectorAll(".mud-dialog button")].some((each) => each.textContent.includes("Allow Control"))`, limit));
const dialogGone = (limit = 10) => passes(sharer.until(`!document.querySelector(".mud-dialog")`, limit));

// The Question Ignores Yes Half A Second, Deny Never Waits
const answer = async (button) => {
    if (button !== "Deny") await wait(600);
    return sharer.clickText(".mud-dialog button", button);
};
const deny = async () => {
    await answer("Deny");
    return toast(helper, "They chose not to share their screen");
};
const live = (limit = 40) => passes(helper.until(`document.getElementById("remote-screen")?.hasAttribute("data-ready")`, limit));
const session = async (button = "View Only") => {
    await enter(await digits());
    if (!(await asked())) throw new Error(`the sharer was never asked, the helper read "${await toasts(helper)}" on ${await helper.evaluate("location.pathname + ' ' + (document.querySelector('input')?.value ?? '')")}, the sharer showed ${await sharer.evaluate("document.querySelector('.session-code')?.textContent ?? 'no code'")}`);
    await answer(button);
    if (!(await live())) throw new Error("the picture never came");
};
const stopFromPage = () => sharer.evaluate(`[...document.querySelectorAll("button")].find((each) => each.innerText.includes("Stop Sharing"))?.click() ?? true`);
const helperOff = (limit = 40) => passes(helper.until(`!document.getElementById("remote-screen") && !!document.querySelector("input") && !document.querySelector("input").disabled`, limit));
const endSession = async () => {
    await stopFromPage();
    await helperOff(15);
};
const sharerBack = (limit = 60) => passes(sharer.until(`!!document.querySelector(".session-code")`, limit));
const frames = () => helper.evaluate("letsControl.stats().then((each) => each?.frames ?? 0)");
const sharerFrames = () => sharer.evaluate("letsControl.stats().then((each) => each?.frames ?? 0)");
const switchControl = () => sharer.evaluate(`document.querySelectorAll(".mud-switch input")[0].click()`);
const switchPause = () => sharer.evaluate(`document.querySelectorAll(".mud-switch input")[1].click()`);
const chip = () => helper.evaluate(`document.querySelector(".header-row .mud-chip")?.innerText.trim()`);
const chipIs = (text) => passes(helper.until(`document.querySelector(".header-row .mud-chip")?.innerText.trim() === ${JSON.stringify(text)}`, 10));
const helperButton = (label) => helper.evaluate(`(() => { const button = [...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === ${JSON.stringify(label)}); if (!button) return null; button.click(); return !button.disabled; })()`);
const notice = () => helper.evaluate(`document.querySelector(".remote")?.dataset.notice ?? "none"`);
const noticeIs = (text, limit = 10) => passes(helper.until(`document.querySelector(".remote")?.dataset.notice === ${JSON.stringify(text)}`, limit));
const healed = (limit = 60) => passes(helper.until(`document.querySelector(".remote") && !document.querySelector(".remote").dataset.notice`, limit));
const stillLive = () => helper.evaluate(`!!document.getElementById("remote-screen")`).catch(() => false);

// Frames Flow Once The Shared Screen Moves
const framesFlow = async (read = frames, limit = 8) => {
    const before = await read();
    const after = await poll(async () => {
        jiggle(sharedScreen());
        const now = await read();
        return now > before ? now : 0;
    }, limit);
    return { before, after, flowing: after > before };
};

// The Newest Log Of A Sandbox
const logOf = (letter) => {
    const logs = path.join(work, `sandbox-${letter}`, "LocalAppData", "LetsControl Debug", "Logs");
    return fs.readFileSync(path.join(logs, fs.readdirSync(logs).sort().at(-1)), "utf8");
};
const sharerLog = () => logOf("a");
const helperLog = () => logOf("b");
const logged = (letter, from, text, limit = 15) => poll(() => logOf(letter).slice(from).includes(text), limit);

// The Shared Screen From The Sharer's Log, Spots On It
const sharedScreen = () => {
    const line = sharerLog().split(/\r?\n/).filter((each) => each.includes("Shared Screen:")).at(-1);
    const [, left, top, width, height] = line.match(/Left = (-?\d+), Top = (-?\d+), Width = (\d+), Height = (\d+)/).map(Number);
    return { left, top, width, height };
};
const pixelOf = (screen, shareX, shareY) => [Math.round(screen.left + shareX * (screen.width - 1)), Math.round(screen.top + shareY * (screen.height - 1))];
const shareOf = (screen, x, y) => [(x - screen.left) / (screen.width - 1), (y - screen.top) / (screen.height - 1)];
const near = (spot, [x, y], slack = 2) => {
    const [atX, atY] = String(spot).split(",").map(Number);
    return Math.abs(atX - x) <= slack && Math.abs(atY - y) <= slack;
};

// The Helper's Pointer At A Share Of Their Picture
const pointAt = async (shareX, shareY, kind = "mouseMoved") => {
    const box = await helper.evaluate(`(() => { const r = document.getElementById("remote-screen").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; })()`);
    await helper.send("Input.dispatchMouseEvent", { type: kind, x: box.x + box.w * shareX, y: box.y + box.h * shareY, button: kind === "mouseMoved" ? "none" : "left", clickCount: 1 });
    await wait(300);
};
const clickThrough = async (x, y) => {
    const [shareX, shareY] = shareOf(sharedScreen(), x, y);
    await pointAt(shareX, shareY, "mousePressed");
    await pointAt(shareX, shareY, "mouseReleased");
};

// What The Helper's Page Would Send, Kept Instead Of Typed
const muzzle = () =>
    helper.evaluate(`(() => { window.__sent = []; window.__send = RTCDataChannel.prototype.send; RTCDataChannel.prototype.send = function (data) { const message = JSON.parse(data); if (message.kind === "key" || message.kind === "text") return void window.__sent.push(message); return window.__send.call(this, data); }; return true; })()`);
const unmuzzle = () => helper.evaluate(`(() => { RTCDataChannel.prototype.send = window.__send; return window.__sent; })()`);

// Forged As If From Their Page, Riding On Ask
const forge = (...messages) =>
    helper.evaluate(`(() => { const send = RTCDataChannel.prototype.send; RTCDataChannel.prototype.send = function (data) { RTCDataChannel.prototype.send = send; send.call(this, data); for (const each of ${JSON.stringify(messages)}) send.call(this, JSON.stringify(each)); }; letsControl.ask(); return true; })()`);

// The Process Holding The Foreground, And The Helper's Window
const foreground = () => ps(`$p = 0; [E.U]::GetWindowThreadProcessId([E.U]::GetForegroundWindow(), [ref]$p) | Out-Null; (Get-Process -Id $p).ProcessName`);
const helperInFront = () => ps(`$p = 0; [E.U]::GetWindowThreadProcessId([E.U]::GetForegroundWindow(), [ref]$p) | Out-Null; $p`) === String(sandboxProcess("b"));
const helperWindow = () => ps(`$r = New-Object E.U+R; [E.U]::GetWindowRect([System.IntPtr]${mainWindow("b")}, [ref]$r) | Out-Null; "$($r.Left),$($r.Top),$($r.Right),$($r.Bottom)"`).split(",").map(Number);

// Test Boxes On The Shared Screen, Clear Of The Helper
const typingTitle = "LetsControl Typing Test";
const typistBox = () => {
    const screen = sharedScreen();
    return { left: screen.left + Math.round(screen.width * 0.1), top: screen.top + Math.round(screen.height * 0.2), width: Math.round(screen.width * 0.35), height: Math.round(screen.height * 0.2) };
};
const catcherBox = () => ({ ...typistBox(), top: sharedScreen().top + Math.round(sharedScreen().height * 0.45) });
const openBoxes = new Set();
const openBox = async (box, limit) => {
    const done = path.join(folder, `box-${Date.now()}.done`);
    const typing = run("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Catch-Typing.ps1"), "-Left", String(box.left), "-Top", String(box.top), "-Width", String(box.width), "-Height", String(box.height), "-Seconds", String(limit), "-Done", done], { windowsHide: true });
    typing.catch(() => {});
    openBoxes.add(done);
    await awaitWindow(typingTitle);
    return {
        finish: async () => {
            fs.writeFileSync(done, "");
            openBoxes.delete(done);
            return JSON.parse((await typing).stdout.trim());
        },
    };
};
const closeBoxes = () => {
    for (const done of openBoxes) fs.writeFileSync(done, "");
    openBoxes.clear();
};

// The Box Read And Emptied Without Typing, Through Its Messages
const boxEdit = `$edit = [E.U]::FindWindowExW([E.U]::FindWindowW([NullString]::Value, '${typingTitle}'), [System.IntPtr]::Zero, [NullString]::Value, [NullString]::Value)`;
const boxRead = () => {
    const read = JSON.parse(ps(`[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; ${boxEdit}; $length = [int][E.U]::SendMessageW($edit, 0x0E, [System.IntPtr]::Zero, [System.IntPtr]::Zero); $text = New-Object System.Text.StringBuilder ($length + 1); [E.U]::SendTextW($edit, 0x0D, [System.IntPtr]($length + 1), $text) | Out-Null; $selection = [int64][E.U]::SendMessageW($edit, 0xB0, [System.IntPtr]::Zero, [System.IntPtr]::Zero); ConvertTo-Json @{ text = $text.ToString(); start = $selection -band 0xFFFF; end = ($selection -shr 16) -band 0xFFFF } -Compress`));
    return { ...read, selected: read.text.slice(read.start, read.end) };
};
const boxText = () => boxRead().text;
const boxReads = (want, limit = 6) => poll(() => boxText() === want, limit);
const clearBox = () => ps(`${boxEdit}; [E.U]::SetTextW($edit, 0x0C, [System.IntPtr]::Zero, '') | Out-Null`);
const clickTypist = () => {
    const box = typistBox();
    return clickThrough(box.left + box.width / 2, box.top + box.height / 2);
};

// A Catcher Under The Bar Takes Any Click Passing Through
const underBar = async (action) => {
    const place = barWindow();
    const catching = run("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Catch-Click.ps1"), "-Left", String(place.left), "-Top", String(place.top), "-Width", String(place.width), "-Height", String(place.height), "-Seconds", "8"], { windowsHide: true });
    catching.catch(() => {});
    await awaitWindow("LetsControl Click Test");
    await action();
    return (await catching).stdout.trim();
};
const markedOnBar = (name) =>
    underBar(() => {
        const button = barButton(name);
        if (!button) throw new Error(`the bar has no ${name}`);
        if (windowAt(button.x, button.y) !== "LetsControl") throw new Error(`the bar is not under ${name}, nothing clicked`);
        markedClick(button.x, button.y);
    });

// Nothing Typed Unless The Box Holds The Foreground
const guard = () => {
    const title = ps(`$t = New-Object System.Text.StringBuilder 256; [E.U]::GetWindowTextW([E.U]::GetForegroundWindow(), $t, 256) | Out-Null; $t.ToString()`);
    if (title !== typingTitle) throw new Error(`the test box is not in front (${title}), nothing typed`);
};
// Typed Key By Key On Their Picture, Shift For Capitals
const codeOf = (character) => (character === " " ? "Space" : character === "\n" ? "Enter" : character === "\t" ? "Tab" : /\d/.test(character) ? `Digit${character}` : `Key${character.toUpperCase()}`);
const typeKeys = async (text) => {
    guard();
    await helper.evaluate(`document.querySelector(".remote").focus()`);
    for (const character of text) {
        const capital = /[A-Z]/.test(character);
        if (capital) await shift("rawKeyDown");
        await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", code: codeOf(character) });
        await helper.send("Input.dispatchKeyEvent", { type: "keyUp", code: codeOf(character) });
        if (capital) await shift("keyUp");
    }
    await wait(150);
};
const press = async (key) => {
    if (key !== "Escape") guard();
    await helper.evaluate(`document.querySelector(".remote").focus()`);
    await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", code: key });
    await helper.send("Input.dispatchKeyEvent", { type: "keyUp", code: key });
    await wait(100);
};
const shift = (kind) => helper.send("Input.dispatchKeyEvent", { type: kind, code: "ShiftLeft", key: "Shift", windowsVirtualKeyCode: 16 });
const home = cursor();
const goHome = () => {
    const [x, y] = home.split(",");
    ps(`[E.U]::SetCursorPos(${x}, ${y}) | Out-Null`);
};

// Real Keys Only While The Helper's Window Is In Front
const keys = { win: [0x5b, 0x5b, 1], alt: [0x12, 0x38, 0], tab: [0x09, 0x0f, 0], f4: [0x73, 0x3e, 0], a: [0x41, 0x1e, 0] };
const chord = (...names) => {
    if (!helperInFront()) throw new Error("the helper's window is not in front, nothing pressed");
    const downs = names.map((name) => `[E.U]::keybd_event(${keys[name][0]}, ${keys[name][1]}, ${keys[name][2]}, [System.UIntPtr]::Zero);`);
    const ups = [...names].reverse().map((name) => `[E.U]::keybd_event(${keys[name][0]}, ${keys[name][1]}, ${keys[name][2] | 2}, [System.UIntPtr]::Zero);`);
    ps(`${downs.join(" ")} Start-Sleep -Milliseconds 60; ${ups.join(" ")}`);
};
const helperToFront = async () => {
    const [left, top] = helperWindow();
    clickOn(left + 160, top + 28, "LetsControl");
    if (!(await poll(helperInFront, 3))) throw new Error("the helper's window did not come forward");
};

const groups = [
    {
        name: "relay down and back",
        own: true,
        run: async () => {
            // Offline At Start, Then Try Again
            await stopRelay();
            await startCopies();
            const offline = await passes(sharer.until(`document.body.innerText.includes("Could not reach the server")`, 25));
            await startRelay();
            const start = Date.now();
            await sharer.clickText("button", "Try Again");
            const shown = await code(10).catch(() => null);
            check("offline then try again", offline && !!shown, `offline panel ${offline}, code ${shown} ${seconds(start)} s after Try Again`);

            // The Helper Told, Then The Waiting Code Renewed
            const before = await code();
            await stopRelay();
            await type("123456789");
            await helper.until(`!!${connectButton} && !${connectButton}.disabled`, 5).catch(() => null);
            await helper.clickText("button", "Connect");
            const told = await toast(helper, "Could not reach the server", 20);
            check("helper with the relay down", told, await toasts(helper));
            await startRelay();
            const restarted = Date.now();
            const after = await newCode(before, 25);
            const offlineAgain = await sharer.evaluate(`document.body.innerText.includes("Could not reach the server")`);
            check("relay restart while waiting gives a new code", !!after, `${before} -> ${after} in ${seconds(restarted)} s, offline panel ${offlineAgain}`);

            // A Session Lives On Without The Relay
            await session();
            await stopRelay();
            const { before: framesBefore, after: framesAfter, flowing } = await framesFlow();
            const sharing = await sharer.evaluate(`document.body.innerText.includes("Sharing Your Screen")`);
            await startRelay();
            await stopFromPage();
            const stopped = await toast(helper, "They stopped sharing");
            check("relay restart during a session keeps it", sharing && flowing && stopped, `frames ${framesBefore} -> ${framesAfter} with the relay down, still sharing ${sharing}, stop reached ${stopped}`);
            await helperOff(15);
        },
    },
    {
        name: "codes without a session",
        run: async () => {
            // Dashes And Spaces
            const spaced = await digits();
            await type(`  ${spaced.slice(0, 3)}-${spaced.slice(3, 6)}-${spaced.slice(6)}  `);
            const allowed = await helper.evaluate(`!${connectButton}.disabled`);
            await joinSlot();
            await helper.clickText("button", "Connect");
            const reached = await asked();
            await deny();
            const cleared = await helper.evaluate(`document.querySelector("input").value === ""`);
            check("code with dashes and spaces", allowed && reached && cleared, `Connect enabled ${allowed}, asked ${reached}, field cleared ${cleared}`);

            // Too Few Digits, Enter Does Nothing
            await newCode(spaced);
            await type("12345678");
            const disabled = await helper.evaluate(`${connectButton}.disabled`);
            await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", key: "Enter", code: "Enter", windowsVirtualKeyCode: 13 });
            await helper.send("Input.dispatchKeyEvent", { type: "keyUp", key: "Enter", code: "Enter", windowsVirtualKeyCode: 13 });
            const notAsked = !(await asked(2));
            check("too few digits", disabled && notAsked, `Connect disabled ${disabled}, nobody asked ${notAsked}`);

            // Three Wrong Codes, Then The Right One
            let shown = await code();
            const codes = [shown];
            for (let attempt = 0; attempt < 3; attempt++) {
                const right = shown.replace(/ /g, "");
                await enter(right.slice(0, 8) + ((Number(right.at(-1)) + 1) % 10));
                await toast(helper, "Wrong code", 30);
                shown = await newCode(shown, 30);
                codes.push(shown);
            }
            await enter(shown.replace(/ /g, ""));
            const fourth = await asked();
            await deny();
            check("three wrong codes, then the right one", fourth && new Set(codes).size === 4, codes.join(", "));

            // Connect Twice, Then Enter With Connect, Each Joins Once
            for (const [name, pressing] of [
                ["Connect pressed twice joins once", `(() => { const button = ${connectButton}; button.click(); button.click(); return true; })()`],
                ["Enter and Connect at once join once", `(() => { document.querySelector("input").dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true })); ${connectButton}.click(); return true; })()`],
            ]) {
                const logStart = helperLog().length;
                await type(await digits());
                await joinSlot(2);
                await helper.evaluate(pressing);
                const once = await asked();
                const told = await deny();
                // A Second Join Would Be Refused Within A Second
                await wait(1000);
                const said = await toasts(helper);
                const wrong = (helperLog().slice(logStart).match(/Entered A Wrong Code|Nobody is waiting/g) ?? []).length;
                check(name, once && told && !said.includes("Nobody is waiting") && wrong === 0, said);
            }

            // The Helper Cancels While Asked
            const cancelled = await code();
            await enter(cancelled.replace(/ /g, ""));
            await asked();
            await helper.clickText("button", "Cancel");
            const left = await toast(sharer, "They left before you answered");
            const closed = await dialogGone();
            const back = await helperOff(10);
            const afterCancel = await newCode(cancelled);
            check("helper cancels while asked", left && closed && back && !!afterCancel, `${await toasts(sharer)}, new code ${afterCancel}`);

            // The Sharer Leaves The Page While Waiting
            const abandoned = await code();
            await sharer.clickText("a.mud-nav-link", "Take Control");
            await sharer.until(`location.pathname.endsWith("take")`, 5).catch(() => null);
            // The Old Room Closes A Moment After Leaving
            await wait(1000);
            await enter(abandoned.replace(/ /g, ""));
            const nobody = await toast(helper, "Nobody is waiting with this code");
            await sharer.clickText("a.mud-nav-link", "Allow Control");
            const afterLeave = await newCode(abandoned);
            check("sharer leaves the page while waiting", nobody && !!afterLeave, `${await toasts(helper)}, new code ${afterLeave}`);

            // A Silent Join Gives A New Code, Never Offline
            const silent = await code();
            await joinSlot();
            const socket = new WebSocket(`ws://localhost:5080/join/${silent.replace(/ /g, "").slice(0, 3)}`, { headers: { "LetsControl-Version": "1.0.0" } });
            await new Promise((resolve) => (socket.onopen = socket.onerror = resolve));
            const start = Date.now();
            let offline = false;
            let next = null;
            while (Date.now() - start < 45000 && !next) {
                offline ||= await sharer.evaluate(`document.body.innerText.includes("Could not reach the server")`);
                next = await newCode(silent, 1);
            }
            const warned = await toast(sharer, "Someone entered a wrong code", 5);
            socket.close();
            check("a silent join gives a new code, never the offline panel", !!next && warned && !offline, `new code after ${seconds(start)} s, offline panel ${offline}`);

            // Copied Only With Clipboard History, Which Puts Theirs Back
            if (ps(`(Get-ItemProperty HKCU:\\Software\\Microsoft\\Clipboard -ErrorAction SilentlyContinue).EnableClipboardHistory`) !== "1") return console.log("SKIP the code copied (clipboard history is off)");
            const copiedCode = await digits();
            await sharer.evaluate(`[...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Copy Code").click()`);
            const copied = await poll(() => {
                const clipboard = ps(`Get-Clipboard -Raw`);
                return clipboard === copiedCode ? clipboard : "";
            }, 4);
            execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Restore-Clipboard.ps1")], { windowsHide: true });
            check("the code copied", copied === copiedCode && (await toast(sharer, "Copied", 5)), `${copied}, theirs put back`);
        },
    },
    {
        name: "one view only session",
        run: async () => {
            await session("View Only");
            const screen = sharedScreen();

            // Their Dot Lands, The Real Pointer Stays
            const start = cursor();
            const landed = [];
            for (const [shareX, shareY] of [[0.3, 0.4], [0.6, 0.2]]) {
                await pointAt(shareX, shareY);
                const [x, y] = pixelOf(screen, shareX, shareY);
                const dot = await poll(() => {
                    const found = dotWindow();
                    return found && Math.abs(found.left + found.width / 2 - x) <= 3 && Math.abs(found.top + found.height / 2 - y) <= 3 ? found : null;
                }, 3);
                landed.push(dot ? `${dot.left + dot.width / 2 - x},${dot.top + dot.height / 2 - y}` : "none");
            }
            const still = cursor() === start;
            check("their pointer shows while they only watch", !landed.includes("none") && still, `dot off by ${landed.join(" and ")}, cursor still ${still}`);

            // Asking Lights The Bar, Giving Control Clears It
            const pressed = await helperButton("Ask for Control");
            const asking = await poll(() => barLit("Allow Control") === "They are asking for control", 6);
            const waits = (await helper.evaluate(`[...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Ask for Control")?.disabled`)) === true;
            await switchControl();
            const given = await chipIs("In Control");
            const cleared = await poll(() => barSays("In Control") && !barLit("Take Back Control"), 5);
            check("asking for control shows on the bar", pressed && asking && waits && given && cleared, `asked ${asking}, button waits ${waits}, given ${given}, cleared ${cleared}`);

            // A Key Leaves Their Page As Pressed, Kept From Them
            await muzzle();
            await helper.evaluate(`document.querySelector(".remote").focus()`);
            await helper.send("Input.dispatchKeyEvent", { type: "rawKeyDown", code: "KeyH" });
            await helper.send("Input.dispatchKeyEvent", { type: "keyUp", code: "KeyH" });
            await helper.until(`window.__sent.filter((each) => each.code === "KeyH").length === 2`, 5).catch(() => null);
            const sent = await unmuzzle();
            const keyed = sent.filter((each) => each.kind === "key" && each.code === "KeyH").map((each) => each.down).join();
            const picture = await helper.until(`[...document.querySelectorAll(".mud-chip")].map((each) => each.innerText.trim()).find((each) => each.includes("×"))`, 5).catch(() => "none");
            check("a key leaves the helper's page as pressed", keyed === "true,false" && /^\d+ × \d+ · /.test(picture ?? ""), `sent ${keyed}, picture chip ${picture}`);
            await switchControl();
            await chipIs("View Only");

            // Actual Size Scrolls, The Dot Still Lands
            await helperButton("Actual Size");
            await helper.until(`document.querySelector(".remote")?.hasAttribute("data-actual")`, 5).catch(() => null);
            await wait(300);
            const sized = await helper.evaluate(`(() => { const video = document.getElementById("remote-screen"); const box = video.parentElement; return { actual: box.hasAttribute("data-actual"), width: Math.round(video.getBoundingClientRect().width), want: Math.round(video.videoWidth / devicePixelRatio), scrolls: box.scrollWidth > box.clientWidth || box.scrollHeight > box.clientHeight, reachable: video.getBoundingClientRect().left >= box.getBoundingClientRect().left - 1 && video.getBoundingClientRect().top >= box.getBoundingClientRect().top - 1 && box.scrollWidth >= Math.round(video.getBoundingClientRect().width) }; })()`);
            await helper.evaluate(`document.querySelector(".remote").scrollTo(160, 90)`);
            await wait(200);
            const visible = await helper.evaluate(`(() => { const video = document.getElementById("remote-screen").getBoundingClientRect(); const box = document.querySelector(".remote").getBoundingClientRect(); const x = (Math.max(video.left, box.left) + Math.min(video.right, box.right)) / 2; const y = (Math.max(video.top, box.top) + Math.min(video.bottom, box.bottom)) / 2; return { x, y, shareX: (x - video.left) / video.width, shareY: (y - video.top) / video.height }; })()`);
            await helper.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: visible.x, y: visible.y });
            const [dotX, dotY] = pixelOf(screen, visible.shareX, visible.shareY);
            const lands = !!(await poll(() => {
                const dot = dotWindow();
                return !!dot && Math.abs(dot.left + dot.width / 2 - dotX) <= 4 && Math.abs(dot.top + dot.height / 2 - dotY) <= 4;
            }, 3));
            await helperButton("Fit to Window");
            const fitted = await passes(helper.until(`!document.querySelector(".remote").hasAttribute("data-actual") && document.getElementById("remote-screen").style.width === ""`, 5));
            check("actual size scrolls their whole screen", sized.actual && Math.abs(sized.width - sized.want) <= 1 && sized.scrolls && sized.reachable && lands && fitted, `${JSON.stringify(sized)}, dot lands ${lands}, fitted again ${fitted}`);

            // Why Their Picture Stopped, Said Over It
            const shown = [];
            for (const each of ["locked", "prompt", "asking", null]) {
                await sharer.evaluate(`letsControl.setNotice(${JSON.stringify(each)})`);
                await poll(async () => (await notice()) === (each ?? "none"), 3);
                shown.push(await notice());
            }
            const said = await helper.evaluate(`(() => { const box = document.querySelector(".remote"); box.dataset.notice = "locked"; const content = getComputedStyle(box, "::after").content; delete box.dataset.notice; return content; })()`);
            check("why their picture stopped, said over it", shown.join() === "locked,prompt,asking,none" && said.includes("Waiting for Them to Unlock"), `${shown.join()} ${said}`);

            // Neither Page Can Be Left
            await sharer.clickText("a.mud-nav-link", "Take Control");
            // Nothing To See Arrive, So A Short Look
            await wait(1000);
            const sharerStays = (await sharer.evaluate(`location.pathname`)) === "/" && !!barWindow();
            const helperLinks = await helper.evaluate(`document.querySelectorAll("a.mud-nav-link").length`);
            const liveAfterLinks = await stillLive();
            check("neither page can be left during a session", sharerStays && helperLinks === 0 && liveAfterLinks, `sharer stays ${sharerStays}, helper links ${helperLinks}, still live ${liveAfterLinks}`);

            // The Helper's Window Minimised And Back
            const handle = mainWindow("b");
            ps(`[E.U]::ShowWindow([System.IntPtr]${handle}, 6) | Out-Null`);
            jiggle(screen);
            // Nothing To See Arrive While Minimised
            await wait(2000);
            const liveMinimised = await stillLive();
            ps(`[E.U]::ShowWindow([System.IntPtr]${handle}, 4) | Out-Null`);
            const restored = await framesFlow();
            goHome();
            check("the helper's window minimised and back shows the picture again", liveMinimised && restored.flowing, `live while minimised ${liveMinimised}, frames ${restored.before} -> ${restored.after}`);

            // A Display Change Measures The Screen Again
            const measuredBefore = (sharerLog().match(/Shared Screen:/g) ?? []).length;
            const events = sharerWindows().find((each) => each.kind.startsWith(".NET-BroadcastEventWindow"));
            if (events) ps(`[E.U]::PostMessageW([System.IntPtr]${events.handle}, 0x7E, [System.IntPtr]32, [System.IntPtr]((1080 -shl 16) -bor 1920)) | Out-Null`);
            const measuredAfter = await poll(() => {
                const count = (sharerLog().match(/Shared Screen:/g) ?? []).length;
                return count > measuredBefore ? count : 0;
            }, 5);
            check("a display change moves clicks with it", !!events && measuredAfter === measuredBefore + 1, `measured ${measuredBefore} -> ${measuredAfter || measuredBefore} times`);
            await endSession();
        },
    },
    {
        name: "one allow control session with one text box",
        run: async () => {
            await session("Allow Control");
            const screen = sharedScreen();
            const typist = await openBox(typistBox(), 300);

            // Typed Text And Keys Reach The Box
            await clickTypist();
            await typeKeys("Hello there 42\nLine two\tTabbed");
            for (const key of ["KeyX", "Backspace", "KeyY"]) await press(key);
            const typedWant = "Hello there 42\r\nLine two\tTabbedy";
            const typed = await boxReads(typedWant);
            check("typed text and keys reach a text box on their screen", typed, `got ${JSON.stringify(boxText())}`);

            // Every Mouse Button And A Double Click, On The Catcher
            const target = catcherBox();
            const catching = run("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Catch-Click.ps1"), "-Left", String(target.left), "-Top", String(target.top), "-Width", String(target.width), "-Height", String(target.height), "-Seconds", "7", "-All"], { windowsHide: true });
            catching.catch(() => {});
            const [middleX, middleY] = [target.left + target.width / 2, target.top + target.height / 2];
            if (!(await poll(() => windowAt(middleX, middleY) === "LetsControl Click Test", 10))) throw new Error(`the click test is not there (${windowAt(middleX, middleY)}), nothing pressed`);
            const picture = await helper.evaluate(`(() => { const r = document.getElementById("remote-screen").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; })()`);
            const point = { x: picture.x + (picture.w * (middleX - screen.left)) / (screen.width - 1), y: picture.y + (picture.h * (middleY - screen.top)) / (screen.height - 1) };
            const pressAt = async (button, clickCount = 1) => {
                await helper.send("Input.dispatchMouseEvent", { type: "mousePressed", ...point, button, clickCount });
                await helper.send("Input.dispatchMouseEvent", { type: "mouseReleased", ...point, button, clickCount });
            };
            for (const button of ["left", "right", "middle"]) {
                await pressAt(button);
                await wait(400);
            }
            await pressAt("left");
            await wait(60);
            await pressAt("left", 2);
            const presses = (await catching).stdout.trim();
            const kinds = presses.split("; ").map((each) => each.replace(/ \d+,\d+$/, ""));
            const spots = presses.split("; ").map((each) => each.match(/(\d+),(\d+)$/)?.slice(1).map(Number) ?? [0, 0]);
            const centred = spots.every(([atX, atY]) => Math.abs(atX - target.width / 2) <= 2 && Math.abs(atY - target.height / 2) <= 2);
            check("every mouse button and a double click land as sent", kinds.join() === "Left,Right,Middle,Left,Left Double" && centred, presses);

            // A Drag Through Their Picture Selects Text
            clearBox();
            await clickTypist();
            const line = "drag across this line of text";
            await typeKeys(line);
            await boxReads(line);
            const box = typistBox();
            const [startX, startY] = shareOf(screen, box.left + 14, box.top + 58);
            const [endX, endY] = shareOf(screen, box.left + Math.round(box.width * 0.4), box.top + 58);
            await pointAt(startX, startY, "mousePressed");
            for (let step = 1; step <= 5; step++) await pointAt(startX + ((endX - startX) * step) / 5, endY);
            await pointAt(endX, endY, "mouseReleased");
            const { selected } = boxRead();
            check("a drag through their picture selects text", selected.length >= 5 && line.includes(selected), `selected ${JSON.stringify(selected)}`);

            // Paused, No Frame Leaves And Nothing Of Theirs Unpauses
            clearBox();
            await clickTypist();
            const forged = [{ kind: "text", text: "sent" }, { kind: "key", code: "KeyQ", down: true }, { kind: "key", code: "KeyQ", down: false }];
            await switchPause();
            const paused = await passes(helper.until(`document.querySelector(".remote")?.dataset.notice === "paused" && document.querySelector(".remote").hasAttribute("data-paused")`, 10));
            const framesBefore = await sharerFrames();
            jiggle(screen);
            // A Frame Leaving Would Show Within A Second
            await wait(1000);
            const framesDuring = await sharerFrames();
            const barPaused = !!barButton("Resume");
            const pointer = cursor();
            await pointAt(0.25, 0.25);
            const pointerStill = cursor() === pointer;
            guard();
            await forge(...forged, { kind: "status", paused: false }, { kind: "setPaused", paused: false });
            const resumeCaught = await markedOnBar("Resume");
            jiggle(screen);
            await wait(1000);
            const framesAfter = await sharerFrames();
            const stillPaused = !!barButton("Resume");
            await switchPause();
            const resumed = await passes(helper.until(`!document.querySelector(".remote")?.hasAttribute("data-paused")`, 10));
            const flowing = await framesFlow(sharerFrames);
            check(
                "paused, nothing leaves and nothing they send unpauses",
                paused && framesDuring - framesBefore <= 1 && barPaused && pointerStill && framesAfter - framesDuring <= 1 && stillPaused && resumed && flowing.flowing,
                `frames ${framesBefore} -> ${framesDuring} -> ${framesAfter} paused, ${flowing.after} resumed, cursor still ${pointerStill}, bar ${barPaused}, still paused ${stillPaused}, beneath the bar got ${resumeCaught}`
            );

            // Only Watching, Forged Input Lands Nowhere Either
            await switchControl();
            await chipIs("View Only");
            guard();
            await forge(...forged);
            // Leaked Input Would Arrive Within Milliseconds
            await wait(800);
            await switchControl();
            await chipIs("In Control");
            await wait(500);
            await clickTypist();
            await typeKeys("after");
            const onlyAfter = await boxReads("after");
            check("nothing they send lands while paused or only watching", onlyAfter, `the box reads ${JSON.stringify(boxText())}`);

            // A Forged Text Message Types Nothing Since Type Text Went
            clearBox();
            await clickTypist();
            guard();
            await forge({ kind: "text", text: "y".repeat(2500) });
            // Text That Landed Would Show Within A Second
            await wait(1000);
            const arrived = boxText().length;
            check("a forged text message types nothing", arrived === 0, `${arrived} characters arrived`);

            // Held Keys Let Go When Control Is Taken Back
            guard();
            await helper.evaluate(`document.querySelector(".remote").focus()`);
            await shift("rawKeyDown");
            const heldBack = await poll(shiftDown, 3);
            await switchControl();
            const releasedBack = await poll(() => !shiftDown(), 3);
            await shift("keyUp");
            check("a held key let go when control is taken back", heldBack && releasedBack, `held ${heldBack}, released ${releasedBack}`);

            // And When Their Picture Loses Focus
            await switchControl();
            await chipIs("In Control");
            guard();
            await helper.evaluate(`document.querySelector(".remote").focus()`);
            await shift("rawKeyDown");
            const heldBlur = await poll(shiftDown, 3);
            await helper.evaluate(`document.querySelector(".remote").dispatchEvent(new FocusEvent("blur"))`);
            const releasedBlur = await poll(() => !shiftDown(), 3);
            await shift("keyUp");
            check("a held key let go when the helper leaves its window", heldBlur && releasedBlur, `held ${heldBlur}, released ${releasedBlur}`);

            // A Key Let Go Over LetsControl Itself Still Lets Go
            const ownPlace = windowRect("a");
            // Read Before The Window, Also Named LetsControl, Comes Back
            const pauseSpot = barButton("Pause");
            const barPlace = barWindow();
            await helper.evaluate(`document.querySelector(".remote").focus()`);
            await shift("rawKeyDown");
            const heldOwn = await poll(shiftDown, 3);
            // Their Input Rests, Then A Real Click Brings It Forward
            await wait(1200);
            restore("a");
            keepOnTop("a", true);
            const [ownLeft, ownTop, ownRight, ownBottom] = windowRect("a");
            // Clicked Where It Shows, Other Windows May Cover Part
            const ownSpots = [0.2, 0.4, 0.6, 0.8].flatMap((across) => [0.1, 0.5, 0.9].map((down) => [ownLeft + (ownRight - ownLeft) * across, ownTop + (ownBottom - ownTop) * down]));
            const ownHandle = mainWindow("a");
            const shown = ownSpots.find(([x, y]) => ps(`[int64][E.U]::GetAncestor([E.U]::WindowFromPoint((New-Object System.Drawing.Point(${Math.round(x)}, ${Math.round(y)}))), 2)`) === ownHandle);
            if (!shown) {
                await shift("keyUp");
                throw new Error("LetsControl is covered everywhere, nothing clicked");
            }
            click(shown[0], shown[1]);
            // The Sharer's Own Click Holds Them A Second
            await wait(1300);
            await shift("keyUp");
            const releasedOwn = await poll(() => !shiftDown(), 3);
            check("a key let go over LetsControl itself is let go", heldOwn && releasedOwn, `held ${heldOwn}, released ${releasedOwn}`);

            // Their Click Through The Bar Never Reaches LetsControl Beneath
            moveWindow("a", [barPlace.left, barPlace.top, barPlace.left + Math.max(960, barPlace.width), barPlace.top + 600]);
            await wait(1200);
            const ownFrom = sharerLog().length;
            await clickThrough(pauseSpot.x, pauseSpot.y);
            const refusedOwn = await logged("a", ownFrom, "Refused Their down On LetsControl Itself", 5);
            moveWindow("a", ownPlace);
            keepOnTop("a", false);
            minimise("a");
            const barUntouched = !!(await poll(() => !!barButton("Pause"), 3));
            check("their click through the bar never reaches LetsControl beneath", refusedOwn && barUntouched, `refused ${refusedOwn}, bar untouched ${barUntouched}`);

            // The Sharer's Own Mouse Comes First
            sharerTouch();
            await pointAt(0.25, 0.25);
            const heldOff = !near(cursor(), pixelOf(screen, 0.25, 0.25));
            const landedLater = await poll(async () => {
                await pointAt(0.25, 0.25);
                return near(cursor(), pixelOf(screen, 0.25, 0.25));
            }, 5);
            check("your own mouse comes first", heldOff && landedLater, `held back right after yours ${heldOff}, landed a second later ${landedLater}`);

            // Their Marked Click Never Presses Stop Sharing
            sharerTouch();
            // As Before, The Sharer's Own Hold Passes First
            await wait(1200);
            const stopCaught = await markedOnBar("Stop Sharing");
            const liveAfterMarked = !!bar().window && !!(await chip());
            check("a click of theirs never presses the bar", liveAfterMarked, `still sharing ${liveAfterMarked}, beneath the bar got ${stopCaught}`);

            // Their Click On The Bar Passes Through Beneath
            let solidUnderTheirPointer = false;
            const passed = await underBar(async () => {
                const pause = barButton("Pause");
                const [shareX, shareY] = shareOf(screen, pause.x, pause.y);
                await pointAt(shareX, shareY);
                solidUnderTheirPointer = (barWindow()?.style & 0x20) === 0;
                await pointAt(shareX, shareY, "mousePressed");
                await pointAt(shareX, shareY, "mouseReleased");
            });
            const notPaused = !barButton("Resume");
            const solidAfter = (barWindow()?.style & 0x20) === 0;
            check("the bar lets their click through to what lies beneath", solidUnderTheirPointer && passed !== "none" && notPaused && solidAfter, `solid while they hover ${solidUnderTheirPointer}, beneath got ${passed}, bar untouched ${notPaused}, solid after ${solidAfter}`);

            // Control Switched Ten Times Ends Where Left
            for (let flip = 0; flip < 10; flip++) {
                await switchControl();
                await wait(80);
            }
            const helperSees = await chipIs("In Control");
            const barSees = await poll(() => barSays("In Control") && !barSays("View Only"), 5);
            const pageSees = await sharer.evaluate(`document.querySelectorAll(".mud-switch input")[0].checked`);
            check("control switched ten times ends where it was left", helperSees && barSees && pageSees, `helper ${helperSees}, bar ${barSees}, switch ${pageSees}`);

            const { closed, lost } = await typist.finish();
            check("the test box stayed open throughout", !closed, `closed ${closed}, lost the foreground ${lost} times`);
            await endSession();
        },
    },
    {
        name: "the bar",
        run: async () => {
            await session("View Only");
            const screen = sharedScreen();

            // Allow And Take Back By Real Clicks
            clickBar("Allow Control");
            const given = await toast(helper, "They gave you control", 10);
            const inControl = await chipIs("In Control");
            await poll(() => !!barButton("Take Back Control"), 3);
            // A Changed Label Takes No Press For Half A Second
            await wait(700);
            clickBar("Take Back Control");
            const taken = await toast(helper, "They took back control", 10);
            const viewOnly = await chipIs("View Only");
            check("bar allow and take back by real clicks", given && inControl && taken && viewOnly, `given ${given}, taken back ${taken}`);

            // A Double Click Presses Once, Never Undoing Itself
            await wait(700);
            const pauseButton = barButton("Pause");
            if (windowAt(pauseButton.x, pauseButton.y) !== "LetsControl") throw new Error("the bar is not under Pause, nothing clicked");
            ps(`[E.U]::SetCursorPos(${pauseButton.x}, ${pauseButton.y}) | Out-Null; foreach ($press in 1..2) { [E.U]::mouse_event(2, 0, 0, 0, [System.UIntPtr]::Zero); [E.U]::mouse_event(4, 0, 0, 0, [System.UIntPtr]::Zero); Start-Sleep -Milliseconds 120 }`);
            const pausedOnce = await noticeIs("paused", 10);
            await wait(1000);
            const stayedPaused = !!barButton("Resume") && (await notice()) === "paused";
            await wait(700);
            clickBar("Resume");
            const resumedAfter = await healed(10);
            check("a double click on the bar presses once", pausedOnce && stayedPaused && resumedAfter, `paused ${pausedOnce}, stayed paused ${stayedPaused}, resumed ${resumedAfter}`);

            // Nothing Moves While Texts Change, About 25 Seconds
            const layout = async () => {
                const read = bar();
                const places = Object.fromEntries((read.buttons ?? []).map((each, index) => [`bar button ${index}`, `${each.x},${each.y}`]));
                for (const text of read.texts ?? []) {
                    if (["View Only", "In Control"].includes(text.name)) places["bar mode left"] = `${Math.round(text.x - text.width / 2)}`;
                }
                // The Picture Chip's Width Follows Its Text
                const page = await helper.evaluate(`Object.fromEntries([...document.querySelectorAll(".header-row > *, .mud-appbar .mud-icon-button")].filter((each) => !each.matches(".tabular, .flex-grow-1") && !each.querySelector(".tabular")).map((each, index) => { const r = each.getBoundingClientRect(); const label = each.getAttribute("aria-label") ?? each.querySelector("button[aria-label]")?.getAttribute("aria-label"); return ["page " + (label ?? each.className.split(" ")[0] + " " + index), Math.round(r.left * 4) / 4 + "," + Math.round(r.top * 4) / 4]; }))`);
                return { texts: read.texts ?? [], places: { window: read.window ? `${read.window.left},${read.window.top},${read.window.width},${read.window.height}` : "none", ...places, ...page } };
            };
            const firstLayout = (await layout()).places;
            const moved = new Set();
            const seen = new Set();
            let freezing = null;
            const steps = [
                [2, switchControl],
                [5, switchPause],
                [8, switchPause],
                [11, switchControl],
                [13, () => helperButton("Ask for Control")],
                [16, switchControl],
                [18, switchControl],
                [
                    19,
                    () => {
                        freezing = freeze("a", 6);
                    },
                ],
            ];
            const start = Date.now();
            while (Date.now() - start < 25000) {
                // Every Step Due Runs, None Skipped By Slow Reads
                while (steps.length && steps[0][0] <= (Date.now() - start) / 1000) await steps.shift()[1]();
                const { texts, places } = await layout();
                // Read Through UI Automation, Edges Round Either Way
                for (const [name, place] of Object.entries(places)) if (firstLayout[name] !== place && !(name.endsWith("left") && Math.abs(Number(firstLayout[name]) - Number(place)) <= 1)) moved.add(`${name} ${firstLayout[name]} -> ${place}`);
                for (const text of texts) seen.add(text.name.replace(/\d+/g, "#"));
            }
            await freezing;
            await healed(40);
            check("nothing moves while texts change", moved.size === 0, `${moved.size ? [...moved].slice(0, 6).join("; ") : "every position held"}, the bar read ${[...seen].join(" | ")}`);

            // A Topmost Test Box Over The Bar, Reaching Below It
            const place = bar().window;
            const stopButton = barButton("Stop Sharing");
            const cover = await openBox({ left: place.left, top: place.top, width: place.width, height: place.height + 200 }, 40);
            const [boxX, boxY] = [place.left + 40, place.top + place.height + 160];
            const [helperLeft, helperTop] = helperWindow();
            const onTop = [];
            // Clicked At Three Moments, Each Pause Deliberate
            for (const pause of [1300, 1650, 1950]) {
                clickOn(boxX, boxY, typingTitle);
                await wait(200);
                onTop.push(windowAt(stopButton.x, stopButton.y));
                if (windowAt(helperLeft + 160, helperTop + 28) === "LetsControl") click(helperLeft + 160, helperTop + 28);
                await wait(pause);
            }
            await cover.finish().catch(() => null);
            goHome();
            check("the bar rises over a window brought to the front", onTop.every((each) => each === "LetsControl"), `on top 200 ms after each click: ${onTop.join(", ")}`);

            // The Arrow, Their Click Stays, A Real One Moves
            const settingsFile = path.join(work, "sandbox-a", "AppData", "LetsControl Debug", "settings.json");
            const saved = () => JSON.parse(fs.readFileSync(settingsFile, "utf8")).BarInCorner;
            const moveName = () => (barButton("Move to the Corner") ? "Move to the Corner" : "Move to the Middle");
            const middle = bar().window?.left;
            await markedOnBar(moveName());
            const stayed = bar().window?.left === middle;
            clickBar(moveName());
            // It Slides There, So Wait Until It Arrives
            const cornered = await poll(() => {
                const now = bar().window;
                return now && now.left < screen.left + 10 ? now : null;
            }, 3);
            const savedCorner = await poll(() => saved() === true, 3);

            // Stop Sharing By A Real Click
            clickBar("Stop Sharing");
            const stopped = await toast(helper, "They stopped sharing", 10);
            check("bar stop sharing by a real click", stopped, await toasts(helper));
            await helperOff(15);

            // The Next Session Starts Where It Was Left
            await session("View Only");
            const kept = (await poll(() => bar().window, 5))?.left === cornered?.left;
            clickBar(moveName());
            const back = await poll(() => bar().window?.left === middle && saved() === false, 3);
            goHome();
            check("the bar moves to the corner and back", stayed && !!cornered && cornered.left < screen.left + 10 && savedCorner && kept && back, `middle at ${middle}, marked click stayed ${stayed}, corner at ${cornered?.left} on a screen from ${screen.left}, saved ${savedCorner}, kept next session ${kept}, back ${back}`);
            await endSession();
        },
    },
    {
        name: "windows and keys",
        run: async () => {
            // A Second Start Shows The First Window
            const count = () => ps(`(Get-Process LetsControl.Desktop).Count`);
            const copies = count();
            minimise("a");
            ps(`$env:LETSCONTROL_ROOT = "$env:TEMP\\LetsControl Tests\\sandbox-a"; $env:LETSCONTROL_QUIET = "1"; Start-Process "${path.join(root, "LetsControl.Desktop", "bin", "Debug", "net11.0-windows10.0.26100.0", "LetsControl.Desktop.exe")}"`);
            const restored = await poll(() => !minimised("a"), 10);
            const settled = await poll(() => count() === copies, 10);
            check("a second start shows the first window", restored && settled, `copies ${copies} -> ${count()}, restored ${restored}`);

            // The Question Brings A Minimised Window Forward
            minimise("a");
            await poll(() => minimised("a"), 3);
            await enter(await digits());
            await asked();
            const forward = await poll(() => !minimised("a"), 5);
            await deny();
            check("the question brings a minimised window forward", forward, `restored ${forward}`);

            // The Question Card, Then Its Open
            await enter(await digits());
            const reached = await asked();
            const cardShown = await poll(() => !!cardWindow(), 5);
            await deny();
            const goneOnAnswer = await poll(() => !cardWindow(), 5);
            await enter(await digits());
            await asked();
            const open = await poll(() => (card().buttons ?? []).find((each) => each.name === "Open"), 5);
            if (!open) throw new Error("the card has no Open");
            clickOn(open.x, open.y, "LetsControl Question");
            const front = await poll(() => foreground() === "LetsControl.Desktop", 3);
            const goneOnOpen = await poll(() => !cardWindow(), 3);
            const stillAsked = await asked(2);
            await deny();
            goHome();
            check("the question card calls the sharer", reached && cardShown && goneOnAnswer && front && goneOnOpen && stillAsked, `shown ${cardShown}, gone once answered ${goneOnAnswer}, Open brought it forward ${front}, gone ${goneOnOpen}, question still up ${stillAsked}`);

            // Alt+F4 In The Helper's Window Keeps It Open
            await session("View Only");
            // Over Other Apps, So Real Clicks Reach It
            keepOnTop("b", true);
            const [left, top, right, bottom] = helperWindow();
            const altResults = [];
            for (const [x, y] of [[left + 160, top + 28], [(left + right) / 2, (top + bottom) / 2]]) {
                clickOn(x, y, "LetsControl");
                const focused = await poll(helperInFront, 3);
                chord("alt", "f4");
                // A Close Would Take Effect Within A Second
                await wait(1200);
                altResults.push({ focused, open: await stillLive() });
            }
            goHome();
            check("Alt+F4 in the helper's window keeps it open", altResults.every((each) => each.focused && each.open), `title bar ${JSON.stringify(altResults[0])}, picture ${JSON.stringify(altResults[1])}`);

            // Every Key On The Helper's Keyboard Goes Over
            await switchControl();
            await chipIs("In Control");
            await helperToFront();
            await helper.evaluate(`document.querySelector(".remote").focus()`);
            await muzzle();
            for (const names of [["win"], ["alt", "tab"], ["alt", "f4"], ["a"]]) {
                chord(...names);
                await wait(400);
            }
            const stillFront = helperInFront();
            const openAfter = await stillLive();
            const sent = (await unmuzzle()).filter((each) => each.kind === "key").map((each) => `${each.code}${each.down ? "+" : "-"}`).join(" ");
            const want = "MetaLeft+ MetaLeft- AltLeft+ Tab+ Tab- AltLeft- AltLeft+ F4+ F4- AltLeft- KeyA+ KeyA-";
            goHome();
            check("every key on the helper's keyboard goes to their PC", sent === want && stillFront && openAfter, `sent ${sent}, helper still in front ${stillFront}, still open ${openAfter}`);
            keepOnTop("b", false);
            await endSession();
        },
    },
    {
        name: "sessions in a row",
        run: async () => {
            const memory = () => Number(ps(`[int]((Get-Process -Id ${sandboxProcess("a")}).WorkingSet64 / 1MB)`));
            const before = memory();
            const times = [];
            // Three By Default, More For A Soak
            for (let round = 0; round < Number(process.env.ROUNDS ?? 3); round++) {
                const start = Date.now();
                const ok = await session().then(() => true, () => false);
                times.push(ok ? seconds(start) : "failed");
                await helper.evaluate(`[...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Disconnect")?.click()`);
                await helperOff(15);
                await sharerBack(15);
            }
            check(`${times.length} sessions in a row`, !times.includes("failed"), `seconds to live ${times.join(", ")}, sharer memory ${before} -> ${memory()} MB`);
        },
    },
    {
        name: "the screen, the cursor, the sound and the mouse",
        run: async () => {
            // The App's Own Screen Choice Names The Shared Monitor
            const detail = await sharer.evaluate(`document.querySelector(".field-detail")?.dataset.detail ?? ""`);
            check("the screen select shows the monitor", /^\d+ × \d+ · \d+ Hz$/.test(detail), detail);

            await session("Allow Control");
            const screen = sharedScreen();
            const stats = await sharer.evaluate("letsControl.stats()");
            check("the picture follows the monitor's rate", stats.rate > 0 && stats.rate <= 100, `${stats.rate} fps`);

            // Their Cursor Drawn Over The Picture, Not In It
            jiggle(screen);
            const drawn = await poll(() => helper.evaluate(`(document.querySelector(".remote-cursor")?.getAttribute("src") ?? "").startsWith("data:image/png")`), 5);
            check("their cursor comes apart from the picture", drawn);

            // A Button Gives The Keyboard Back To Their Picture
            await helperButton("Actual Size");
            await wait(300);
            const focused = await helper.evaluate(`document.activeElement === document.querySelector(".remote")`);
            await helperButton("Fit to Window");
            check("a title button gives focus back", focused);

            // Sound Turned On Flows, Muting Shows On Their Side
            await sharer.evaluate(`document.querySelectorAll(".mud-switch input")[2].click()`);
            const player = run("powershell", ["-NoProfile", "-Command", "$p = New-Object System.Media.SoundPlayer 'C:\\Windows\\Media\\Alarm01.wav'; $p.PlaySync(); $p.PlaySync()"], { windowsHide: true }).catch(() => null);
            const soundBytes = () => helper.evaluate("letsControl.stats().then((each) => each?.soundBytes ?? 0)");
            await wait(1500);
            const before = await soundBytes();
            await wait(2000);
            const after = await soundBytes();
            const muteShown = await poll(() => helper.evaluate(`!![...document.querySelectorAll("button")].find((each) => each.getAttribute("aria-label") === "Mute Their Sound")`), 5);
            check("their sound flows once shared", after > before + 4000 && muteShown, `${before} -> ${after} bytes, mute shown ${muteShown}`);

            // The Sharer's Own Mouse Holds Them Back, They Are Told
            sharerTouch();
            await wait(100);
            await pointAt(0.3, 0.3);
            const told = await noticeIs("mouse", 3);
            const cleared = await poll(async () => (await notice()) === "none", 5);
            check("the sharer's mouse tells them why", told && cleared, `told ${told}, cleared ${cleared}`);

            // Paused, Neither Cursor Nor Sound Leaves
            await switchPause();
            await noticeIs("paused");
            const hidden = await poll(() => helper.evaluate(`document.querySelector(".remote-cursor").hidden`), 3);
            const stopped = await poll(() => /Stopped Sharing Sound/.test(sharerLog().slice(-2000)), 5);
            check("paused, no cursor and no sound", hidden && stopped, `cursor hidden ${hidden}, sound stopped ${stopped}`);
            await switchPause();
            await player;
            goHome();
            await endSession();
        },
    },
    {
        name: "the network",
        run: async () => {
            await session("Allow Control");
            const logs = { a: sharerLog().length, b: helperLog().length };

            // Shift Held, The Helper Frozen, Control Switched Meanwhile
            await helper.evaluate(`document.querySelector(".remote").focus()`);
            await shift("rawKeyDown");
            const held = await poll(shiftDown, 3);
            const helperFrozen = Date.now();
            const freezingHelper = freeze("b", 9);
            const released = await poll(() => !shiftDown(), 8);
            // Switched Once The Link Is Surely Quiet
            await wait(Math.max(0, 5000 - (Date.now() - helperFrozen)));
            await switchControl();
            await freezingHelper;
            await shift("keyUp");
            const helperHealed = await healed();
            check("a dropped link lets go of held keys", held && released && helperHealed, `held ${held}, let go while dropped ${released}, healed ${helperHealed}`);
            const told = await chipIs("View Only");
            check("control changed while the link is down reaches the helper", helperHealed && told, `helper reads ${await chip()}`);

            // The Sharer Frozen 20 Seconds, Lost Then Back
            await switchControl();
            await chipIs("In Control");
            await joinSlot(2);
            const sharerFrom = sharerLog().length;
            const sharerFrozen = Date.now();
            const catcher = catcherBox();
            const catching = run("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(tests, "Catch-Click.ps1"), "-Left", String(catcher.left), "-Top", String(catcher.top), "-Width", String(catcher.width), "-Height", String(catcher.height), "-Seconds", "40"], { windowsHide: true });
            catching.catch(() => {});
            await awaitWindow("LetsControl Click Test");
            const freezingSharer = freeze("a", 20);
            const lost = await noticeIs("lost", 25);
            const barTold = await logged("a", sharerFrom, "Lost The Picture's Link, Reconnecting", 15);

            // Clicked While Down, It Must Never Land Once Healed
            await clickThrough(catcher.left + catcher.width / 2, catcher.top + catcher.height / 2);
            await freezingSharer;
            const back = await healed();
            await wait(3000);
            const barBack = await logged("a", sharerFrom, "Got The Picture's Link Back", 15);
            const flow = await framesFlow();
            const resumed = [sharerLog().slice(logs.a), helperLog().slice(logs.b)].map((each) => (each.match(/Resumed The Session/g) ?? []).length);
            const liveAfter = await stillLive();
            check(
                "a frozen network comes back on its own",
                lost && barTold && back && barBack && liveAfter && flow.flowing,
                `lost ${lost}, bar reconnecting ${barTold}, back ${back} after ${seconds(sharerFrozen)} s, bar back ${barBack}, resumed sharer ${resumed[0]} helper ${resumed[1]} times, frames ${flow.before} -> ${flow.after}`
            );
            const caught = (await catching).stdout.trim();
            check("a click made while the link is down never lands later", caught === "none" || caught === "", `the catcher got ${caught || "nothing"}`);

            // Closing While The Picture Is Down Says So At Once
            const freezingClose = freeze("a", 25);
            const lostAgain = await noticeIs("lost", 25);
            const start = Date.now();
            closeApp("a");
            const stopped = await toast(helper, "They stopped sharing", 30);
            const took = seconds(start);
            freezingClose.thaw();
            await freezingClose;
            stale = true;
            check("closing LetsControl while the picture is down says so at once", lostAgain && stopped && Number(took) < 5, `told ${stopped} ${took} s after the close, ${await toasts(helper)}`);
        },
    },
    {
        name: "crashes and closes",
        run: async () => {
            // The Sharer's Page Crashes
            await session();
            const sharerStart = Date.now();
            const sharerFrom = sharerLog().length;
            const helperFrom = helperLog().length;
            killRenderer("a");
            // The Crash Settles Before DevTools Can Reattach
            await wait(2000);
            await reconnect();
            const fresh = await passes(code(30));
            const quiet = !sharerLog().slice(sharerFrom).includes("Said ");
            const barGone = !bar().window;
            const helperEnded = await helperOff(60);
            const helperTold = helperLog().slice(helperFrom).includes('Said "They stopped sharing"');
            check("the sharer's page crashes during a session", fresh && quiet && barGone && helperEnded && helperTold, `new code ${fresh}, no message ${quiet}, bar gone ${barGone}, helper ended within ${seconds(sharerStart)} s, told ${helperTold}`);

            // The Helper's Page Crashes
            await session();
            const helperStart = Date.now();
            const sharerFromAgain = sharerLog().length;
            killRenderer("b");
            await wait(2000);
            await reconnect();
            const helperBack = await helperOff(30);
            const helperQuiet = (await toasts(helper)) === "";
            const sharerEnded = await sharerBack(60);
            const sharerTold = sharerLog().slice(sharerFromAgain).includes('Said "They disconnected"');
            check("the helper's page crashes during a session", helperBack && helperQuiet && sharerEnded && sharerTold, `helper back to its code ${helperBack}, no message ${helperQuiet}, sharer ended within ${seconds(helperStart)} s, told ${sharerTold}`);

            // The Helper's App Killed
            await session();
            const killed = Date.now();
            killApp("b");
            stale = true;
            const ended = await sharerBack(60);
            const gone = !bar().window;
            const lostTold = await toast(sharer, "Lost the connection", 5);
            check("the helper's app killed during a session", ended && gone && lostTold, `the sharer ended ${seconds(killed)} s later, bar gone ${gone}, ${await toasts(sharer)}`);
        },
    },
    {
        name: "keep sharing and nobody answers",
        own: true,
        run: async () => {
            await startCopies("-Check 8 -Ask 6");
            stale = true;

            // Nobody Answers The Question
            await enter(await digits());
            await asked();
            const askedAt = Date.now();
            const notAnswered = await toast(helper, "They chose not to share their screen", 20);
            const closed = await dialogGone();
            check("nobody answers the question", notAnswered && closed, `${seconds(askedAt)} s with -Ask 6`);

            // Keep Sharing Asked, Kept By A Real Click
            await session();
            const keep = await poll(() => {
                const button = barButton("Keep Sharing");
                return button?.status === "Sharing stops in a minute" ? button : null;
            }, 15);
            const helperSaw = await notice();
            if (keep) clickOn(keep.x, keep.y, "LetsControl");
            const keptBack = await poll(() => barSays("View Only") && !!barButton("Allow Control") && !barLit("Allow Control"), 5);
            const helperAfter = await notice();
            check("keep sharing asked and kept", !!keep && keptBack && helperSaw === "asking" && helperAfter === "none", `asked ${JSON.stringify(keep)}, helper saw ${helperSaw} then ${helperAfter}`);

            // Asked Again, Unanswered, Sharing Stops
            const start = Date.now();
            const stopped = await toast(sharer, "Sharing stopped, nobody said to keep going", 30);
            const helperTold = await toast(helper, "Sharing stopped, nobody said to keep going", 10);
            const gone = !bar().window;
            check("keep sharing unanswered", stopped && helperTold && gone, `${seconds(start)} s, bar gone ${gone}, ${await toasts(helper)}`);

            // The Sharer Closes LetsControl While Asked
            await helperOff(15);
            await enter(await digits());
            await asked();
            closeApp("a");
            const closedTold = await toast(helper, "They closed LetsControl before answering", 15);
            check("the sharer closes LetsControl while asked", closedTold, await toasts(helper));
        },
    },
    {
        name: "an outdated copy is told to update",
        own: true,
        run: async () => {
            await stopRelay();
            await startRelay(["--Update:Latest=9.9"]);
            await startCopies();
            stale = true;
            const sharerTold = await passes(sharer.until(`document.body.innerText.includes("Update LetsControl")`, 30));
            await helper.clickText("a.mud-nav-link", "Take Control");
            const helperTold = await passes(helper.until(`document.body.innerText.includes("Update LetsControl") && !document.querySelector("input")`, 30));
            await sharer.shot(`${folder}/outdated-sharer.png`);
            await stopRelay();
            await startRelay();
            check("an outdated copy is told to update", sharerTold && helperTold, `sharer ${sharerTold}, helper ${helperTold}`);
        },
    },
    {
        name: "a real resolution change moves clicks and the frame",
        when: () => process.env.RESOLUTION === "1",
        run: async () => {
            await session("Allow Control");
            const before = sharedScreen();

            // Only The Shared Monitor Changes, Smaller In Its Own Shape
            const device = sharerLog().split(/\r?\n/).filter((each) => each.includes("Shared Screen:")).at(-1).match(/Device = (\S+),/)[1];
            const smaller = before.width > before.height ? [1920, 1080] : [1080, 1920];
            const resolution = path.join(tests, "Set-Resolution.ps1");
            const measured = [];
            try {
                for (const [index, [width, height]] of [smaller, [before.width, before.height]].entries()) {
                    const count = (sharerLog().match(/Shared Screen:/g) ?? []).length;
                    execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", resolution, "-Device", device, ...(index === 1 ? ["-Reset"] : ["-Width", String(width), "-Height", String(height)])], { windowsHide: true });
                    await poll(() => (sharerLog().match(/Shared Screen:/g) ?? []).length > count && sharedScreen().width === width, 10);
                    const screen = sharedScreen();
                    const frame = await poll(() => {
                        const found = sharerWindows().find((each) => each.visible && each.title === "LetsControl Frame");
                        return found && found.left === screen.left && found.top === screen.top && found.width === screen.width && found.height === screen.height ? found : null;
                    }, 5);

                    // Spots Left Of The Helper's Window, Wherever Windows Moved It
                    let lands = true;
                    for (const [shareX, shareY] of [[0.15, 0.2], [0.3, 0.6]]) {
                        await pointAt(shareX, shareY);
                        lands &&= near(cursor(), pixelOf(screen, shareX, shareY));
                    }
                    measured.push({ size: `${screen.width} x ${screen.height}`, fits: !!frame, lands });
                }
            } finally {
                execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", resolution, "-Reset"], { windowsHide: true });
                goHome();
            }
            const ok = measured.length === 2 && measured[0].size === `${smaller[0]} x ${smaller[1]}` && measured[1].size === `${before.width} x ${before.height}` && measured.every((each) => each.fits && each.lands);
            check("a real resolution change moves clicks and the frame with it", ok, JSON.stringify(measured));
            await endSession();
        },
    },
    {
        name: "closed during a session, then too many tries",
        run: async () => {
            // The Sharer Closes LetsControl During A Session
            await session();
            const start = Date.now();
            closeApp("a");
            stale = true;
            const told = await toast(helper, "They stopped sharing", 10);
            check("the sharer closes LetsControl during a session", told, `${seconds(start)} s`);
            await helperOff(15);

            // Last, So Nothing Waits Out The Minute After
            for (let attempt = 0; attempt < 12; attempt++) {
                await new Promise((resolve) => {
                    const socket = new WebSocket("ws://localhost:5080/join/100");
                    socket.onerror = socket.onclose = () => resolve();
                });
            }
            await type("100000000");
            await helper.until(`!!${connectButton} && !${connectButton}.disabled`, 5).catch(() => null);
            await helper.clickText("button", "Connect");
            const refused = await toast(helper, "Too many tries");
            check("too many tries", refused, await toasts(helper));
        },
    },
];

const passStart = Date.now();
try {
    await startRelay();
    for (const [index, group] of groups.entries()) {
        const number = index + 1;
        if (number < Number(first) || number > Number(last) || skipped.includes(number)) continue;
        if (group.when && !group.when()) {
            console.log(`SKIP ${number} ${group.name}`);
            continue;
        }
        current = { number, checks: 0, passed: 0, start: Date.now(), last: Date.now() };
        try {
            if (stale && !group.own) await startCopies();
            await group.run();
        } catch (error) {
            check(group.name, false, String(error?.message ?? error).slice(0, 300));
            closeBoxes();
            stale = true;
            if (!relayNormal) {
                await stopRelay();
                await startRelay().catch(() => {});
            }
        }
        goHome();
        console.log(`== ${number} ${group.name}: ${current.passed} of ${current.checks} in ${seconds(current.start)} s`);
    }
} finally {
    closeBoxes();
    await stopRelay();
    goHome();
}

const summary = `${results.filter((each) => each.startsWith("PASS")).length} of ${results.length} passed in ${seconds(passStart)} s, ${joinCount} joins counted`;
fs.writeFileSync(path.join(folder, "edges.txt"), [...results, summary].join("\r\n"));
console.log(summary);
sharer?.close();
helper?.close();
process.exit(0);
