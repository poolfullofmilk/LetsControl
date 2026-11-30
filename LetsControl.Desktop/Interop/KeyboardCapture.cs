using System.Runtime.InteropServices;
using LetsControl.Services.Input;
using NLog;

namespace LetsControl.Desktop.Interop;

public static unsafe partial class KeyboardCapture
{
    private const int LowLevelKeyboard = 13;
    private const int KeyUp = 0x101;
    private const int SystemKeyUp = 0x105;
    private const uint ExtendedFlag = 0x1;
    private const uint EscapeKey = 0x1B;

    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();
    private static nint s_hook;
    private static nint s_window;
    private static Func<bool>? s_fullScreen;
    private static Action<string, bool>? s_send;

    // Only Keys Caught Going Down Are Caught Coming Up
    private static readonly HashSet<string> s_held = [];

    public static void Set(
        bool capturing,
        nint window,
        Func<bool> fullScreen,
        Action<string, bool> send
    )
    {
        // Hooked Only While Their Picture Has The Keyboard
        (s_window, s_fullScreen, s_send) = (window, fullScreen, send);
        if (s_hook != 0)
        {
            _ = UnhookWindowsHookEx(s_hook);
            s_hook = 0;
        }

        // Hooked Afresh Each Time, Windows Drops A Slow Hook Silently
        s_held.Clear();
        if (capturing)
        {
            s_hook = SetWindowsHookExW(LowLevelKeyboard, &OnKey, GetModuleHandleW(null), 0);
        }
    }

    [UnmanagedCallersOnly]
    private static nint OnKey(int code, nint message, nint data)
    {
        // Their Picture In Front, Every Key Is Theirs
        try
        {
            var key = (KeyInfo*)data;
            if (
                code >= 0
                && (uint)key->ExtraInfo != InputInjector.Marker
                && GetForegroundWindow() == s_window
                && !(key->VirtualKey == EscapeKey && s_fullScreen?.Invoke() == true)
                && InputInjector.CodeOf(
                    key->Scan,
                    (key->Flags & ExtendedFlag) != 0,
                    key->VirtualKey
                )
                    is { } name
            )
            {
                // A Key Up Never Seen Going Down Stays The Helper's
                var down = message is not KeyUp and not SystemKeyUp;
                if (down)
                {
                    s_held.Add(name);
                }

                if (down || s_held.Remove(name))
                {
                    s_send?.Invoke(name, down);
                    return 1;
                }
            }
        }
        catch (Exception exception)
        {
            // A Throw Here Ends The App, The Key Passes
            s_logger.Error(exception, "Failed To Catch A Key");
        }

        return CallNextHookEx(0, code, message, data);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInfo
    {
        public uint VirtualKey;
        public uint Scan;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [LibraryImport("user32.dll")]
    private static partial nint SetWindowsHookExW(
        int kind,
        delegate* unmanaged<int, nint, nint, nint> callback,
        nint module,
        uint thread
    );

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(nint hook);

    [LibraryImport("user32.dll")]
    private static partial nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);
}
