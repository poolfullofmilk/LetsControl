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
        Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);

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

    // STUN Only, Fixed So No Relay Adds Its Own
    public const string IceServers =
        "[{\"urls\":[\"stun:stun.cloudflare.com:3478\",\"stun:stun.l.google.com:19302\"]}]";

    // Where An Outdated Copy Sends People For The Newest
    public const string ReleasesPage =
        "https://github.com/poolfullofmilk/LetsControl/releases/latest";

    // Tests Keep Every Write Under This Folder
    public static readonly string? SandboxRoot = TestSwitch("LETSCONTROL_ROOT") is { } root
        ? Path.GetFullPath(root)
        : null;

    public static string? TestSwitch(string name)
    {
        // Debug Builds Read Test Switches, Release Builds Never Do
#if DEBUG
        return Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;
#else
        _ = name;
        return null;
#endif
    }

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

    // On This PC Only, Never Synced Like Documents
    public static readonly string LogsDirectory = Path.Combine(LocalDirectory, "Logs");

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
