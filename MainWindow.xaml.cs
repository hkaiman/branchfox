using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BranchFox.Services;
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
    private List<PaletteCommand> _paletteCommands = new();
    private bool _wasActivated;

    private sealed class PaletteCommand
    {
        public string Title { get; init; } = "";
        public string Shortcut { get; init; } = "";
        public Action Run { get; init; } = () => { };
    }

    private sealed class ShortcutItem
    {
        public string Action { get; init; } = "";
        public string Keys { get; init; } = "";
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
        Log.Info("BranchFox started");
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
            Log.Error("Open repository failed", ex);
            MessageBox.Show(this, ex.Message, "BranchFox", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        view.OpenPathRequested += path => OpenRepoTab(path, select: true);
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
            new() { Title = "Open Repository…", Shortcut = "Ctrl+O", Run = () => OpenRepo_Click(this, new RoutedEventArgs()) },
            new() { Title = "Clone Repository…", Run = () => Clone_Click(this, new RoutedEventArgs()) },
            new() { Title = "Open from Hosting (Bitbucket / GitHub / GitLab)…", Run = () => Bitbucket_Click(this, new RoutedEventArgs()) },
            new() { Title = "Settings…", Run = () => Settings_Click(this, new RoutedEventArgs()) },
            new() { Title = "Keyboard Shortcuts", Shortcut = "?", Run = OpenShortcuts },
            new() { Title = "Refresh", Shortcut = "Ctrl+R", Run = () => Refresh_Click(this, new RoutedEventArgs()) },
        };

        if (ActiveView() is { } view)
        {
            commands.AddRange(new[]
            {
                new PaletteCommand { Title = "New Branch…", Run = () => view.CommandNewBranch() },
                new PaletteCommand { Title = "Fetch", Run = () => view.CommandFetch() },
                new PaletteCommand { Title = "Pull", Run = () => view.CommandPull() },
                new PaletteCommand { Title = "Push", Run = () => view.CommandPush() },
                new PaletteCommand { Title = "Stage All", Run = () => view.CommandStageAll() },
                new PaletteCommand { Title = "Unstage All", Run = () => view.CommandUnstageAll() },
                new PaletteCommand { Title = "Stash All", Run = () => view.CommandStashAll() },
                new PaletteCommand { Title = "Add Remote…", Run = () => view.CommandAddRemote() },
                new PaletteCommand { Title = "Add Tag…", Run = () => view.CommandAddTag() },
                new PaletteCommand { Title = "Worktrees…", Run = () => view.CommandShowWorktrees() },
                new PaletteCommand { Title = "Search Commits", Shortcut = "Ctrl+F", Run = () => view.CommandFocusFilter() },
                new PaletteCommand { Title = "Write Commit Message", Shortcut = "Ctrl+Enter", Run = () => view.CommandFocusCommitMessage() },
                new PaletteCommand { Title = "Clear Commit Filter", Run = () => view.CommandClearFilter() },
                new PaletteCommand { Title = "Toggle Side-by-Side Diff", Run = () => view.CommandToggleSplit() },
                new PaletteCommand { Title = "Toggle Hide Whitespace", Run = () => view.CommandToggleWhitespace() },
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

    private void FilterPalette()
    {
        var query = PaletteBox.Text.Trim();
        var filtered = query.Length == 0
            ? _paletteCommands
            : _paletteCommands.Where(c => c.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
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
