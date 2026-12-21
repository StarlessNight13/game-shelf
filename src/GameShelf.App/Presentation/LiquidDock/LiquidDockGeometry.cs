namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>WPF-neutral point in the Liquid Dock's local stage space.</summary>
public readonly record struct LiquidDockPoint(double X, double Y);

/// <summary>WPF-neutral axis-aligned rectangle in local stage space.</summary>
public readonly record struct LiquidDockRect(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;

    public bool Contains(double x, double y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
}

/// <summary>
/// Liquid Dock dimensions in DIPs. Reference measurements assume a 40 DIP base icon; every
/// geometric length scales by <see cref="Scale"/> while physics rates stay time-based.
/// <see cref="StageWidth"/> and <see cref="StageHeight"/> are explicit local stage DIPs so a
/// caller can match an existing viewport; <see cref="ForIconSize"/> scales the reference stage.
/// </summary>
public sealed record LiquidDockMetrics
{
    public const double ReferenceIconSize = 40;
    public const double ReferenceStageWidth = 1040;
    public const double ReferenceStageHeight = 280;

    public static LiquidDockMetrics Default { get; } = new();

    public double IconSize { get; init; } = ReferenceIconSize;
    public double StageWidth { get; init; } = ReferenceStageWidth;
    public double StageHeight { get; init; } = ReferenceStageHeight;

    public double BleedColumnWidth { get; init; }
    public double FloatingCornerRadius { get; init; } = 37;
    public bool ResponsiveBleed => BleedColumnWidth > 0;

    public double Scale => IconSize / ReferenceIconSize;
    public double CenterX => StageWidth * 0.5;

    /// <summary>Builds the reference stage scaled uniformly with the configured icon size.</summary>
    public static LiquidDockMetrics ForIconSize(double iconSize)
    {
        if (!double.IsFinite(iconSize) || iconSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(iconSize), iconSize, "Liquid Dock icon size must be finite and positive.");
        var scale = iconSize / ReferenceIconSize;
        var metrics = new LiquidDockMetrics
        {
            IconSize = iconSize,
            StageWidth = ReferenceStageWidth * scale,
            StageHeight = ReferenceStageHeight * scale
        };
        metrics.Validate();
        return metrics;
    }

    public void Validate()
    {
        if (!double.IsFinite(BleedColumnWidth) || BleedColumnWidth < 0
            || !double.IsFinite(FloatingCornerRadius) || FloatingCornerRadius < 0)
            throw new ArgumentOutOfRangeException(nameof(BleedColumnWidth));
        if (!double.IsFinite(IconSize) || IconSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(IconSize), IconSize, "Liquid Dock icon size must be finite and positive.");
        if (!double.IsFinite(StageWidth) || StageWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(StageWidth), StageWidth, "Liquid Dock stage width must be finite and positive.");
        if (!double.IsFinite(StageHeight) || StageHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(StageHeight), StageHeight, "Liquid Dock stage height must be finite and positive.");
        var scale = IconSize / ReferenceIconSize;
        if (!double.IsFinite(scale) || !double.IsFinite(scale * 148) || !double.IsFinite(scale * 1040) ||
            !double.IsFinite(scale * 280) || !double.IsFinite(StageWidth * 0.5) ||
            !double.IsFinite(StageWidth * 0.5 + 200 * scale))
            throw new ArgumentOutOfRangeException(nameof(IconSize), IconSize, "Liquid Dock metrics overflow finite geometry.");
    }
}

/// <summary>
/// Complete renderer-facing shape for one numeric state. Top and bottom samples are already
/// interpolated between the floating rounded shape and the edge-connected droplet so the two
/// curves stay matched through <see cref="EdgeT"/>. Top has 128 samples; bottom has 40.
/// </summary>
public sealed record LiquidDockShapeSnapshot(
    LiquidDockMetrics Metrics,
    double ModeT,
    double EdgeT,
    double ContentHalfWidth,
    double FloatingHalfWidth,
    double DropHalfWidth,
    double ActiveHalfWidth,
    double DockBottomY,
    double FloatingShapeTopY,
    double FloatingShapeBottomY,
    double FloatingDockHeight,
    double Clearance,
    double EdgeHeight,
    double PeakHeight,
    double Sigma,
    LiquidDockRect ActiveBounds,
    LiquidDockRect FloatingShadowBounds,
    double FloatingShadowCornerRadius,
    double FloatingShadowOpacity,
    double BleedOpacity,
    double CirclesOpacity,
    double BottomStrokeOpacity,
    IReadOnlyList<LiquidDockPoint> TopPoints,
    IReadOnlyList<LiquidDockPoint> BottomPoints);

/// <summary>
/// Pure geometry for the reference Liquid Dock. The floating dock is 74 DIPs high with 26 DIPs
/// clearance and rounded local wave-adapted caps; the edge-connected shape is a bottom-attached
/// droplet with 148-DIP flanks and a mode-dependent 78/80-DIP center height. The top edge uses
/// the pin factor 1 - |u|^4, and the flank/width profile follows 1 - .18u^2 - .82|u|^3.4.
/// </summary>
public static class LiquidDockGeometry
{
    public const int TopPointCount = LiquidDockPhysics.WaveNodeCount;
    public const int BottomPointCount = 40;

    public const double FloatingDockHeight = 74;
    public const double FloatingClearance = 26;
    public const double EdgeFlank = 148;
    public const double EdgeHeightCircles = 80;
    public const double EdgeHeightBleed = 78;
    public const double PeakCircles = 19;
    public const double PeakBleed = 21;
    public const double SigmaCircles = 104;
    public const double SigmaBleed = 108;
    public const double FloatingPaddingCircles = 24;
    public const double FloatingPaddingBleed = 6;
    public const double TopCapFraction = 0.085;
    public const double BottomCapFraction = 0.14;
    public const double FloatingSideExtent = 14;
    public const double FloatingShadowHeight = 20;
    public const double FloatingShadowWidthInset = 28;
    public const double MinimumFloatingShadowWidth = 100;
    public const double FloatingShadowRadius = 10;
    public const double EdgeLabelBottom = 4.5;
    public const double LabelVerticalOffset = 10;
    public const double LabelFadeOffset = 4;

    private static readonly double[] TopEdgeU = new double[TopPointCount];
    private static readonly double[] TopDropletProfile = new double[TopPointCount];
    private static readonly double[] TopPinFactor = new double[TopPointCount];
    private static readonly double[] TopFloatingU = new double[TopPointCount];
    private static readonly double[] TopCapCos = new double[TopPointCount];
    private static readonly double[] TopCapSin = new double[TopPointCount];
    private static readonly double[] BottomT = new double[BottomPointCount];
    private static readonly double[] BottomFloatingU = new double[BottomPointCount];
    private static readonly double[] BottomCapCos = new double[BottomPointCount];
    private static readonly double[] BottomCapSin = new double[BottomPointCount];

    static LiquidDockGeometry()
    {
        for (var i = 0; i < TopPointCount; i++)
        {
            var t = i / (double)(TopPointCount - 1);
            var edgeU = t * 2 - 1;
            TopEdgeU[i] = edgeU;
            TopDropletProfile[i] = DropletProfile(edgeU);
            TopPinFactor[i] = PinFactor(edgeU);
            if (t < TopCapFraction)
            {
                var a = t / TopCapFraction;
                var theta = Math.PI - a * (Math.PI * 0.5);
                TopCapCos[i] = Math.Cos(theta);
                TopCapSin[i] = Math.Sin(theta);
            }
            else if (t > 1 - TopCapFraction)
            {
                var a = (t - (1 - TopCapFraction)) / TopCapFraction;
                var theta = (Math.PI * 0.5) * (1 - a);
                TopCapCos[i] = Math.Cos(theta);
                TopCapSin[i] = Math.Sin(theta);
            }
            else
            {
                TopFloatingU[i] = (t - TopCapFraction) / (1 - 2 * TopCapFraction);
            }
        }
        for (var i = 0; i < BottomPointCount; i++)
        {
            var t = i / (double)(BottomPointCount - 1);
            BottomT[i] = t;
            if (t < BottomCapFraction)
            {
                var a = t / BottomCapFraction;
                var theta = -a * (Math.PI * 0.5);
                BottomCapCos[i] = Math.Cos(theta);
                BottomCapSin[i] = Math.Sin(theta);
            }
            else if (t > 1 - BottomCapFraction)
            {
                var a = (t - (1 - BottomCapFraction)) / BottomCapFraction;
                var theta = -Math.PI * 0.5 - a * (Math.PI * 0.5);
                BottomCapCos[i] = Math.Cos(theta);
                BottomCapSin[i] = Math.Sin(theta);
            }
            else
            {
                BottomFloatingU[i] = (t - BottomCapFraction) / (1 - 2 * BottomCapFraction);
            }
        }
    }

    /// <summary>Droplet cross-section profile; <paramref name="u"/> is clamped to [-1, 1].</summary>
    public static double DropletProfile(double u)
    {
        if (!double.IsFinite(u)) return 0;
        var au = Math.Min(1, Math.Abs(u));
        return Math.Max(0, 1 - 0.18 * au * au - 0.82 * Math.Pow(au, 3.4));
    }

    /// <summary>Edge wave pin mask 1 - |u|^4; <paramref name="u"/> is clamped to [-1, 1].</summary>
    public static double PinFactor(double u)
    {
        if (!double.IsFinite(u)) return 0;
        var au = Math.Min(1, Math.Abs(u));
        return 1 - Math.Pow(au, 4);
    }

    public static double PeakHeight(double modeT, LiquidDockMetrics metrics)
    {
        metrics.Validate();
        var mode = LiquidDockPhysics.Clamp01(double.IsFinite(modeT) ? modeT : 0);
        return LiquidDockPhysics.Lerp(PeakCircles, metrics.ResponsiveBleed ? 65 : PeakBleed, mode) * metrics.Scale;
    }

    public static double Sigma(double modeT, LiquidDockMetrics metrics)
    {
        metrics.Validate();
        var mode = LiquidDockPhysics.Clamp01(double.IsFinite(modeT) ? modeT : 0);
        return LiquidDockPhysics.Lerp(SigmaCircles, SigmaBleed, mode) * metrics.Scale;
    }

    public static double EdgeHeight(double modeT, LiquidDockMetrics metrics)
    {
        metrics.Validate();
        var mode = LiquidDockPhysics.Clamp01(double.IsFinite(modeT) ? modeT : 0);
        return LiquidDockPhysics.Lerp(EdgeHeightCircles, EdgeHeightBleed, mode) * metrics.Scale;
    }

    public static double FloatingPadding(double modeT, LiquidDockMetrics metrics)
    {
        metrics.Validate();
        var mode = LiquidDockPhysics.Clamp01(double.IsFinite(modeT) ? modeT : 0);
        return LiquidDockPhysics.Lerp(FloatingPaddingCircles, FloatingPaddingBleed, mode) * metrics.Scale;
    }

    public static double FloatingHalfWidth(double contentHalfWidth, double modeT, LiquidDockMetrics metrics) =>
        contentHalfWidth + FloatingPadding(modeT, metrics);

    public static double DropHalfWidth(double contentHalfWidth, LiquidDockMetrics metrics, double modeT = 0)
    {
        metrics.Validate();
        return contentHalfWidth + EdgeFlank * metrics.Scale * (metrics.ResponsiveBleed ? 1 - LiquidDockPhysics.Clamp01(modeT) : 1);
    }

    public static double ActiveHalfWidth(double contentHalfWidth, double modeT, double edgeT, LiquidDockMetrics metrics)
    {
        metrics.Validate();
        var mode = LiquidDockPhysics.Clamp01(double.IsFinite(modeT) ? modeT : 0);
        var edge = LiquidDockPhysics.Clamp01(double.IsFinite(edgeT) ? edgeT : 0);
        var floating = FloatingHalfWidth(contentHalfWidth, mode, metrics);
        var drop = contentHalfWidth + EdgeFlank * metrics.Scale * (metrics.ResponsiveBleed ? 1 - mode : 1);
        return LiquidDockPhysics.Lerp(floating, drop, edge);
    }

    /// <summary>
    /// Builds the top (128) and bottom (40) morphed shape points plus shadow/opacity numerics.
    /// All values are clamped/sanitized so the returned points are finite for finite inputs.
    /// </summary>
    public static LiquidDockShapeSnapshot BuildShape(
        LiquidDockMetrics metrics,
        double modeT,
        double edgeT,
        double contentHalfWidth,
        LiquidDockWaveField wave)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(wave);
        metrics.Validate();
        if (!double.IsFinite(modeT) || !double.IsFinite(edgeT) || !double.IsFinite(contentHalfWidth))
            throw new ArgumentOutOfRangeException(nameof(modeT), "Liquid Dock shape inputs must be finite.");
        if (Math.Abs(wave.Scale - metrics.Scale) > 1e-9 * Math.Max(1, metrics.Scale))
            throw new ArgumentException("Wave field scale must match the Liquid Dock metrics scale.", nameof(wave));

        var mode = LiquidDockPhysics.Clamp01(modeT);
        var edge = LiquidDockPhysics.Clamp01(edgeT);
        var scale = metrics.Scale;
        var center = metrics.CenterX;
        var stageHeight = metrics.StageHeight;
        var floatingHeight = FloatingDockHeight * scale;
        var clearance = FloatingClearance * scale;
        var floatHalf = contentHalfWidth + LiquidDockPhysics.Lerp(FloatingPaddingCircles, FloatingPaddingBleed, mode) * scale;
        var dropHalf = contentHalfWidth + EdgeFlank * scale * (metrics.ResponsiveBleed ? 1 - mode : 1);
        var activeHalf = LiquidDockPhysics.Lerp(floatHalf, dropHalf, edge);
        var bottomY = stageHeight - clearance * (1 - edge);
        var floatingBottomY = stageHeight - clearance;
        var floatingTopY = floatingBottomY - floatingHeight;
        var hEdge = LiquidDockPhysics.Lerp(EdgeHeightCircles, EdgeHeightBleed, mode) * scale;
        var peak = LiquidDockPhysics.Lerp(PeakCircles, PeakBleed, mode) * scale;
        var sigma = LiquidDockPhysics.Lerp(SigmaCircles, SigmaBleed, mode) * scale;

        var leftFloat = center - floatHalf;
        var rightFloat = center + floatHalf;
        var leftWave = Math.Max(-4 * scale, wave.GetHeight(0));
        var rightWave = Math.Max(-4 * scale, wave.GetHeight(wave.NodeCount - 1));
        var leftY = floatingTopY - leftWave;
        var rightY = floatingTopY - rightWave;
        var leftRadius = Math.Min(metrics.FloatingCornerRadius * scale, (floatingBottomY - leftY) * 0.5);
        var rightRadius = Math.Min(metrics.FloatingCornerRadius * scale, (floatingBottomY - rightY) * 0.5);

        var topPoints = new LiquidDockPoint[TopPointCount];
        for (var i = 0; i < TopPointCount; i++)
        {
            var t = i / (double)(TopPointCount - 1);
            double floatingX;
            double floatingY;
            if (t < TopCapFraction)
            {
                floatingX = leftFloat + leftRadius + TopCapCos[i] * leftRadius;
                floatingY = leftY + leftRadius - TopCapSin[i] * leftRadius;
            }
            else if (t > 1 - TopCapFraction)
            {
                floatingX = rightFloat - rightRadius + TopCapCos[i] * rightRadius;
                floatingY = rightY + rightRadius - TopCapSin[i] * rightRadius;
            }
            else
            {
                var u = TopFloatingU[i];
                floatingX = LiquidDockPhysics.Lerp(leftFloat + leftRadius, rightFloat - rightRadius, u);
                floatingY = floatingTopY - wave.Sample(u);
            }

            var edgeX = center + TopEdgeU[i] * dropHalf;
            var profile = metrics.ResponsiveBleed ? mode * 0.75 + (1 - mode * 0.75) * TopDropletProfile[i] : TopDropletProfile[i];
            var baseHeight = hEdge * profile;
            var edgeY = stageHeight - Math.Max(0, baseHeight + wave.GetHeight(i) * TopPinFactor[i]);

            topPoints[i] = new LiquidDockPoint(
                LiquidDockPhysics.Lerp(floatingX, edgeX, edge),
                LiquidDockPhysics.Lerp(floatingY, edgeY, edge));
        }

        var bottomPoints = new LiquidDockPoint[BottomPointCount];
        for (var i = 0; i < BottomPointCount; i++)
        {
            var t = BottomT[i];
            double floatingX;
            double floatingY;
            if (t < BottomCapFraction)
            {
                floatingX = rightFloat - rightRadius + BottomCapCos[i] * rightRadius;
                floatingY = floatingBottomY - rightRadius - BottomCapSin[i] * rightRadius;
            }
            else if (t > 1 - BottomCapFraction)
            {
                floatingX = leftFloat + leftRadius + BottomCapCos[i] * leftRadius;
                floatingY = floatingBottomY - leftRadius - BottomCapSin[i] * leftRadius;
            }
            else
            {
                var u = BottomFloatingU[i];
                floatingX = LiquidDockPhysics.Lerp(rightFloat - rightRadius, leftFloat + leftRadius, u);
                floatingY = floatingBottomY;
            }

            var edgeX = LiquidDockPhysics.Lerp(center + dropHalf, center - dropHalf, t);
            bottomPoints[i] = new LiquidDockPoint(
                LiquidDockPhysics.Lerp(floatingX, edgeX, edge),
                LiquidDockPhysics.Lerp(floatingY, stageHeight, edge));
        }

        var shadowLeft = center - floatHalf + FloatingSideExtent * scale;
        var shadowTop = bottomY - 12 * scale;
        var shadowWidth = Math.Max(MinimumFloatingShadowWidth * scale, floatHalf * 2 - FloatingShadowWidthInset * scale);
        var shadowHeight = FloatingShadowHeight * scale;
        var shadow = new LiquidDockRect(
            shadowLeft,
            shadowTop,
            shadowLeft + Math.Max(0, shadowWidth),
            shadowTop + shadowHeight);
        var shadowOpacity = LiquidDockPhysics.Clamp01((1 - edge) * (1 - mode) * 0.88);
        var activeBounds = new LiquidDockRect(
            center - activeHalf,
            0,
            center + activeHalf,
            stageHeight);

        return new LiquidDockShapeSnapshot(
            metrics,
            mode,
            edge,
            contentHalfWidth,
            floatHalf,
            dropHalf,
            activeHalf,
            bottomY,
            floatingTopY,
            floatingBottomY,
            floatingHeight,
            clearance,
            hEdge,
            peak,
            sigma,
            activeBounds,
            shadow,
            FloatingShadowRadius * scale,
            shadowOpacity,
            mode,
            1 - mode,
            1 - edge,
            topPoints,
            bottomPoints);
    }
}
