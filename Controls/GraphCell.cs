using System.Windows;
using System.Windows.Media;
using BranchFox.Models;

namespace BranchFox.Controls;

public sealed class GraphCell : FrameworkElement
{
    private const double LaneWidth = 12;
    private const double X0 = 10;
    private const double RowHeight = 28;

    private static readonly SolidColorBrush[] LaneBrushes = BuildBrushes();
    private static readonly SolidColorBrush DotRingBrush = Frozen(Color.FromRgb(0x12, 0x17, 0x1F));

    public GraphCell()
    {
        DataContextChanged += (_, _) => InvalidateVisual();
        Width = 100;
        Height = RowHeight;
        SnapsToDevicePixels = true;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private static SolidColorBrush[] BuildBrushes()
    {
        var colors = new[]
        {
            Color.FromRgb(0x58, 0xA6, 0xFF),
            Color.FromRgb(0xF0, 0x88, 0x3E),
            Color.FromRgb(0x3F, 0xB9, 0x50),
            Color.FromRgb(0xBC, 0x8C, 0xFF),
            Color.FromRgb(0xFF, 0x7B, 0x72),
            Color.FromRgb(0x39, 0xC5, 0xCF),
            Color.FromRgb(0xE3, 0xB3, 0x41),
            Color.FromRgb(0x56, 0xD3, 0x64),
        };

        var brushes = new SolidColorBrush[colors.Length];
        for (var i = 0; i < colors.Length; i++)
            brushes[i] = Frozen(colors[i]);
        return brushes;
    }

    private static SolidColorBrush LaneBrush(int lane) =>
        LaneBrushes[Math.Abs(lane) % LaneBrushes.Length];

    private static Pen MakePen(Brush brush) =>
        new(brush, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

    protected override void OnRender(DrawingContext dc)
    {
        if (DataContext is not CommitNode node)
            return;

        var h = ActualHeight > 0 ? ActualHeight : RowHeight;
        var cy = h / 2;
        var maxLane = Math.Max(1, (int)((ActualWidth - X0 - 4) / LaneWidth));

        foreach (var lane in node.LanesBefore)
        {
            if (lane >= maxLane)
                continue;
            var x = X0 + lane * LaneWidth;
            var pen = MakePen(LaneBrush(lane));
            if (lane == node.Lane)
                dc.DrawLine(pen, new Point(x, 0), new Point(x, cy));
            else
                dc.DrawLine(pen, new Point(x, 0), new Point(x, h));
        }

        var commitLane = Math.Min(node.Lane, maxLane - 1);
        var commitX = X0 + commitLane * LaneWidth;

        foreach (var parentLane in node.ParentLanes)
        {
            if (parentLane == node.Lane)
            {
                dc.DrawLine(MakePen(LaneBrush(node.Lane)), new Point(commitX, cy), new Point(commitX, h));
                continue;
            }

            var pLane = Math.Min(parentLane, maxLane - 1);
            var px = X0 + pLane * LaneWidth;
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(commitX, cy), false, false);
                var midY = cy + (h - cy) * 0.55;
                g.BezierTo(new Point(commitX, midY), new Point(px, midY), new Point(px, h), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, MakePen(LaneBrush(node.Lane)), geo);
        }

        dc.DrawEllipse(LaneBrush(node.Lane), new Pen(DotRingBrush, 2), new Point(commitX, cy), 4.2, 4.2);
    }
}
