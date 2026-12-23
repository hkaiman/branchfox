using System.IO;
using System.Windows;
using System.Windows.Controls;
using BranchFox.Services;
using Microsoft.Win32;

namespace BranchFox;

public partial class CloneDialog : Window
{
    private readonly string _defaultParent;
    private CancellationTokenSource? _cts;
    private string? _activeTarget;
    private bool _cloning;
    private bool _closed;

    public string? ClonedPath { get; private set; }

    public CloneDialog(string defaultParent, string? initialUrl = null)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        Closed += (_, _) =>
        {
            _closed = true;
            _cts?.Cancel();
        };

        _defaultParent = defaultParent;
        DestBox.Text = defaultParent;
        if (!string.IsNullOrWhiteSpace(initialUrl))
            UrlBox.Text = initialUrl;
        UpdateTargetPreview();
    }

    private void UrlBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateTargetPreview();

    private void DestBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateTargetPreview();

    private static string DeriveFolderName(string url)
    {
        var value = url.Trim();
        if (value.Length == 0)
            return "";
        if (value.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            value = value[..^4];
        var slash = value.LastIndexOfAny(new[] { '/', '\\' });
        var colon = value.LastIndexOf(':');
        var cut = Math.Max(slash, colon);
        return cut >= 0 && cut < value.Length - 1 ? value[(cut + 1)..] : value;
    }

    private string? TargetDirectory()
    {
        var dest = DestBox.Text.Trim();
        var name = DeriveFolderName(UrlBox.Text);
        if (dest.Length == 0 || name.Length == 0)
            return null;
        try
        {
            return System.IO.Path.Combine(dest, name);
        }
        catch
        {
            return null;
        }
    }

    private void UpdateTargetPreview()
    {
        var target = TargetDirectory();
        TargetText.Text = target != null ? $"Target: {target}" : "Target: set a repository URL and destination folder";
        if (!_cloning)
            ErrorText.Visibility = Visibility.Collapsed;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (_cloning)
            return;
        var dialog = new OpenFolderDialog { Title = "Choose clone destination" };
        var dest = DestBox.Text.Trim();
        if (dest.Length > 0 && Directory.Exists(dest))
            dialog.InitialDirectory = dest;
        if (dialog.ShowDialog(this) == true)
            DestBox.Text = dialog.FolderName;
    }

    private async void Clone_Click(object sender, RoutedEventArgs e)
    {
        if (_cloning)
            return;

        var url = UrlBox.Text.Trim();
        if (url.Length == 0)
        {
            ShowError("Enter a repository URL.");
            UrlBox.Focus();
            return;
        }

        var target = TargetDirectory();
        if (string.IsNullOrWhiteSpace(target))
        {
            ShowError("Set a destination folder and a valid repository URL.");
            return;
        }

        string fullTarget;
        try
        {
            fullTarget = System.IO.Path.GetFullPath(target);
        }
        catch (Exception ex)
        {
            ShowError($"Invalid destination path: {ex.Message}");
            return;
        }

        if (File.Exists(fullTarget))
        {
            ShowError("The destination path points to an existing file.");
            return;
        }
        if (Directory.Exists(fullTarget) && Directory.EnumerateFileSystemEntries(fullTarget).Any())
        {
            ShowError("The destination folder already exists and is not empty.");
            return;
        }

        try
        {
            Directory.CreateDirectory(Directory.GetParent(fullTarget)?.FullName ?? _defaultParent);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            return;
        }

        _cloning = true;
        _activeTarget = fullTarget;
        ErrorText.Visibility = Visibility.Collapsed;
        StatusText.Text = "Cloning…";
        SetBusy(true);
        _cts = new CancellationTokenSource();

        var lastUpdate = DateTime.MinValue;
        var progress = new Progress<string>(line =>
        {
            if (!_cloning)
                return;
            if (DateTime.UtcNow - lastUpdate < TimeSpan.FromMilliseconds(120))
                return;
            lastUpdate = DateTime.UtcNow;
            var cleaned = line.Trim();
            if (cleaned.Length == 0)
                return;
            StatusText.Text = cleaned.Length > 100 ? cleaned[..100] + "…" : cleaned;
        });

        try
        {
            await NetworkService.CloneAsync(url, fullTarget, progress, _cts.Token);
            ClonedPath = fullTarget;
            _cloning = false;
            if (!_closed)
                DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            _cloning = false;
            TryDeletePartialTarget(fullTarget);
            StatusText.Text = "Clone cancelled.";
            if (!_closed)
                DialogResult = false;
        }
        catch (Exception ex)
        {
            _cloning = false;
            TryDeletePartialTarget(fullTarget);
            StatusText.Text = "";
            ShowError(ex.Message);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (!_closed)
                SetBusy(false);
        }
    }

    private void TryDeletePartialTarget(string target)
    {
        if (!string.Equals(target, _activeTarget, StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
        }
        catch
        {
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_cloning)
        {
            StatusText.Text = "Cancelling…";
            _cts?.Cancel();
            return;
        }
        DialogResult = false;
    }

    private void SetBusy(bool busy)
    {
        UrlBox.IsEnabled = !busy;
        DestBox.IsEnabled = !busy;
        CloneButton.IsEnabled = !busy;
        CancelButton.Content = busy ? "Cancel" : "Cancel";
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
