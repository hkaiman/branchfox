using System.Windows;
using System.Windows.Controls;
using BranchFox.Models;

namespace BranchFox;

public partial class ConflictResolverDialog : Window
{
    private readonly ConflictVersions _versions;

    public string Result { get; private set; } = "";

    public ConflictResolverDialog(ConflictVersions versions)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        _versions = versions;

        Title = $"Resolve Conflict — {versions.Path}";
        PathText.Text = versions.Path;
        OursBox.Text = versions.Ours ?? "(file not present on our side)";
        TheirsBox.Text = versions.Theirs ?? "(file not present on their side)";
        OutputBox.Text = versions.Ours ?? versions.Theirs ?? "";
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var lines = string.IsNullOrEmpty(OutputBox.Text) ? 0 : OutputBox.Text.Split('\n').Length;
        StatusText.Text = $"{lines} line{(lines == 1 ? "" : "s")}";
    }

    private void OutputBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateStatus();

    private void TakeOurs_Click(object sender, RoutedEventArgs e) => OutputBox.Text = _versions.Ours ?? "";

    private void TakeTheirs_Click(object sender, RoutedEventArgs e) => OutputBox.Text = _versions.Theirs ?? "";

    private void TakeBoth_Click(object sender, RoutedEventArgs e) => OutputBox.Text = Join(_versions.Ours, _versions.Theirs);

    private void TakeBothReversed_Click(object sender, RoutedEventArgs e) => OutputBox.Text = Join(_versions.Theirs, _versions.Ours);

    private static string Join(string? first, string? second)
    {
        first ??= "";
        second ??= "";
        if (first.Length == 0)
            return second;
        if (second.Length == 0)
            return first;
        var separator = first.EndsWith("\n", StringComparison.Ordinal) ? "" : "\n";
        return first + separator + second;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Result = OutputBox.Text;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
