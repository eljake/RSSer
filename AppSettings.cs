using System.IO;
using System.Text.Json;

namespace RSSer;

public sealed class AppSettings
{
    public const int MinRefreshMinutes = 1;
    public const int MaxRefreshMinutes = 1440;
    public const int MinRetentionDays = 1;
    public const int MaxRetentionDays = 999;
    public const int MinMaxEntries = 1;
    public const int MaxMaxEntries = 999;

    public int RefreshIntervalMinutes { get; set; } = 5;
    public bool ShowPopups { get; set; } = true;
    public int RetentionDays { get; set; } = 30;
    public int MaxEntriesPerFeed { get; set; } = 999;

    public static AppSettings Load(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(filePath)) ?? new AppSettings();
                settings.RefreshIntervalMinutes = Math.Clamp(settings.RefreshIntervalMinutes, MinRefreshMinutes, MaxRefreshMinutes);
                settings.RetentionDays = Math.Clamp(settings.RetentionDays, MinRetentionDays, MaxRetentionDays);
                settings.MaxEntriesPerFeed = Math.Clamp(settings.MaxEntriesPerFeed, MinMaxEntries, MaxMaxEntries);
                return settings;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Fall back to defaults if the settings file is unreadable.
        }
        return new AppSettings();
    }

    public void Save(string filePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        var temporaryPath = filePath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporaryPath, filePath, overwrite: true);
    }
}
