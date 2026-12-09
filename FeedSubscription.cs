using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RSSer;

public sealed class FeedSubscription : INotifyPropertyChanged
{
    private readonly HashSet<string> _knownEntryIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _firstSeen = new(StringComparer.Ordinal);
    private string _title;
    private string _status = "Waiting to load...";
    private bool _hasLoaded;
    private bool _hasUnread;

    public FeedSubscription(string url)
    {
        Url = url;
        _title = new Uri(url).Host;
        EntriesView = System.Windows.Data.CollectionViewSource.GetDefaultView(Entries);
    }

    public string Url { get; }
    public string Title => _title;
    public string DisplayName => _hasUnread ? $"{_title} (new)" : _title;
    public string Status => _status;
    public bool HasUnread => _hasUnread;
    public ObservableCollection<FeedEntry> Entries { get; } = [];

    public System.ComponentModel.ICollectionView EntriesView { get; }

    public void SetSearch(string? text)
    {
        var terms = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        EntriesView.Filter = terms.Length == 0
            ? null
            : item => item is FeedEntry entry && terms.All(term =>
                entry.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                entry.Summary.Contains(term, StringComparison.CurrentCultureIgnoreCase));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CachedFeed CreateCache() => new(Url, Title, _hasLoaded, HasUnread,
        Entries.ToList(), new Dictionary<string, DateTimeOffset>(_firstSeen, StringComparer.Ordinal));

    public void Restore(CachedFeed cache, DateTimeOffset cutoff, int maxEntries)
    {
        if (cache.Url != Url)
        {
            throw new ArgumentException("The cached feed URL does not match this subscription.", nameof(cache));
        }
        _title = cache.Title;
        _hasLoaded = cache.HasLoaded;
        _knownEntryIds.Clear();
        _firstSeen.Clear();
        foreach (var (id, firstSeen) in cache.FirstSeen)
        {
            _knownEntryIds.Add(id);
            _firstSeen.Add(id, firstSeen);
        }
        Entries.Clear();
        foreach (var entry in cache.Entries)
        {
            Entries.Add(entry);
        }
        Purge(cutoff);
        TrimTo(maxEntries);
        SetUnread(cache.HasUnread);
        OnPropertyChanged(nameof(Title));
        SetStatus($"{Entries.Count} saved entries. Waiting to refresh...");
    }

    public IReadOnlyList<FeedEntry> Update(string? title, IEnumerable<FeedEntry> entries, DateTimeOffset? cutoff = null, int maxEntries = 999)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            _title = title.Trim();
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(DisplayName));
        }

        var items = entries.DistinctBy(entry => entry.Id).ToList();
        var now = DateTimeOffset.UtcNow;
        var newItems = items.Where(entry => _knownEntryIds.Add(entry.Id)).ToList();
        foreach (var item in newItems)
        {
            _firstSeen[item.Id] = now;
        }
        if (cutoff is { } limit)
        {
            // Expired entries stay known so they are never shown or announced later.
            items = items.Where(entry => !IsExpired(entry, limit)).ToList();
            newItems = newItems.Where(entry => !IsExpired(entry, limit)).ToList();
        }
        if (!_hasLoaded)
        {
            foreach (var item in items.Take(maxEntries))
            {
                Entries.Add(item);
            }
            newItems.Clear();
            _hasLoaded = true;
        }
        else if (newItems.Count > 0)
        {
            foreach (var item in newItems.AsEnumerable().Reverse())
            {
                Entries.Insert(0, item);
            }
            SetUnread(true);
        }

        TrimTo(maxEntries);
        if (cutoff is { } purgeLimit)
        {
            Purge(purgeLimit);
        }
        SetStatus($"{Entries.Count} entries.");
        return newItems;
    }

    public void TrimTo(int maxEntries)
    {
        while (Entries.Count > maxEntries)
        {
            Entries.RemoveAt(Entries.Count - 1);
        }
    }

    public int Purge(DateTimeOffset cutoff)
    {
        var removed = 0;
        for (var index = Entries.Count - 1; index >= 0; index--)
        {
            if (IsExpired(Entries[index], cutoff))
            {
                Entries.RemoveAt(index);
                removed++;
            }
        }
        if (removed > 0)
        {
            SetStatus($"{Entries.Count} entries.");
        }
        return removed;
    }

    // Entries without a publish date age from when RSSer first saw them.
    private bool IsExpired(FeedEntry entry, DateTimeOffset cutoff) =>
        (entry.PublishedAt ?? _firstSeen.GetValueOrDefault(entry.Id, DateTimeOffset.MaxValue)) < cutoff;

    public void MarkAsRead()
    {
        SetUnread(false);
        SetStatus($"{Entries.Count} entries. All caught up.");
    }

    public void SetStatus(string status)
    {
        _status = status;
        OnPropertyChanged(nameof(Status));
    }

    private void SetUnread(bool value)
    {
        _hasUnread = value;
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(DisplayName));
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
