using System.Windows;

namespace RSSer;

public partial class SettingsWindow : Window
{
    private readonly Func<int, int> _purge;

    public SettingsWindow(AppSettings settings, Func<int, int> purge)
    {
        _purge = purge;
        InitializeComponent();
        RetentionTextBox.Text = settings.RetentionDays.ToString();
        MaxEntriesTextBox.Text = settings.MaxEntriesPerFeed.ToString();
        MaxEntriesHintTextBlock.Text = $"Between {AppSettings.MinMaxEntries} and {AppSettings.MaxMaxEntries}. The oldest entries are dropped first.";
        RetentionHintTextBlock.Text = $"Between {AppSettings.MinRetentionDays} and {AppSettings.MaxRetentionDays} days. Older entries are removed.";
        IntervalTextBox.Text = settings.RefreshIntervalMinutes.ToString();
        IntervalHintTextBlock.Text = $"Between {AppSettings.MinRefreshMinutes} and {AppSettings.MaxRefreshMinutes} minutes.";
        ShowPopupsCheckBox.IsChecked = settings.ShowPopups;
    }

    public int RefreshIntervalMinutes { get; private set; }
    public bool ShowPopups { get; private set; }
    public int RetentionDays { get; private set; }
    public int MaxEntriesPerFeed { get; private set; }

    private bool TryReadRetention(out int days)
    {
        if (int.TryParse(RetentionTextBox.Text.Trim(), out days) &&
            days >= AppSettings.MinRetentionDays && days <= AppSettings.MaxRetentionDays)
        {
            return true;
        }
        System.Windows.MessageBox.Show(this, RetentionHintTextBlock.Text, "Invalid retention", MessageBoxButton.OK, MessageBoxImage.Warning);
        RetentionTextBox.Focus();
        RetentionTextBox.SelectAll();
        return false;
    }

    private void PurgeButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadRetention(out var days))
        {
            return;
        }
        if (System.Windows.MessageBox.Show(this, $"Remove all entries older than {days} days?", "Purge now", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }
        var removed = _purge(days);
        System.Windows.MessageBox.Show(this, $"Removed {removed} entries.", "Purge now", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(IntervalTextBox.Text.Trim(), out var minutes) ||
            minutes < AppSettings.MinRefreshMinutes || minutes > AppSettings.MaxRefreshMinutes)
        {
            System.Windows.MessageBox.Show(this, IntervalHintTextBlock.Text, "Invalid interval", MessageBoxButton.OK, MessageBoxImage.Warning);
            IntervalTextBox.Focus();
            IntervalTextBox.SelectAll();
            return;
        }
        if (!TryReadRetention(out var retention))
        {
            return;
        }
        RetentionDays = retention;
        if (!int.TryParse(MaxEntriesTextBox.Text.Trim(), out var maxEntries) ||
            maxEntries < AppSettings.MinMaxEntries || maxEntries > AppSettings.MaxMaxEntries)
        {
            System.Windows.MessageBox.Show(this, MaxEntriesHintTextBlock.Text, "Invalid maximum", MessageBoxButton.OK, MessageBoxImage.Warning);
            MaxEntriesTextBox.Focus();
            MaxEntriesTextBox.SelectAll();
            return;
        }
        MaxEntriesPerFeed = maxEntries;
        RefreshIntervalMinutes = minutes;
        ShowPopups = ShowPopupsCheckBox.IsChecked == true;
        DialogResult = true;
    }
}
