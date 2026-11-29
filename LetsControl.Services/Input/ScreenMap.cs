using System.Diagnostics;
using System.Runtime.InteropServices;
using LetsControl.Data.Helpers;
using LetsControl.Data.ViewModels;

namespace LetsControl.Services.Input;

public static unsafe partial class ScreenMap
{
    // Display Configuration Requests
    private const uint OnlyActivePaths = 0x2;
    private const int SourceNameRequest = 1;
    private const int TargetNameRequest = 2;

    static ScreenMap()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static IReadOnlyList<ScreenBounds> All()
    {
        // Left To Right, Like Windows' Display Settings
        var monitors = Monitors();
        if (
            AppInfo.TestSwitch("LETSCONTROL_ONLY_SCREEN") is { } only
            && monitors.FirstOrDefault(screen => screen.Device == only) is { Width: > 0 } guarded
        )
        {
            // Tests On A Shared PC Offer Only Their Own Screen
            return [guarded];
        }

        return [.. monitors.OrderBy(screen => screen.Left).ThenBy(screen => screen.Top)];
    }

    public static ScreenBounds AtPointer()
    {
        // Where People Look, Else The Main Monitor
        var monitors = All();
        var pointed = GetCursorPos(out var point)
            ? monitors.FirstOrDefault(screen =>
                point.X >= screen.Left
                && point.X < screen.Left + screen.Width
                && point.Y >= screen.Top
                && point.Y < screen.Top + screen.Height
            )
            : default;
        return pointed.Width > 0 ? pointed : Pick(monitors, null);
    }

    public static ScreenBounds Named(string? device)
    {
        return Pick(All(), device);
    }

    public static ScreenBounds Pick(IReadOnlyList<ScreenBounds> monitors, string? device)
    {
        // The Named Monitor, Else The Main One, Else Any
        return monitors.FirstOrDefault(screen => screen.Device == device) is { Width: > 0 } named
                ? named
            : monitors.FirstOrDefault(screen => screen.Left == 0 && screen.Top == 0)
                is { Width: > 0 } main
                ? main
            : monitors.Count > 0 ? monitors[0]
            : default;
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

        // Each Monitor's Own Name And Refresh Rate, Else Display N
        var details = DisplayDetails();
        for (var index = 0; index < monitors.Count; index++)
        {
            var screen = monitors[index];
            details.TryGetValue(screen.Device, out var detail);
            monitors[index] = screen with
            {
                Name = string.IsNullOrWhiteSpace(detail.Name)
                    ? $"Display {index + 1}"
                    : detail.Name,
                RefreshRate = detail.RefreshRate > 1 ? detail.RefreshRate : 60,
            };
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

    private static Dictionary<string, (string Name, int RefreshRate)> DisplayDetails()
    {
        // LetsClip's Way: Display Config Names Each Active Monitor
        var details = new Dictionary<string, (string Name, int RefreshRate)>(
            StringComparer.OrdinalIgnoreCase
        );
        if (GetDisplayConfigBufferSizes(OnlyActivePaths, out var pathCount, out var modeCount) != 0)
        {
            return details;
        }

        var paths = new PathInfo[pathCount];
        var modes = new ModeInfo[modeCount];
        fixed (PathInfo* pathPointer = paths)
        fixed (ModeInfo* modePointer = modes)
        {
            if (
                QueryDisplayConfig(
                    OnlyActivePaths,
                    ref pathCount,
                    pathPointer,
                    ref modeCount,
                    modePointer,
                    0
                ) != 0
            )
            {
                return details;
            }
        }

        foreach (var path in paths.AsSpan(0, (int)pathCount))
        {
            var source = new SourceName
            {
                Type = SourceNameRequest,
                Size = (uint)sizeof(SourceName),
                AdapterLow = path.SourceAdapterLow,
                AdapterHigh = path.SourceAdapterHigh,
                Id = path.SourceId,
            };
            var target = new TargetName
            {
                Type = TargetNameRequest,
                Size = (uint)sizeof(TargetName),
                AdapterLow = path.TargetAdapterLow,
                AdapterHigh = path.TargetAdapterHigh,
                Id = path.TargetId,
            };
            if (
                DisplayConfigGetDeviceInfo(&source) != 0
                || DisplayConfigGetDeviceInfo(&target) != 0
            )
            {
                continue;
            }

            // The Target's Own Fraction Rounded, 59.94 Hz Reads 60
            var hertz =
                path.RefreshDenominator == 0
                    ? 0
                    : (int)Math.Round(path.RefreshNumerator / (double)path.RefreshDenominator);
            details.TryAdd(
                new string(source.ViewGdiDeviceName).TrimEnd('\0'),
                (new string(target.MonitorFriendlyDeviceName).TrimEnd('\0'), hertz)
            );
        }

        return details;
    }

    private static bool SelfTestPasses()
    {
        ScreenBounds main = new(@"\\.\DISPLAY1", 0, 0, 1920, 1080);
        ScreenBounds left = new(@"\\.\DISPLAY2", -1920, 0, 1920, 1080);
        ScreenBounds wide = new(@"\\.\DISPLAY3", 1920, 0, 2560, 1440);
        ScreenBounds[] screens = [left, main, wide];
        return Pick(screens, @"\\.\DISPLAY2") == left
            && Pick(screens, @"\\.\DISPLAY3") == wide
            && Pick(screens, @"\\.\DISPLAY9") == main
            && Pick(screens, null) == main
            && Pick([left, wide], null) == left
            && Pick([], @"\\.\DISPLAY1") == default;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        // DISPLAYCONFIG_PATH_INFO
        public uint SourceAdapterLow;
        public int SourceAdapterHigh;
        public uint SourceId;
        public uint SourceModeIndex;
        public uint SourceStatus;
        public uint TargetAdapterLow;
        public int TargetAdapterHigh;
        public uint TargetId;
        public uint TargetModeIndex;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint TargetStatus;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct ModeInfo
    {
        // DISPLAYCONFIG_MODE_INFO, Read Only Through Query
        [FieldOffset(0)]
        public uint InfoType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SourceName
    {
        // DISPLAYCONFIG_SOURCE_DEVICE_NAME
        public int Type;
        public uint Size;
        public uint AdapterLow;
        public int AdapterHigh;
        public uint Id;
        public fixed char ViewGdiDeviceName[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TargetName
    {
        // DISPLAYCONFIG_TARGET_DEVICE_NAME
        public int Type;
        public uint Size;
        public uint AdapterLow;
        public int AdapterHigh;
        public uint Id;
        public uint Flags;
        public uint OutputTechnology;
        public ushort ManufactureId;
        public ushort ProductCodeId;
        public uint ConnectorInstance;
        public fixed char MonitorFriendlyDeviceName[64];
        public fixed char MonitorDevicePath[128];
    }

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
    private static partial int GetDisplayConfigBufferSizes(
        uint flags,
        out uint pathCount,
        out uint modeCount
    );

    [LibraryImport("user32.dll")]
    private static partial int QueryDisplayConfig(
        uint flags,
        ref uint pathCount,
        PathInfo* paths,
        ref uint modeCount,
        ModeInfo* modes,
        nint topology
    );

    [LibraryImport("user32.dll")]
    private static partial int DisplayConfigGetDeviceInfo(void* request);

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
