using System.Windows;
using System.Windows.Controls;

namespace BranchFox;

public static class Prompt
{
    public static string? Show(Window owner, string title, string label)
    {
        var win = new Window
        {
            Title = title,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.ToolWindow,
        };

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) });

        var box = new TextBox { Padding = new Thickness(6, 5, 6, 5), FontSize = 13 };
        root.Children.Add(box);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };

        var ok = new Button { Content = "OK", Width = 80, Padding = new Thickness(0, 5, 0, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Width = 80, Padding = new Thickness(0, 5, 0, 5), IsCancel = true };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        win.Content = root;

        string? result = null;
        ok.Click += (_, _) =>
        {
            result = box.Text.Trim();
            win.DialogResult = true;
        };
        win.Loaded += (_, _) => box.Focus();

        win.ShowDialog();
        return result;
    }
}
