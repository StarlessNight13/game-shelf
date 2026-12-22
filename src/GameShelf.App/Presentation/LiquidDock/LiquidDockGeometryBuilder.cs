using System.Windows;
using System.Windows.Media;

namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Pure analytical <see cref="StreamGeometry"/> and rectangle helpers for Liquid Dock
/// silhouette clipping, outer flank cover extension, and aspect-preserving center-crop image
/// placement (equivalent to SVG <c>xMidYMid slice</c>).
/// </summary>
public static class LiquidDockGeometryBuilder
{
    private const double CoincidentPointEpsilonSquared = 1e-6; // 0.001 DIP
    /// <summary>
    /// Builds a frozen closed <see cref="StreamGeometry"/> for filling and clipping the full
    /// dock silhouette. Uses <see cref="LiquidDockContourSnapshot.FullContour"/> when provided
    /// with at least 3 finite points; otherwise stitches <c>TopContour</c> and
    /// <c>BottomContour</c>, automatically orienting the bottom contour to avoid self-crossing.
    /// </summary>
    public static StreamGeometry? BuildClosedSilhouetteGeometry(LiquidDockContourSnapshot? contour)
    {
        if (contour is null)
            return null;

        if (contour.FullContour is { Count: >= 3 } full)
            return BuildSinglePathGeometry(full, isClosed: true, isFilled: true, contour.UseSmoothMidpointCurves);

        var top = contour.TopContour;
        var bottom = contour.BottomContour;
        if (top is null || top.Count < 2 || bottom is null || bottom.Count < 2)
            return null;

        if (!AreAllFinite(top) || !AreAllFinite(bottom))
            return null;

        var reverseBottom = ShouldReverseBottom(top, bottom);
        var bottomStart = reverseBottom ? bottom[bottom.Count - 1] : bottom[0];
        var includeBottomFirst = DistanceSquared(top[top.Count - 1], bottomStart) > CoincidentPointEpsilonSquared;
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var context = geometry.Open())
        {
            context.BeginFigure(top[0], isFilled: true, isClosed: true);
            AppendContourPoints(context, top, reverse: false, startIndex: 0, includeFirstPoint: false, contour.UseSmoothMidpointCurves);
            AppendContourPoints(context, bottom, reverse: reverseBottom, startIndex: 0, includeFirstPoint: includeBottomFirst, contour.UseSmoothMidpointCurves);
        }

        geometry.Freeze();
        return geometry;
    }

    /// <summary>
    /// Computes the finite bounding box covering all sampled points of the silhouette.
    /// Returns <see cref="Rect.Empty"/> when fewer than 2 valid points exist.
    /// </summary>
    public static Rect ComputeContourBounds(LiquidDockContourSnapshot? contour)
    {
        if (contour is null)
            return Rect.Empty;

        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        var count = 0;

        if (contour.FullContour is { Count: > 0 } full)
        {
            AccumulateBounds(full, ref minX, ref minY, ref maxX, ref maxY, ref count);
        }
        else
        {
            if (contour.TopContour is { Count: > 0 } top)
                AccumulateBounds(top, ref minX, ref minY, ref maxX, ref maxY, ref count);
            if (contour.BottomContour is { Count: > 0 } bottom)
                AccumulateBounds(bottom, ref minX, ref minY, ref maxX, ref maxY, ref count);
        }

        return count >= 2
            ? new Rect(minX, minY, Math.Max(0.0, maxX - minX), Math.Max(0.0, maxY - minY))
            : Rect.Empty;
    }

    /// <summary>
    /// Computes the minimum top Y and maximum bottom Y of the dock contour within
    /// [<paramref name="sliceLeft"/>, <paramref name="sliceRight"/>] in stage coordinates.
    /// </summary>
    public static (double TopY, double BottomY) ComputeSliceVerticalBounds(
        LiquidDockContourSnapshot? contour,
        double sliceLeft,
        double sliceRight)
    {
        if (contour is null || !double.IsFinite(sliceLeft) || !double.IsFinite(sliceRight) || sliceRight <= sliceLeft)
            return (0, 0);

        var topSlice = SliceContourHorizontal(contour.TopContour, reverse: false, sliceLeft, sliceRight);
        var bottomSlice = SliceContourHorizontal(contour.BottomContour,
            reverse: contour.TopContour.Count >= 2 && ShouldReverseBottom(contour.TopContour, contour.BottomContour),
            sliceLeft, sliceRight);

        var minTop = double.PositiveInfinity;
        var maxBottom = double.NegativeInfinity;
        foreach (var p in topSlice)
            if (double.IsFinite(p.Y) && p.Y < minTop) minTop = p.Y;
        foreach (var p in bottomSlice)
            if (double.IsFinite(p.Y) && p.Y > maxBottom) maxBottom = p.Y;

        if (!double.IsFinite(minTop) || !double.IsFinite(maxBottom) || maxBottom <= minTop)
        {
            var bounds = ComputeContourBounds(contour);
            return bounds.IsEmpty ? (0, contour.StageHeight) : (bounds.Top, bounds.Bottom);
        }
        return (minTop, maxBottom);
    }

    /// <summary>
    /// Analytically slices the closed dock silhouette between <paramref name="sliceLeft"/>
    /// and <paramref name="sliceRight"/> (linearly interpolating exact entry/exit points on
    /// both contours), translated by (<paramref name="offsetX"/>, <paramref name="offsetY"/>)
    /// into caller-local coordinates.
    /// </summary>
    public static StreamGeometry? BuildSliceSilhouetteGeometry(
        LiquidDockContourSnapshot? contour,
        double sliceLeft,
        double sliceRight,
        double offsetX = 0,
        double offsetY = 0)
    {
        if (contour is null || contour.TopContour.Count < 2 || contour.BottomContour.Count < 2)
            return null;
        if (!double.IsFinite(sliceLeft) || !double.IsFinite(sliceRight) || sliceRight - sliceLeft <= 0.1)
            return null;
        if (!double.IsFinite(offsetX)) offsetX = 0;
        if (!double.IsFinite(offsetY)) offsetY = 0;
        if (!AreAllFinite(contour.TopContour) || !AreAllFinite(contour.BottomContour))
            return null;

        var topSlice = SliceContourHorizontal(contour.TopContour, reverse: false, sliceLeft, sliceRight);
        var reverseBottom = ShouldReverseBottom(contour.TopContour, contour.BottomContour);
        var bottomSlice = SliceContourHorizontal(contour.BottomContour, reverseBottom, sliceLeft, sliceRight);
        if (topSlice.Count < 2 || bottomSlice.Count < 2)
            return null;

        var topPoints = new Point[topSlice.Count];
        for (var i = 0; i < topSlice.Count; i++)
            topPoints[i] = new Point(topSlice[i].X + offsetX, topSlice[i].Y + offsetY);

        var bottomPoints = new Point[bottomSlice.Count];
        for (var i = 0; i < bottomSlice.Count; i++)
            bottomPoints[i] = new Point(bottomSlice[i].X + offsetX, bottomSlice[i].Y + offsetY);

        var includeBottomFirst = DistanceSquared(topPoints[^1], bottomPoints[0]) > CoincidentPointEpsilonSquared;
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var context = geometry.Open())
        {
            context.BeginFigure(topPoints[0], isFilled: true, isClosed: true);
            AppendContourPoints(context, topPoints, reverse: false, startIndex: 0, includeFirstPoint: false,
                contour.UseSmoothMidpointCurves);
            AppendContourPoints(context, bottomPoints, reverse: false, startIndex: 0, includeFirstPoint: includeBottomFirst,
                contour.UseSmoothMidpointCurves);
        }

        geometry.Freeze();
        return geometry;
    }

    private static List<Point> SliceContourHorizontal(
        IReadOnlyList<Point> points,
        bool reverse,
        double sliceLeft,
        double sliceRight)
    {
        var count = points.Count;
        var result = new List<Point>(count + 2);
        if (count < 2) return result;

        Point Get(int idx) => reverse ? points[count - 1 - idx] : points[idx];
        var leftToRight = Get(count - 1).X >= Get(0).X;
        var minX = Math.Min(sliceLeft, sliceRight);
        var maxX = Math.Max(sliceLeft, sliceRight);

        // Build monotone sequence in original traversal order.
        var totalMin = double.PositiveInfinity;
        var totalMax = double.NegativeInfinity;
        for (var i = 0; i < count; i++)
        {
            var x = Get(i).X;
            if (x < totalMin) totalMin = x;
            if (x > totalMax) totalMax = x;
        }
        var clampedMin = Math.Clamp(minX, totalMin, totalMax);
        var clampedMax = Math.Clamp(maxX, totalMin, totalMax);
        if (clampedMax <= clampedMin + 1e-6) return result;

        var startX = leftToRight ? clampedMin : clampedMax;
        var endX = leftToRight ? clampedMax : clampedMin;

        static Point Interp(Point a, Point b, double targetX)
        {
            var dx = b.X - a.X;
            if (Math.Abs(dx) < 1e-9) return new Point(targetX, (a.Y + b.Y) * 0.5);
            var t = Math.Clamp((targetX - a.X) / dx, 0, 1);
            return new Point(targetX, a.Y + (b.Y - a.Y) * t);
        }

        var started = false;
        for (var i = 0; i < count - 1; i++)
        {
            var a = Get(i);
            var b = Get(i + 1);
            var segMin = Math.Min(a.X, b.X);
            var segMax = Math.Max(a.X, b.X);
            if (segMax < clampedMin - 1e-6 || segMin > clampedMax + 1e-6)
                continue;

            var aInside = a.X >= clampedMin - 1e-6 && a.X <= clampedMax + 1e-6;
            var bInside = b.X >= clampedMin - 1e-6 && b.X <= clampedMax + 1e-6;

            if (!started)
            {
                result.Add(aInside ? a : Interp(a, b, startX));
                started = true;
            }
            else if (!aInside && bInside)
            {
                result.Add(Interp(a, b, startX));
            }

            if (bInside)
            {
                var prev = result[^1];
                if (DistanceSquared(prev, b) > 1e-6) result.Add(b);
            }
            else if (aInside)
            {
                var exit = Interp(a, b, endX);
                if (DistanceSquared(result[^1], exit) > 1e-6) result.Add(exit);
            }
            else if ((a.X < clampedMin && b.X > clampedMax) || (a.X > clampedMax && b.X < clampedMin))
            {
                var exit = Interp(a, b, endX);
                if (DistanceSquared(result[^1], exit) > 1e-6) result.Add(exit);
            }
        }

        return result;
    }

    /// <summary>
    /// Computes horizontal clip bounds for one Liquid Bleed slot. First and last covers
    /// extend outward through the flanks and rounded endcaps so no blank seam appears inside
    /// the outer <see cref="StreamGeometry"/> clip.
    /// </summary>
    public static (double Left, double Right) ComputeExtendedSlotBounds(
        int index,
        int itemCount,
        double slotLeft,
        double slotRight,
        double stageWidth,
        Rect contourBounds,
        bool extendToStageEdges)
    {
        var left = slotLeft;
        var right = slotRight;

        if (index == 0)
        {
            var outerLeft = extendToStageEdges
                ? 0.0
                : (contourBounds.IsEmpty ? slotLeft : Math.Min(slotLeft, contourBounds.Left));
            left = Math.Min(left, outerLeft);
        }

        if (index == itemCount - 1)
        {
            var outerRight = extendToStageEdges
                ? stageWidth
                : (contourBounds.IsEmpty ? slotRight : Math.Max(slotRight, contourBounds.Right));
            right = Math.Max(right, outerRight);
        }

        return right > left ? (left, right) : (left, left);
    }

    /// <summary>
    /// Computes an aspect-preserving center-crop destination rectangle matching SVG
    /// <c>preserveAspectRatio="xMidYMid slice"</c> for drawing <paramref name="artwork"/>
    /// inside an already-clipped <paramref name="targetBounds"/>.
    /// </summary>
    public static Rect ComputeAspectFillRect(ImageSource artwork, Rect targetBounds)
    {
        if (targetBounds.IsEmpty || targetBounds.Width <= 0 || targetBounds.Height <= 0)
            return Rect.Empty;

        var srcW = artwork.Width;
        var srcH = artwork.Height;
        if (!double.IsFinite(srcW) || !double.IsFinite(srcH) || srcW <= 0 || srcH <= 0)
            return targetBounds;

        var targetAspect = targetBounds.Width / targetBounds.Height;
        var sourceAspect = srcW / srcH;

        double drawW;
        double drawH;
        if (sourceAspect > targetAspect)
        {
            drawH = targetBounds.Height;
            drawW = drawH * sourceAspect;
        }
        else
        {
            drawW = targetBounds.Width;
            drawH = drawW / sourceAspect;
        }

        var drawX = targetBounds.Left + (targetBounds.Width - drawW) * 0.5;
        var drawY = targetBounds.Top + (targetBounds.Height - drawH) * 0.5;
        return new Rect(drawX, drawY, drawW, drawH);
    }

    private static StreamGeometry? BuildSinglePathGeometry(
        IReadOnlyList<Point> points,
        bool isClosed,
        bool isFilled,
        bool useSmoothMidpointCurves)
    {
        if (!AreAllFinite(points))
            return null;

        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], isFilled, isClosed);
            AppendContourPoints(context, points, reverse: false, startIndex: 0, includeFirstPoint: false, useSmoothMidpointCurves);
        }

        geometry.Freeze();
        return geometry;
    }

    private static void AppendContourPoints(
        StreamGeometryContext context,
        IReadOnlyList<Point> points,
        bool reverse,
        int startIndex,
        bool includeFirstPoint,
        bool useSmoothMidpointCurves)
    {
        var count = points.Count;
        if (count == 0)
            return;

        Point Get(int i) => reverse ? points[count - 1 - i] : points[i];

        if (includeFirstPoint)
            context.LineTo(Get(startIndex), isStroked: true, isSmoothJoin: false);

        if (!useSmoothMidpointCurves || count - startIndex < 3)
        {
            for (var i = startIndex + 1; i < count; i++)
                context.LineTo(Get(i), isStroked: true, isSmoothJoin: true);
            return;
        }

        // Exact HTML quadratic-midpoint spline: Q p[i] midpoint(p[i], p[i+1]), ending at p[n-1].
        for (var i = startIndex + 1; i < count - 1; i++)
        {
            var current = Get(i);
            var next = Get(i + 1);
            var mid = new Point((current.X + next.X) * 0.5, (current.Y + next.Y) * 0.5);
            context.QuadraticBezierTo(current, mid, isStroked: true, isSmoothJoin: true);
        }

        context.LineTo(Get(count - 1), isStroked: true, isSmoothJoin: true);
    }

    private static bool ShouldReverseBottom(IReadOnlyList<Point> top, IReadOnlyList<Point> bottom)
    {
        var topEnd = top[top.Count - 1];
        var dStart = DistanceSquared(topEnd, bottom[0]);
        var dEnd = DistanceSquared(topEnd, bottom[bottom.Count - 1]);
        return dEnd < dStart;
    }

    private static double DistanceSquared(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    private static bool AreAllFinite(IReadOnlyList<Point> points)
    {
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y))
                return false;
        }

        return true;
    }

    private static void AccumulateBounds(
        IReadOnlyList<Point> points,
        ref double minX,
        ref double minY,
        ref double maxX,
        ref double maxY,
        ref int count)
    {
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y))
                continue;

            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
            count++;
        }
    }
}
