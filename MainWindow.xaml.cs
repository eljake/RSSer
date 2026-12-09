using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace RSSer;

public partial class MainWindow : Window
{
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RSSer");
    private static readonly string SettingsPath = Path.Combine(DataDirectory, "settings.json");
    private readonly AppSettings _settings = AppSettings.Load(SettingsPath);
    private readonly DispatcherTimer _refreshTimer = new();
    private readonly FeedStore _feedStore = new(Path.Combine(DataDirectory, "feeds.json"));
    private readonly FeedEntryStore _entryStore = new(Path.Combine(DataDirectory, "Entries"));
    private readonly HashSet<string> _unreadableEntryCaches = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _shutdownCancellation = new();
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Icon _normalIcon;
    private readonly Icon _unreadIcon;
    private bool _isRefreshing;
    private bool _refreshRequested;
    private bool _isExiting;
    private bool _exitRequested;
    private bool _canSaveFeeds = true;

    public ObservableCollection<FeedSubscription> Feeds { get; } = [];

    public MainWindow()
    {
        InitializeComponent();
        Feeds.CollectionChanged += (_, args) =>
        {
            if (args.NewItems is not null && !string.IsNullOrWhiteSpace(SearchTextBox.Text))
            {
                foreach (FeedSubscription feed in args.NewItems)
                {
                    feed.SetSearch(SearchTextBox.Text);
                }
            }
        };
        DataContext = this;

        _normalIcon = LoadTrayIcon("RSSer.ico");
        _unreadIcon = LoadTrayIcon("RSSer.Unread.ico");
        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _normalIcon,
            Text = "RSSer — no new entries",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip()
        };
        _notifyIcon.ContextMenuStrip.Items.Add("Open RSSer", null, (_, _) => Dispatcher.InvokeAsync(ShowWindow));
        _notifyIcon.ContextMenuStrip.Items.Add("Refresh all feeds", null, async (_, _) => await Dispatcher.InvokeAsync(RefreshFeedAsync).Task.Unwrap());
        _notifyIcon.ContextMenuStrip.Items.Add("Mark all as read", null, (_, _) => Dispatcher.InvokeAsync(MarkAllEntriesAsRead));
        _trayPopupsItem = new Forms.ToolStripMenuItem("Show popups") { CheckOnClick = true, Checked = _settings.ShowPopups };
        _trayPopupsItem.Click += (_, _) => Dispatcher.InvokeAsync(() => SetShowPopups(_trayPopupsItem.Checked));
        _notifyIcon.ContextMenuStrip.Items.Add(_trayPopupsItem);
        _notifyIcon.ContextMenuStrip.Items.Add("Settings...", null, (_, _) => Dispatcher.InvokeAsync(() => { ShowWindow(); OpenSettings(); }));
        _notifyIcon.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        _notifyIcon.ContextMenuStrip.Items.Add("Exit", null, (_, _) => Dispatcher.InvokeAsync(ExitApplication));
        _notifyIcon.DoubleClick += (_, _) => Dispatcher.InvokeAsync(ShowWindow);
        _notifyIcon.BalloonTipClicked += (_, _) => Dispatcher.InvokeAsync(ShowWindow);
        _refreshTimer.Interval = TimeSpan.FromMinutes(_settings.RefreshIntervalMinutes);
        _refreshTimer.Tick += async (_, _) => await RefreshFeedAsync();
        PopupsMenuItem.IsChecked = _settings.ShowPopups;
        UpdateLogoForTheme();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
    }

    private void SystemEvents_UserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)
        {
            Dispatcher.InvokeAsync(UpdateLogoForTheme);
        }
    }

    private void UpdateLogoForTheme()
    {
        var isLight = Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not int value || value != 0;
        var logo = isLight ? "LLLabs.Light.png" : "LLLabs.Dark.png";
        LogoImage.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri($"pack://application:,,,/Assets/{logo}"));
    }

    private readonly Forms.ToolStripMenuItem _trayPopupsItem;

    private string IntervalText => _settings.RefreshIntervalMinutes == 1 ? "every minute" : $"every {_settings.RefreshIntervalMinutes} minutes";

    private void SettingsMenuItem_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void PopupsMenuItem_Click(object sender, RoutedEventArgs e) => SetShowPopups(PopupsMenuItem.IsChecked);

    private void OpenSettings()
    {
        var dialog = new SettingsWindow(_settings, PurgeEntriesOlderThan) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }
        _settings.RefreshIntervalMinutes = dialog.RefreshIntervalMinutes;
        _settings.ShowPopups = dialog.ShowPopups;
        _settings.RetentionDays = dialog.RetentionDays;
        _settings.MaxEntriesPerFeed = dialog.MaxEntriesPerFeed;
        foreach (var feed in Feeds)
        {
            feed.TrimTo(_settings.MaxEntriesPerFeed);
        }
        var cutoff = RetentionCutoff;
        foreach (var feed in Feeds)
        {
            feed.Purge(cutoff);
        }
        _refreshTimer.Interval = TimeSpan.FromMinutes(_settings.RefreshIntervalMinutes);
        if (_refreshTimer.IsEnabled)
        {
            _refreshTimer.Stop();
            _refreshTimer.Start();
        }
        PopupsMenuItem.IsChecked = _settings.ShowPopups;
        _trayPopupsItem.Checked = _settings.ShowPopups;
        SaveSettings();
        StatusTextBlock.Text = $"Settings saved. Feeds are checked {IntervalText}; popups {(_settings.ShowPopups ? "on" : "off")}; entries kept {_settings.RetentionDays} days, max {_settings.MaxEntriesPerFeed} per feed.";
        foreach (var feed in Feeds)
        {
            SaveEntries(feed);
        }
    }

    private DateTimeOffset RetentionCutoff => DateTimeOffset.UtcNow.AddDays(-_settings.RetentionDays);

    private int PurgeEntriesOlderThan(int days)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days);
        var removed = Feeds.Sum(feed => feed.Purge(cutoff));
        StatusTextBlock.Text = $"Purged {removed} entries older than {days} days.";
        foreach (var feed in Feeds)
        {
            SaveEntries(feed);
        }
        return removed;
    }

    private void SaveEntries(FeedSubscription feed)
    {
        if (_unreadableEntryCaches.Contains(feed.Url))
        {
            feed.SetStatus("Entry cache could not be loaded and has not been overwritten. Fix the file in %LOCALAPPDATA%\\RSSer\\Entries and restart to enable saving.");
            return;
        }
        try
        {
            _entryStore.Save(feed.CreateCache());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            feed.SetStatus($"Could not save entries: {ex.Message}");
            StatusTextBlock.Text = $"Could not save entries for {feed.Title}: {ex.Message}";
        }
    }

    private void SetShowPopups(bool enabled)
    {
        _settings.ShowPopups = enabled;
        PopupsMenuItem.IsChecked = enabled;
        _trayPopupsItem.Checked = enabled;
        SaveSettings();
        StatusTextBlock.Text = enabled ? "Tray popups enabled." : "Tray popups disabled.";
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save(SettingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusTextBlock.Text = $"Could not save settings: {ex.Message}";
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        FeedUrlTextBox.Focus();
        try
        {
            foreach (var url in _feedStore.LoadOrCreate())
            {
                var feed = new FeedSubscription(url);
                try
                {
                    if (_entryStore.Load(url) is { } cache)
                    {
                        feed.Restore(cache, RetentionCutoff, _settings.MaxEntriesPerFeed);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                {
                    _unreadableEntryCaches.Add(url);
                    StatusTextBlock.Text = $"Could not load saved entries for {url}: {ex.Message} The cache in %LOCALAPPDATA%\\RSSer\\Entries has not been overwritten.";
                }
                Feeds.Add(feed);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _canSaveFeeds = false;
            StatusTextBlock.Text = $"Could not load saved feeds: {ex.Message} Fix %LOCALAPPDATA%\\RSSer\\feeds.json and restart. The file has not been overwritten.";
        }
        if (Feeds.Count > 0)
        {
            FeedTabs.SelectedIndex = 0;
        }
        UpdateTrayState();
        _refreshTimer.Start();
        await RefreshFeedAsync();
    }

    private async void AddFeedButton_Click(object sender, RoutedEventArgs e) => await SetFeedAsync(FeedUrlTextBox.Text);

    private async void FeedUrlTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SetFeedAsync(FeedUrlTextBox.Text);
        }
    }

    private async Task SetFeedAsync(string rawUrl)
    {
        if (!FeedStore.TryNormalizeUrl(rawUrl, out var url))
        {
            ShowAddFeedError("Enter a valid feed URL beginning with http:// or https://.");
            return;
        }

        var existingFeed = Feeds.FirstOrDefault(feed => feed.Url == url);
        if (existingFeed is not null)
        {
            FeedTabs.SelectedItem = existingFeed;
            StatusTextBlock.Text = "That feed is already saved.";
            return;
        }

        ParsedFeed parsed;
        AddFeedButton.IsEnabled = false;
        FeedUrlTextBox.IsEnabled = false;
        StatusTextBlock.Text = "Checking that the address is an RSS feed...";
        try
        {
            parsed = await DownloadFeedAsync(url, _shutdownCancellation.Token);
        }
        catch (OperationCanceledException) when (_isExiting)
        {
            return;
        }
        catch (FeedFormatException ex)
        {
            ShowAddFeedError($"{url}\n\nThis is not an RSS feed.\n{ex.Message}");
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            ShowAddFeedError($"{url}\n\nCould not download the feed.\n{ex.Message}");
            return;
        }
        finally
        {
            if (!_isExiting)
            {
                AddFeedButton.IsEnabled = true;
                FeedUrlTextBox.IsEnabled = true;
            }
        }

        if (_isExiting)
        {
            return;
        }
        existingFeed = Feeds.FirstOrDefault(feed => feed.Url == url);
        if (existingFeed is not null)
        {
            FeedTabs.SelectedItem = existingFeed;
            StatusTextBlock.Text = "That feed is already saved.";
            return;
        }
        if (!TrySaveFeeds(Feeds.Select(feed => feed.Url).Append(url)))
        {
            return;
        }
        var newFeed = new FeedSubscription(url);
        newFeed.Update(parsed.Title, parsed.Entries, RetentionCutoff, _settings.MaxEntriesPerFeed);
        newFeed.SetStatus($"{newFeed.Entries.Count} entries. Checks {IntervalText}.");
        Feeds.Add(newFeed);
        FeedTabs.SelectedItem = newFeed;
        FeedUrlTextBox.Clear();
        StatusTextBlock.Text = $"Added \u201c{newFeed.Title}\u201d. {Feeds.Count} saved feeds, checked {IntervalText}.";
        SaveEntries(newFeed);
    }

    private void ShowAddFeedError(string message)
    {
        StatusTextBlock.Text = "The feed was not added.";
        System.Windows.MessageBox.Show(this, message, "RSSer - feed not added", MessageBoxButton.OK, MessageBoxImage.Error);
        FeedUrlTextBox.Focus();
        FeedUrlTextBox.SelectAll();
    }

    private static async Task<ParsedFeed> DownloadFeedAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        var version = typeof(MainWindow).Assembly.GetName().Version;
        request.Headers.UserAgent.ParseAdd($"RSSer/{version} (+RSS feed reader)");
        request.Headers.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/xml;q=0.9, text/xml;q=0.8, */*;q=0.1");
        using var response = await HttpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return FeedParser.Parse(stream);
    }

    private bool TrySaveFeeds(IEnumerable<string> urls)
    {
        if (!_canSaveFeeds)
        {
            System.Windows.MessageBox.Show(this, "The saved feed list could not be loaded. Fix %LOCALAPPDATA%\\RSSer\\feeds.json and restart before adding or removing feeds.",
                "RSSer - saved feeds", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        try
        {
            _feedStore.Save(urls);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusTextBlock.Text = $"Could not save feeds: {ex.Message} No feeds were added or removed.";
            return false;
        }
    }

    private void RemoveFeedButton_Click(object sender, RoutedEventArgs e)
    {
        if (FeedTabs.SelectedItem is not FeedSubscription feed)
        {
            StatusTextBlock.Text = "Select a saved feed to remove.";
            return;
        }
        if (!TrySaveFeeds(Feeds.Where(item => item != feed).Select(item => item.Url)))
        {
            return;
        }
        var index = Feeds.IndexOf(feed);
        Feeds.Remove(feed);
        if (Feeds.Count > 0)
        {
            FeedTabs.SelectedIndex = Math.Min(index, Feeds.Count - 1);
        }
        UpdateTrayState();
        StatusTextBlock.Text = $"Feed removed. {Feeds.Count} saved feeds.";
        try
        {
            _entryStore.Delete(feed.Url);
            _unreadableEntryCaches.Remove(feed.Url);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusTextBlock.Text = $"Feed removed, but could not delete its saved entries: {ex.Message}";
        }
    }

    private async Task RefreshFeedAsync()
    {
        if (_isExiting)
        {
            return;
        }
        if (_isRefreshing)
        {
            _refreshRequested = true;
            return;
        }

        _isRefreshing = true;
        var cancellationToken = _shutdownCancellation.Token;
        try
        {
            do
            {
                _refreshRequested = false;
                foreach (var feed in Feeds.ToArray())
                {
                    if (_isExiting)
                    {
                        break;
                    }
                    if (Feeds.Contains(feed))
                    {
                        await RefreshSubscriptionAsync(feed, cancellationToken);
                    }
                }
            } while (_refreshRequested && !_isExiting);
        }
        finally
        {
            _isRefreshing = false;
            if (_isExiting)
            {
                _shutdownCancellation.Dispose();
            }
        }
    }

    private async Task RefreshSubscriptionAsync(FeedSubscription feed, CancellationToken cancellationToken)
    {
        feed.SetStatus("Checking for updates...");
        try
        {
            var parsed = await DownloadFeedAsync(feed.Url, cancellationToken);
            if (_isExiting || !Feeds.Contains(feed))
            {
                return;
            }

            var newItems = feed.Update(parsed.Title, parsed.Entries, RetentionCutoff, _settings.MaxEntriesPerFeed);
            feed.SetStatus($"{feed.Entries.Count} entries. Checks {IntervalText}.");
            SaveEntries(feed);
            UpdateTrayState();
            if (newItems.Count > 0 && _settings.ShowPopups)
            {
                var body = newItems.Count == 1
                    ? newItems[0].Title
                    : $"{newItems.Count} new entries, latest: {newItems[0].Title}";
                _notifyIcon.ShowBalloonTip(5000, $"New in {feed.Title}", body, Forms.ToolTipIcon.Info);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Closing the window intentionally cancels any active feed request.
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or FeedFormatException or IOException)
        {
            if (!_isExiting && Feeds.Contains(feed))
            {
                feed.SetStatus($"Could not refresh this feed: {ex.Message}");
            }
        }
    }

    private void FeedsMenuItem_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != FeedsMenuItem)
        {
            return;
        }

        FeedsMenuItem.Items.Clear();
        if (Feeds.Count == 0)
        {
            FeedsMenuItem.Items.Add(new System.Windows.Controls.MenuItem { Header = "No feeds saved", IsEnabled = false });
            return;
        }

        foreach (var feed in Feeds)
        {
            var header = new System.Windows.Controls.StackPanel { Margin = new Thickness(0, 2, 0, 2) };
            header.Children.Add(new System.Windows.Controls.TextBlock { Text = feed.DisplayName, FontWeight = FontWeights.SemiBold });
            var urlText = new System.Windows.Controls.TextBlock { Text = feed.Url, FontSize = 12 };
            urlText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            header.Children.Add(urlText);

            var feedItem = new System.Windows.Controls.MenuItem { Header = header, ToolTip = feed.Url };
            System.Windows.Automation.AutomationProperties.SetName(feedItem, $"{feed.DisplayName}, {feed.Url}");
            var showItem = new System.Windows.Controls.MenuItem { Header = "_Show feed" };
            showItem.Click += (_, _) => FeedTabs.SelectedItem = feed;
            var copyItem = new System.Windows.Controls.MenuItem { Header = "_Copy URL" };
            copyItem.Click += (_, _) => CopyToClipboard(feed.Url, $"Copied {feed.Url}");
            feedItem.Items.Add(showItem);
            feedItem.Items.Add(copyItem);
            FeedsMenuItem.Items.Add(feedItem);
        }

        FeedsMenuItem.Items.Add(new System.Windows.Controls.Separator());
        var copyAllItem = new System.Windows.Controls.MenuItem { Header = "Copy _all URLs" };
        copyAllItem.Click += (_, _) => CopyToClipboard(
            string.Join(Environment.NewLine, Feeds.Select(feed => feed.Url)), $"Copied {Feeds.Count} feed URLs.");
        FeedsMenuItem.Items.Add(copyAllItem);
    }

    private void CopyToClipboard(string text, string successMessage)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
            StatusTextBlock.Text = successMessage;
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            StatusTextBlock.Text = $"Could not copy to the clipboard: {ex.Message}";
        }
    }

    private void HelpMenuItem_Click(object sender, RoutedEventArgs e)
    {
        new HelpWindow { Owner = this }.ShowDialog();
    }

    private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var version = typeof(MainWindow).Assembly.GetName().Version!.ToString(3);
        var message = $"RSSer\nVersion {version}\nBy Jacob Lindquist 2002-2026\n\nFree software\n\nDisclaimer\n" +
            "THE SOFTWARE IS PROVIDED \u201cAS IS\u201d, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, " +
            "INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. " +
            "IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, " +
            "WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE " +
            "OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.";

        System.Windows.MessageBox.Show(this, message, "About RSSer", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshFeedAsync();

    private void MarkReadButton_Click(object sender, RoutedEventArgs e) => MarkEntriesAsRead();

    private void MarkEntriesAsRead()
    {
        if (_isExiting)
        {
            return;
        }

        if (FeedTabs.SelectedItem is FeedSubscription feed)
        {
            feed.MarkAsRead();
            SaveEntries(feed);
            UpdateTrayState();
        }
    }

    private void MarkAllEntriesAsRead()
    {
        if (_isExiting)
        {
            return;
        }
        foreach (var feed in Feeds)
        {
            feed.MarkAsRead();
            SaveEntries(feed);
        }
        UpdateTrayState();
    }

    private void UpdateTrayState()
    {
        var hasUnread = Feeds.Any(feed => feed.HasUnread);
        _notifyIcon.Icon = hasUnread ? _unreadIcon : _normalIcon;
        _notifyIcon.Text = hasUnread ? "RSSer — new feed entries" : "RSSer — no new entries";
    }

    private void SearchTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        foreach (var feed in Feeds)
        {
            feed.SetSearch(SearchTextBox.Text);
        }
    }

    private void SearchTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SearchTextBox.Clear();
            e.Handled = true;
        }
    }

    private static void CopyEntry(FeedEntry entry)
    {
        var text = string.IsNullOrWhiteSpace(entry.Summary) ? entry.Title : $"{entry.Title}{Environment.NewLine}{Environment.NewLine}{entry.Summary}";
        try
        {
            System.Windows.Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The clipboard can be briefly locked by another program.
        }
    }

    private void EntriesListBox_ContextMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        var listBox = (System.Windows.Controls.ListBox)sender;
        if (listBox.SelectedItem is not FeedEntry entry)
        {
            e.Handled = true;
            return;
        }
        var copyItem = new System.Windows.Controls.MenuItem { Header = "_Copy", InputGestureText = "Ctrl+C" };
        copyItem.Click += (_, _) =>
        {
            CopyEntry(entry);
            StatusTextBlock.Text = "Entry copied to the clipboard.";
        };
        listBox.ContextMenu = new System.Windows.Controls.ContextMenu { Items = { copyItem } };
    }

    private void EntriesListBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control &&
            sender is System.Windows.Controls.ListBox { SelectedItem: FeedEntry entry })
        {
            CopyEntry(entry);
            StatusTextBlock.Text = "Entry copied to the clipboard.";
            e.Handled = true;
        }
    }

    // Right-clicking selects the entry so the highlighted row matches what gets copied.
    private void EntriesListBox_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            System.Windows.Controls.ItemsControl.ContainerFromElement((System.Windows.Controls.ListBox)sender, source) is System.Windows.Controls.ListBoxItem item)
        {
            item.IsSelected = true;
            item.Focus();
        }
    }

    private void EntriesListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.ListBox { SelectedItem: FeedEntry { Link: not null } entry })
        {
            Process.Start(new ProcessStartInfo(entry.Link.AbsoluteUri) { UseShellExecute = true });
        }
    }

    private void ExitApplication()
    {
        _exitRequested = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_exitRequested)
        {
            e.Cancel = true;
            Hide();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _isExiting = true;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
        _refreshTimer.Stop();
        _shutdownCancellation.Cancel();
        if (!_isRefreshing)
        {
            _shutdownCancellation.Dispose();
        }

        _notifyIcon.Visible = false;
        var trayMenu = _notifyIcon.ContextMenuStrip;
        _notifyIcon.Dispose();
        trayMenu?.Dispose();
        _normalIcon.Dispose();
        _unreadIcon.Dispose();
        base.OnClosed(e);
    }

    private void ShowWindow()
    {
        if (_isExiting)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Show();
        Activate();
    }

    private static Icon LoadTrayIcon(string fileName)
    {
        var resource = System.Windows.Application.GetResourceStream(
            new Uri($"pack://application:,,,/Assets/{fileName}"))
            ?? throw new InvalidOperationException($"Missing tray icon resource: {fileName}");
        using var stream = resource.Stream;
        using var icon = new Icon(stream, Forms.SystemInformation.SmallIconSize);
        return (Icon)icon.Clone();
    }
}

public sealed record FeedEntry(string Id, string Title, string Summary, DateTimeOffset? PublishedAt, Uri? Link)
{
    public string PublishedText => PublishedAt?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? string.Empty;
}