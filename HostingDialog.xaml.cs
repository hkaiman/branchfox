using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BranchFox.Models;
using BranchFox.Services;

namespace BranchFox;

public enum HostingDialogMode
{
    Clone,
    Pick,
}

public partial class HostingDialog : Window
{
    private sealed class ProviderOption
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
    }

    private readonly HostingDialogMode _mode;
    private readonly List<ProviderOption> _providers = new()
    {
        new ProviderOption { Id = "bitbucket", Name = "Bitbucket Cloud" },
        new ProviderOption { Id = "github", Name = "GitHub" },
        new ProviderOption { Id = "gitlab", Name = "GitLab" },
    };
    private string _provider = "bitbucket";
    private List<HostingRepo> _allRepos = new();
    private CancellationTokenSource? _cts;
    private bool _loading;
    private bool _editing;
    private bool _closed;
    private bool _suppressProviderChange;

    public string? ClonedPath { get; private set; }
    public HostingRepo? SelectedRepo { get; private set; }

    public HostingDialog(HostingDialogMode mode)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        _mode = mode;

        Title = mode == HostingDialogMode.Pick ? "Add Remote from Hosting" : "Open from Hosting";
        TitleText.Text = Title;
        ActionButton.Content = mode == HostingDialogMode.Pick ? "Use Selected" : "Clone Selected…";

        ProviderList.ItemsSource = _providers;
        Loaded += (_, _) => InitializeState();
        Closed += (_, _) =>
        {
            _closed = true;
            _cts?.Cancel();
        };
    }

    public static string? ShowForClone(Window owner)
    {
        var dialog = new HostingDialog(HostingDialogMode.Clone) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.ClonedPath : null;
    }

    public static HostingRepo? ShowPicker(Window owner)
    {
        var dialog = new HostingDialog(HostingDialogMode.Pick) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.SelectedRepo : null;
    }

    private void InitializeState()
    {
        _provider = HostingConfigStore.SelectedProvider;
        _suppressProviderChange = true;
        ProviderList.SelectedItem = _providers.FirstOrDefault(p => p.Id == _provider);
        _suppressProviderChange = false;
        UpdateProviderUi();

        if (HostingConfigStore.GetConfig(_provider).IsConfigured)
        {
            ShowMainPanel();
            _ = LoadReposAsync();
        }
        else
        {
            ShowSetupPanel(editing: false);
        }
    }

    private void UpdateProviderUi()
    {
        var isBitbucket = _provider == "bitbucket";
        WorkspacePanel.Visibility = isBitbucket ? Visibility.Visible : Visibility.Collapsed;
        TokenLabel.Text = isBitbucket ? "API token" : "Personal access token";
        HintText.Text = HostingConfigStore.TokenHint(_provider);
    }

    private void ProviderList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProviderChange || ProviderList.SelectedItem is not ProviderOption option)
            return;
        if (option.Id == _provider)
            return;

        _provider = option.Id;
        HostingConfigStore.SetSelectedProvider(_provider);
        UpdateProviderUi();
        _allRepos = new List<HostingRepo>();
        ReposList.ItemsSource = null;

        if (HostingConfigStore.GetConfig(_provider).IsConfigured)
        {
            ShowMainPanel();
            _ = LoadReposAsync();
        }
        else
        {
            ShowSetupPanel(editing: false);
        }
    }

    private void ShowSetupPanel(bool editing)
    {
        _editing = editing;
        MainPanel.Visibility = Visibility.Collapsed;
        SetupPanel.Visibility = Visibility.Visible;
        ConnectedActions.Visibility = Visibility.Collapsed;
        ProviderList.IsEnabled = !editing;
        UpdateProviderUi();

        var config = HostingConfigStore.GetConfig(_provider);
        TokenHint.Visibility = editing && config.HasToken ? Visibility.Visible : Visibility.Collapsed;
        SetupErrorText.Visibility = Visibility.Collapsed;
        TokenBox.Clear();
        WorkspaceBox.Text = editing ? config.Workspace : HostingConfigStore.WorkspaceFor(_provider);
        if (editing)
            TokenBox.Focus();
        else
            TokenBox.Focus();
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
        var workspace = HostingConfigStore.WorkspaceFor(_provider);
        SubtitleText.Text = string.IsNullOrEmpty(workspace)
            ? $"{HostingConfigStore.DisplayName(_provider)} · connected"
            : $"{HostingConfigStore.DisplayName(_provider)} · workspace {workspace}";
        FilterBox.Text = "";
        FilterBox.IsEnabled = true;
        RefreshButton.IsEnabled = true;
    }

    private void OpenTokenPage_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(HostingConfigStore.TokenPageUrl(_provider)) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private static Task<List<HostingRepo>> ListForProviderAsync(string provider, string workspace, string token, IProgress<string>? progress, CancellationToken ct) => provider switch
    {
        "github" => GitHubService.ListRepositoriesAsync(token, progress, ct),
        "gitlab" => GitLabService.ListRepositoriesAsync(token, progress, ct),
        _ => BitbucketService.ListRepositoriesAsync(workspace, token, progress, ct),
    };

    private async void SaveConnect_Click(object sender, RoutedEventArgs e)
    {
        var workspace = _provider == "bitbucket" ? WorkspaceBox.Text.Trim() : "";
        var token = TokenBox.Password.Trim();
        var config = HostingConfigStore.GetConfig(_provider);

        if (_provider == "bitbucket" && workspace.Length == 0)
        {
            ShowSetupError("Enter your Bitbucket workspace slug.");
            WorkspaceBox.Focus();
            return;
        }

        if (token.Length == 0 && !(_editing && config.HasToken))
        {
            ShowSetupError("Enter a personal access token.");
            TokenBox.Focus();
            return;
        }

        var tokenToUse = token.Length > 0 ? token : HostingConfigStore.TokenFor(_provider);
        SetSetupBusy(true);
        SetupErrorText.Visibility = Visibility.Collapsed;
        CancelOperation();

        try
        {
            _cts = new CancellationTokenSource();
            var progress = new Progress<string>(line => { if (!_closed) StatusText.Text = line; });
            var repos = await ListForProviderAsync(_provider, workspace, tokenToUse, progress, _cts.Token);

            try
            {
                HostingConfigStore.Save(_provider, workspace, token.Length > 0 ? token : null);
            }
            catch (Exception ex)
            {
                ShowSetupError($"Could not store the token in Windows Credential Manager: {ex.Message}");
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
        ProviderList.IsEnabled = !busy && !_editing;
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

        var config = HostingConfigStore.GetConfig(_provider);
        if (!config.IsConfigured)
        {
            ShowSetupPanel(editing: false);
            return;
        }

        _loading = true;
        MainErrorText.Visibility = Visibility.Collapsed;
        _allRepos = new List<HostingRepo>();
        ReposList.ItemsSource = null;
        FilterBox.IsEnabled = false;
        RefreshButton.IsEnabled = false;
        ActionButton.IsEnabled = false;
        LoadingText.Visibility = Visibility.Visible;
        EmptyText.Visibility = Visibility.Collapsed;
        StatusText.Text = $"Loading repositories from {HostingConfigStore.DisplayName(_provider)}…";
        CancelOperation();

        try
        {
            _cts = new CancellationTokenSource();
            var progress = new Progress<string>(line => { if (!_closed) StatusText.Text = line; });
            _allRepos = await ListForProviderAsync(_provider, config.Workspace, HostingConfigStore.TokenFor(_provider), progress, _cts.Token);
            ApplyFilter();
            var where = string.IsNullOrEmpty(config.Workspace) ? HostingConfigStore.DisplayName(_provider) : config.Workspace;
            StatusText.Text = $"{_allRepos.Count} repositor{(_allRepos.Count == 1 ? "y" : "ies")} in {where}";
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
        List<HostingRepo> filtered;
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

        var selected = ReposList.SelectedItem as HostingRepo;
        ReposList.ItemsSource = filtered;
        if (selected != null && filtered.Contains(selected))
            ReposList.SelectedItem = selected;

        EmptyText.Visibility = !_loading && filtered.Count == 0 && MainErrorText.Visibility != Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;
        EmptyText.Text = _allRepos.Count == 0
            ? $"No repositories found in {HostingConfigStore.DisplayName(_provider)}."
            : "No repositories match your filter.";

        UpdateActionState();
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ReposList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActionState();

    private void UpdateActionState()
    {
        var repo = ReposList.SelectedItem as HostingRepo;
        ActionButton.IsEnabled = !_loading && repo != null;
        if (repo != null)
            StatusText.Text = $"{repo.FullName}  ·  {repo.CloneUrl}";
        else if (!_loading && MainPanel.Visibility == Visibility.Visible && _allRepos.Count > 0)
            StatusText.Text = $"{_allRepos.Count} repositor{(_allRepos.Count == 1 ? "y" : "ies")} in {HostingConfigStore.DisplayName(_provider)}";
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
        HostingConfigStore.Clear(_provider);
        _allRepos = new List<HostingRepo>();
        ReposList.ItemsSource = null;
        SubtitleText.Text = $"Connect {HostingConfigStore.DisplayName(_provider)} to browse and clone repositories";
        ShowSetupPanel(editing: false);
    }

    private void ReposList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ActionButton.IsEnabled)
            Action_Click(sender, e);
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (ReposList.SelectedItem is not HostingRepo repo)
            return;

        if (_mode == HostingDialogMode.Pick)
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
