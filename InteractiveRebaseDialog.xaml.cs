using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BranchFox.Models;

namespace BranchFox;

public partial class InteractiveRebaseDialog : Window
{
    private sealed class TodoRow : INotifyPropertyChanged
    {
        private static readonly Brush PickBrush = MakeBrush("#C9D1D9");
        private static readonly Brush RewordBrush = MakeBrush("#BC8CFF");
        private static readonly Brush FoldBrush = MakeBrush("#E3B341");
        private static readonly Brush DropBrush = MakeBrush("#F85149");

        private string _action = "pick";

        public string Sha { get; init; } = "";
        public string ShortSha { get; init; } = "";
        public string Summary { get; init; } = "";
        public string FullMessage { get; init; } = "";
        public string? NewMessage { get; set; }

        public string Action
        {
            get => _action;
            set
            {
                if (_action == value)
                    return;
                _action = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Action)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActionLabel)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActionBrush)));
            }
        }

        public string ActionLabel => _action switch
        {
            "reword" => "Reword",
            "squash" => "Squash",
            "fixup" => "Fixup",
            "drop" => "Drop",
            _ => "Pick",
        };

        public Brush ActionBrush => _action switch
        {
            "reword" => RewordBrush,
            "squash" or "fixup" => FoldBrush,
            "drop" => DropBrush,
            _ => PickBrush,
        };

        public event PropertyChangedEventHandler? PropertyChanged;

        private static Brush MakeBrush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
    }

    private readonly List<TodoRow> _rows;

    public List<RebaseTodoItem>? Plan { get; private set; }

    public InteractiveRebaseDialog(string baseShortSha, List<RebaseCommitInfo> commits)
    {
        InitializeComponent();
        WindowTheme.EnableDarkTitleBar(this);
        BaseText.Text = $"Rebasing {commits.Count} commit{(commits.Count == 1 ? "" : "s")} onto {baseShortSha}";
        _rows = commits.Select(c => new TodoRow
        {
            Sha = c.Sha,
            ShortSha = c.ShortSha,
            Summary = c.Summary,
            FullMessage = c.FullMessage,
        }).ToList();
        TodosList.ItemsSource = _rows;
    }

    private void RefreshList()
    {
        TodosList.ItemsSource = null;
        TodosList.ItemsSource = _rows;
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TodoRow row })
            return;

        var next = row.Action switch
        {
            "pick" => "reword",
            "reword" => "squash",
            "squash" => "fixup",
            "fixup" => "drop",
            _ => "pick",
        };

        if (next == "reword")
        {
            var message = Prompt.ShowMultiline(this, "Reword commit", $"New message for {row.ShortSha}:", row.NewMessage ?? row.FullMessage);
            if (message == null)
                return;
            if (string.IsNullOrWhiteSpace(message))
            {
                ShowError("The commit message cannot be empty.");
                return;
            }
            row.NewMessage = message.TrimEnd();
        }

        row.Action = next;
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(sender, -1);

    private void Down_Click(object sender, RoutedEventArgs e) => Move(sender, 1);

    private void Move(object sender, int delta)
    {
        if (sender is not Button { DataContext: TodoRow row })
            return;

        var index = _rows.IndexOf(row);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _rows.Count)
            return;

        _rows.RemoveAt(index);
        _rows.Insert(target, row);
        RefreshList();
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        var kept = _rows.Where(r => r.Action != "drop").ToList();
        if (kept.Count == 0)
        {
            ShowError("At least one commit must remain.");
            return;
        }
        if (kept[0].Action is "squash" or "fixup")
        {
            ShowError("The first remaining commit must be Pick.");
            return;
        }

        Plan = _rows.Select(r => new RebaseTodoItem { Action = r.Action, Sha = r.Sha, Summary = r.Summary, NewMessage = r.Action == "reword" ? r.NewMessage : null }).ToList();
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
