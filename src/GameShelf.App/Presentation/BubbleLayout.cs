using System.Windows;
using System.Windows.Media;
using GameShelf.Core.Settings;
namespace GameShelf.App.Presentation;

public static class BubbleLayout
{
    // Reserve the origin for the launcher. Shell positions never depend on the total library count.
    public static IReadOnlyList<Point> IconCenters(int count, BubbleAppearance appearance)
    {
        var points = new List<Point>();
        for (var shell = 1; points.Count < count; shell++)
        {
            if (appearance == BubbleAppearance.Hexagon)
            {
                var q = 0; var r = -shell;
                var directions = new (int Q, int R)[] { (1,0), (0,1), (-1,1), (-1,0), (0,-1), (1,-1) };
                foreach (var direction in directions)
                    for (var step = 0; step < shell; step++)
                    {
                        if (points.Count == count) return points;
                        var pitch = BubbleMetrics.IconDiameter / 2 + BubbleMetrics.Gutter / Math.Sqrt(3);
                        points.Add(new Point(1.5 * pitch * q, Math.Sqrt(3) * pitch * (r + q / 2.0)));
                        q += direction.Q; r += direction.R;
                    }
            }
            else
            {
                var radius = shell * (BubbleMetrics.IconDiameter + BubbleMetrics.Gutter);
                var capacity = (int)Math.Floor(Math.PI / Math.Asin((BubbleMetrics.IconDiameter + BubbleMetrics.Gutter) / (2 * radius)));
                for (var i = 0; i < capacity && points.Count < count; i++)
                {
                    var angle = -Math.PI / 2 + 2 * Math.PI * i / capacity;
                    points.Add(new Point(radius * Math.Cos(angle), radius * Math.Sin(angle)));
                }
            }
        }
        return points;
    }

    public static Size ContentSize(int count, BubbleAppearance appearance)
    {
        var points = IconCenters(count, appearance);
        var x = points.Select(p => Math.Abs(p.X)).DefaultIfEmpty(0).Max();
        var y = points.Select(p => Math.Abs(p.Y)).DefaultIfEmpty(0).Max();
        return new Size(2 * (x + BubbleMetrics.IconDiameter / 2 + BubbleMetrics.Inset),
            2 * (y + BubbleMetrics.IconDiameter / 2 + BubbleMetrics.Inset) + BubbleMetrics.LabelHeight);
    }

    public static Geometry CellGeometry(double diameter, BubbleAppearance appearance)
    {
        var radius = diameter / 2;
        if (appearance == BubbleAppearance.Circle) return new EllipseGeometry(new Point(radius, radius), radius, radius);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            var vertices = Enumerable.Range(0, 6).Select(i => new Point(radius + radius * Math.Cos(i * Math.PI / 3), radius + radius * Math.Sin(i * Math.PI / 3))).ToArray();
            context.BeginFigure(vertices[0], true, true);
            context.PolyLineTo(vertices.Skip(1).ToArray(), true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
