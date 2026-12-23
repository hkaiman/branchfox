using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BranchFox.Models;
using BranchFox.Services;
using Microsoft.Win32;

namespace BranchFox;

public partial class MainWindow : Window
{
    private readonly GitService _git = new();
    private List<FileChange> _staged = new();
    private List<FileChange> _unstaged = new();
    private string? _lastRepoPath;

    public MainWindow()
    {
        InitializeComponent();
        Closed += (_, _) => _git.Dispose();
        Loaded += (_, _) => TryOpenLastRepo();
    }

    private void TryOpenLastRepo()
    {
        if (_lastRepoPath != null && Directory.Exists(_lastRepoPath))
            TryOpenRepo(_lastRepoPath);
    }

    private void OpenRepo_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Open Git repository" };
        if (_lastRepoPath != null && Directory.Exists(_lastRepoPath))
            dialog.InitialDirectory = _lastRepoPath;
        if (dialog.ShowDialog(this) == true)
            TryOpenRepo(dialog.FolderName);
    }

    private void TryOpenRepo(string path)
    {
        try
        {
            _git.Open(path);
            _lastRepoPath = _git.RepoPath;
            ReloadAll();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_git.IsOpen)
            ReloadAll();
        else
            OpenRepo_Click(sender, e);
    }

    private void ReloadAll()
    {
        if (!_git.IsOpen)
        {
            RepoPathText.Text = "No repository open";
            return;
        }

        RepoPathText.Text = _git.RepoPath ?? "";

        try
        {
            var branches = _git.GetBranches();
            BranchesList.ItemsSource = branches;
            BranchesList.SelectedItem = branches.FirstOrDefault(b => b.IsCurrent);
            RepoSummaryText.Text = branches.FirstOrDefault(b => b.IsCurrent) is { } current
                ? $"On {current.Name}"
                : "";

            var commits = _git.GetCommits(400);
            CommitsList.ItemsSource = commits;
            HistoryHeader.Text = $"HISTORY ({commits.Count})";
            EmptyHistoryText.Visibility = commits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyHistoryText.Text = commits.Count == 0
                ? "No commits yet. Stage files and create the first commit."
                : "";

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
        StagedHeader.Text = $"STAGED ({_staged.Count})";
        UnstagedHeader.Text = $"UNSTAGED ({_unstaged.Count})";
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
        if (StagedList.SelectedItem is not FileChange change)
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
        if (UnstagedList.SelectedItem is not FileChange change)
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
        if (!_git.IsOpen) return;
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
        if (!_git.IsOpen) return;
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
        if (!_git.IsOpen)
            return;

        var message = CommitMessageBox.Text.Trim();
        if (message.Length == 0)
        {
            MessageBox.Show(this, "Enter a commit message.", "BranchFox", MessageBoxButton.OK, MessageBoxImage.Information);
            CommitMessageBox.Focus();
            return;
        }
        if (_staged.Count == 0)
        {
            MessageBox.Show(this, "Stage some changes first.", "BranchFox", MessageBoxButton.OK, MessageBoxImage.Information);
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
        if (BranchesList.SelectedItem is not BranchInfo branch || branch.IsCurrent)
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
        if (!_git.IsOpen)
            return;

        var name = Prompt.Show(this, "New branch", "Branch name:");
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
        MessageBox.Show(this, ex.Message, "BranchFox", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
