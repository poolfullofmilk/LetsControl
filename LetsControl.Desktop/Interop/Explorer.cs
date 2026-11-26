using System.ComponentModel;
using System.Diagnostics;
using NLog;

namespace LetsControl.Desktop.Interop;

public static class Explorer
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    public static void Open(string target)
    {
        // A File Or Folder In Its Default App, Through Explorer
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\""))?.Dispose();
        }
        catch (Win32Exception exception)
        {
            // A Failed Shell Launch Never Fails What Asked
            s_logger.Warn($"Failed To Open Explorer {exception.GetType().Name}");
        }
    }

    public static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Open(folder);
    }
}
