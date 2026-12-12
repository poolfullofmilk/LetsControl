using System.Text.Json;
using System.Text.Json.Serialization;
using LetsControl.Data.Helpers;
using LetsShared.Desktop;
using NLog;

namespace LetsControl.Services.Storage;

public sealed record UserSettings(
    string? Server = null,
    WindowBounds? Window = null,
    bool BarInCorner = false,
    string? Screen = null,
    string? SeenCommit = null
)
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();
    private static readonly string s_filePath = Path.Combine(
        AppInfo.DataDirectory,
        "settings.json"
    );
    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    // Your Own Relay From Settings, Else The One Built In
    [JsonIgnore]
    public Uri ServerUri =>
        Uri.TryCreate(Server, UriKind.Absolute, out var server)
            ? server
            : new Uri(AppInfo.DefaultServer);

    public static UserSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(s_filePath)) ?? new();
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // Missing Or Broken, The Defaults Stand
            return new();
        }
    }

    public void Save()
    {
        try
        {
            // Written Whole Then Swapped In, Never Half A File
            Directory.CreateDirectory(AppInfo.DataDirectory);
            var temporary = s_filePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, s_json));
            File.Move(temporary, s_filePath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            s_logger.Warn($"Failed To Save Settings {exception.GetType().Name}");
        }
    }
}
