using NLog;

namespace LetsControl.Services.Storage;

public static class OldUnpacks
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    public static void Remove()
    {
        // A Release Unpacks To %Temp%\.net\LetsControl_v<version>\<id>
        var current = new DirectoryInfo(
            AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)
        );
        var version = current.Parent;
        if (
            version?.Parent is not { } unpacks
            || !version.Name.StartsWith("LetsControl_v", StringComparison.Ordinal)
        )
        {
            return;
        }

        // Every Older Version's Copy, And Older Builds Of This One
        var old = unpacks
            .EnumerateDirectories("LetsControl_v*")
            .Where(folder => folder.FullName != version.FullName)
            .Concat(
                version.EnumerateDirectories().Where(folder => folder.FullName != current.FullName)
            );
        foreach (var folder in old)
        {
            try
            {
                folder.Delete(recursive: true);
                s_logger.Info($"Removed The Old Unpacked Copy {folder.Name}");
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                // Still In Use Or Locked, Tried Again Next Start
                s_logger.Debug(
                    $"Kept The Old Unpacked Copy {folder.Name}, {exception.GetType().Name}"
                );
            }
        }
    }
}
