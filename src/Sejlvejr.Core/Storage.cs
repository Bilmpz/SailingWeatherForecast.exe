using System.Text.Json;

namespace Sejlvejr.Core;

/// <summary>Settings and notification memory as two small JSON files in %APPDATA%\Sejlvejr.</summary>
public sealed class Storage
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string directory;

    public Storage(string? directory = null)
    {
        this.directory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sejlvejr");
    }

    public string Directory => directory;
    private string SettingsPath => Path.Combine(directory, "settings.json");
    private string StatePath => Path.Combine(directory, "state.json");

    public bool SettingsExist => File.Exists(SettingsPath);

    public Settings LoadSettings() => (Read<Settings>(SettingsPath) ?? new Settings()).Normalized();

    public void SaveSettings(Settings settings) => Write(SettingsPath, settings.Normalized());

    public NotificationState LoadState() => Read<NotificationState>(StatePath) ?? new NotificationState();

    public void SaveState(NotificationState state) => Write(StatePath, state);

    private static T? Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Write<T>(string path, T value)
    {
        System.IO.Directory.CreateDirectory(directory);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Options));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Appends a line to fejl.log, for errors that would otherwise go unseen in a tray app.</summary>
    public void Log(string message)
    {
        try
        {
            System.IO.Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "fejl.log"), $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (IOException)
        {
            // logging must never be the thing that fails
        }
    }
}
