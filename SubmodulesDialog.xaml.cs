using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BranchFox.Models;
using BranchFox.Services;

namespace BranchFox;

public partial class SubmodulesDialog : Window
{
    private readonly GitService _git;

    public bool Changed { get; private set; }

    public SubmodulesDialog(string repoPath, GitService git)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        _git = git;
        RepoPathText.Text = repoPath;
        LoadSubmodules();
    }

    private void LoadSubmodules()
    {
        try
        {
            var modules = _git.GetSubmodules();
            SubmodulesList.ItemsSource = modules;
            EmptyText.Visibility = modules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateButtons();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void UpdateButtons()
    {
        UpdateSelectedButton.IsEnabled = SubmodulesList.SelectedItem is SubmoduleInfo;
    }

    private void SubmodulesList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void SubmodulesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (UpdateSelectedButton.IsEnabled)
            UpdateSelected_Click(sender, e);
    }

    private void UpdateSelected_Click(object sender, RoutedEventArgs e)
    {
        if (SubmodulesList.SelectedItem is not SubmoduleInfo info)
            return;

        UpdateSubmodule(info.Path);
    }

    private void UpdateAll_Click(object sender, RoutedEventArgs e) => UpdateSubmodule(null);

    private void UpdateSubmodule(string? path)
    {
        if (SettingsStore.Current.ConfirmDestructiveActions)
        {
            var message = path == null
                ? "Update all submodules (git submodule update --init --recursive)?"
                : $"Init / update submodule '{path}'?";
            if (MessageBox.Show(this, message, "Submodules", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;
        }

        ErrorText.Visibility = Visibility.Collapsed;
        UpdateSelectedButton.IsEnabled = false;
        UpdateAllButton.IsEnabled = false;
        try
        {
            _git.UpdateSubmodule(path);
            Changed = true;
            LoadSubmodules();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            UpdateAllButton.IsEnabled = true;
            UpdateButtons();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
