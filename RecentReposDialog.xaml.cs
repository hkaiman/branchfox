using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BranchFox.Services;

namespace BranchFox;

public partial class RecentReposDialog : Window
{
    private sealed class RecentRepoRow
    {
        public string Path { get; init; } = "";
        public string Name { get; init; } = "";
        public bool IsMissing { get; init; }
        public string WhenText { get; init; } = "";
    }

    public string? SelectedPath { get; private set; }

    public RecentReposDialog()
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        LoadRecents();
    }

    private void LoadRecents()
    {
        var rows = new List<RecentRepoRow>();
        var now = DateTime.UtcNow;
        foreach (var entry in SettingsStore.Current.RecentRepos)
        {
            var exists = !string.IsNullOrEmpty(entry.Path) && Directory.Exists(entry.Path);
            var when = "";
            if (entry.LastOpenedUtc != default)
            {
                var local = DateTime.SpecifyKind(entry.LastOpenedUtc, DateTimeKind.Utc).ToLocalTime();
                var span = now - entry.LastOpenedUtc;
                when = span.TotalMinutes < 1 ? "just now"
                    : span.TotalHours < 1 ? $"{(int)span.TotalMinutes}m ago"
                    : span.TotalDays < 1 ? $"{(int)span.TotalHours}h ago"
                    : local.ToString("d MMM yyyy");
            }
            rows.Add(new RecentRepoRow
            {
                Path = entry.Path,
                Name = string.IsNullOrWhiteSpace(entry.Name) ? (Path.GetFileName(entry.Path) is { Length: > 0 } n ? n : entry.Path) : entry.Name,
                IsMissing = !exists,
                WhenText = when,
            });
        }

        ReposList.ItemsSource = rows;
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var row = ReposList.SelectedItem as RecentRepoRow;
        OpenButton.IsEnabled = row != null && !row.IsMissing;
        RemoveButton.IsEnabled = row != null;
    }

    private void ReposList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void ReposList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (OpenButton.IsEnabled)
            Open_Click(sender, e);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (ReposList.SelectedItem is not RecentRepoRow row || row.IsMissing)
            return;
        SelectedPath = row.Path;
        DialogResult = true;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (ReposList.SelectedItem is not RecentRepoRow row)
            return;
        SettingsStore.RemoveRecentRepo(row.Path);
        LoadRecents();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
