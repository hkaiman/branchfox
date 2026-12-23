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
            RepoSummaryText.Text = current != null ? $"On {current.Name}" : "";
            CommitButton.Content = current != null ? $"Commit to {current.Name}" : "Commit";
            StatusBranchText.Text = current != null ? $"branch  {current.Name}" : "";

            var commits = _git.GetCommits(400);
            CommitsList.ItemsSource = commits;
            HistoryHeader.Text = $"({commits.Count})";
            EmptyHistoryText.Visibility = commits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyHistoryText.Text = commits.Count == 0
                ? "No commits yet. Stage files and create the first commit."
                : "";

            UpdateSyncStatus(_git.GetSyncStatus());
            LoadRemotes();
            LoadChanges();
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
        var remotes = _git.GetRemotes();
        RemotesList.ItemsSource = remotes;
        RemoteBranchesList.ItemsSource = _git.GetRemoteBranches();
        RemotesSection.Visibility = remotes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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

    private async Task RunNetworkAsync(string label, Func<IProgress<string>, CancellationToken, Task> op, string successMessage)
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

        await RunNetworkAsync(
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

        await RunNetworkAsync(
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

        await RunNetworkAsync(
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
                await RunNetworkAsync(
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
            ShowDiff($"{commit.ShortSha} · {commit.Summary}", _git.GetCommitDiff(commit.Sha));
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void StagedList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StagedList.SelectedItem is not FileChange change)
            return;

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
        if (_staged.Count == 0)
        {
            MessageBox.Show(OwnerWindow!, "Stage some changes first.", "BranchFox", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            _git.Commit(message);
            CommitMessageBox.Clear();
            ClearDiff();
            ReloadAll();
        }
        catch (Exception ex)
        {
            ShowError(ex);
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
