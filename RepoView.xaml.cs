using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    private int _commitLimit = 400;
    private string _currentBranch = "";
    private string? _draftBeforeAmend;
    private bool _suppressAmend;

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

    public string RepoPath { get; private set; } = "";
    public string RepoName => string.IsNullOrEmpty(RepoPath) ? "Repository" : new DirectoryInfo(RepoPath).Name;

    public RepoView()
    {
        InitializeComponent();
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    public void LoadRepo(string path)
    {
        _git.Open(path);
        RepoPath = _git.RepoPath ?? path;
        ReloadAll();
    }

    public void Refresh() => ReloadAll();

    public void Dispose()
    {
        _clearOperationTimer?.Stop();
        _opCts?.Cancel();
        _opCts?.Dispose();
        _opCts = null;
        _git.Dispose();
    }

    private void ReloadAll()
    {
        if (!_git.IsOpen)
            return;

        try
        {
            var branches = _git.GetBranches();
            BranchesList.ItemsSource = branches;
            BranchesList.SelectedItem = branches.FirstOrDefault(b => b.IsCurrent);
            var current = branches.FirstOrDefault(b => b.IsCurrent);
            _currentBranch = current?.Name ?? "";
            RepoSummaryText.Text = current != null ? $"On {current.Name}" : "";
            StatusBranchText.Text = current != null ? $"branch  {current.Name}" : "";

            var commits = _git.GetCommits(_commitLimit);
            CommitsList.ItemsSource = commits;
            HistoryHeader.Text = $"({commits.Count})";
            LoadMoreButton.Visibility = commits.Count >= _commitLimit ? Visibility.Visible : Visibility.Collapsed;
            EmptyHistoryText.Visibility = commits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyHistoryText.Text = commits.Count == 0
                ? "No commits yet. Stage files and create the first commit."
                : "";

            UpdateSyncStatus(_git.GetSyncStatus());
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
    }

    private void LoadRemotes()
    {
        RemotesList.ItemsSource = _git.GetRemotes();
        RemoteBranchesList.ItemsSource = _git.GetRemoteBranches();
    }

    private void LoadTags() => TagsList.ItemsSource = _git.GetTags();

    private void LoadStashes() => StashesList.ItemsSource = _git.GetStashes();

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
            CommitButton.Content = "Amend commit";
        else
            CommitButton.Content = _currentBranch.Length > 0 ? $"Commit to {_currentBranch}" : "Commit";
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
            ShowOperationDone(successMessage);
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
        }
        catch (Exception ex)
        {
            SetOperationText("", OpDone);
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
            ShowDiff($"{change.DisplayPath}  (staged)", _git.GetStagedDiff(change.Path));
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
            ShowDiff(change.DisplayPath, _git.GetUnstagedDiff(change.Path, change.IsUntracked));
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
        var confirm = MessageBox.Show(
            OwnerWindow!,
            $"Undo the last commit {state.HeadShortSha}?\n\n{summary}\n\nIts changes will stay staged.",
            "Undo last commit",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK)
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

        var confirm = MessageBox.Show(
            OwnerWindow!,
            $"Discard changes to {change.DisplayPath}?\n\nThis cannot be undone.",
            "Discard changes",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK)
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

        var confirm = MessageBox.Show(
            OwnerWindow!,
            $"Discard all {_unstaged.Count} unstaged change(s)?\n\nUntracked files will be deleted. This cannot be undone.",
            "Discard all changes",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK)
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
        await RunGitCommandAsync("Stashing…", new[] { "stash", "push", "-u" }, "Changes stashed");
    }

    private async void StashFile_Click(object sender, RoutedEventArgs e)
    {
        if (!_git.IsOpen || _busy || UnstagedList.SelectedItem is not FileChange change)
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
        _ = RunStashActionAsync("apply", stash);
    }

    private async void StashApply_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy && StashesList.SelectedItem is StashInfo stash)
            await RunStashActionAsync("apply", stash);
    }

    private async void StashPop_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy && StashesList.SelectedItem is StashInfo stash)
            await RunStashActionAsync("pop", stash);
    }

    private async void StashDrop_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || StashesList.SelectedItem is not StashInfo stash)
            return;

        var confirm = MessageBox.Show(OwnerWindow!, $"Drop {stash.Ref}?\n\n{stash.Message}", "Drop stash", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK)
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

        var confirm = MessageBox.Show(OwnerWindow!, $"Delete tag '{tag.Name}'?", "Delete tag", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK)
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
            CommitsList.ItemsSource = commits;
            HistoryHeader.Text = $"({commits.Count})";
            LoadMoreButton.Visibility = commits.Count >= _commitLimit ? Visibility.Visible : Visibility.Collapsed;
            EmptyHistoryText.Visibility = commits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
        if (_busy || BranchesList.SelectedItem is not BranchInfo branch || branch.IsCurrent)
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

    private void ShowDiff(string header, string? patch)
    {
        DiffHeaderText.Text = header;
        var lines = DiffParser.Parse(patch);
        DiffList.ItemsSource = lines;
        DiffScroll.ScrollToVerticalOffset(0);
        DiffScroll.ScrollToHorizontalOffset(0);
        EmptyDiffText.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyDiffText.Text = "No textual diff available.";
    }

    private void ClearDiff()
    {
        DiffHeaderText.Text = "";
        DiffList.ItemsSource = null;
        CommitDetailsPanel.Visibility = Visibility.Collapsed;
        ParentsPanel.Children.Clear();
        EmptyDiffText.Visibility = Visibility.Visible;
        EmptyDiffText.Text = "Select a file or commit to view its diff.";
    }

    private void ShowError(Exception ex)
    {
        var owner = OwnerWindow;
        if (owner != null)
            MessageBox.Show(owner, ex.Message, "BranchFox", MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show(ex.Message, "BranchFox", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
