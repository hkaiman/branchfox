using System.Windows;
using System.Windows.Media;
using BranchFox.Models;

namespace BranchFox.Controls;

public sealed class GraphCell : FrameworkElement
{
    private const double LaneWidth = 14;
    private const double X0 = 12;

    private static readonly SolidColorBrush[] LaneBrushes = BuildBrushes();

    public GraphCell()
    {
        DataContextChanged += (_, _) => InvalidateVisual();
        Width = 120;
        Height = 30;
        SnapsToDevicePixels = true;
    }

    private static SolidColorBrush[] BuildBrushes()
    {
        var colors = new[]
        {
            Color.FromRgb(0x4C, 0x9A, 0xFF),
            Color.FromRgb(0xF2, 0x99, 0x4A),
            Color.FromRgb(0x27, 0xAE, 0x60),
            Color.FromRgb(0xBB, 0x6B, 0xD9),
            Color.FromRgb(0xEB, 0x57, 0x57),
            Color.FromRgb(0x56, 0xCC, 0xF2),
            Color.FromRgb(0xF2, 0xC9, 0x4C),
            Color.FromRgb(0x6F, 0xCF, 0x97),
            Color.FromRgb(0x9B, 0x51, 0xE0),
        };

        var brushes = new SolidColorBrush[colors.Length];
        for (var i = 0; i < colors.Length; i++)
        {
            var b = new SolidColorBrush(colors[i]);
            b.Freeze();
            brushes[i] = b;
        }
        return brushes;
    }

    private static SolidColorBrush LaneBrush(int lane) =>
        LaneBrushes[Math.Abs(lane) % LaneBrushes.Length];

    private static Pen MakePen(Brush brush) =>
        new(brush, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

    protected override void OnRender(DrawingContext dc)
    {
        if (DataContext is not CommitNode node)
            return;

        var h = ActualHeight > 0 ? ActualHeight : 30;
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

            if (!node.LanesBefore.Contains(pLane))
            {
                dc.DrawLine(MakePen(LaneBrush(parentLane)), new Point(px, h - 0.5), new Point(px, h));
            }
        }

        dc.DrawEllipse(LaneBrush(node.Lane), new Pen(Brushes.White, 1.5), new Point(commitX, cy), 4.5, 4.5);
    }
}
