using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BranchFox.Models;
using BranchFox.Services;

namespace BranchFox;

public partial class RepoView : UserControl
{
    private readonly GitService _git = new();
    private List<FileChange> _staged = new();
    private List<FileChange> _unstaged = new();
    private bool _busy;
    private CancellationTokenSource? _opCts;
    private DispatcherTimer? _clearOperationTimer;
    private DispatcherTimer? _toastTimer;
    private int _commitLimit = 400;
    private string _currentBranch = "";
    private string? _draftBeforeAmend;
    private bool _suppressAmend;
    private RepoOperation _currentOperation = RepoOperation.None;
    private List<CommitNode> _loadedCommits = new();
    private DispatcherTimer? _filterTimer;
    private CancellationTokenSource? _filterCts;
    private string? _lastPatch;
    private DiffActionMode _shownDiffMode = DiffActionMode.None;
    private string? _shownFilePath;
    private DiffLine? _contextDiffLine;
    private bool _splitView;
    private bool _hideWhitespace;
    private bool _suspended;
    private bool _watchNeedsHistory;
    private bool _watchNeedsStatus;
    private DateTime _watcherSuppressUntil;
    private static readonly HashSet<string> WatcherIgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".vs", ".idea", "bin", "obj", "dist", "build", "target",
        "__pycache__", ".next", ".gradle", "coverage", ".venv", "venv",
    };
    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _watchTimer;
    private List<BranchInfo> _branches = new();
    private readonly Dictionary<string, bool> _groupExpanded = new(StringComparer.OrdinalIgnoreCase);
    private int _splitChangeCursor = -1;
    private bool _showCommitPage;

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".tif", ".tiff" };

    private static readonly Brush SyncMuted = MakeBrush("#6E7A8C");
    private static readonly Brush SyncAhead = MakeBrush("#E3B341");
    private static readonly Brush OpRunning = MakeBrush("#D29922");
    private static readonly Brush OpDone = MakeBrush("#8B96A8");

    private static Brush MakeBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    public event Action<string>? OpenPathRequested;
    public event Action<bool>? DirtyChanged;
    public bool IsDirty { get; private set; }

    public string RepoPath { get; private set; } = "";
    public string RepoName => string.IsNullOrEmpty(RepoPath) ? "Repository" : new DirectoryInfo(RepoPath).Name;

    public RepoView()
    {
        InitializeComponent();
        ShowMainPage(fileStatus: false);

        if (SystemParameters.WorkArea.Height < 900)
        {
            SetSectionCollapsed(StashesToggle, StashesLists, true);
            SetSectionCollapsed(TagsToggle, TagsLists, true);
            SetSectionCollapsed(RemotesToggle, RemotesLists, true);
        }
    }

    private static void SetSectionCollapsed(Button toggle, FrameworkElement lists, bool collapsed)
    {
        lists.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        toggle.Content = collapsed ? "▸" : "▾";
    }

    private void ShowHistoryPage_Click(object sender, RoutedEventArgs e) => ShowMainPage(fileStatus: false);

    private void ShowFileStatusPage_Click(object sender, RoutedEventArgs e) => ShowMainPage(fileStatus: true);

    private void ShowMainPage(bool fileStatus)
    {
        _showCommitPage = fileStatus;
        HistoryPanel.Visibility = fileStatus ? Visibility.Collapsed : Visibility.Visible;
        ChangesPanel.Visibility = fileStatus ? Visibility.Visible : Visibility.Collapsed;
        CommitBar.Visibility = fileStatus ? Visibility.Visible : Visibility.Collapsed;
        WorkSplitter.Visibility = fileStatus ? Visibility.Visible : Visibility.Collapsed;
        WorkSplitterRow.Height = fileStatus ? new GridLength(4) : new GridLength(0);
        LeftColumn.Width = fileStatus ? new GridLength(340) : new GridLength(1.55, GridUnitType.Star);
        StyleNavButton(HistoryNavButton, !fileStatus);
        StyleNavButton(FileStatusNavButton, fileStatus);
    }

    private void StyleNavButton(Button button, bool active)
    {
        button.Background = active ? MakeBrush("#1E2B42") : Brushes.Transparent;
        button.Foreground = active ? MakeBrush("#E6EDF3") : MakeBrush("#9BA7B8");
        button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    public void CommandShowFileStatusPage() => ShowMainPage(fileStatus: true);

    public void CommandShowHistoryPage() => ShowMainPage(fileStatus: false);

    private Window? OwnerWindow => Window.GetWindow(this);

    public bool IsBusy => _busy;

    public void LoadRepo(string path)
    {
        _suspended = false;
        _git.Open(path);
        RepoPath = _git.RepoPath ?? path;
        ReloadAll();
        ApplySettings();
    }

    public void Refresh() => ReloadAll();

    public void Suspend()
    {
        if (_suspended || _busy)
            return;

        _suspended = true;
        StopWatcher();
        _watchTimer?.Stop();
        _watchNeedsHistory = false;
        _watchNeedsStatus = false;
        _filterTimer?.Stop();
        _filterCts?.Cancel();

        try
        {
            CommitsList.ItemsSource = null;
            _loadedCommits.Clear();
            BranchesList.ItemsSource = null;
            _branches.Clear();
            StagedList.ItemsSource = null;
            UnstagedList.ItemsSource = null;
            _staged = new List<FileChange>();
            _unstaged = new List<FileChange>();
            RemotesList.ItemsSource = null;
            RemoteBranchesList.ItemsSource = null;
            TagsList.ItemsSource = null;
            StashesList.ItemsSource = null;
            ClearDiff();
            EmptyHistoryText.Visibility = Visibility.Collapsed;
            _git.Dispose();
        }
        catch
        {
        }
    }

    public void LoadRepoSuspended(string path)
    {
        _git.Open(path);
        RepoPath = _git.RepoPath ?? path;
        _git.Dispose();
        _suspended = true;
    }

    public void Resume()
    {
        if (!_suspended)
            return;

        _suspended = false;
        try
        {
            if (RepoPath.Length > 0 && Directory.Exists(RepoPath))
            {
                _git.Open(RepoPath);
                ReloadAll();
                ApplySettings();
            }
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    public void ApplySettings()
    {
        if (SettingsStore.Current.AutoRefreshOnFileChanges)
            StartWatcher();
        else
            StopWatcher();
    }

    private void StartWatcher()
    {
        StopWatcher();
        if (!_git.IsOpen || RepoPath.Length == 0 || !Directory.Exists(RepoPath))
            return;

        try
        {
            _watcher = new FileSystemWatcher(RepoPath)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
                InternalBufferSize = 32 * 1024,
            };
            _watcher.Changed += OnFileSystemEvent;
            _watcher.Created += OnFileSystemEvent;
            _watcher.Deleted += OnFileSystemEvent;
            _watcher.Renamed += OnFileSystemRenamed;
            _watcher.Error += (_, _) => { };
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            Log.Error("File watcher start failed", ex);
            StopWatcher();
        }
    }

    private void StopWatcher()
    {
        if (_watcher == null)
            return;
        try
        {
            _watcher.EnableRaisingEvents = false;
        }
        catch
        {
        }
        _watcher.Dispose();
        _watcher = null;
    }

    private void OnFileSystemRenamed(object sender, RenamedEventArgs e) => OnFileSystemEvent(sender, e);

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        if (_suspended)
            return;

        var full = e.FullPath ?? "";
        var marker = Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar;
        var gitIndex = full.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        bool history;
        if (gitIndex >= 0)
        {
            var relative = full[(gitIndex + marker.Length)..].Replace('\\', '/');
            var refsChanged = relative.StartsWith("refs/", StringComparison.OrdinalIgnoreCase) ||
                              relative.Equals("HEAD", StringComparison.OrdinalIgnoreCase) ||
                              relative.Equals("MERGE_HEAD", StringComparison.OrdinalIgnoreCase) ||
                              relative.Equals("CHERRY_PICK_HEAD", StringComparison.OrdinalIgnoreCase) ||
                              relative.Equals("REBASE_HEAD", StringComparison.OrdinalIgnoreCase) ||
                              relative.Equals("REVERT_HEAD", StringComparison.OrdinalIgnoreCase);
            var indexChanged = relative.Equals("index", StringComparison.OrdinalIgnoreCase);
            if (!refsChanged && !indexChanged)
                return;
            history = refsChanged;
        }
        else
        {
            if (string.IsNullOrEmpty(RepoPath) || !full.StartsWith(RepoPath, StringComparison.OrdinalIgnoreCase))
                return;
            var relative = Path.GetRelativePath(RepoPath, full).Replace('\\', '/');
            var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < segments.Length - 1; i++)
            {
                if (WatcherIgnoredDirs.Contains(segments[i]))
                    return;
            }
            if (segments.Length > 0 && WatcherIgnoredDirs.Contains(segments[0]) && relative.Contains('/'))
                return;
            history = false;
        }

        if (!Dispatcher.CheckAccess())
            Dispatcher.BeginInvoke(new Action(() => ScheduleWatchRefresh(history)));
        else
            ScheduleWatchRefresh(history);
    }

    private void ScheduleWatchRefresh(bool history)
    {
        if (_suspended)
            return;
        if (history)
            _watchNeedsHistory = true;
        else
            _watchNeedsStatus = true;

        if (_watchTimer == null)
        {
            _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _watchTimer.Tick += (_, _) => WatchTimer_Tick();
        }
        _watchTimer.Stop();
        _watchTimer.Start();
    }

    private void WatchTimer_Tick()
    {
        _watchTimer?.Stop();
        if (_suspended || !_git.IsOpen)
        {
            _watchNeedsHistory = false;
            _watchNeedsStatus = false;
            return;
        }
        if (_busy || !IsVisible || DateTime.UtcNow < _watcherSuppressUntil)
        {
            _watchTimer?.Start();
            return;
        }

        var history = _watchNeedsHistory;
        var status = _watchNeedsStatus;
        _watchNeedsHistory = false;
        _watchNeedsStatus = false;
        if (history)
            Refresh();
        else if (status)
            RefreshWorkingTree();
    }

    private void RefreshWorkingTree()
    {
        if (_suspended || !_git.IsOpen || _busy)
            return;

        try
        {
            LoadChanges();
            UpdateHeadActions();
            UpdateOperationBanner();
            UpdateSyncStatus(_git.GetSyncStatus());
        }
        catch (Exception ex)
        {
            Log.Info("Auto-refresh skipped: " + ex.Message);
        }
    }

    public void CommandNewBranch() => NewBranch_Click(this, new RoutedEventArgs());
    public void CommandFetch() => Fetch_Click(this, new RoutedEventArgs());
    public void CommandPull() => Pull_Click(this, new RoutedEventArgs());
    public void CommandPush() => Push_Click(this, new RoutedEventArgs());
    public void CommandStageAll() => StageAll_Click(this, new RoutedEventArgs());
    public void CommandUnstageAll() => UnstageAll_Click(this, new RoutedEventArgs());
    public void CommandStashAll() => StashAll_Click(this, new RoutedEventArgs());
    public void CommandAddRemote() => AddRemote_Click(this, new RoutedEventArgs());
    public void CommandAddTag() => AddTag_Click(this, new RoutedEventArgs());

    public void CommandFocusFilter()
    {
        FilterBox.Focus();
        FilterBox.SelectAll();
    }

    public void CommandFocusCommitMessage()
    {
        ShowMainPage(fileStatus: true);
        CommitMessageBox.Focus();
        CommitMessageBox.CaretIndex = CommitMessageBox.Text.Length;
    }

    public void CommandShowWorktrees() => Worktrees_Click(this, new RoutedEventArgs());
    public void CommandShowSubmodules() => Submodules_Click(this, new RoutedEventArgs());
    public void CommandShowPullRequests() => PullRequests_Click(this, new RoutedEventArgs());
    public void CommandToggleSplit() => SplitViewCheck.IsChecked = !(SplitViewCheck.IsChecked == true);
    public void CommandToggleWhitespace() => HideWhitespaceCheck.IsChecked = !(HideWhitespaceCheck.IsChecked == true);
    public void CommandClearFilter() => FilterBox.Clear();

    public void Dispose()
    {
        _clearOperationTimer?.Stop();
        _toastTimer?.Stop();
        _toastTimer = null;
        _watchTimer?.Stop();
        _watchTimer = null;
        _filterTimer?.Stop();
        _filterTimer = null;
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        _filterCts = null;
        StopWatcher();
        _opCts?.Cancel();
        _opCts?.Dispose();
        _opCts = null;
        _git.Dispose();
    }

    private void ReloadAll()
    {
        if (_suspended || !_git.IsOpen)
            return;
        _watcherSuppressUntil = DateTime.UtcNow.AddMilliseconds(1000);

        try
        {
            var branches = _git.GetBranches();
            _branches = branches;
            ApplyBranchFilter();
            var current = branches.FirstOrDefault(b => b.IsCurrent);
            _currentBranch = current?.Name ?? "";
            RepoSummaryText.Text = current != null ? $"On {current.Name}" : "";
            StatusBranchText.Text = current != null ? $"branch  {current.Name}" : "";

            var commits = _git.GetCommits(_commitLimit);
            _loadedCommits = commits;
            ApplyCommitFilter();

            UpdateSyncStatus(_git.GetSyncStatus());
            UpdateOperationBanner();
            UpdateHeadActions();
            LoadRemotes();
            LoadTags();
            LoadStashes();
            LoadChanges();
            UpdateCommitButtonLabel();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void LoadChanges()
    {
        _staged = _git.GetStagedChanges();
        _unstaged = _git.GetUnstagedChanges();
        StagedList.ItemsSource = _staged;
        UnstagedList.ItemsSource = _unstaged;
        StagedHeader.Text = $"Staged ({_staged.Count})";
        UnstagedHeader.Text = $"Unstaged ({_unstaged.Count})";
        StatusChangesText.Text = $"{_staged.Count} staged · {_unstaged.Count} unstaged";
        var total = _staged.Count + _unstaged.Count;
        FileStatusNavText.Text = total > 0 ? $"File Status ({total})" : "File Status";
        var branch = _currentBranch.Length > 0 ? _currentBranch : "repository";
        CommitSummaryText.Text = _staged.Count > 0
            ? $"Commit to {branch} · {_staged.Count} file{(_staged.Count == 1 ? "" : "s")} staged"
            : _unstaged.Count > 0
                ? $"{_unstaged.Count} unstaged change{(_unstaged.Count == 1 ? "" : "s")} — stage files on the left to commit"
                : "No local changes";
        UpdateCommitButtonLabel();

        var dirty = _staged.Count + _unstaged.Count > 0;
        if (dirty != IsDirty)
        {
            IsDirty = dirty;
            DirtyChanged?.Invoke(dirty);
        }
    }

    private void BranchFilter_TextChanged(object sender, TextChangedEventArgs e) => ApplyBranchFilter();

    private BranchInfo? SelectedBranch => (BranchesList.SelectedItem as BranchListItem)?.Branch;

    private void ApplyBranchFilter()
    {
        if (BranchesList == null)
            return;

        var query = BranchFilterBox?.Text.Trim() ?? "";
        var filtered = query.Length == 0
            ? _branches
            : _branches.Where(b => b.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        var items = new List<BranchListItem>();
        foreach (var branch in filtered
                     .Where(b => !b.Name.Contains('/'))
                     .OrderByDescending(b => b.IsCurrent)
                     .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase))
        {
            items.Add(new BranchListItem { Name = branch.Name, FullName = branch.Name, Branch = branch });
        }

        var groups = filtered
            .Where(b => b.Name.Contains('/'))
            .GroupBy(b => b.Name[..b.Name.IndexOf('/')])
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var cropped = group.Key.Length + 1;
            var children = group
                .Select(b => new BranchListItem
                {
                    Name = b.Name.Length > cropped ? b.Name[cropped..] : b.Name,
                    FullName = b.Name,
                    IsChild = true,
                    Branch = b,
                })
                .OrderByDescending(i => i.IsCurrent)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var containsCurrent = children.Any(i => i.IsCurrent);
            var expanded = query.Length > 0 ||
                           (_groupExpanded.TryGetValue(group.Key, out var stored) ? stored : containsCurrent);

            items.Add(new BranchListItem
            {
                IsGroup = true,
                GroupName = group.Key,
                GroupCount = children.Count,
                IsExpanded = expanded,
                HasCurrentChild = containsCurrent,
            });

            if (expanded)
                items.AddRange(children);
        }

        BranchesList.ItemsSource = items;
        var currentItem = items.FirstOrDefault(i => i.Branch is { IsCurrent: true }) ??
                          items.FirstOrDefault(i => i.Branch != null);
        if (currentItem != null)
            BranchesList.SelectedItem = currentItem;
    }

    private void BranchesList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var container = ItemsControl.ContainerFromElement(BranchesList, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (container?.DataContext is BranchListItem { IsGroup: true } group)
        {
            if (e.ClickCount <= 1)
            {
                _groupExpanded[group.GroupName] = !group.IsExpanded;
                ApplyBranchFilter();
            }
            e.Handled = true;
        }
    }

    private void BranchesList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var container = ItemsControl.ContainerFromElement(BranchesList, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (container?.DataContext is BranchListItem { IsGroup: true })
        {
            e.Handled = true;
            return;
        }

        if (container?.DataContext is BranchListItem item)
        {
            BranchesList.SelectedItem = item;
            container.Focus();
        }
    }

    private static void ToggleSection(Button toggle, FrameworkElement lists) =>
        SetSectionCollapsed(toggle, lists, lists.Visibility == Visibility.Visible);

    private void RemotesToggle_Click(object sender, RoutedEventArgs e) => ToggleSection(RemotesToggle, RemotesLists);

    private void TagsToggle_Click(object sender, RoutedEventArgs e) => ToggleSection(TagsToggle, TagsLists);

    private void StashesToggle_Click(object sender, RoutedEventArgs e) => ToggleSection(StashesToggle, StashesLists);

    private void CommitFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        _filterTimer?.Stop();
        _filterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _filterTimer.Tick += (_, _) =>
        {
            _filterTimer?.Stop();
            _filterTimer = null;
            ApplyCommitFilter();
        };
        _filterTimer.Start();
    }

    private void ApplyCommitFilter()
    {
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        _filterCts = null;

        var query = FilterBox.Text.Trim();
        if (query.Length == 0)
        {
            ShowCommits(_loadedCommits, filtered: false);
            return;
        }

        if (query.StartsWith("path:", StringComparison.OrdinalIgnoreCase))
        {
            var path = query[5..].Trim();
            if (path.Length == 0)
            {
                ShowCommits(_loadedCommits, filtered: false);
                return;
            }
            _ = ApplyPathFilterAsync(path);
            return;
        }

        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var filtered = _loadedCommits.Where(c => terms.All(t =>
            c.Summary.Contains(t, StringComparison.OrdinalIgnoreCase) ||
            c.AuthorName.Contains(t, StringComparison.OrdinalIgnoreCase) ||
            c.Sha.Contains(t, StringComparison.OrdinalIgnoreCase))).ToList();
        ShowCommits(filtered, filtered: true);
    }

    private async Task ApplyPathFilterAsync(string path)
    {
        var cts = new CancellationTokenSource();
        _filterCts = cts;
        try
        {
            SetOperationText($"Filtering commits by path '{path}'…", OpRunning);
            var touched = await Task.Run(() => _git.GetCommitsTouchingPath(path), cts.Token);
            if (cts.IsCancellationRequested)
                return;

            var filtered = _loadedCommits.Where(c => touched.Contains(c.Sha)).ToList();
            ShowCommits(filtered, filtered: true);
            SetOperationText($"{filtered.Count} commit(s) touch '{path}'", OpDone);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            SetOperationText("", OpDone);
            ShowError(ex);
        }
    }

    private void ShowCommits(List<CommitNode> commits, bool filtered)
    {
        CommitsList.ItemsSource = commits;
        var filterActive = FilterBox.Text.Trim().Length > 0;
        HistoryHeader.Text = filterActive ? $"({commits.Count} of {_loadedCommits.Count})" : $"({commits.Count})";
        LoadMoreButton.Visibility = !filterActive && _loadedCommits.Count >= _commitLimit
            ? Visibility.Visible
            : Visibility.Collapsed;
        EmptyHistoryText.Visibility = commits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHistoryText.Text = commits.Count == 0
            ? (filterActive ? "No commits match the filter." : "No commits yet. Stage files and create the first commit.")
            : "";
    }

    private void LoadRemotes()
    {
        var remotes = _git.GetRemotes();
        RemotesList.ItemsSource = remotes;
        RemoteBranchesList.ItemsSource = _git.GetRemoteBranches();
        RemotesHeaderText.Text = $"Remotes ({remotes.Count})";
    }

    private void LoadTags()
    {
        var tags = _git.GetTags();
        TagsList.ItemsSource = tags;
        TagsHeaderText.Text = $"Tags ({tags.Count})";
    }

    private void LoadStashes()
    {
        var stashes = _git.GetStashes();
        StashesList.ItemsSource = stashes;
        StashesHeaderText.Text = $"Stashes ({stashes.Count})";
    }

    private void UpdateOperationBanner()
    {
        var op = _git.GetOperationState();
        _currentOperation = op;
        if (op == RepoOperation.None)
        {
            OperationBanner.Visibility = Visibility.Collapsed;
            return;
        }

        OperationBanner.Visibility = Visibility.Visible;
        OperationBannerText.Text = op switch
        {
            RepoOperation.Merge => "Merge in progress — resolve conflicts, stage the files, then press Commit.",
            RepoOperation.Rebase => "Rebase in progress — resolve conflicts, stage the files, then Continue (or Abort).",
            RepoOperation.CherryPick => "Cherry-pick in progress — resolve conflicts, stage the files, then Continue (or Abort).",
            _ => "Revert in progress — resolve conflicts, stage the files, then Continue (or Abort).",
        };
        OperationContinueButton.Visibility = op == RepoOperation.Merge ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateHeadActions()
    {
        var state = _git.GetHeadState();
        AmendCheckBox.IsEnabled = state.HasHead;
        if (!state.HasHead && AmendCheckBox.IsChecked == true)
        {
            _suppressAmend = true;
            AmendCheckBox.IsChecked = false;
            _suppressAmend = false;
        }

        UndoButton.IsEnabled = state.CanUndo;
        UndoButton.ToolTip = !state.HasHead
            ? "There is no commit to undo"
            : state.IsPushed
                ? "The latest commit is already on a remote branch"
                : !state.HasParent
                    ? "Cannot undo the initial commit"
                    : "Undo the last local commit (changes stay staged)";
    }

    private void UpdateCommitButtonLabel()
    {
        if (AmendCheckBox.IsChecked == true)
        {
            CommitButton.Content = "Amend commit";
            return;
        }

        if (_staged.Count > 0)
        {
            var branch = _currentBranch.Length > 0 ? _currentBranch : "repository";
            CommitButton.Content = $"Commit {_staged.Count} file{(_staged.Count == 1 ? "" : "s")} to {branch}";
        }
        else
        {
            CommitButton.Content = _currentBranch.Length > 0 ? $"Commit to {_currentBranch}" : "Commit";
        }
    }

    private void UpdateSyncStatus(SyncStatus sync)
    {
        if (!sync.HasUpstream)
        {
            SyncStatusText.Text = "";
            SyncStatusText.ToolTip = "No upstream configured for this branch";
            return;
        }

        var parts = new List<string>();
        if (sync.Ahead > 0) parts.Add($"↑{sync.Ahead}");
        if (sync.Behind > 0) parts.Add($"↓{sync.Behind}");

        if (parts.Count == 0)
        {
            SyncStatusText.Text = "in sync";
            SyncStatusText.Foreground = SyncMuted;
            SyncStatusText.ToolTip = "In sync with upstream";
        }
        else
        {
            SyncStatusText.Text = string.Join(" ", parts);
            SyncStatusText.Foreground = SyncAhead;
            SyncStatusText.ToolTip = $"{sync.Ahead} commit(s) ahead, {sync.Behind} commit(s) behind upstream";
        }
    }

    private void SetOperationText(string text, Brush brush)
    {
        StatusOperationText.Text = text;
        StatusOperationText.Foreground = brush;
    }

    private void ShowToast(string message, bool success = true, bool info = false)
    {
        if (ToastBorder == null || ToastText == null)
            return;

        ToastText.Text = message;
        if (info)
        {
            ToastBorder.Background = MakeBrush("#152A47");
            ToastBorder.BorderBrush = MakeBrush("#2A4A73");
            ToastIcon.Text = "i";
            ToastIcon.Foreground = MakeBrush("#79C0FF");
        }
        else if (success)
        {
            ToastBorder.Background = MakeBrush("#12261E");
            ToastBorder.BorderBrush = MakeBrush("#1F5A32");
            ToastIcon.Text = "✓";
            ToastIcon.Foreground = MakeBrush("#7EE787");
        }
        else
        {
            ToastBorder.Background = MakeBrush("#3A1618");
            ToastBorder.BorderBrush = MakeBrush("#6B2A2E");
            ToastIcon.Text = "!";
            ToastIcon.Foreground = MakeBrush("#FFA198");
        }

        ToastBorder.Visibility = Visibility.Visible;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(success ? 5 : 4) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            _toastTimer = null;
            ToastBorder.Visibility = Visibility.Collapsed;
        };
        _toastTimer.Start();
    }

    private void StopClearTimer()
    {
        _clearOperationTimer?.Stop();
        _clearOperationTimer = null;
    }

    private void ShowOperationDone(string message)
    {
        SetOperationText(message, OpDone);
        StopClearTimer();
        _clearOperationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _clearOperationTimer.Tick += (_, _) =>
        {
            StopClearTimer();
            if (!_busy)
                SetOperationText("", OpDone);
        };
        _clearOperationTimer.Start();
    }

    private void SetSyncButtonsEnabled(bool enabled)
    {
        FetchButton.IsEnabled = enabled;
        PullButton.IsEnabled = enabled;
        PushButton.IsEnabled = enabled;
    }

    private async Task RunGitOperationAsync(string label, Func<IProgress<string>, CancellationToken, Task> op, string successMessage)
    {
        if (_busy || !_git.IsOpen)
            return;

        _busy = true;
        StopClearTimer();
        _opCts = new CancellationTokenSource();
        SetOperationText(label, OpRunning);
        ShowToast(label, info: true);
        CancelOperationButton.Visibility = Visibility.Visible;
        SetSyncButtonsEnabled(false);

        var lastUpdate = DateTime.MinValue;
        var progress = new Progress<string>(line =>
        {
            if (DateTime.UtcNow - lastUpdate < TimeSpan.FromMilliseconds(120))
                return;
            lastUpdate = DateTime.UtcNow;
            var cleaned = line.Trim();
            if (cleaned.Length == 0)
                return;
            SetOperationText(cleaned.Length > 90 ? cleaned[..90] + "…" : cleaned, OpRunning);
        });

        try
        {
            await op(progress, _opCts.Token);
            _git.RefreshRepository();
            ReloadAll();
            ClearDiff();
            var toast = successMessage;
            if (toast.StartsWith("Fetch", StringComparison.OrdinalIgnoreCase))
            {
                var sync = SyncStatusText.Text.Trim();
                toast += string.IsNullOrEmpty(sync) ? " · no upstream configured" : $" · {sync}";
            }
            ShowOperationDone(toast);
            ShowToast(toast, success: true);
        }
        catch (OperationCanceledException)
        {
            try
            {
                _git.RefreshRepository();
                ReloadAll();
            }
            catch
            {
            }
            ShowOperationDone("Cancelled");
            ShowToast("Operation cancelled", info: true);
        }
        catch (Exception ex)
        {
            try
            {
                _git.RefreshRepository();
                ReloadAll();
                ClearDiff();
            }
            catch
            {
            }
            SetOperationText("", OpDone);
            ShowToast("Operation failed — see the error dialog", success: false);
            ShowError(ex);
        }
        finally
        {
            _busy = false;
            _opCts?.Dispose();
            _opCts = null;
            CancelOperationButton.Visibility = Visibility.Collapsed;
            SetSyncButtonsEnabled(true);
        }
    }

    private async void Fetch_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        if (_git.GetRemotes().Count == 0)
        {
            ShowError(new InvalidOperationException("No remote configured. Add a remote first."));
            return;
        }

        await RunGitOperationAsync(
            "Fetching…",
            (progress, ct) => NetworkService.FetchAsync(RepoPath, progress, ct),
            "Fetch complete");
    }

    private async void Pull_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        if (_git.GetRemotes().Count == 0)
        {
            ShowError(new InvalidOperationException("No remote configured. Add a remote first."));
            return;
        }

        if (!ConfirmAction($"Pull from the configured remote into '{_currentBranch}' (fast-forward only)?", "Pull"))
            return;

        await RunGitOperationAsync(
            "Pulling…",
            (progress, ct) => NetworkService.PullAsync(RepoPath, progress, ct),
            "Pull complete");
    }

    private async void Push_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        PushInfo push;
        try
        {
            push = _git.GetPushInfo();
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return;
        }

        var pushTarget = push.SetUpstream
            ? $"'{push.Branch}' to '{push.Remote}' (setting upstream)"
            : $"'{push.Branch}' to its upstream";
        if (!ConfirmAction($"Push {pushTarget}?", "Push"))
            return;

        await RunGitOperationAsync(
            "Pushing…",
            (progress, ct) => NetworkService.PushAsync(
                RepoPath,
                push.SetUpstream ? push.Remote : null,
                push.SetUpstream ? push.Branch : null,
                push.SetUpstream,
                progress,
                ct),
            "Push complete");
    }

    private void CancelOperation_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
            return;
        SetOperationText("Cancelling…", OpRunning);
        _opCts?.Cancel();
    }

    private async void AddRemote_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        var input = RemoteDialog.Show(owner, "Add Remote", "Add a remote", "origin", "", lockName: false);
        if (input == null)
            return;

        try
        {
            var added = _git.AddOrUpdateRemote(input.Name, input.Url);
            _git.RefreshRepository();
            ReloadAll();

            if (added)
            {
                await RunGitOperationAsync(
                    "Fetching…",
                    (progress, ct) => NetworkService.FetchAsync(RepoPath, progress, ct),
                    $"Added remote '{input.Name}' and fetched");
            }
            else
            {
                ShowOperationDone($"Remote '{input.Name}' updated");
            }
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void RemotesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_busy || RemotesList.SelectedItem is not RemoteInfo remote)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        var input = RemoteDialog.Show(owner, "Edit Remote", "Edit remote", remote.Name, remote.Url, lockName: true);
        if (input == null)
            return;

        try
        {
            _git.AddOrUpdateRemote(input.Name, input.Url);
            _git.RefreshRepository();
            ReloadAll();
            ShowOperationDone($"Remote '{input.Name}' updated");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void RemoteBranchesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_busy || RemoteBranchesList.SelectedItem is not RemoteBranchInfo info || string.IsNullOrEmpty(info.ShortName))
            return;

        if (!ConfirmAction($"Checkout remote branch '{info.FriendlyName}'?", "Checkout remote branch"))
            return;

        try
        {
            _git.CheckoutRemoteBranch(info);
            ReloadAll();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void CommitsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CommitsList.SelectedItem is not CommitNode commit)
            return;

        try
        {
            var details = _git.GetCommitDetails(commit.Sha);
            ShowCommitDetails(details);
            ShowDiff($"{commit.ShortSha} · {commit.Summary}", _git.GetCommitDiff(commit.Sha));
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void ShowCommitDetails(CommitDetails details)
    {
        DetailsAuthorText.Text = $"{details.AuthorName} <{details.AuthorEmail}>  ·  {details.AuthorWhenText}";
        DetailsShaText.Text = details.ShortSha;
        DetailsMessageText.Text = details.FullMessage;
        DetailsMessageText.ToolTip = details.FullMessage;

        ParentsPanel.Children.Clear();
        if (details.ParentShas.Length == 0)
        {
            ParentsPanel.Children.Add(new TextBlock
            {
                Text = "(root commit)",
                Foreground = (Brush)FindResource("TextMuted"),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else
        {
            foreach (var parentSha in details.ParentShas)
            {
                var shortSha = parentSha.Length >= 7 ? parentSha[..7] : parentSha;
                var button = new Button
                {
                    Content = shortSha,
                    Tag = parentSha,
                    Style = (Style)FindResource("LinkButton"),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    Padding = new Thickness(4, 1, 4, 1),
                    Margin = new Thickness(0, 0, 4, 0),
                };
                button.Click += ParentLink_Click;
                ParentsPanel.Children.Add(button);
            }
        }

        CommitDetailsPanel.Visibility = Visibility.Visible;
    }

    private void ParentLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string sha })
            JumpToCommit(sha);
    }

    private void JumpToCommit(string sha)
    {
        if (CommitsList.ItemsSource is not IEnumerable<CommitNode> commits)
            return;

        var node = commits.FirstOrDefault(c => c.Sha == sha);
        if (node == null)
        {
            ShowOperationDone("Commit is not in the loaded history — use Load more commits.");
            return;
        }

        CommitsList.SelectedItem = node;
        CommitsList.ScrollIntoView(node);
    }

    private void StagedList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StagedList.SelectedItem is not FileChange change)
            return;

        CommitDetailsPanel.Visibility = Visibility.Collapsed;

        try
        {
            ShowFileDiff(change, staged: true);
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void UnstagedList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UnstagedList.SelectedItem is not FileChange change)
            return;

        CommitDetailsPanel.Visibility = Visibility.Collapsed;

        try
        {
            ShowFileDiff(change, staged: false);
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void StagedList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_busy || StagedList.SelectedItem is not FileChange change)
            return;

        try
        {
            _git.Unstage(change.Path);
            ReloadChangesOnly();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void UnstagedList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_busy || UnstagedList.SelectedItem is not FileChange change)
            return;

        try
        {
            _git.Stage(change.Path);
            ReloadChangesOnly();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void StageAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy) return;
        try
        {
            _git.StageAll();
            ReloadChangesOnly();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void UnstageAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy) return;
        try
        {
            _git.UnstageAll();
            ReloadChangesOnly();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void ReloadChangesOnly()
    {
        _watcherSuppressUntil = DateTime.UtcNow.AddMilliseconds(1000);
        try
        {
            LoadChanges();
            ClearDiff();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void Commit_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        var message = CommitMessageBox.Text.Trim();
        if (message.Length == 0)
        {
            MessageBox.Show(OwnerWindow!, "Enter a commit message.", "BranchFox", MessageBoxButton.OK, MessageBoxImage.Information);
            CommitMessageBox.Focus();
            return;
        }

        var amending = AmendCheckBox.IsChecked == true;
        if (amending)
        {
            var state = _git.GetHeadState();
            if (!state.HasHead)
            {
                ShowError(new InvalidOperationException("There is no commit to amend."));
                return;
            }
            if (_staged.Count == 0 && string.Equals(message, state.HeadMessage.Trim(), StringComparison.Ordinal))
            {
                MessageBox.Show(OwnerWindow!, "Nothing to amend: stage changes or edit the commit message.", "BranchFox", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }
        else if (_staged.Count == 0)
        {
            MessageBox.Show(OwnerWindow!, "Stage some changes first.", "BranchFox", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            if (amending)
                _git.AmendCommit(message);
            else
                _git.Commit(message);

            SettingsStore.AddRecentCommitMessage(message);
            _draftBeforeAmend = "";
            AmendCheckBox.IsChecked = false;
            CommitMessageBox.Clear();
            ClearDiff();
            ReloadAll();
            ShowOperationDone(amending ? "Commit amended" : "Committed");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void Recent_Click(object sender, RoutedEventArgs e)
    {
        var messages = SettingsStore.Current.RecentCommitMessages;
        if (messages.Count == 0)
        {
            ShowOperationDone("No recent commit messages yet");
            return;
        }

        var menu = new ContextMenu { PlacementTarget = RecentButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var message in messages)
        {
            var firstLine = message.Split('\n')[0];
            var header = firstLine.Length > 64 ? firstLine[..64] + "…" : firstLine;
            var item = new MenuItem { Header = header, ToolTip = message };
            item.Click += (_, _) =>
            {
                CommitMessageBox.Text = message;
                CommitMessageBox.CaretIndex = CommitMessageBox.Text.Length;
                CommitMessageBox.Focus();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private bool ConfirmAction(string message, string title)
    {
        if (!SettingsStore.Current.ConfirmDestructiveActions)
            return true;
        return MessageBox.Show(OwnerWindow!, message, title, MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;
    }

    private void AmendCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressAmend || !_git.IsOpen)
            return;

        if (AmendCheckBox.IsChecked == true)
        {
            var state = _git.GetHeadState();
            if (!state.HasHead)
            {
                _suppressAmend = true;
                AmendCheckBox.IsChecked = false;
                _suppressAmend = false;
                return;
            }

            _draftBeforeAmend = CommitMessageBox.Text;
            CommitMessageBox.Text = state.HeadMessage;
            CommitMessageBox.CaretIndex = CommitMessageBox.Text.Length;
        }
        else
        {
            CommitMessageBox.Text = _draftBeforeAmend ?? "";
            _draftBeforeAmend = null;
        }

        UpdateCommitButtonLabel();
    }

    private void UndoLastCommit_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        HeadState state;
        try
        {
            state = _git.GetHeadState();
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return;
        }

        if (!state.CanUndo)
        {
            var reason = !state.HasHead
                ? "There is no commit to undo."
                : state.IsPushed
                    ? "The latest commit is already on a remote branch, so it cannot be undone."
                    : "Cannot undo the initial commit.";
            ShowError(new InvalidOperationException(reason));
            return;
        }

        var summary = state.HeadMessage.Split('\n')[0];
        if (!ConfirmAction(
                $"Undo the last commit {state.HeadShortSha}?\n\n{summary}\n\nIts changes will stay staged.",
                "Undo last commit"))
            return;

        try
        {
            var message = _git.UndoLastCommit();
            _suppressAmend = true;
            AmendCheckBox.IsChecked = false;
            _suppressAmend = false;
            _draftBeforeAmend = null;
            CommitMessageBox.Text = message.Trim();
            ClearDiff();
            ReloadAll();
            ShowOperationDone("Undid last commit (changes kept)");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void ListItem_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox list)
            return;
        var item = ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) as ListBoxItem;
        if (item != null)
        {
            list.SelectedItem = item.DataContext;
            item.Focus();
        }
    }

    private void DiscardChange_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || UnstagedList.SelectedItem is not FileChange change)
            return;

        if (!ConfirmAction(
                $"Discard changes to {change.DisplayPath}?\n\nThis cannot be undone.",
                "Discard changes"))
            return;

        try
        {
            _git.DiscardChange(change.Path, change.IsUntracked);
            ReloadChangesOnly();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void DiscardAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || _unstaged.Count == 0)
            return;

        if (!ConfirmAction(
                $"Discard all {_unstaged.Count} unstaged change(s)?\n\nUntracked files will be deleted. This cannot be undone.",
                "Discard all changes"))
            return;

        try
        {
            foreach (var change in _unstaged.ToList())
                _git.DiscardChange(change.Path, change.IsUntracked);
            ReloadChangesOnly();
            ShowOperationDone("Discarded unstaged changes");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private Task RunGitCommandAsync(string label, string[] args, string successMessage) =>
        RunGitOperationAsync(
            label,
            (progress, ct) => GitRunner.RunAsync(args, RepoPath, line => progress?.Report(line), ct),
            successMessage);

    private async void StashAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;
        if (!ConfirmAction("Stash all local changes (including untracked files)?", "Stash all changes"))
            return;
        await RunGitCommandAsync("Stashing…", new[] { "stash", "push", "-u" }, "Changes stashed");
    }

    private async void StashFile_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || UnstagedList.SelectedItem is not FileChange change)
            return;
        if (!ConfirmAction($"Stash changes in '{change.Path}'?", "Stash file"))
            return;
        await RunGitCommandAsync("Stashing…", new[] { "stash", "push", "-u", "--", change.Path }, "File stashed");
    }

    private void StashesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StashesList.SelectedItem is not StashInfo stash)
            return;

        CommitDetailsPanel.Visibility = Visibility.Collapsed;
        try
        {
            ShowDiff($"{stash.Ref} · {stash.Message}", _git.GetStashDiff(stash.Ref));
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void StashesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_busy || StashesList.SelectedItem is not StashInfo stash)
            return;
        if (!ConfirmAction($"Apply {stash.Ref}?\n\n{stash.Message}", "Apply stash"))
            return;
        _ = RunStashActionAsync("apply", stash);
    }

    private async void StashApply_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || StashesList.SelectedItem is not StashInfo stash)
            return;
        if (!ConfirmAction($"Apply {stash.Ref}?\n\n{stash.Message}", "Apply stash"))
            return;
        await RunStashActionAsync("apply", stash);
    }

    private async void StashPop_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || StashesList.SelectedItem is not StashInfo stash)
            return;
        if (!ConfirmAction($"Pop {stash.Ref}?\n\n{stash.Message}\n\nApplies the stash and removes it from the list.", "Pop stash"))
            return;
        await RunStashActionAsync("pop", stash);
    }

    private async void StashDrop_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || StashesList.SelectedItem is not StashInfo stash)
            return;

        if (!ConfirmAction($"Drop {stash.Ref}?\n\n{stash.Message}", "Drop stash"))
            return;

        await RunStashActionAsync("drop", stash);
    }

    private Task RunStashActionAsync(string action, StashInfo stash)
    {
        var label = action switch
        {
            "apply" => "Applying stash…",
            "pop" => "Popping stash…",
            _ => "Dropping stash…",
        };
        var done = action switch
        {
            "apply" => "Stash applied",
            "pop" => "Stash popped",
            _ => "Stash dropped",
        };
        return RunGitCommandAsync(label, new[] { "stash", action, stash.Ref }, done);
    }

    private void AddTag_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        string? targetSha = null;
        string targetLabel;
        if (CommitsList.SelectedItem is CommitNode selected)
        {
            targetSha = selected.Sha;
            targetLabel = selected.ShortSha;
        }
        else
        {
            try
            {
                var state = _git.GetHeadState();
                if (!state.HasHead)
                {
                    ShowError(new InvalidOperationException("There is no commit to tag yet."));
                    return;
                }
                targetLabel = state.HeadShortSha;
            }
            catch (Exception ex)
            {
                ShowError(ex);
                return;
            }
        }

        var name = Prompt.Show(owner, "Create tag", $"Tag name for {targetLabel}:");
        if (string.IsNullOrWhiteSpace(name))
            return;

        try
        {
            _git.CreateTag(name.Trim(), targetSha);
            ReloadAll();
            ShowOperationDone($"Tag '{name.Trim()}' created");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void TagDelete_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || TagsList.SelectedItem is not TagInfo tag)
            return;

        if (!ConfirmAction($"Delete tag '{tag.Name}'?", "Delete tag"))
            return;

        try
        {
            _git.DeleteTag(tag.Name);
            ReloadAll();
            ShowOperationDone($"Tag '{tag.Name}' deleted");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void TagsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TagsList.SelectedItem is TagInfo tag)
            JumpToCommit(tag.Sha);
    }

    private async void LoadMore_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        _busy = true;
        LoadMoreButton.IsEnabled = false;
        SetSyncButtonsEnabled(false);
        StopClearTimer();
        SetOperationText("Loading commits…", OpRunning);

        try
        {
            _commitLimit += 400;
            var commits = await Task.Run(() => _git.GetCommits(_commitLimit));
            _loadedCommits = commits;
            ApplyCommitFilter();
            ShowOperationDone($"Loaded {commits.Count} commits");
        }
        catch (Exception ex)
        {
            SetOperationText("", OpDone);
            ShowError(ex);
        }
        finally
        {
            _busy = false;
            LoadMoreButton.IsEnabled = true;
            SetSyncButtonsEnabled(true);
        }
    }

    private void CommitMessageBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Commit_Click(sender, e);
            e.Handled = true;
        }
    }

    private void BranchesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_busy || SelectedBranch is not { } branch || branch.IsCurrent)
            return;

        if (!ConfirmAction($"Checkout branch '{branch.Name}'?", "Checkout branch"))
            return;

        try
        {
            _git.Checkout(branch.Name);
            ReloadAll();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void Tools_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = ToolsButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        var pullRequests = new MenuItem { Header = "Pull Requests…" };
        pullRequests.Click += (_, _) => PullRequests_Click(this, new RoutedEventArgs());
        menu.Items.Add(pullRequests);
        var worktrees = new MenuItem { Header = "Worktrees…" };
        worktrees.Click += (_, _) => Worktrees_Click(this, new RoutedEventArgs());
        menu.Items.Add(worktrees);
        var submodules = new MenuItem { Header = "Submodules…" };
        submodules.Click += (_, _) => Submodules_Click(this, new RoutedEventArgs());
        menu.Items.Add(submodules);
        menu.IsOpen = true;
    }

    private void PullRequests_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        RemoteHostInfo? host;
        try
        {
            host = _git.GetRemoteHostInfo();
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return;
        }

        if (host == null)
        {
            ShowError(new InvalidOperationException("The origin remote is not a GitHub, GitLab or Bitbucket Cloud repository."));
            return;
        }

        var token = HostingConfigStore.TokenFor(host.Provider);
        var dialog = new PullRequestsDialog(host, token) { Owner = owner };
        dialog.ShowDialog();
    }

    private void Submodules_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        var dialog = new SubmodulesDialog(RepoPath, _git) { Owner = owner };
        dialog.ShowDialog();
        if (dialog.Changed)
            ReloadAll();
    }

    private void Worktrees_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        var dialog = new WorktreesDialog(RepoPath, _git) { Owner = owner };
        if (dialog.ShowDialog() == true && !string.IsNullOrEmpty(dialog.OpenPath))
        {
            OpenPathRequested?.Invoke(dialog.OpenPath);
            return;
        }

        if (dialog.Changed)
            ReloadAll();
    }

    private void NewBranch_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        var name = Prompt.Show(owner, "New branch", "Branch name:");
        if (string.IsNullOrWhiteSpace(name))
            return;

        try
        {
            _git.CreateBranch(name);
            ReloadAll();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void BranchMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu)
            return;

        var branch = SelectedBranch;
        var hasSelection = branch != null;
        var notCurrent = hasSelection && !branch!.IsCurrent;

        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.IsEnabled = item.Name switch
            {
                "BranchCheckoutItem" => notCurrent,
                "BranchMergeItem" => notCurrent,
                "BranchRebaseItem" => notCurrent,
                "BranchRenameItem" => hasSelection,
                "BranchClearUpstreamItem" => hasSelection && branch!.IsTracking,
                "BranchDeleteItem" => notCurrent,
                _ => hasSelection,
            };
        }
    }

    private void BranchCheckout_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || SelectedBranch is not { } branch || branch.IsCurrent)
            return;

        if (!ConfirmAction($"Checkout branch '{branch.Name}'?", "Checkout branch"))
            return;

        try
        {
            _git.Checkout(branch.Name);
            ReloadAll();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async void BranchMerge_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || SelectedBranch is not { } branch || branch.IsCurrent)
            return;

        if (!ConfirmAction($"Merge '{branch.Name}' into the current branch '{_currentBranch}'?", "Merge branch"))
            return;

        await RunGitCommandAsync("Merging…", new[] { "merge", "--no-edit", branch.Name }, $"Merged '{branch.Name}'");
    }

    private async void BranchRebase_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || SelectedBranch is not { } branch || branch.IsCurrent)
            return;

        if (!ConfirmAction($"Rebase '{_currentBranch}' onto '{branch.Name}'?\n\nThis rewrites commits on '{_currentBranch}'.", "Rebase branch"))
            return;

        await RunGitCommandAsync("Rebasing…", new[] { "rebase", branch.Name }, $"Rebased onto '{branch.Name}'");
    }

    private void BranchRename_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || SelectedBranch is not { } branch)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        var newName = Prompt.Show(owner, "Rename branch", $"New name for '{branch.Name}':");
        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName.Trim(), branch.Name, StringComparison.Ordinal))
            return;

        try
        {
            _git.RenameBranch(branch.Name, newName.Trim());
            ReloadAll();
            ShowOperationDone($"Renamed '{branch.Name}' to '{newName.Trim()}'");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async void BranchClearUpstream_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || SelectedBranch is not { } branch || !branch.IsTracking)
            return;

        if (!ConfirmAction($"Clear upstream for '{branch.Name}'?", "Clear upstream"))
            return;

        await RunGitCommandAsync(
            "Clearing upstream…",
            new[] { "branch", "--unset-upstream", branch.Name },
            $"Cleared upstream for '{branch.Name}'");
    }

    private void BranchDelete_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || SelectedBranch is not { } branch || branch.IsCurrent)
            return;

        bool merged;
        try
        {
            merged = _git.IsBranchMergedIntoHead(branch.Name);
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return;
        }

        var message = merged
            ? $"Delete branch '{branch.Name}'?"
            : $"Branch '{branch.Name}' has commits that are not merged into '{_currentBranch}'.\n\nDelete it anyway? Its commits will be removed.";
        if (!ConfirmAction(message, "Delete branch"))
            return;

        try
        {
            _git.DeleteBranch(branch.Name, force: !merged);
            ReloadAll();
            ShowOperationDone($"Deleted branch '{branch.Name}'");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async void RemoteSetUpstream_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || RemoteBranchesList.SelectedItem is not RemoteBranchInfo info || _currentBranch.Length == 0)
            return;

        if (!ConfirmAction($"Set upstream of '{_currentBranch}' to '{info.FriendlyName}'?", "Set upstream"))
            return;

        await RunGitCommandAsync(
            "Setting upstream…",
            new[] { "branch", $"--set-upstream-to={info.FriendlyName}", _currentBranch },
            $"Upstream set to {info.FriendlyName}");
    }

    private async void CommitCherryPick_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || CommitsList.SelectedItem is not CommitNode commit)
            return;

        if (!ConfirmAction($"Cherry-pick {commit.ShortSha} into '{_currentBranch}'?\n\n{commit.Summary}", "Cherry-pick commit"))
            return;

        await RunGitCommandAsync("Cherry-picking…", new[] { "cherry-pick", commit.Sha }, $"Cherry-picked {commit.ShortSha}");
    }

    private async void CommitInteractiveRebase_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || CommitsList.SelectedItem is not CommitNode commit)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        List<RebaseCommitInfo> commits;
        try
        {
            commits = _git.GetCommitsForInteractiveRebase(commit.Sha);
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return;
        }

        try
        {
            if (_git.GetStagedChanges().Count + _git.GetUnstagedChanges().Count > 0)
            {
                ShowError(new InvalidOperationException("Commit or stash your changes before starting an interactive rebase."));
                return;
            }
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return;
        }

        var dialog = new InteractiveRebaseDialog(commit.ShortSha, commits) { Owner = owner };
        if (dialog.ShowDialog() != true || dialog.Plan == null || dialog.Plan.Count == 0)
            return;

        var baseSha = commit.Sha;
        var plan = dialog.Plan;
        await RunGitOperationAsync(
            "Interactive rebasing…",
            (progress, ct) => Task.Run(() => _git.StartInteractiveRebase(baseSha, plan)),
            "Interactive rebase complete");
    }

    private async void CommitRevert_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || CommitsList.SelectedItem is not CommitNode commit)
            return;

        if (!ConfirmAction($"Create a revert commit for {commit.ShortSha}?\n\n{commit.Summary}", "Revert commit"))
            return;

        await RunGitCommandAsync("Reverting…", new[] { "revert", "--no-edit", commit.Sha }, $"Reverted {commit.ShortSha}");
    }

    private async void OperationContinue_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        if (_currentOperation == RepoOperation.Merge)
        {
            ShowOperationDone("Stage the resolved files and press Commit to finish the merge.");
            return;
        }

        var args = _currentOperation switch
        {
            RepoOperation.Rebase => new[] { "rebase", "--continue" },
            RepoOperation.CherryPick => new[] { "cherry-pick", "--continue" },
            RepoOperation.Revert => new[] { "revert", "--continue" },
            _ => null,
        };
        if (args == null)
            return;

        var label = _currentOperation switch
        {
            RepoOperation.Rebase => "Continuing rebase…",
            RepoOperation.CherryPick => "Continuing cherry-pick…",
            _ => "Continuing revert…",
        };
        await RunGitCommandAsync(label, args, "Operation continued");
    }

    private async void OperationAbort_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy)
            return;

        var args = _currentOperation switch
        {
            RepoOperation.Merge => new[] { "merge", "--abort" },
            RepoOperation.Rebase => new[] { "rebase", "--abort" },
            RepoOperation.CherryPick => new[] { "cherry-pick", "--abort" },
            RepoOperation.Revert => new[] { "revert", "--abort" },
            _ => null,
        };
        if (args == null)
            return;

        if (!ConfirmAction($"Abort the in-progress {_currentOperation.ToString().ToLowerInvariant()}?", "Abort operation"))
            return;

        await RunGitCommandAsync("Aborting…", args, $"{_currentOperation} aborted");
    }

    private FileChange? ChangeFromMenu(object sender)
    {
        var tag = (sender as MenuItem)?.Tag as string;
        return tag == "staged"
            ? StagedList.SelectedItem as FileChange
            : UnstagedList.SelectedItem as FileChange;
    }

    private Window? DialogOwner => OwnerWindow;

    private void UnstagedMenu_Opened(object sender, RoutedEventArgs e)
    {
        ResolveConflictMenuItem.IsEnabled = UnstagedList.SelectedItem is FileChange { StatusLetter: "U" };
    }

    private void ResolveConflict_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || UnstagedList.SelectedItem is not FileChange { StatusLetter: "U" } change)
            return;

        var owner = OwnerWindow;
        if (owner == null)
            return;

        try
        {
            var versions = _git.GetConflictVersions(change.Path);
            var dialog = new ConflictResolverDialog(versions) { Owner = owner };
            if (dialog.ShowDialog() != true)
                return;

            _git.WriteResolvedConflict(change.Path, dialog.Result);
            ClearDiff();
            ReloadAll();
            ShowOperationDone($"Marked '{change.Path}' as resolved");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void FileHistory_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || ChangeFromMenu(sender) is not { } change)
            return;
        var owner = DialogOwner;
        if (owner == null)
            return;

        try
        {
            var entries = _git.GetFileHistory(change.Path);
            var dialog = new FileHistoryDialog(change.Path, entries, sha => _git.GetFileCommitDiff(sha, change.Path)) { Owner = owner };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void Blame_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || ChangeFromMenu(sender) is not { } change)
            return;
        var owner = DialogOwner;
        if (owner == null)
            return;

        try
        {
            var lines = _git.GetBlame(change.Path);
            var dialog = new BlameDialog(change.Path, lines) { Owner = owner };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (ChangeFromMenu(sender) is not { } change)
            return;

        var full = Path.Combine(RepoPath, change.Path);
        if (!File.Exists(full))
        {
            ShowError(new InvalidOperationException("The file no longer exists on disk."));
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void ShowInFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ChangeFromMenu(sender) is not { } change)
            return;

        var full = Path.Combine(RepoPath, change.Path);
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{full}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private static bool IsImagePath(string path) =>
        ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    private static ImageSource? DecodeImage(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0)
            return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(bytes);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private void ShowFileDiff(FileChange change, bool staged)
    {
        var header = staged ? $"{change.DisplayPath}  (staged)" : change.DisplayPath;
        CommitDetailsPanel.Visibility = Visibility.Collapsed;

        if (IsImagePath(change.Path) && TryShowImageDiff(change, staged, header))
            return;

        if (staged)
            ShowDiff(header, _git.GetStagedDiff(change.Path), DiffActionMode.UnstageStaged, change.Path);
        else if (change.IsUntracked)
            ShowDiff(header, _git.GetUnstagedDiff(change.Path, true), DiffActionMode.None, change.Path);
        else
            ShowDiff(header, _git.GetUnstagedDiff(change.Path, false), DiffActionMode.StageUnstaged, change.Path);
    }

    private bool TryShowImageDiff(FileChange change, bool staged, string header)
    {
        var (oldBytes, newBytes) = _git.GetImageVersions(change.Path, staged, change.IsUntracked);
        var oldImage = DecodeImage(oldBytes);
        var newImage = DecodeImage(newBytes);
        if (oldImage == null && newImage == null)
            return false;

        _lastPatch = null;
        _shownDiffMode = DiffActionMode.None;
        _shownFilePath = change.Path;
        _contextDiffLine = null;
        DiffHeaderText.Text = header;
        DiffList.ItemsSource = null;
        SplitList.ItemsSource = null;
        DiffList.Visibility = Visibility.Collapsed;
        SplitScroll.Visibility = Visibility.Collapsed;
        ImageOld.Source = oldImage;
        ImageNew.Source = newImage;
        ImageOldLabel.Text = oldImage != null ? "Before" : "Before (new file)";
        ImageNewLabel.Text = newImage != null ? "After" : "After (deleted)";
        ImageDiffPanel.Visibility = Visibility.Visible;
        EmptyDiffText.Visibility = Visibility.Collapsed;
        return true;
    }

    private void DiffViewToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (HideWhitespaceCheck == null || SplitViewCheck == null)
            return;
        _hideWhitespace = HideWhitespaceCheck.IsChecked == true;
        _splitView = SplitViewCheck.IsChecked == true;
        if (_lastPatch != null)
            RenderDiff();
    }

    private void RenderDiff()
    {
        ImageDiffPanel.Visibility = Visibility.Collapsed;
        ImageOld.Source = null;
        ImageNew.Source = null;
        _splitChangeCursor = -1;

        if (DiffParser.IsLfsPointerPatch(_lastPatch))
        {
            DiffList.ItemsSource = null;
            SplitList.ItemsSource = null;
            DiffList.Visibility = Visibility.Collapsed;
            SplitScroll.Visibility = Visibility.Collapsed;
            EmptyDiffText.Visibility = Visibility.Visible;
            EmptyDiffText.Text = "Git LFS pointer file — contents are stored in Git LFS. Run 'git lfs pull' (or 'git lfs smudge') to fetch the file.";
            return;
        }

        var isBinary = _lastPatch != null &&
                       (_lastPatch.Contains("Binary files ", StringComparison.Ordinal) ||
                        _lastPatch.Contains("GIT binary patch", StringComparison.Ordinal));
        if (isBinary)
        {
            DiffList.ItemsSource = null;
            SplitList.ItemsSource = null;
            DiffList.Visibility = Visibility.Collapsed;
            SplitScroll.Visibility = Visibility.Collapsed;
            EmptyDiffText.Visibility = Visibility.Visible;
            EmptyDiffText.Text = "Binary file — no textual diff available.";
            return;
        }

        var lines = DiffParser.Parse(_lastPatch, _hideWhitespace ? DiffActionMode.None : _shownDiffMode);
        if (_hideWhitespace)
            lines = DiffParser.HideWhitespaceOnlyChanges(lines);

        if (_splitView)
        {
            DiffList.Visibility = Visibility.Collapsed;
            SplitScroll.Visibility = Visibility.Visible;
            SplitList.ItemsSource = lines.Count > 0 ? DiffParser.ToSplitRows(lines) : null;
        }
        else
        {
            SplitScroll.Visibility = Visibility.Collapsed;
            DiffList.Visibility = Visibility.Visible;
            DiffList.ItemsSource = lines;
        }

        EmptyDiffText.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyDiffText.Text = _lastPatch == null ? "Select a file or commit to view its diff" : "No textual diff available.";
        Dispatcher.BeginInvoke(new Action(ResetDiffScroll), DispatcherPriority.Background);
    }

    private void ResetDiffScroll()
    {
        var scroll = FindScrollViewer(DiffList);
        scroll?.ScrollToVerticalOffset(0);
        scroll?.ScrollToHorizontalOffset(0);
        SplitScroll.ScrollToVerticalOffset(0);
        SplitScroll.ScrollToHorizontalOffset(0);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer)
                return viewer;
            var nested = FindScrollViewer(child);
            if (nested != null)
                return nested;
        }
        return null;
    }

    private static DiffLine? FindDiffLine(object? source)
    {
        var current = source as DependencyObject;
        while (current != null)
        {
            if (current is FrameworkElement { DataContext: DiffLine line })
                return line;
            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    private void DiffLine_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        _contextDiffLine = FindDiffLine(e.OriginalSource);
        if (_contextDiffLine != null && !DiffList.SelectedItems.Contains(_contextDiffLine))
            DiffList.SelectedItem = _contextDiffLine;
    }

    private static bool IsStageableLine(DiffLine line) =>
        line.Kind is "add" or "remove" && line.HunkIndex >= 0 && line.BodyIndex >= 0;

    private List<DiffLine> GetStageableSelectedLines() =>
        DiffList.SelectedItems.OfType<DiffLine>().Where(IsStageableLine).ToList();

    private void DiffMenu_Opened(object sender, RoutedEventArgs e)
    {
        var selected = GetStageableSelectedLines();
        var sameHunk = selected.Count > 0 && selected.Select(l => l.HunkIndex).Distinct().Count() == 1;
        var canStage = !_hideWhitespace && _shownDiffMode == DiffActionMode.StageUnstaged && sameHunk;
        StageLineMenuItem.IsEnabled = canStage;
        StageLineMenuItem.Header = selected.Count > 1 ? "Stage selected lines" : "Stage line";
        DiscardHunkMenuItem.IsEnabled = !_hideWhitespace && _shownDiffMode == DiffActionMode.StageUnstaged &&
                                        _contextDiffLine is { Kind: "hunk", HunkIndex: >= 0 } && !canStage;
    }

    private void DiffHunkAction_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _hideWhitespace || sender is not Button { DataContext: DiffLine line } || string.IsNullOrEmpty(_shownFilePath))
            return;

        try
        {
            if (_shownDiffMode == DiffActionMode.UnstageStaged)
                _git.UnstageHunk(_shownFilePath, line.HunkIndex);
            else if (_shownDiffMode == DiffActionMode.StageUnstaged)
                _git.StageHunk(_shownFilePath, line.HunkIndex);
            else
                return;

            AfterPatchChange();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void DiffStageLine_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _hideWhitespace || _shownDiffMode != DiffActionMode.StageUnstaged || string.IsNullOrEmpty(_shownFilePath))
            return;

        var lines = GetStageableSelectedLines();
        if (lines.Count == 0 && _contextDiffLine is { } context && IsStageableLine(context))
            lines = new List<DiffLine> { context };
        if (lines.Count == 0)
            return;
        if (lines.Select(l => l.HunkIndex).Distinct().Count() > 1)
        {
            ShowError(new InvalidOperationException("Select lines within a single hunk."));
            return;
        }

        try
        {
            _git.StageLines(_shownFilePath, lines[0].HunkIndex, lines.Select(l => l.BodyIndex));
            AfterPatchChange();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void DiscardHunk_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _hideWhitespace || _shownDiffMode != DiffActionMode.StageUnstaged ||
            string.IsNullOrEmpty(_shownFilePath) || _contextDiffLine is not { Kind: "hunk", HunkIndex: >= 0 } hunk)
            return;

        if (!ConfirmAction($"Discard this hunk?\n\n{hunk.Text}\n\nThe changes in these lines will be lost and cannot be undone.", "Discard hunk"))
            return;

        try
        {
            _git.DiscardHunk(_shownFilePath, hunk.HunkIndex);
            AfterPatchChange();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    public void CommandNextChange(bool previous)
    {
        if (_splitView)
        {
            if (SplitList.ItemsSource is not List<SplitRow> rows || rows.Count == 0)
                return;
            var indices = Enumerable.Range(0, rows.Count)
                .Where(i => !rows[i].IsFull && (rows[i].LeftKind == "remove" || rows[i].RightKind == "add"))
                .ToList();
            if (indices.Count == 0)
                return;
            _splitChangeCursor = previous
                ? (_splitChangeCursor <= 0 ? indices.Count - 1 : _splitChangeCursor - 1)
                : (_splitChangeCursor + 1 >= indices.Count ? 0 : _splitChangeCursor + 1);
            var target = indices[_splitChangeCursor];
            if (SplitList.ItemContainerGenerator.ContainerFromIndex(target) is FrameworkElement element)
                element.BringIntoView();
            else
                SplitScroll.ScrollToVerticalOffset(Math.Max(0, target * 19 - 60));
            ShowOperationDone($"Change {_splitChangeCursor + 1} / {indices.Count}");
        }
        else
        {
            if (DiffList.ItemsSource is not List<DiffLine> lines || lines.Count == 0)
                return;
            var indices = Enumerable.Range(0, lines.Count).Where(i => lines[i].Kind is "add" or "remove").ToList();
            if (indices.Count == 0)
                return;
            var current = DiffList.SelectedIndex;
            int target;
            if (!previous)
                target = indices.FirstOrDefault(i => i > current, indices[0]);
            else
                target = indices.LastOrDefault(i => i < current, indices[^1]);
            DiffList.SelectedIndex = target;
            DiffList.ScrollIntoView(DiffList.Items[target]);
            ShowOperationDone($"Change {indices.IndexOf(target) + 1} / {indices.Count}");
        }
    }

    private void AfterPatchChange()
    {
        _watcherSuppressUntil = DateTime.UtcNow.AddMilliseconds(1000);
        var path = _shownFilePath;
        try
        {
            LoadChanges();
            UpdateHeadActions();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }

        ClearDiff();
        if (path == null)
            return;

        var unstaged = _unstaged.FirstOrDefault(c => c.Path == path);
        if (unstaged != null)
        {
            UnstagedList.SelectedItem = unstaged;
            UnstagedList.ScrollIntoView(unstaged);
            return;
        }

        var staged = _staged.FirstOrDefault(c => c.Path == path);
        if (staged != null)
        {
            StagedList.SelectedItem = staged;
            StagedList.ScrollIntoView(staged);
        }
    }

    private void ShowDiff(string header, string? patch, DiffActionMode mode = DiffActionMode.None, string? filePath = null)
    {
        _lastPatch = patch;
        _shownDiffMode = mode;
        _shownFilePath = filePath;
        _contextDiffLine = null;
        DiffHeaderText.Text = header;
        RenderDiff();
    }

    private void ClearDiff()
    {
        _lastPatch = null;
        _shownDiffMode = DiffActionMode.None;
        _shownFilePath = null;
        _contextDiffLine = null;
        DiffHeaderText.Text = "";
        DiffList.ItemsSource = null;
        SplitList.ItemsSource = null;
        SplitScroll.Visibility = Visibility.Collapsed;
        DiffList.Visibility = Visibility.Visible;
        ImageDiffPanel.Visibility = Visibility.Collapsed;
        ImageOld.Source = null;
        ImageNew.Source = null;
        CommitDetailsPanel.Visibility = Visibility.Collapsed;
        ParentsPanel.Children.Clear();
        EmptyDiffText.Visibility = Visibility.Visible;
        EmptyDiffText.Text = "Select a file or commit to view its diff.";
    }

    private void ShowError(Exception ex)
    {
        Log.Error("RepoView error", ex);
        var owner = OwnerWindow;
        if (owner != null)
            MessageBox.Show(owner, ex.Message, "BranchFox", MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show(ex.Message, "BranchFox", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
