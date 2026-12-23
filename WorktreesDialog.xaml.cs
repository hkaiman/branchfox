using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BranchFox.Models;
using BranchFox.Services;
using Microsoft.Win32;

namespace BranchFox;

public partial class WorktreesDialog : Window
{
    private readonly string _repoPath;
    private readonly GitService _git;

    public bool Changed { get; private set; }
    public string? OpenPath { get; private set; }

    public WorktreesDialog(string repoPath, GitService git)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        _repoPath = repoPath;
        _git = git;
        RepoPathText.Text = repoPath;
        LoadWorktrees();
    }

    private void LoadWorktrees()
    {
        try
        {
            var worktrees = _git.GetWorktrees();
            WorktreesList.ItemsSource = worktrees;
            EmptyText.Visibility = worktrees.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateButtons();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void UpdateButtons()
    {
        var selected = WorktreesList.SelectedItem as WorktreeInfo;
        OpenButton.IsEnabled = selected != null && Directory.Exists(selected.Path);
        var isMain = selected != null && string.Equals(
            Path.GetFullPath(selected.Path).TrimEnd('\\', '/'),
            Path.GetFullPath(_repoPath).TrimEnd('\\', '/'),
            StringComparison.OrdinalIgnoreCase);
        RemoveButton.IsEnabled = selected != null && !isMain;
        RemoveButton.ToolTip = isMain ? "The main worktree cannot be removed" : null;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "New worktree folder" };
        if (dialog.ShowDialog(this) == true)
            PathBox.Text = dialog.FolderName;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        var path = PathBox.Text.Trim();
        var branch = BranchBox.Text.Trim();
        if (path.Length == 0)
        {
            ShowError("Choose a folder for the new worktree.");
            PathBox.Focus();
            return;
        }
        if (branch.Length == 0)
        {
            ShowError("Enter a branch name.");
            BranchBox.Focus();
            return;
        }

        AddButton.IsEnabled = false;
        try
        {
            _git.AddWorktree(path, branch, NewBranchCheck.IsChecked == true);
            Changed = true;
            PathBox.Clear();
            BranchBox.Clear();
            LoadWorktrees();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            AddButton.IsEnabled = true;
        }
    }

    private void WorktreesList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void WorktreesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (OpenButton.IsEnabled)
            Open_Click(sender, e);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (WorktreesList.SelectedItem is not WorktreeInfo info || !Directory.Exists(info.Path))
            return;
        if (string.Equals(
                Path.GetFullPath(info.Path).TrimEnd('\\', '/'),
                Path.GetFullPath(_repoPath).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase))
        {
            ShowError("That worktree is already open in this tab.");
            return;
        }
        OpenPath = info.Path;
        DialogResult = true;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (WorktreesList.SelectedItem is not WorktreeInfo info)
            return;

        if (SettingsStore.Current.ConfirmDestructiveActions)
        {
            var confirm = MessageBox.Show(this, $"Remove worktree '{info.DisplayBranch}' at:\n{info.Path}?\n\nThe folder must be clean.", "Remove worktree", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.OK)
                return;
        }

        try
        {
            _git.RemoveWorktree(info.Path, force: false);
            Changed = true;
            LoadWorktrees();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
