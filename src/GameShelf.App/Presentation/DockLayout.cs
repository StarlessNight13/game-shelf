using System.Collections.Concurrent;

namespace GameShelf.App.Presentation;

/// <summary>One icon after proximity magnification, in the Dock's local DIP space.</summary>
public readonly record struct DockFace(
    int Index,
    double RestCenterX,
    double CenterX,
    double Size,
    double BottomY,
    double Scale)
{
    public double Left => CenterX - Size / 2;
    public double Right => CenterX + Size / 2;
    public double Top => BottomY - Size;
    public double Bottom => BottomY;
}

/// <summary>Rectangular area that must remain available for every swept icon face.</summary>
public readonly record struct DockEnvelope(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;

    public bool Contains(DockFace face) =>
        face.Left >= Left && face.Right <= Right && face.Top >= Top && face.Bottom <= Bottom;
}

/// <summary>Stable ordered faces plus the rest width they occupy before magnification.</summary>
public sealed record DockLayoutResult(
    IReadOnlyList<DockFace> Faces,
    DockMetrics Metrics,
    double RestWidth,
    double BaselineY);

/// <summary>
/// Deterministic proximity geometry for the Dock. All input and output values are DIPs in
/// one local coordinate space: x grows right from the first icon's resting left edge and
/// icons sit on <c>baselineY</c>, so magnification grows upward from the bottom origin.
/// Scale is derived from stable centers, never from animated positions.
/// </summary>
public static class DockLayout
{
    private const double EnvelopeSampleStep = 2;
    private const double EnvelopeMargin = 3;
    private const int MinimumProbeCount = 24;

    private readonly record struct EnvelopeCacheKey(int ProbeCount, DockMetrics SweptMetrics);

    private static readonly ConcurrentDictionary<EnvelopeCacheKey, double> EnvelopeExpansionCache = new();

    /// <summary>Resting centers measured from the content's left edge.</summary>
    public static double[] StableCenters(int count, DockMetrics metrics)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Dock icon count must be non-negative.");
        metrics.Validate();
        var centers = new double[count];
        for (var i = 0; i < count; i++) centers[i] = metrics.BaseSize / 2 + i * metrics.Pitch;
        return centers;
    }

    public static double RestWidth(int count, DockMetrics metrics)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Dock icon count must be non-negative.");
        metrics.Validate();
        return count == 0 ? 0 : count * metrics.BaseSize + (count - 1) * metrics.Gap;
    }

    /// <summary>1× outside the influence distance, 2.25× directly under the pointer.</summary>
    public static double ScaleAt(double distance, DockMetrics metrics)
    {
        metrics.Validate();
        return ScaleCore(distance, metrics);
    }

    /// <summary>
    /// Outward displacement in DIPs for a pointer at signed offset <c>pointerX - centerX</c>.
    /// Zero under the pointer, peaking at half influence and returning to zero at the influence
    /// boundary so a stationary pointer never sees a jump.
    /// </summary>
    public static double DisplacementAt(double distance, DockMetrics metrics)
    {
        metrics.Validate();
        return DisplacementCore(distance, metrics);
    }

    /// <summary>
    /// Ordered, non-obscuring faces for a pointer at <paramref name="pointerX"/>.
    /// Neighbours are pushed away from the pointer until adjacent faces no longer overlap.
    /// </summary>
    public static DockLayoutResult Compute(int count, DockMetrics metrics, double pointerX, double baselineY)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Dock icon count must be non-negative.");
        metrics.Validate();
        if (!double.IsFinite(pointerX))
            throw new ArgumentOutOfRangeException(nameof(pointerX), pointerX, "Dock pointer position must be finite.");
        if (!double.IsFinite(baselineY))
            throw new ArgumentOutOfRangeException(nameof(baselineY), baselineY, "Dock baseline must be finite.");

        var restWidth = count == 0 ? 0 : count * metrics.BaseSize + (count - 1) * metrics.Gap;
        if (count == 0) return new DockLayoutResult([], metrics, 0, baselineY);

        var centers = StableCenters(count, metrics);
        var halfSizes = new double[count];
        var rawCenters = new double[count];
        for (var i = 0; i < count; i++)
        {
            var distance = pointerX - centers[i];
            var scale = ScaleCore(distance, metrics);
            halfSizes[i] = metrics.BaseSize * scale / 2;
            rawCenters[i] = centers[i] + DisplacementCore(distance, metrics);
        }

        // Split at the pointer: the right side can only move right and the left side only
        // left, so a single pass per side resolves every overlap without oscillation.
        var right = 0;
        while (right < count && centers[right] <= pointerX) right++;

        var finalCenters = new double[count];
        if (right < count)
        {
            var first = right;
            double previousCenter;
            double previousHalf;
            if (first == 0)
            {
                finalCenters[0] = rawCenters[0];
                previousCenter = finalCenters[0];
                previousHalf = halfSizes[0];
                first = 1;
            }
            else
            {
                previousCenter = rawCenters[first - 1];
                previousHalf = halfSizes[first - 1];
            }

            for (var i = first; i < count; i++)
            {
                var center = Math.Max(rawCenters[i], previousCenter + previousHalf + halfSizes[i]);
                finalCenters[i] = center;
                previousCenter = center;
                previousHalf = halfSizes[i];
            }
        }

        double? nextCenter = right < count ? finalCenters[right] : null;
        var nextHalf = right < count ? halfSizes[right] : 0;
        for (var i = right - 1; i >= 0; i--)
        {
            var center = rawCenters[i];
            if (nextCenter is { } following)
                center = Math.Min(center, following - nextHalf - halfSizes[i]);
            finalCenters[i] = center;
            nextCenter = center;
            nextHalf = halfSizes[i];
        }

        var faces = new DockFace[count];
        for (var i = 0; i < count; i++)
        {
            var size = halfSizes[i] * 2;
            faces[i] = new DockFace(i, centers[i], finalCenters[i], size, baselineY, size / metrics.BaseSize);
        }

        return new DockLayoutResult(faces, metrics, restWidth, baselineY);
    }

    /// <summary>
    /// Conservative area covering every pointer position, enlarged by a bounded spring
    /// overshoot fraction. Includes icon faces only; the view adds tray, label and control gutters.
    /// The extent is symmetric about the rest width, so the worst case is measured once and
    /// cached; large counts reuse a bounded local probe because proximity cannot reach farther
    /// than the influence plus the reflow tail. Pass only realized/overscan entries.
    /// </summary>
    public static DockEnvelope ComputeEnvelope(int count, DockMetrics metrics, double baselineY, double overshoot = 0)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Dock icon count must be non-negative.");
        metrics.Validate();
        if (!double.IsFinite(baselineY))
            throw new ArgumentOutOfRangeException(nameof(baselineY), baselineY, "Dock baseline must be finite.");
        if (!double.IsFinite(overshoot) || overshoot < 0)
            throw new ArgumentOutOfRangeException(nameof(overshoot), overshoot, "Dock overshoot must be finite and non-negative.");
        if (count == 0) return new DockEnvelope(0, baselineY, 0, baselineY);

        var restWidth = RestWidth(count, metrics);
        var swept = metrics with
        {
            MaximumScale = 1 + (metrics.MaximumScale - 1) * (1 + overshoot),
            Nudge = metrics.Nudge * (1 + overshoot)
        };
        var probeCount = Math.Min(count, ProbeCount(swept));
        var expansion = EnvelopeExpansionCache.GetOrAdd(
            new EnvelopeCacheKey(probeCount, swept),
            key => MeasureExpansion(key.ProbeCount, key.SweptMetrics));

        return new DockEnvelope(
            -expansion,
            baselineY - metrics.BaseSize * swept.MaximumScale - EnvelopeMargin,
            restWidth + expansion,
            baselineY);
    }

    private static int ProbeCount(DockMetrics metrics)
    {
        var reach = (int)Math.Ceiling(2 * metrics.Influence / metrics.Pitch) + 1;
        return Math.Max(MinimumProbeCount, 2 * reach + 4);
    }

    private static double MeasureExpansion(int count, DockMetrics swept)
    {
        var restWidth = RestWidth(count, swept);
        var span = restWidth + 2 * swept.Influence;
        var step = Math.Min(EnvelopeSampleStep, span / 16);
        if (step <= 0) step = EnvelopeSampleStep;

        var minLeft = 0.0;
        for (var pointer = -swept.Influence; pointer <= restWidth + swept.Influence + step / 2; pointer += step)
        {
            var layout = Compute(count, swept, pointer, 0);
            if (layout.Faces.Count > 0) minLeft = Math.Min(minLeft, layout.Faces[0].Left);
        }

        return Math.Max(0, -minLeft) + EnvelopeMargin;
    }

    private static double ScaleCore(double distance, DockMetrics metrics)
    {
        var influence = Math.Min(Math.Abs(distance), metrics.Influence) / metrics.Influence;
        return 1 + (metrics.MaximumScale - 1) * (1 - influence);
    }

    /// <summary>Outward displacement away from a pointer at signed offset <paramref name="distance"/>.</summary>
    private static double DisplacementCore(double distance, DockMetrics metrics)
    {
        var magnitude = Math.Abs(distance);
        if (magnitude >= metrics.Influence || metrics.Nudge == 0) return 0;
        var phase = Math.PI * magnitude / metrics.Influence;
        return -Math.Sign(distance) * metrics.Nudge * Math.Sin(phase);
    }
}
