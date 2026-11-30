using System.Diagnostics;
using System.Runtime.InteropServices;
using LetsControl.Data.ViewModels;

namespace LetsControl.Services.Input;

public sealed record RemoteInput(
    string Kind,
    double X,
    double Y,
    int Button,
    double DeltaX,
    double DeltaY,
    string? Code,
    bool Down,
    string? Text,
    bool Hidden
);

public static partial class InputInjector
{
    private const uint MouseInput = 0;
    private const nint NoActivate = 0x8000000;
    private const uint NextWindow = 2;
    private const uint KeyboardInput = 1;
    private const uint Move = 0x1;
    private const uint Wheel = 0x800;
    private const uint HorizontalWheel = 0x1000;
    private const uint VirtualDesk = 0x4000;
    private const uint Absolute = 0x8000;
    private const uint Extended = 0x1;
    private const uint KeyUp = 0x2;
    private const uint ScanCode = 0x8;
    private const uint Unicode = 0x4;

    // On Every Input Sent Here, So The Bar Knows Theirs
    public const uint Marker = 0x4C435254;

    // A Pasted Text Types This Much At Most
    public const int MostText = 2000;

    // A Wheel Notch, And The Most One Message May Turn
    private const int Notch = 120;
    private const int MostWheel = 10 * Notch;

    // Left, Middle, Right, Back And Forward, In The Page's Order
    private static readonly (uint Down, uint Up, uint Data)[] s_buttons =
    [
        (0x2, 0x4, 0),
        (0x20, 0x40, 0),
        (0x8, 0x10, 0),
        (0x80, 0x100, 1),
        (0x80, 0x100, 2),
    ];

    // Set 1 Scan Codes By Key Code, 0xE0 Marks Extended
    private static readonly Dictionary<string, ushort> s_scanCodes = new()
    {
        ["Escape"] = 0x01,
        ["Digit1"] = 0x02,
        ["Digit2"] = 0x03,
        ["Digit3"] = 0x04,
        ["Digit4"] = 0x05,
        ["Digit5"] = 0x06,
        ["Digit6"] = 0x07,
        ["Digit7"] = 0x08,
        ["Digit8"] = 0x09,
        ["Digit9"] = 0x0A,
        ["Digit0"] = 0x0B,
        ["Minus"] = 0x0C,
        ["Equal"] = 0x0D,
        ["Backspace"] = 0x0E,
        ["Tab"] = 0x0F,
        ["KeyQ"] = 0x10,
        ["KeyW"] = 0x11,
        ["KeyE"] = 0x12,
        ["KeyR"] = 0x13,
        ["KeyT"] = 0x14,
        ["KeyY"] = 0x15,
        ["KeyU"] = 0x16,
        ["KeyI"] = 0x17,
        ["KeyO"] = 0x18,
        ["KeyP"] = 0x19,
        ["BracketLeft"] = 0x1A,
        ["BracketRight"] = 0x1B,
        ["Enter"] = 0x1C,
        ["ControlLeft"] = 0x1D,
        ["KeyA"] = 0x1E,
        ["KeyS"] = 0x1F,
        ["KeyD"] = 0x20,
        ["KeyF"] = 0x21,
        ["KeyG"] = 0x22,
        ["KeyH"] = 0x23,
        ["KeyJ"] = 0x24,
        ["KeyK"] = 0x25,
        ["KeyL"] = 0x26,
        ["Semicolon"] = 0x27,
        ["Quote"] = 0x28,
        ["Backquote"] = 0x29,
        ["ShiftLeft"] = 0x2A,
        ["Backslash"] = 0x2B,
        ["KeyZ"] = 0x2C,
        ["KeyX"] = 0x2D,
        ["KeyC"] = 0x2E,
        ["KeyV"] = 0x2F,
        ["KeyB"] = 0x30,
        ["KeyN"] = 0x31,
        ["KeyM"] = 0x32,
        ["Comma"] = 0x33,
        ["Period"] = 0x34,
        ["Slash"] = 0x35,
        ["ShiftRight"] = 0x36,
        ["NumpadMultiply"] = 0x37,
        ["AltLeft"] = 0x38,
        ["Space"] = 0x39,
        ["CapsLock"] = 0x3A,
        ["F1"] = 0x3B,
        ["F2"] = 0x3C,
        ["F3"] = 0x3D,
        ["F4"] = 0x3E,
        ["F5"] = 0x3F,
        ["F6"] = 0x40,
        ["F7"] = 0x41,
        ["F8"] = 0x42,
        ["F9"] = 0x43,
        ["F10"] = 0x44,
        ["ScrollLock"] = 0x46,
        ["Numpad7"] = 0x47,
        ["Numpad8"] = 0x48,
        ["Numpad9"] = 0x49,
        ["NumpadSubtract"] = 0x4A,
        ["Numpad4"] = 0x4B,
        ["Numpad5"] = 0x4C,
        ["Numpad6"] = 0x4D,
        ["NumpadAdd"] = 0x4E,
        ["Numpad1"] = 0x4F,
        ["Numpad2"] = 0x50,
        ["Numpad3"] = 0x51,
        ["Numpad0"] = 0x52,
        ["NumpadDecimal"] = 0x53,
        ["IntlBackslash"] = 0x56,
        ["F11"] = 0x57,
        ["F12"] = 0x58,
        ["IntlRo"] = 0x73,
        ["IntlYen"] = 0x7D,
        ["NumpadEnter"] = 0xE01C,
        ["ControlRight"] = 0xE01D,
        ["NumpadDivide"] = 0xE035,
        ["PrintScreen"] = 0xE037,
        ["AltRight"] = 0xE038,
        ["Home"] = 0xE047,
        ["ArrowUp"] = 0xE048,
        ["PageUp"] = 0xE049,
        ["ArrowLeft"] = 0xE04B,
        ["ArrowRight"] = 0xE04D,
        ["End"] = 0xE04F,
        ["ArrowDown"] = 0xE050,
        ["PageDown"] = 0xE051,
        ["Insert"] = 0xE052,
        ["Delete"] = 0xE053,
        ["MetaLeft"] = 0xE05B,
        ["MetaRight"] = 0xE05C,
        ["ContextMenu"] = 0xE05D,
    };

    // Pause And Num Lock Share A Scan Code
    private static readonly Dictionary<string, (ushort Key, uint Flags)> s_virtualKeys = new()
    {
        ["Pause"] = (0x13, 0),
        ["NumLock"] = (0x90, Extended),
    };

    // The Same Table Read Backwards, For The Helper's Own Keyboard
    private static readonly Dictionary<ushort, string> s_codesByScan = s_scanCodes.ToDictionary(
        pair => pair.Value,
        pair => pair.Key
    );

    // Held Now, Let Go When Control Or The Session Ends
    private static readonly HashSet<string> s_keysDown = [];
    private static readonly HashSet<int> s_buttonsDown = [];

    static InputInjector()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static void Apply(RemoteInput input, ScreenBounds screen)
    {
        switch (input.Kind)
        {
            case "move":
                SendMouse(screen, input.X, input.Y, Move, 0);
                break;
            case "down" or "up" when input.Button is >= 0 and < 5:
                var (down, up, data) = s_buttons[input.Button];
                var isDown = input.Kind == "down";
                if (isDown ? s_buttonsDown.Add(input.Button) : s_buttonsDown.Remove(input.Button))
                {
                    SendMouse(screen, input.X, input.Y, Move | (isDown ? down : up), data);
                }

                break;
            case "wheel":
                if (WheelOf(input.DeltaY) is not 0 and var vertical)
                {
                    Send(Mouse(0, 0, Wheel, unchecked((uint)vertical)));
                }

                if (WheelOf(input.DeltaX) is not 0 and var horizontal)
                {
                    Send(Mouse(0, 0, HorizontalWheel, unchecked((uint)horizontal)));
                }

                break;
            case "key" when input.Code is { } code && IsKnown(code):
                // Held Keys Repeat, Only Keys Pressed Here Are Released
                if (input.Down)
                {
                    s_keysDown.Add(code);
                    SendKey(code, true);
                }
                else if (s_keysDown.Remove(code))
                {
                    SendKey(code, false);
                }

                break;
        }
    }

    public static bool ReachesThisApp(RemoteInput input, ScreenBounds screen)
    {
        // Letting Go Always Lands, Nothing Stays Held
        switch (input.Kind)
        {
            case "down":
                var (x, y) = PixelOf(screen, input.X, input.Y);
                return CoversPoint(x, y);
            case "wheel":
                return GetCursorPos(out var point) && CoversPoint(point.X, point.Y);
            case "key" when input.Down:
            case "text":
                return IsOwnWindow(GetForegroundWindow());
            default:
                return false;
        }
    }

    private static bool CoversPoint(int x, int y)
    {
        // Any Window Of Ours There, Whatever Lies Above It
        for (var window = GetTopWindow(0); window != 0; window = GetWindow(window, NextWindow))
        {
            if (
                IsOwnWindow(window)
                && IsWindowVisible(window)
                && !IsIconic(window)
                && GetWindowRect(window, out var rect)
                && x >= rect.Left
                && x < rect.Right
                && y >= rect.Top
                && y < rect.Bottom
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOwnWindow(nint window)
    {
        // The Bar, Frame And Dot Never Activate
        var root = window == 0 ? 0 : GetAncestor(window, 2);
        return root != 0
            && GetWindowThreadProcessId(root, out var process) != 0
            && process == Environment.ProcessId
            && (GetWindowLongPtrW(root, -20) & NoActivate) == 0;
    }

    public static void Type(string text)
    {
        // Typed As Characters, So Any Keyboard Layout Reads The Same
        ReleaseAll();
        foreach (var input in TextInputs(text))
        {
            Send(input);
        }
    }

    public static (int X, int Y) PixelOf(ScreenBounds screen, double x, double y)
    {
        // A Share Of The Picture Becomes One Screen Pixel
        return (
            screen.Left + (int)Math.Round(Share(x) * Math.Max(0, screen.Width - 1)),
            screen.Top + (int)Math.Round(Share(y) * Math.Max(0, screen.Height - 1))
        );
    }

    public static void ReleaseAll()
    {
        // Nothing Stays Held After The Helper Lets Go
        foreach (var code in s_keysDown)
        {
            SendKey(code, false);
        }

        foreach (var button in s_buttonsDown)
        {
            Send(Mouse(0, 0, s_buttons[button].Up, s_buttons[button].Data));
        }

        s_keysDown.Clear();
        s_buttonsDown.Clear();
    }

    public static string? CodeOf(uint scan, bool extended, uint virtualKey)
    {
        // A Key On This Keyboard, Named Like The Page
        if (s_virtualKeys.FirstOrDefault(pair => pair.Value.Key == virtualKey).Key is { } named)
        {
            return named;
        }

        return s_codesByScan.GetValueOrDefault(
            (ushort)((scan & 0xFFu) | (extended ? 0xE000u : 0u))
        );
    }

    private static bool IsKnown(string code)
    {
        return s_scanCodes.ContainsKey(code) || s_virtualKeys.ContainsKey(code);
    }

    private static void SendKey(string code, bool down)
    {
        if (s_scanCodes.TryGetValue(code, out var scan))
        {
            Send(
                Key(
                    0,
                    (ushort)(scan & 0xFF),
                    ScanCode | (scan > 0xFF ? Extended : 0) | (down ? 0 : KeyUp)
                )
            );
        }
        else if (s_virtualKeys.TryGetValue(code, out var virtualKey))
        {
            Send(Key(virtualKey.Key, 0, virtualKey.Flags | (down ? 0 : KeyUp)));
        }
    }

    private static void SendMouse(ScreenBounds screen, double x, double y, uint flags, uint data)
    {
        // A Share Becomes A Pixel, Then 0 To 65535 Overall
        var (left, top, width, height) = (
            GetSystemMetrics(76),
            GetSystemMetrics(77),
            Math.Max(1, GetSystemMetrics(78)),
            Math.Max(1, GetSystemMetrics(79))
        );
        var (pixelX, pixelY) = PixelOf(screen, x, y);
        Send(
            Mouse(
                AbsoluteOf(pixelX - left, width),
                AbsoluteOf(pixelY - top, height),
                flags | Absolute | VirtualDesk,
                data
            )
        );
    }

    private static int AbsoluteOf(int pixel, int span)
    {
        // The Pixel's Middle, So Either Rounding Lands On It
        return Math.Clamp((int)((pixel + 0.5) * 65536 / span), 0, 65535);
    }

    private static double Share(double value)
    {
        return double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
    }

    private static IEnumerable<Input> TextInputs(string text)
    {
        // New Lines Press Enter, Tabs Press Tab, Returns Are Dropped
        foreach (var character in Shortened(text))
        {
            if (character is '\r')
            {
                continue;
            }

            var (virtualKey, scan, flags) = character switch
            {
                '\n' => ((ushort)0, (ushort)0x1C, ScanCode),
                '\t' => ((ushort)0, (ushort)0x0F, ScanCode),
                _ => ((ushort)0, (ushort)character, Unicode),
            };
            yield return Key(virtualKey, scan, flags);
            yield return Key(virtualKey, scan, flags | KeyUp);
        }
    }

    public static string Shortened(string text)
    {
        // Never Half An Emoji At The Cut
        if (text.Length <= MostText)
        {
            return text;
        }

        return text[..(char.IsHighSurrogate(text[MostText - 1]) ? MostText - 1 : MostText)];
    }

    private static int WheelOf(double units)
    {
        return double.IsFinite(units)
            ? (int)Math.Clamp(Math.Round(units), -MostWheel, MostWheel)
            : 0;
    }

    private static Input Mouse(int x, int y, uint flags, uint data)
    {
        return new Input
        {
            Type = MouseInput,
            Data = new InputUnion
            {
                Mouse = new MouseData
                {
                    X = x,
                    Y = y,
                    Data = data,
                    Flags = flags,
                    ExtraInfo = (nint)Marker,
                },
            },
        };
    }

    private static Input Key(ushort virtualKey, ushort scan, uint flags)
    {
        return new Input
        {
            Type = KeyboardInput,
            Data = new InputUnion
            {
                Keyboard = new KeyboardData
                {
                    VirtualKey = virtualKey,
                    Scan = scan,
                    Flags = flags,
                    ExtraInfo = (nint)Marker,
                },
            },
        };
    }

    private static unsafe void Send(Input input)
    {
        // Windows Refuses Input Into Apps Running As Administrator, Quietly
        _ = SendInput(1, &input, sizeof(Input));
    }

    private static bool SelfTestPasses()
    {
        // Every Value Maps Back Through MulDiv To Its Pixel
        static int Back(int value, int span) => (int)((long)value * span / 65536);
        int[] spans = [1366, 1920, 3840, 5760];
        return spans.All(span =>
                Enumerable.Range(0, span).All(pixel => Back(AbsoluteOf(pixel, span), span) == pixel)
            )
            && s_scanCodes.Values.Distinct().Count() == s_scanCodes.Count
            && s_scanCodes.Values.All(scan => scan < 0x80 || scan >> 8 == 0xE0)
            && Share(double.NaN) == 0
            && Share(2) == 1
            && WheelOf(1e9) == MostWheel
            && TextInputs("a\r\n\u00E9").Count() == 6
            && TextInputs(new string('x', MostText + 5)).Count() == MostText * 2
            && Shortened(new string('x', MostText - 1) + "\U0001F600").Length == MostText - 1
            && TextInputs("\n").First().Data.Keyboard is { Scan: 0x1C, Flags: ScanCode }
            && TextInputs("\u00E9").Last().Data.Keyboard is { Scan: 0xE9, Flags: Unicode | KeyUp }
            && CodeOf(0x5B, true, 0x5B) == "MetaLeft"
            && CodeOf(0x0F, false, 0x09) == "Tab"
            && CodeOf(0x21D, false, 0xA2) == "ControlLeft"
            && CodeOf(0x45, true, 0x90) == "NumLock"
            && CodeOf(0x45, false, 0x13) == "Pause"
            && CodeOf(0x1C, true, 0x0D) == "NumpadEnter"
            && CodeOf(0x7F, false, 0) is null
            && s_scanCodes.All(pair => CodeOf(pair.Value, pair.Value > 0xFF, 0) == pair.Key);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseData Mouse;

        [FieldOffset(0)]
        public KeyboardData Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardData
    {
        public ushort VirtualKey;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [LibraryImport("user32.dll")]
    private static unsafe partial uint SendInput(uint count, Input* inputs, int size);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out CursorPoint point);

    [LibraryImport("user32.dll")]
    private static partial nint GetTopWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint relation);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out WindowRectangle rectangle);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowLongPtrW(nint window, int index);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint kind);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
