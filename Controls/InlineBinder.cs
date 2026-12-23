using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BranchFox.Models;

namespace BranchFox.Controls;

public static class InlineBinder
{
    private static readonly Brush EmphasisBackground = CreateEmphasisBrush();

    private static Brush CreateEmphasisBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        brush.Freeze();
        return brush;
    }

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.RegisterAttached(
        "Segments",
        typeof(IEnumerable<DiffSegment>),
        typeof(InlineBinder),
        new PropertyMetadata(null, OnSegmentsChanged));

    public static void SetSegments(DependencyObject element, IEnumerable<DiffSegment>? value) =>
        element.SetValue(SegmentsProperty, value);

    public static IEnumerable<DiffSegment>? GetSegments(DependencyObject element) =>
        (IEnumerable<DiffSegment>?)element.GetValue(SegmentsProperty);

    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock textBlock)
            return;

        textBlock.Inlines.Clear();
        if (e.NewValue is not IEnumerable<DiffSegment> segments)
            return;

        foreach (var segment in segments)
        {
            if (string.IsNullOrEmpty(segment.Text))
                continue;
            var run = new Run(segment.Text);
            if (segment.Emphasis)
            {
                run.FontWeight = FontWeights.SemiBold;
                run.Background = EmphasisBackground;
            }
            textBlock.Inlines.Add(run);
        }
    }
}
