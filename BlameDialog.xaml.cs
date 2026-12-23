using System.Windows;
using BranchFox.Models;

namespace BranchFox;

public partial class BlameDialog : Window
{
    public BlameDialog(string path, List<BlameLine> lines)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        Title = $"Blame — {path}";
        PathText.Text = path;
        BlameList.ItemsSource = lines;
    }
}
