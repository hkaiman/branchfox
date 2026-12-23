using System.Windows;
using System.Windows.Controls;
using BranchFox.Models;
using BranchFox.Services;

namespace BranchFox;

public partial class FileHistoryDialog : Window
{
    private readonly Func<string, string> _diffLoader;

    public FileHistoryDialog(string path, List<FileHistoryEntry> entries, Func<string, string> diffLoader)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        _diffLoader = diffLoader;
        Title = $"File History — {path}";
        PathText.Text = path;
        HistoryList.ItemsSource = entries;
        if (entries.Count > 0)
            HistoryList.SelectedIndex = 0;
    }

    private void HistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryList.SelectedItem is not FileHistoryEntry entry)
            return;

        try
        {
            var patch = _diffLoader(entry.Sha);
            var lines = DiffParser.Parse(patch);
            DiffList.ItemsSource = lines;
            EmptyText.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = "No textual diff available.";
            DiffScroll.ScrollToVerticalOffset(0);
            DiffScroll.ScrollToHorizontalOffset(0);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "BranchFox", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
