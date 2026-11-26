using System.Diagnostics;

namespace LetsControl.Desktop.Helpers;

public static class Formatter
{
    static Formatter()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static string FormatDuration(TimeSpan length)
    {
        // Zero Parts Left Out, Like LetsClip: 1h5m, 4m12s, 0s
        var seconds = (long)Math.Max(0, length.TotalSeconds);
        var parts = new[] { (seconds / 3600, "h"), (seconds / 60 % 60, "m"), (seconds % 60, "s") }
            .Where(part => part.Item1 > 0)
            .Select(part => $"{part.Item1}{part.Item2}");
        return seconds == 0 ? "0s" : string.Concat(parts);
    }

    private static bool SelfTestPasses()
    {
        return FormatDuration(TimeSpan.Zero) == "0s"
            && FormatDuration(TimeSpan.FromSeconds(252)) == "4m12s"
            && FormatDuration(TimeSpan.FromSeconds(3605)) == "1h5s"
            && FormatDuration(TimeSpan.FromMinutes(60)) == "1h"
            && FormatDuration(TimeSpan.FromSeconds(-3)) == "0s";
    }
}
