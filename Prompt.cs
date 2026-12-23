using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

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
            Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x11, 0x17)),
        };
        WindowTheme.EnableDarkTitleBar(win);

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xD1, 0xD9)),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6),
        });

        var box = new TextBox { Padding = new Thickness(8, 6, 8, 6), FontSize = 12 };
        if (Application.Current?.TryFindResource("InputBox") is Style boxStyle)
            box.Style = boxStyle;
        root.Children.Add(box);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };

        var ok = new Button { Content = "OK", MinWidth = 80, Padding = new Thickness(14, 6, 14, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, Padding = new Thickness(14, 6, 14, 6), IsCancel = true };
        if (Application.Current?.TryFindResource("PrimaryButton") is Style primaryStyle)
            ok.Style = primaryStyle;
        if (Application.Current?.TryFindResource("GhostButton") is Style ghostStyle)
            cancel.Style = ghostStyle;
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
        win.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };

        win.ShowDialog();
        return result;
    }

    public static string? ShowMultiline(Window owner, string title, string label, string initial)
    {
        var win = new Window
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.ToolWindow,
            Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x11, 0x17)),
        };
        WindowTheme.EnableDarkTitleBar(win);

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xD1, 0xD9)),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6),
        });

        var box = new TextBox
        {
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 12,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 150,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = initial,
        };
        if (Application.Current?.TryFindResource("InputBox") is Style boxStyle)
            box.Style = boxStyle;
        root.Children.Add(box);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };

        var ok = new Button { Content = "OK", MinWidth = 80, Padding = new Thickness(14, 6, 14, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, Padding = new Thickness(14, 6, 14, 6), IsCancel = true };
        if (Application.Current?.TryFindResource("PrimaryButton") is Style primaryStyle)
            ok.Style = primaryStyle;
        if (Application.Current?.TryFindResource("GhostButton") is Style ghostStyle)
            cancel.Style = ghostStyle;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        win.Content = root;

        string? result = null;
        ok.Click += (_, _) =>
        {
            result = box.Text;
            win.DialogResult = true;
        };
        win.Loaded += (_, _) =>
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
        };

        win.ShowDialog();
        return result;
    }
}
