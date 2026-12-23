using System.Windows;

namespace BranchFox;

public sealed class RemoteInput
{
    public string Name { get; init; } = "";
    public string Url { get; init; } = "";
}

public partial class RemoteDialog : Window
{
    public RemoteInput? Result { get; private set; }

    private RemoteDialog(string title, string heading, string name, string url, bool lockName)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        Title = title;
        HeadingText.Text = heading;
        NameBox.Text = name;
        UrlBox.Text = url;
        UrlBox.SelectAll();
        if (lockName)
            NameBox.IsReadOnly = true;
        Loaded += (_, _) => UrlBox.Focus();
    }

    public static RemoteInput? Show(Window owner, string title, string heading, string name, string url, bool lockName)
    {
        var dialog = new RemoteDialog(title, heading, name, url, lockName) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    private void BrowseBitbucket_Click(object sender, RoutedEventArgs e)
    {
        var repo = BitbucketDialog.ShowPicker(this);
        if (repo == null)
            return;

        UrlBox.Text = repo.CloneUrl;
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var url = UrlBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError("Remote name is required.");
            NameBox.Focus();
            return;
        }
        if (url.Length == 0)
        {
            ShowError("Remote URL is required.");
            UrlBox.Focus();
            return;
        }

        Result = new RemoteInput { Name = name, Url = url };
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
