# A Monitor's Resolution For This Sign In Only, Or Back
param([string]$Device, [int]$Width, [int]$Height, [switch]$Reset)
$ErrorActionPreference = "Stop"
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Resolution {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Mode {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, PositionX, PositionY, Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public short LogPixels;
        public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public int IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int index, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string device, ref Mode mode, IntPtr window, int flags, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string device, IntPtr mode, IntPtr window, int flags, IntPtr parameter);

    // Never Written To The Registry, A Restart Undoes It
    public static int Set(string device, int width, int height) {
        var mode = new Mode(); mode.Size = (short)Marshal.SizeOf(typeof(Mode));
        if (!EnumDisplaySettingsW(device, -1, ref mode)) return -100;
        mode.PelsWidth = width; mode.PelsHeight = height; mode.Fields = 0x80000 | 0x100000;
        return ChangeDisplaySettingsExW(device, ref mode, IntPtr.Zero, 0, IntPtr.Zero);
    }
    public static int Reset() { return ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero); }
}
'@
# Only A Named Monitor Changes, Never One By Default
if (-not $Reset -and -not $Device) { throw "Name The Monitor To Change" }
if ($Reset) { [Resolution]::Reset() } else { [Resolution]::Set($Device, $Width, $Height) }
