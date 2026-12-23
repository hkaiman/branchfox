using System.Reflection;
using System.Windows;
using BranchFox.Services;
using Microsoft.Win32;

namespace BranchFox;

public partial class SettingsDialog : Window
{
    public SettingsDialog()
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);

        var settings = SettingsStore.Current;
        ConfirmDestructiveCheck.IsChecked = settings.ConfirmDestructiveActions;
        RefreshOnFocusCheck.IsChecked = settings.RefreshOnFocus;
        AutoRefreshCheck.IsChecked = settings.AutoRefreshOnFileChanges;
        SignCommitsCheck.IsChecked = settings.SignCommits;
        CloneParentBox.Text = AppPaths.GetCloneParent();
        UpdateRecentState();

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"BranchFox {version?.ToString(3) ?? "1.1.0"}";
    }

    private void UpdateRecentState()
    {
        var count = SettingsStore.Current.RecentCommitMessages.Count;
        RecentCountText.Text = count == 0 ? "No recent messages" : $"{count} saved";
        ClearRecentButton.IsEnabled = count > 0;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Default clone destination" };
        var current = CloneParentBox.Text.Trim();
        if (current.Length > 0 && System.IO.Directory.Exists(current))
            dialog.InitialDirectory = current;
        if (dialog.ShowDialog(this) == true)
            CloneParentBox.Text = dialog.FolderName;
    }

    private void ClearRecent_Click(object sender, RoutedEventArgs e)
    {
        SettingsStore.Current.RecentCommitMessages.Clear();
        SettingsStore.Save();
        UpdateRecentState();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var settings = SettingsStore.Current;
        settings.ConfirmDestructiveActions = ConfirmDestructiveCheck.IsChecked == true;
        settings.RefreshOnFocus = RefreshOnFocusCheck.IsChecked == true;
        settings.AutoRefreshOnFileChanges = AutoRefreshCheck.IsChecked == true;
        settings.SignCommits = SignCommitsCheck.IsChecked == true;

        var cloneParent = CloneParentBox.Text.Trim();
        settings.CloneParent = cloneParent.Length > 0 ? cloneParent : null;

        SettingsStore.Save();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
