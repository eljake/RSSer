using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RSSer;

public sealed record CachedFeed(string Url, string Title, bool HasLoaded, bool HasUnread,
    List<FeedEntry> Entries, Dictionary<string, DateTimeOffset> FirstSeen);

public sealed class FeedEntryStore(string directory)
{
    private string GetPath(string url) => Path.Combine(directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))) + ".json");

    public CachedFeed? Load(string url)
    {
        var path = GetPath(url);
        if (!File.Exists(path))
        {
            return null;
        }
        using var stream = File.OpenRead(path);
        var cache = JsonSerializer.Deserialize<CachedFeed>(stream);
        if (cache is null || cache.Url != url || cache.Title is null ||
            cache.Entries is null || cache.FirstSeen is null ||
            cache.Entries.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Id) ||
                entry.Title is null || entry.Summary is null ||
                !cache.FirstSeen.ContainsKey(entry.Id) ||
                (entry.Link is not null && (!entry.Link.IsAbsoluteUri ||
                    (entry.Link.Scheme != Uri.UriSchemeHttp && entry.Link.Scheme != Uri.UriSchemeHttps)))) ||
            cache.Entries.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count() != cache.Entries.Count ||
            (!cache.HasLoaded && (cache.Entries.Count > 0 || cache.FirstSeen.Count > 0)))
        {
            throw new InvalidDataException("The saved entry cache is invalid.");
        }
        return cache;
    }

    public void Save(CachedFeed cache)
    {
        Directory.CreateDirectory(directory);
        var path = GetPath(cache.Url);
        var temporaryPath = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = File.Create(temporaryPath))
            {
                JsonSerializer.Serialize(stream, cache);
            }
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public void Delete(string url)
    {
        try
        {
            File.Delete(GetPath(url));
        }
        catch (DirectoryNotFoundException)
        {
            // No entries have been saved yet.
        }
    }
}
