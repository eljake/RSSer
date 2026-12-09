using System.IO;
using System.Text.Json;

namespace RSSer;

public sealed class FeedStore(string filePath)
{
    public const string DefaultFeedUrl = "https://radar.cloudflare.com/zero-wire/cves/feed";

    public IReadOnlyList<string> LoadOrCreate()
    {
        if (!File.Exists(filePath))
        {
            Save([DefaultFeedUrl]);
            return [DefaultFeedUrl];
        }

        var urls = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(filePath))
            ?? throw new InvalidDataException("The saved feed list is empty or invalid.");
        var result = new List<string>();
        foreach (var url in urls)
        {
            if (!TryNormalizeUrl(url, out var normalized))
            {
                throw new InvalidDataException("The saved feed list contains an invalid HTTP or HTTPS URL.");
            }
            if (!result.Contains(normalized, StringComparer.Ordinal))
            {
                result.Add(normalized);
            }
        }
        return result;
    }

    public void Save(IEnumerable<string> urls)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $"{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(urls, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public static bool TryNormalizeUrl(string? value, out string normalized)
    {
        if (Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            normalized = uri.AbsoluteUri;
            return true;
        }
        normalized = string.Empty;
        return false;
    }
}
