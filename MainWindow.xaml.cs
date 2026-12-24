using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BranchFox.Services;
using Microsoft.Win32;

namespace BranchFox;

public sealed class RepoTab : INotifyPropertyChanged
{
    private bool _isDirty;

    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public RepoView View { get; init; } = null!;

    public bool IsDirty
    {
        get => _isDirty;
        set
        {
            if (_isDirty == value)
                return;
            _isDirty = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDirty)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    private readonly List<RepoTab> _tabs = new();
    private List<PaletteCommand> _paletteCommands = new();
    private bool _wasActivated;
    private Point _tabDragStart;
    private RepoTab? _dragTab;
    private RepoView? _activeView;

    private sealed class PaletteCommand
    {
        public string Category { get; init; } = "";
        public string Title { get; init; } = "";
        public string Shortcut { get; init; } = "";
        public Action Run { get; init; } = () => { };
    }

    private sealed class ShortcutItem
    {
        public string Action { get; init; } = "";
        public string Keys { get; init; } = "";
    }

    private sealed class WelcomeRecentItem
    {
        public string Name { get; init; } = "";
        public string Path { get; init; } = "";
    }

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
        Activated += (_, _) =>
        {
            if (_wasActivated && SettingsStore.Current.RefreshOnFocus && ActiveView() is { } view)
                view.Refresh();
            _wasActivated = true;
        };
        Log.Info($"BranchFox {AppInfo.Version} started ({AppInfo.Distribution})");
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
        var settings = SettingsStore.Current;
        try
        {
            if (settings.OpenTabs.Count > 0)
            {
                activePath = settings.ActiveTab;
                saved.AddRange(settings.OpenTabs);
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
            OpenRepoTab(path, select: false, recordRecent: false);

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

    private RepoTab? OpenRepoTab(string path, bool select, bool recordRecent = true)
    {
        var normalized = NormalizePath(path);
        var existing = _tabs.FirstOrDefault(t => string.Equals(NormalizePath(t.Path), normalized, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (recordRecent)
                SettingsStore.AddRecentRepo(existing.Path, existing.Name);
            if (select)
                TabsList.SelectedItem = existing;
            return existing;
        }

        var view = new RepoView();
        try
        {
            if (select)
                view.LoadRepo(path);
            else
                view.LoadRepoSuspended(path);
        }
        catch (Exception ex)
        {
            view.Dispose();
            Log.Error("Open repository failed", ex);
            MessageBox.Show(this, ex.Message, "BranchFox", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        view.OpenPathRequested += path => OpenRepoTab(path, select: true);
        var tab = new RepoTab { Path = view.RepoPath, Name = view.RepoName, View = view, IsDirty = view.IsDirty };
        view.DirtyChanged += dirty => tab.IsDirty = dirty;
        if (recordRecent)
            SettingsStore.AddRecentRepo(tab.Path, tab.Name);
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

    private RepoView? ActiveView() => (TabsList.SelectedItem as RepoTab)?.View;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (PaletteOverlay.Visibility == Visibility.Visible)
        {
            switch (key)
            {
                case Key.Escape:
                    ClosePalette();
                    e.Handled = true;
                    return;
                case Key.Enter:
                    ExecuteSelectedPalette();
                    e.Handled = true;
                    return;
                case Key.Down:
                    MovePaletteSelection(1);
                    e.Handled = true;
                    return;
                case Key.Up:
                    MovePaletteSelection(-1);
                    e.Handled = true;
                    return;
                default:
                    return;
            }
        }

        if (ShortcutsOverlay.Visibility == Visibility.Visible)
        {
            if (key == Key.Escape || key == Key.OemQuestion)
            {
                CloseShortcuts();
                e.Handled = true;
            }
            return;
        }

        if (key == Key.F7)
        {
            if (ActiveView() is { } diffView)
            {
                diffView.CommandNextChange(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                e.Handled = true;
            }
            return;
        }

        if (key == Key.OemQuestion && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
            Keyboard.FocusedElement is not TextBox && Keyboard.FocusedElement is not PasswordBox)
        {
            OpenShortcuts();
            e.Handled = true;
            return;
        }

        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (!ctrl)
            return;

        if (key == Key.K)
        {
            OpenPalette();
            e.Handled = true;
        }
        else if (key == Key.O)
        {
            OpenRepo_Click(sender, e);
            e.Handled = true;
        }
        else if (key == Key.R)
        {
            Refresh_Click(sender, e);
            e.Handled = true;
        }
        else if (key == Key.F && ActiveView() is { } view)
        {
            view.CommandFocusFilter();
            e.Handled = true;
        }
    }

    private void OpenShortcuts()
    {
        ShortcutsList.ItemsSource = new List<ShortcutItem>
        {
            new() { Action = "Command palette", Keys = "Ctrl+K" },
            new() { Action = "Open repository", Keys = "Ctrl+O" },
            new() { Action = "Refresh active repository", Keys = "Ctrl+R" },
            new() { Action = "Search commits", Keys = "Ctrl+F" },
            new() { Action = "Commit (in message box)", Keys = "Ctrl+Enter" },
            new() { Action = "Next / previous change in diff", Keys = "F7 / Shift+F7" },
            new() { Action = "New branch, fetch, pull, push, stage all, stash, worktrees…", Keys = "Ctrl+K" },
            new() { Action = "This shortcut sheet", Keys = "?" },
            new() { Action = "Close palette / filter / dialog", Keys = "Esc" },
        };
        ShortcutsOverlay.Visibility = Visibility.Visible;
    }

    private void CloseShortcuts()
    {
        ShortcutsOverlay.Visibility = Visibility.Collapsed;
    }

    private void ShortcutsOverlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ShortcutsOverlay))
            CloseShortcuts();
    }

    private void OpenPalette()
    {
        if (PaletteOverlay.Visibility == Visibility.Visible)
            return;

        var commands = new List<PaletteCommand>
        {
            new() { Category = "Repo", Title = "Open Repository…", Shortcut = "Ctrl+O", Run = () => OpenRepo_Click(this, new RoutedEventArgs()) },
            new() { Category = "Repo", Title = "Recent Repositories…", Run = () => RecentRepos_Click(this, new RoutedEventArgs()) },
            new() { Category = "Repo", Title = "Clone Repository…", Run = () => Clone_Click(this, new RoutedEventArgs()) },
            new() { Category = "Repo", Title = "Open from Hosting (Bitbucket / GitHub / GitLab)…", Run = () => Bitbucket_Click(this, new RoutedEventArgs()) },
            new() { Category = "Repo", Title = "Settings…", Run = () => Settings_Click(this, new RoutedEventArgs()) },
            new() { Category = "Repo", Title = "Keyboard Shortcuts", Shortcut = "?", Run = OpenShortcuts },
            new() { Category = "Repo", Title = "Refresh", Shortcut = "Ctrl+R", Run = () => Refresh_Click(this, new RoutedEventArgs()) },
        };

        if (ActiveView() is { } view)
        {
            commands.AddRange(new[]
            {
                new PaletteCommand { Category = "Git", Title = "New Branch…", Run = () => view.CommandNewBranch() },
                new PaletteCommand { Category = "Git", Title = "Fetch", Run = () => view.CommandFetch() },
                new PaletteCommand { Category = "Git", Title = "Pull", Run = () => view.CommandPull() },
                new PaletteCommand { Category = "Git", Title = "Push", Run = () => view.CommandPush() },
                new PaletteCommand { Category = "Git", Title = "Stage All", Run = () => view.CommandStageAll() },
                new PaletteCommand { Category = "Git", Title = "Unstage All", Run = () => view.CommandUnstageAll() },
                new PaletteCommand { Category = "Git", Title = "Stash All", Run = () => view.CommandStashAll() },
                new PaletteCommand { Category = "Git", Title = "Add Remote…", Run = () => view.CommandAddRemote() },
                new PaletteCommand { Category = "Git", Title = "Add Tag…", Run = () => view.CommandAddTag() },
                new PaletteCommand { Category = "Git", Title = "Worktrees…", Run = () => view.CommandShowWorktrees() },
                new PaletteCommand { Category = "Git", Title = "Submodules…", Run = () => view.CommandShowSubmodules() },
                new PaletteCommand { Category = "Git", Title = "Pull Requests…", Run = () => view.CommandShowPullRequests() },
                new PaletteCommand { Category = "View", Title = "Search Commits", Shortcut = "Ctrl+F", Run = () => view.CommandFocusFilter() },
                new PaletteCommand { Category = "View", Title = "Open File Status Page", Run = () => view.CommandShowFileStatusPage() },
                new PaletteCommand { Category = "View", Title = "Open History Page", Run = () => view.CommandShowHistoryPage() },
                new PaletteCommand { Category = "View", Title = "Write Commit Message", Shortcut = "Ctrl+Enter", Run = () => view.CommandFocusCommitMessage() },
                new PaletteCommand { Category = "View", Title = "Clear Commit Filter", Run = () => view.CommandClearFilter() },
                new PaletteCommand { Category = "View", Title = "Toggle Side-by-Side Diff", Run = () => view.CommandToggleSplit() },
                new PaletteCommand { Category = "View", Title = "Toggle Hide Whitespace", Run = () => view.CommandToggleWhitespace() },
                new PaletteCommand { Category = "View", Title = "Next Change in Diff", Shortcut = "F7", Run = () => view.CommandNextChange(false) },
                new PaletteCommand { Category = "View", Title = "Previous Change in Diff", Shortcut = "Shift+F7", Run = () => view.CommandNextChange(true) },
            });
        }

        _paletteCommands = commands;
        PaletteBox.Text = "";
        FilterPalette();
        PaletteOverlay.Visibility = Visibility.Visible;
        PaletteBox.Focus();
    }

    private void ClosePalette()
    {
        PaletteOverlay.Visibility = Visibility.Collapsed;
        PaletteBox.Text = "";
    }

    private static int FuzzyScore(string query, string text)
    {
        if (query.Length == 0)
            return 0;
        var qi = 0;
        var score = 0;
        var lastMatch = -2;
        var consecutive = 0;
        for (var i = 0; i < text.Length && qi < query.Length; i++)
        {
            if (char.ToLowerInvariant(text[i]) != char.ToLowerInvariant(query[qi]))
                continue;
            score += 10;
            if (lastMatch == i - 1)
            {
                consecutive++;
                score += consecutive * 5;
            }
            else
            {
                consecutive = 0;
            }
            if (i == 0 || text[i - 1] == ' ' || text[i - 1] == '-' || text[i - 1] == '/')
                score += 8;
            lastMatch = i;
            qi++;
        }
        return qi == query.Length ? score : int.MinValue;
    }

    private void FilterPalette()
    {
        var query = PaletteBox.Text.Trim();
        var recent = SettingsStore.Current.RecentPaletteCommands;
        int RecentIndex(PaletteCommand c)
        {
            var idx = recent.FindIndex(r => string.Equals(r, c.Title, StringComparison.OrdinalIgnoreCase));
            return idx < 0 ? int.MaxValue : idx;
        }

        List<PaletteCommand> filtered;
        if (query.Length == 0)
        {
            filtered = _paletteCommands
                .OrderBy(RecentIndex)
                .ThenBy(c => c.Category)
                .ThenBy(c => c.Title)
                .ToList();
        }
        else
        {
            filtered = _paletteCommands
                .Select(c => (Command: c, Score: FuzzyScore(query, c.Title)))
                .Where(x => x.Score != int.MinValue)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => RecentIndex(x.Command))
                .ThenBy(x => x.Command.Title)
                .Select(x => x.Command)
                .ToList();
        }

        PaletteList.ItemsSource = filtered;
        if (filtered.Count > 0)
            PaletteList.SelectedIndex = 0;
    }

    private void PaletteBox_TextChanged(object sender, TextChangedEventArgs e) => FilterPalette();

    private void MovePaletteSelection(int delta)
    {
        if (PaletteList.Items.Count == 0)
            return;

        var index = Math.Max(0, Math.Min(PaletteList.Items.Count - 1, PaletteList.SelectedIndex + delta));
        PaletteList.SelectedIndex = index;
        PaletteList.ScrollIntoView(PaletteList.SelectedItem);
    }

    private void ExecuteSelectedPalette()
    {
        if (PaletteList.SelectedItem is not PaletteCommand command)
            return;

        var recent = SettingsStore.Current.RecentPaletteCommands;
        recent.RemoveAll(r => string.Equals(r, command.Title, StringComparison.OrdinalIgnoreCase));
        recent.Insert(0, command.Title);
        if (recent.Count > 8)
            recent.RemoveRange(8, recent.Count - 8);
        SettingsStore.Save();

        ClosePalette();
        command.Run();
    }

    private void PaletteList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => ExecuteSelectedPalette();

    private void PaletteOverlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, PaletteOverlay))
            ClosePalette();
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
        var cloned = HostingDialog.ShowForClone(this);
        if (!string.IsNullOrWhiteSpace(cloned))
            OpenRepoTab(cloned, select: true);
    }

    private void TabsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var tab = TabsList.SelectedItem as RepoTab;
        var newView = tab?.View;
        if (_activeView != null && !ReferenceEquals(_activeView, newView) && !_activeView.IsBusy)
            _activeView.Suspend();
        _activeView = newView;
        if (newView != null)
            newView.Resume();
        RepoHost.Content = newView;
        UpdateEmptyState();
        SaveTabs();
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RepoTab tab })
            CloseTab(tab);
    }

    private static RepoTab? FindTabFromSource(object? source)
    {
        var current = source as DependencyObject;
        while (current != null)
        {
            if (current is Button)
                return null;
            if (current is FrameworkElement { DataContext: RepoTab tab })
                return tab;
            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    private void TabsList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            if (FindTabFromSource(e.OriginalSource) is { } tab)
            {
                CloseTab(tab);
                e.Handled = true;
            }
            return;
        }

        if (e.ChangedButton == MouseButton.Left)
        {
            _tabDragStart = e.GetPosition(TabsList);
            _dragTab = FindTabFromSource(e.OriginalSource);
        }
    }

    private void TabsList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragTab == null || e.LeftButton != MouseButtonState.Pressed)
            return;

        var position = e.GetPosition(TabsList);
        if (Math.Abs(position.X - _tabDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - _tabDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var tab = _dragTab;
        _dragTab = null;
        DragDrop.DoDragDrop(TabsList, tab, DragDropEffects.Move);
    }

    private void TabsList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(RepoTab)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void TabsList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(RepoTab)) is not RepoTab dragged)
            return;

        var target = FindTabFromSource(e.OriginalSource);
        if (target == null || ReferenceEquals(target, dragged))
            return;

        var from = _tabs.IndexOf(dragged);
        var targetIndex = _tabs.IndexOf(target);
        if (from < 0 || targetIndex < 0)
            return;

        var after = false;
        if (TabsList.ItemContainerGenerator.ContainerFromItem(target) is FrameworkElement container)
            after = e.GetPosition(container).X > container.ActualWidth / 2;

        _tabs.RemoveAt(from);
        if (from < targetIndex)
            targetIndex--;
        var insert = after ? targetIndex + 1 : targetIndex;
        insert = Math.Clamp(insert, 0, _tabs.Count);
        _tabs.Insert(insert, dragged);
        TabsList.Items.Refresh();
        TabsList.SelectedItem = dragged;
        SaveTabs();
    }

    private void CloseTab(RepoTab tab)
    {
        var index = _tabs.IndexOf(tab);
        if (index < 0)
            return;

        var wasSelected = ReferenceEquals(TabsList.SelectedItem, tab);
        if (wasSelected)
        {
            TabsList.SelectedItem = null;
            if (ReferenceEquals(_activeView, tab.View))
                _activeView = null;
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
        if (_tabs.Count == 0)
            RefreshRecentUi();
    }

    private void RefreshRecentUi()
    {
        var items = SettingsStore.Current.RecentRepos
            .Where(r => !string.IsNullOrEmpty(r.Path) && Directory.Exists(r.Path))
            .Take(6)
            .Select(r => new WelcomeRecentItem
            {
                Name = string.IsNullOrWhiteSpace(r.Name) ? System.IO.Path.GetFileName(r.Path) : r.Name,
                Path = r.Path,
            })
            .ToList();
        WelcomeRecentList.ItemsSource = items;
        WelcomeRecentPanel.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RecentRepos_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new RecentReposDialog { Owner = this };
        if (dialog.ShowDialog() == true && !string.IsNullOrEmpty(dialog.SelectedPath))
            OpenRepoTab(dialog.SelectedPath, select: true);
    }

    private void WelcomeRecent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path } && Directory.Exists(path))
            OpenRepoTab(path, select: true);
    }

    private void SaveTabs()
    {
        try
        {
            var settings = SettingsStore.Current;
            settings.OpenTabs = _tabs.Select(t => t.Path).ToList();
            settings.ActiveTab = (TabsList.SelectedItem as RepoTab)?.Path;
            SettingsStore.Save();
        }
        catch
        {
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsDialog { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        foreach (var tab in _tabs)
            tab.View.ApplySettings();
    }
}
