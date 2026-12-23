using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BranchFox.Models;
using BranchFox.Services;

namespace BranchFox;

public partial class PullRequestsDialog : Window
{
    private readonly RemoteHostInfo _host;
    private readonly string _token;
    private CancellationTokenSource? _cts;
    private bool _loading;
    private bool _closed;

    public PullRequestsDialog(RemoteHostInfo host, string token)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        _host = host;
        _token = token;
        Title = $"Pull Requests — {host.FullName}";
        SubtitleText.Text = $"{host.ProviderName} · {host.FullName}";
        Loaded += (_, _) => _ = LoadAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            _cts?.Cancel();
        };
    }

    private async Task LoadAsync()
    {
        if (_loading)
            return;

        _loading = true;
        ErrorText.Visibility = Visibility.Collapsed;
        EmptyText.Visibility = Visibility.Collapsed;
        LoadingText.Visibility = Visibility.Visible;
        PrList.ItemsSource = null;
        RefreshButton.IsEnabled = false;
        OpenButton.IsEnabled = false;
        StatusText.Text = "Loading…";
        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        try
        {
            var progress = new Progress<string>(line => { if (!_closed) StatusText.Text = line; });
            var items = await PullRequestService.ListOpenAsync(_host, _token, progress, _cts.Token);
            PrList.ItemsSource = items;
            EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = $"No open pull requests in {_host.FullName}.";
            StatusText.Text = $"{items.Count} open pull request{(items.Count == 1 ? "" : "s")}";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
            StatusText.Text = "";
        }
        finally
        {
            _loading = false;
            _cts?.Dispose();
            _cts = null;
            if (!_closed)
            {
                LoadingText.Visibility = Visibility.Collapsed;
                RefreshButton.IsEnabled = true;
                UpdateButton();
            }
        }
    }

    private void UpdateButton()
    {
        OpenButton.IsEnabled = PrList.SelectedItem is PullRequestInfo { WebUrl.Length: > 0 };
    }

    private void PrList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButton();

    private void PrList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (OpenButton.IsEnabled)
            OpenInBrowser();
    }

    private void Open_Click(object sender, RoutedEventArgs e) => OpenInBrowser();

    private void OpenInBrowser()
    {
        if (PrList.SelectedItem is not PullRequestInfo { WebUrl.Length: > 0 } pr)
            return;

        try
        {
            Process.Start(new ProcessStartInfo(pr.WebUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (!_loading)
            await LoadAsync();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        if (!_closed)
            DialogResult = false;
    }
}
