using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace LetsControl.Data.Helpers;

public static class AppInfo
{
    public const string DisplayName = "LetsControl";
    public const string Author = "Poolfullofmilk";

    // The Relay Every Copy Uses, A Setting Can Name Another
    public const string DefaultServer = "wss://letscontrol.azurewebsites.net";

    public static Version Version { get; } =
        Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0);

    // Shown Like The Release Tags, v1.0
    public static string VersionText { get; } = "v" + Version.ToString(Version.Build > 0 ? 3 : 2);

    // Windows 11 Keeps The Old Version Number, Its Build Tells
    public static string WindowsText { get; } =
        $"Windows 11 Build {Environment.OSVersion.Version.Build}";

    // Debug Builds Never Touch The Released App's Files
#if DEBUG
    public const string FolderName = "LetsControl Debug";
#else
    public const string FolderName = "LetsControl";
#endif

    // Tests Keep Every Write Under This Folder
    public static readonly string? SandboxRoot = Environment.GetEnvironmentVariable(
        "LETSCONTROL_ROOT"
    )
        is { Length: > 0 } root
        ? Path.GetFullPath(root)
        : null;

    // Settings
    public static readonly string DataDirectory = Path.Combine(
        BaseOf(Environment.SpecialFolder.ApplicationData, "AppData"),
        FolderName
    );

    // The Browser Profile, Disposable
    public static readonly string LocalDirectory = Path.Combine(
        BaseOf(Environment.SpecialFolder.LocalApplicationData, "LocalAppData"),
        FolderName
    );

    public static readonly string LogsDirectory = Path.Combine(
        BaseOf(Environment.SpecialFolder.MyDocuments, "Documents"),
        FolderName,
        "Logs"
    );

    public static string SignalName(string signal)
    {
        // A Sandbox Gets Its Own, Tests Never Reach The App
        if (SandboxRoot is not { } sandbox)
        {
            return $"{FolderName}.{signal}";
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sandbox.ToUpperInvariant()));
        return $"{FolderName}.{Convert.ToHexString(hash)[..16]}.{signal}";
    }

    private static string BaseOf(Environment.SpecialFolder folder, string sandboxName)
    {
        return SandboxRoot is { } sandbox
            ? Path.Combine(sandbox, sandboxName)
            : Environment.GetFolderPath(folder);
    }
}
