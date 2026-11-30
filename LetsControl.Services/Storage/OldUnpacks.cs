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
        if (version?.Parent is not { } unpacks || VersionOf(version.Name) is not { } running)
        {
            return;
        }

        // Every Older Version's Copy, And Older Builds Of This One
        var old = unpacks
            .EnumerateDirectories("LetsControl_v*")
            .Where(folder => VersionOf(folder.Name) is { } found && found < running)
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

    private static Version? VersionOf(string folder)
    {
        // A Newer Version's Copy Is Never Ours To Remove
        const string Prefix = "LetsControl_v";
        return
            folder.StartsWith(Prefix, StringComparison.Ordinal)
            && Version.TryParse(folder[Prefix.Length..], out var version)
            ? version
            : null;
    }
}
