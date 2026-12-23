using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace BranchFox;

public sealed class RepoTab
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public RepoView View { get; init; } = null!;
}

public partial class MainWindow : Window
{
    private readonly List<RepoTab> _tabs = new();

    public MainWindow()
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);

        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(MinWidth, workArea.Width - 32));
        Height = Math.Min(Height, Math.Max(MinHeight, workArea.Height - 32));

        TabsList.ItemsSource = _tabs;
        Closed += (_, _) => CloseAllTabs();
        Loaded += (_, _) => RestoreTabs();
    }

    private void RestoreTabs()
    {
        var args = Environment.GetCommandLineArgs()
            .Skip(1)
            .Where(a => Directory.Exists(a))
            .ToList();

        if (args.Count > 0)
        {
            var last = args[^1];
            foreach (var path in args)
                OpenRepoTab(path, select: false);
            SelectPath(last);
            return;
        }

        var saved = new List<string>();
        string? activePath = null;
        try
        {
            if (File.Exists(AppPaths.TabsFile))
            {
                var lines = File.ReadAllLines(AppPaths.TabsFile)
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0)
                    .ToList();
                if (lines.Count > 0)
                {
                    activePath = lines[0];
                    saved.AddRange(lines);
                }
            }
            else if (File.Exists(AppPaths.LegacyLastRepoFile))
            {
                var legacy = File.ReadAllText(AppPaths.LegacyLastRepoFile).Trim();
                if (legacy.Length > 0)
                {
                    activePath = legacy;
                    saved.Add(legacy);
                }
            }
        }
        catch
        {
        }

        foreach (var path in saved.Distinct(StringComparer.OrdinalIgnoreCase))
            OpenRepoTab(path, select: false);

        if (!SelectPath(activePath))
            SelectPath(saved.FirstOrDefault());

        UpdateEmptyState();
    }

    private static string NormalizePath(string path)
    {
        try
        {
            var full = System.IO.Path.GetFullPath(path);
            return System.IO.Path.GetFullPath(full).TrimEnd('\\', '/');
        }
        catch
        {
            return path.TrimEnd('\\', '/');
        }
    }

    private bool SelectPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var normalized = NormalizePath(path);
        var tab = _tabs.FirstOrDefault(t => string.Equals(NormalizePath(t.Path), normalized, StringComparison.OrdinalIgnoreCase));
        if (tab == null)
            return false;

        TabsList.SelectedItem = tab;
        return true;
    }

    private void OpenRepo_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Open Git repository" };
        if (TabsList.SelectedItem is RepoTab active && Directory.Exists(active.Path))
            dialog.InitialDirectory = active.Path;
        if (dialog.ShowDialog(this) == true)
            OpenRepoTab(dialog.FolderName, select: true);
    }

    private RepoTab? OpenRepoTab(string path, bool select)
    {
        var normalized = NormalizePath(path);
        var existing = _tabs.FirstOrDefault(t => string.Equals(NormalizePath(t.Path), normalized, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (select)
                TabsList.SelectedItem = existing;
            return existing;
        }

        var view = new RepoView();
        try
        {
            view.LoadRepo(path);
        }
        catch (Exception ex)
        {
            view.Dispose();
            MessageBox.Show(this, ex.Message, "BranchFox", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        var tab = new RepoTab { Path = view.RepoPath, Name = view.RepoName, View = view };
        _tabs.Add(tab);
        TabsList.Items.Refresh();

        if (select)
            TabsList.SelectedItem = tab;

        UpdateEmptyState();
        SaveTabs();
        return tab;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (TabsList.SelectedItem is RepoTab tab)
            tab.View.Refresh();
        else
            OpenRepo_Click(sender, e);
    }

    private void Clone_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CloneDialog(AppPaths.GetCloneParent()) { Owner = this };
        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.ClonedPath))
            return;

        var parent = System.IO.Path.GetDirectoryName(dialog.ClonedPath);
        if (!string.IsNullOrEmpty(parent))
            AppPaths.SaveCloneParent(parent);

        OpenRepoTab(dialog.ClonedPath, select: true);
    }

    private void Bitbucket_Click(object sender, RoutedEventArgs e)
    {
        var cloned = BitbucketDialog.ShowForClone(this);
        if (!string.IsNullOrWhiteSpace(cloned))
            OpenRepoTab(cloned, select: true);
    }

    private void TabsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var tab = TabsList.SelectedItem as RepoTab;
        RepoHost.Content = tab?.View;
        UpdateEmptyState();
        SaveTabs();
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: RepoTab tab })
            return;

        var index = _tabs.IndexOf(tab);
        if (index < 0)
            return;

        var wasSelected = ReferenceEquals(TabsList.SelectedItem, tab);
        if (wasSelected)
        {
            TabsList.SelectedItem = null;
            RepoHost.Content = null;
        }

        _tabs.Remove(tab);
        TabsList.Items.Refresh();
        tab.View.Dispose();

        if (wasSelected && _tabs.Count > 0)
            TabsList.SelectedItem = _tabs[Math.Min(index, _tabs.Count - 1)];

        UpdateEmptyState();
        SaveTabs();
    }

    private void CloseAllTabs()
    {
        SaveTabs();
        foreach (var tab in _tabs)
            tab.View.Dispose();
        _tabs.Clear();
    }

    private void UpdateEmptyState()
    {
        WelcomePanel.Visibility = _tabs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveTabs()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.SettingsDir);
            var lines = new List<string>();
            if (TabsList.SelectedItem is RepoTab active)
                lines.Add(active.Path);
            lines.AddRange(_tabs
                .Where(t => !ReferenceEquals(t, TabsList.SelectedItem))
                .Select(t => t.Path));
            File.WriteAllLines(AppPaths.TabsFile, lines);
        }
        catch
        {
        }
    }
}
