using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;

namespace LetsControl.Services.Input;

public static unsafe partial class ScreenMap
{
    static ScreenMap()
    {
        Debug.Assert(SelfTestPasses());
    }

    // How Many Monitors Windows Shows, For Switch Screen
    public static int Count => Monitors().Count;

    public static ScreenBounds AtPointer()
    {
        // Where People Look, Else The Main Monitor
        var monitors = Monitors();
        if (
            AppInfo.TestSwitch("LETSCONTROL_ONLY_SCREEN") is { } only
            && monitors.FirstOrDefault(screen => screen.Device == only) is { Width: > 0 } guarded
        )
        {
            // Tests On A Shared PC Stay On Their Own Screen
            return guarded;
        }

        var pointed = GetCursorPos(out var point)
            ? monitors.FirstOrDefault(screen =>
                point.X >= screen.Left
                && point.X < screen.Left + screen.Width
                && point.Y >= screen.Top
                && point.Y < screen.Top + screen.Height
            )
            : default;
        return pointed.Width > 0 ? pointed : Pick(monitors, null, 0, 0);
    }

    public static ScreenBounds Find(string? trackId, int width, int height)
    {
        // Chromium's Track Label Holds The EnumDisplayDevices Index
        var parts = trackId?.Split(':') ?? [];
        var device =
            parts is ["screen", var number, ..]
            && uint.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                ? DeviceAt(index)
                : null;
        return Pick(Monitors(), device, width, height);
    }

    public static ScreenBounds Pick(
        IReadOnlyList<ScreenBounds> monitors,
        string? device,
        int width,
        int height
    )
    {
        // The Name Unless Another Monitor Has The Size, Else Main
        bool Fits(ScreenBounds screen) =>
            (screen.Width == width && screen.Height == height)
            || (screen.Width == height && screen.Height == width);
        var sized = monitors.Where(Fits).ToList();
        var named = monitors.FirstOrDefault(screen => screen.Device == device);
        return named.Width > 0 && (Fits(named) || sized.Count == 0) ? named
            : sized.Count == 1 ? sized[0]
            : monitors.FirstOrDefault(screen => screen.Left == 0 && screen.Top == 0)
                is { Width: > 0 } main
                ? main
            : monitors.Count > 0 ? monitors[0]
            : default;
    }

    private static string? DeviceAt(uint index)
    {
        var device = new DisplayDevice { Size = sizeof(DisplayDevice) };
        return EnumDisplayDevicesW(null, index, &device, 0) ? new string(device.Name) : null;
    }

    private static List<ScreenBounds> Monitors()
    {
        // In Screen Pixels, The App Is Per Monitor DPI Aware
        var monitors = new List<ScreenBounds>();
        var handle = GCHandle.Alloc(monitors);
        try
        {
            _ = EnumDisplayMonitors(0, 0, &Collect, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return monitors;
    }

    [UnmanagedCallersOnly]
    private static int Collect(nint monitor, nint context, nint bounds, nint state)
    {
        var info = new MonitorInfo { Size = sizeof(MonitorInfo) };
        if (GetMonitorInfoW(monitor, &info))
        {
            ((List<ScreenBounds>)GCHandle.FromIntPtr(state).Target!).Add(
                new ScreenBounds(
                    new string(info.Device),
                    info.Left,
                    info.Top,
                    info.Right - info.Left,
                    info.Bottom - info.Top
                )
            );
        }

        return 1;
    }

    private static bool SelfTestPasses()
    {
        ScreenBounds main = new(@"\\.\DISPLAY1", 0, 0, 1920, 1080);
        ScreenBounds left = new(@"\\.\DISPLAY2", -1920, 0, 1920, 1080);
        ScreenBounds wide = new(@"\\.\DISPLAY3", 1920, 0, 2560, 1440);
        ScreenBounds[] screens = [main, left, wide];
        return Pick(screens, @"\\.\DISPLAY2", 1920, 1080) == left
            && Pick(screens, @"\\.\DISPLAY1", 1920, 1080) == main
            && Pick(screens, @"\\.\DISPLAY9", 2560, 1440) == wide
            && Pick(screens, @"\\.\DISPLAY3", 1920, 1080) == main
            && Pick(screens, null, 1080, 1920) == main
            && Pick(screens, @"\\.\DISPLAY3", 2560, 2560) == wide
            && Pick(screens, @"\\.\DISPLAY2", 2560, 2560) == left
            && Pick([], @"\\.\DISPLAY1", 1920, 1080) == default;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayDevice
    {
        public int Size;
        public fixed char Name[32];
        public fixed char String[128];
        public uint StateFlags;
        public fixed char Id[128];
        public fixed char Key[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int WorkLeft;
        public int WorkTop;
        public int WorkRight;
        public int WorkBottom;
        public uint Flags;
        public fixed char Device[32];
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevicesW(
        char* device,
        uint index,
        DisplayDevice* displayDevice,
        uint flags
    );

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(
        nint deviceContext,
        nint clip,
        delegate* unmanaged<nint, nint, nint, nint, int> callback,
        nint state
    );

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor, MonitorInfo* info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Point point);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }
}
