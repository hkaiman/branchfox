using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BranchFox.Models;
using BranchFox.Services;

namespace BranchFox;

public enum BitbucketDialogMode
{
    Clone,
    Pick,
}

public partial class BitbucketDialog : Window
{
    private readonly BitbucketDialogMode _mode;
    private List<BitbucketRepo> _allRepos = new();
    private CancellationTokenSource? _cts;
    private bool _loading;
    private bool _editing;
    private bool _closed;

    public string? ClonedPath { get; private set; }
    public BitbucketRepo? SelectedRepo { get; private set; }

    public BitbucketDialog(BitbucketDialogMode mode)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        _mode = mode;

        Title = mode == BitbucketDialogMode.Pick ? "Add Bitbucket Remote" : "Open from Bitbucket";
        TitleText.Text = Title;
        ActionButton.Content = mode == BitbucketDialogMode.Pick ? "Use Selected" : "Clone Selected…";

        Loaded += (_, _) => InitializeState();
        Closed += (_, _) =>
        {
            _closed = true;
            _cts?.Cancel();
        };
    }

    public static string? ShowForClone(Window owner)
    {
        var dialog = new BitbucketDialog(BitbucketDialogMode.Clone) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.ClonedPath : null;
    }

    public static BitbucketRepo? ShowPicker(Window owner)
    {
        var dialog = new BitbucketDialog(BitbucketDialogMode.Pick) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.SelectedRepo : null;
    }

    private void InitializeState()
    {
        var config = BitbucketConfigStore.GetConfig();
        if (config.IsConfigured)
        {
            ShowMainPanel();
            _ = LoadReposAsync();
        }
        else
        {
            WorkspaceBox.Text = config.Workspace;
            ShowSetupPanel(editing: false);
        }
    }

    private void ShowSetupPanel(bool editing)
    {
        _editing = editing;
        MainPanel.Visibility = Visibility.Collapsed;
        SetupPanel.Visibility = Visibility.Visible;
        ConnectedActions.Visibility = Visibility.Collapsed;
        SetupHeading.Text = editing ? "Edit Bitbucket connection" : "Connect Bitbucket Cloud";
        TokenHint.Visibility = editing && BitbucketConfigStore.GetConfig().HasToken ? Visibility.Visible : Visibility.Collapsed;
        SetupErrorText.Visibility = Visibility.Collapsed;
        TokenBox.Clear();
        if (editing)
        {
            WorkspaceBox.Text = BitbucketConfigStore.Workspace;
            TokenBox.Focus();
        }
        else
        {
            TokenBox.Focus();
        }
        StatusText.Text = "";
        MainErrorText.Visibility = Visibility.Collapsed;
        ActionButton.IsEnabled = false;
    }

    private void ShowMainPanel()
    {
        _editing = false;
        SetupPanel.Visibility = Visibility.Collapsed;
        MainPanel.Visibility = Visibility.Visible;
        ConnectedActions.Visibility = Visibility.Visible;
        SubtitleText.Text = $"Workspace: {BitbucketConfigStore.Workspace}";
        FilterBox.Text = "";
        FilterBox.IsEnabled = true;
        RefreshButton.IsEnabled = true;
    }

    private void OpenTokenPage_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://id.atlassian.com/manage-profile/security/api-tokens")
            {
                UseShellExecute = true,
            });
        }
        catch
        {
        }
    }

    private async void SaveConnect_Click(object sender, RoutedEventArgs e)
    {
        var workspace = WorkspaceBox.Text.Trim();
        var token = TokenBox.Password.Trim();
        var config = BitbucketConfigStore.GetConfig();

        if (workspace.Length == 0)
        {
            ShowSetupError("Enter your Bitbucket workspace slug.");
            WorkspaceBox.Focus();
            return;
        }

        if (token.Length == 0 && !(_editing && config.HasToken))
        {
            ShowSetupError("Enter an API token.");
            TokenBox.Focus();
            return;
        }

        var tokenToUse = token.Length > 0 ? token : BitbucketConfigStore.Token;
        SetSetupBusy(true);
        SetupErrorText.Visibility = Visibility.Collapsed;
        CancelOperation();

        try
        {
            _cts = new CancellationTokenSource();
            var progress = new Progress<string>(line => { if (!_closed) StatusText.Text = line; });
            var repos = await BitbucketService.ListRepositoriesAsync(workspace, tokenToUse, progress, _cts.Token);

            try
            {
                BitbucketConfigStore.Save(workspace, token.Length > 0 ? token : null);
            }
            catch (Exception ex)
            {
                ShowSetupError($"Could not store the API token in Windows Credential Manager: {ex.Message}");
                return;
            }

            TokenBox.Clear();
            _allRepos = repos;
            ShowMainPanel();
            ApplyFilter();
            StatusText.Text = $"{repos.Count} repositor{(repos.Count == 1 ? "y" : "ies")} loaded";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowSetupError(ex.Message);
        }
        finally
        {
            SetSetupBusy(false);
            CancelOperation();
        }
    }

    private void SetSetupBusy(bool busy)
    {
        WorkspaceBox.IsEnabled = !busy;
        TokenBox.IsEnabled = !busy;
        SaveConnectButton.IsEnabled = !busy;
        SaveConnectButton.Content = busy ? "Connecting…" : "Save & Connect";
    }

    private void ShowSetupError(string message)
    {
        SetupErrorText.Text = message;
        SetupErrorText.Visibility = Visibility.Visible;
    }

    private async Task LoadReposAsync()
    {
        if (_loading)
            return;

        var config = BitbucketConfigStore.GetConfig();
        if (!config.IsConfigured)
        {
            ShowSetupPanel(editing: false);
            return;
        }

        _loading = true;
        MainErrorText.Visibility = Visibility.Collapsed;
        _allRepos = new List<BitbucketRepo>();
        ReposList.ItemsSource = null;
        FilterBox.IsEnabled = false;
        RefreshButton.IsEnabled = false;
        ActionButton.IsEnabled = false;
        LoadingText.Visibility = Visibility.Visible;
        EmptyText.Visibility = Visibility.Collapsed;
        StatusText.Text = "Loading repositories from Bitbucket…";
        CancelOperation();

        try
        {
            _cts = new CancellationTokenSource();
            var progress = new Progress<string>(line => { if (!_closed) StatusText.Text = line; });
            _allRepos = await BitbucketService.ListRepositoriesAsync(config.Workspace, BitbucketConfigStore.Token, progress, _cts.Token);
            ApplyFilter();
            StatusText.Text = $"{_allRepos.Count} repositor{(_allRepos.Count == 1 ? "y" : "ies")} in {config.Workspace}";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            MainErrorText.Text = ex.Message;
            MainErrorText.Visibility = Visibility.Visible;
            StatusText.Text = "";
        }
        finally
        {
            _loading = false;
            CancelOperation();
            if (!_closed)
            {
                FilterBox.IsEnabled = true;
                RefreshButton.IsEnabled = true;
                LoadingText.Visibility = Visibility.Collapsed;
                ApplyFilter();
            }
        }
    }

    private void CancelOperation()
    {
        _cts?.Dispose();
        _cts = null;
    }

    private void ApplyFilter()
    {
        if (MainPanel.Visibility != Visibility.Visible)
            return;

        var query = FilterBox.Text.Trim();
        List<BitbucketRepo> filtered;
        if (query.Length == 0)
        {
            filtered = _allRepos;
        }
        else
        {
            filtered = _allRepos.Where(r =>
                r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.FullName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.Slug.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.Description.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var selected = ReposList.SelectedItem as BitbucketRepo;
        ReposList.ItemsSource = filtered;
        if (selected != null && filtered.Contains(selected))
            ReposList.SelectedItem = selected;

        EmptyText.Visibility = !_loading && filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = _allRepos.Count == 0
            ? "No repositories found in this workspace."
            : "No repositories match your filter.";

        UpdateActionState();
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ReposList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActionState();

    private void UpdateActionState()
    {
        var repo = ReposList.SelectedItem as BitbucketRepo;
        ActionButton.IsEnabled = !_loading && repo != null;
        if (repo != null)
            StatusText.Text = $"{repo.FullName}  ·  {repo.CloneUrl}";
        else if (!_loading && MainPanel.Visibility == Visibility.Visible && _allRepos.Count > 0)
            StatusText.Text = $"{_allRepos.Count} repositor{(_allRepos.Count == 1 ? "y" : "ies")} in {BitbucketConfigStore.Workspace}";
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        await LoadReposAsync();
    }

    private void Edit_Click(object sender, RoutedEventArgs e) => ShowSetupPanel(editing: true);

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        BitbucketConfigStore.Clear();
        _allRepos = new List<BitbucketRepo>();
        ReposList.ItemsSource = null;
        SubtitleText.Text = "Connect Bitbucket Cloud to browse and clone repositories";
        WorkspaceBox.Text = "";
        ShowSetupPanel(editing: false);
    }

    private void ReposList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ActionButton.IsEnabled)
            Action_Click(sender, e);
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (ReposList.SelectedItem is not BitbucketRepo repo)
            return;

        if (_mode == BitbucketDialogMode.Pick)
        {
            SelectedRepo = repo;
            DialogResult = true;
            return;
        }

        var clone = new CloneDialog(AppPaths.GetCloneParent(), repo.CloneUrl) { Owner = this };
        if (clone.ShowDialog() != true || string.IsNullOrWhiteSpace(clone.ClonedPath))
            return;

        var parent = Path.GetDirectoryName(clone.ClonedPath);
        if (!string.IsNullOrEmpty(parent))
            AppPaths.SaveCloneParent(parent);

        ClonedPath = clone.ClonedPath;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        if (!_closed)
            DialogResult = false;
    }
}
