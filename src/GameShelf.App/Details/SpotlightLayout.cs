using System.Windows;
using System.Windows.Media;

namespace GameShelf.App.Details;

/// <summary>
/// Where the light and the details go for one lit game. Window and panel are physical pixels; the rest is in DIPs
/// from the window's top-left corner.
/// </summary>
internal sealed record SpotlightLayout(Rect Window, Rect Panel, Size Size, Rect Cover, double BeamTop, double BeamHalfWidth)
{
    /// <summary>
    /// Distance from the top of <see cref="Cover"/> down to the game's real upper edge, at even steps across it.
    /// Empty for a straight edge; Dock covers follow the wave of the Dock.
    /// </summary>
    internal IReadOnlyList<double> Edge { get; init; } = [];

    /// <summary>The details in the same DIPs as <see cref="Cover"/>.</summary>
    internal Rect Details { get; } = new((Panel.Left - Window.Left) * Size.Width / Window.Width, (Panel.Top - Window.Top) * Size.Height / Window.Height,
        Panel.Width * Size.Width / Window.Width, Panel.Height * Size.Height / Window.Height);

    /// <summary>The y position of the game's upper edge at <paramref name="x"/>.</summary>
    internal double TopAt(double x)
    {
        if (Edge.Count < 2) return Cover.Top;
        var position = Math.Clamp((x - Cover.Left) / Cover.Width, 0, 1) * (Edge.Count - 1);
        var index = Math.Min((int)position, Edge.Count - 2);
        return Cover.Top + Edge[index] + (Edge[index + 1] - Edge[index]) * (position - index);
    }

    /// <summary>True when the light would be drawn exactly the same, in the same place.</summary>
    internal bool HasSameLight(SpotlightLayout other) => this with { Edge = other.Edge } == other && Edge.SequenceEqual(other.Edge);

    /// <summary>The same window and light, with the game where it is now.</summary>
    /// <param name="bounds">Physical screen pixels.</param>
    internal SpotlightLayout At(Rect bounds, Geometry? outline)
    {
        var (x, y) = (Size.Width / Window.Width, Size.Height / Window.Height);
        return (this with
        {
            Cover = new Rect((bounds.Left - Window.Left) * x, (bounds.Top - Window.Top) * y, bounds.Width * x, bounds.Height * y), Edge = []
        }).Along(outline);
    }

    /// <summary>The largest distance in DIPs between the two games' sides and upper edges, within the same window.</summary>
    internal double Drift(SpotlightLayout other)
    {
        if (Edge.Count != other.Edge.Count) return double.PositiveInfinity;
        var (a, b) = (Cover, other.Cover);
        var sides = Math.Max(Math.Max(Math.Abs(a.Left - b.Left), Math.Abs(a.Right - b.Right)), Math.Max(Math.Abs(a.Top - b.Top), Math.Abs(a.Bottom - b.Bottom)));
        return Edge.Zip(other.Edge, (mine, its) => Math.Abs(a.Top + mine - b.Top - its)).Append(sides).Max();
    }

    /// <summary>Takes the upper edge from a silhouette whose origin is the cover's top-left corner.</summary>
    internal SpotlightLayout Along(Geometry? outline)
    {
        if (outline is null) return this;
        const int steps = 48;
        var edge = Enumerable.Repeat(double.PositiveInfinity, steps + 1).ToArray();
        foreach (var figure in outline.GetFlattenedPathGeometry(0.5, ToleranceType.Absolute).Figures)
        {
            var from = figure.StartPoint;
            foreach (var to in figure.Segments.SelectMany(Points).Append(figure.StartPoint))
            {
                var (left, right) = from.X <= to.X ? (from, to) : (to, from);
                for (var i = 0; i <= steps; i++)
                {
                    var x = Cover.Width * i / steps;
                    if (x < left.X - 0.5 || x > right.X + 0.5) continue;
                    var share = right.X - left.X < 0.01 ? 0 : Math.Clamp((x - left.X) / (right.X - left.X), 0, 1);
                    // A vertical side touches the end columns along its whole length; its upper end counts.
                    var y = right.X - left.X < 0.01 ? Math.Min(left.Y, right.Y) : left.Y + (right.Y - left.Y) * share;
                    edge[i] = Math.Min(edge[i], y);
                }
                from = to;
            }
        }
        return edge.All(double.IsFinite) ? this with { Edge = [.. edge.Select(y => Math.Clamp(y, 0, Cover.Height))] } : this;

        static IEnumerable<Point> Points(PathSegment segment) => segment switch
        {
            LineSegment line => [line.Point], PolyLineSegment lines => lines.Points, _ => []
        };
    }

    /// <summary>How far the darkening reaches past the beam and the game.</summary>
    internal const double ShadeReach = 150;
    private const double Gap = 52, Margin = 8;

    /// <param name="panel">Wanted panel size in DIPs.</param>
    internal static SpotlightLayout Calculate(Rect cover, Rect monitor, Rect work, double scale, Size panel)
    {
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        var margin = Margin * scale;
        var width = Math.Min(panel.Width * scale, Math.Max(1, work.Width - 2 * margin));
        var height = Math.Min(panel.Height * scale, Math.Max(1, work.Height - 2 * margin));
        var center = cover.Left + cover.Width / 2;
        var left = Math.Clamp(center - width / 2, work.Left + margin, work.Right - margin - width);
        // Too little room above a tall cover: stay on screen and overlap it instead.
        var top = Math.Clamp(cover.Top - Gap * scale - height, work.Top + margin, work.Bottom - margin - height);

        var beamTop = Math.Max(monitor.Top, Math.Min(top - 90 * scale, cover.Top - 200 * scale));
        var half = Math.Max(cover.Width / 2 + 90 * scale, width / 2 + 200 * scale);
        var window = Rect.Union(new Rect(center - half, beamTop, 2 * half, Math.Max(1, cover.Bottom - beamTop)), cover);
        window.Inflate((ShadeReach + 4) * scale, (ShadeReach + 4) * scale);
        window.Intersect(monitor); // Never light a neighboring monitor.
        if (window.IsEmpty) window = cover;
        window = new Rect(new Point(Math.Floor(window.Left), Math.Floor(window.Top)),
            new Point(Math.Ceiling(window.Right), Math.Ceiling(window.Bottom)));
        return new(window, new Rect(Math.Round(left), Math.Round(top), Math.Ceiling(width), Math.Ceiling(height)),
            new Size(window.Width / scale, window.Height / scale),
            new Rect((cover.Left - window.Left) / scale, (cover.Top - window.Top) / scale, cover.Width / scale, cover.Height / scale),
            (beamTop - window.Top) / scale, half / scale);
    }
}
