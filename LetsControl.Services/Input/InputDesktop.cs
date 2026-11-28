using System.Runtime.InteropServices;

namespace LetsControl.Services.Input;

public static unsafe partial class InputDesktop
{
    private const uint ReadObjects = 0x1;
    private const int Name = 2;

    public static bool IsDefault()
    {
        // A Security Prompt Or The Lock Screen Takes The Input
        var desktop = OpenInputDesktop(0, false, ReadObjects);
        if (desktop == 0)
        {
            return false;
        }

        try
        {
            var name = stackalloc char[32];
            return GetUserObjectInformationW(desktop, Name, name, 64, out var length)
                && new string(name, 0, Math.Max(0, (int)(length / 2) - 1)) == "Default";
        }
        finally
        {
            _ = CloseDesktop(desktop);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint OpenInputDesktop(
        uint flags,
        [MarshalAs(UnmanagedType.Bool)] bool inherit,
        uint access
    );

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetUserObjectInformationW(
        nint handle,
        int index,
        char* information,
        uint length,
        out uint needed
    );

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(nint desktop);
}
