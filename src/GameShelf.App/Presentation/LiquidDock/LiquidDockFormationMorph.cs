namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Pure, WPF-free analytical 128/40-node contour morph for the redesigned Liquid Formation
/// appearance and intentional surface-tension disappearance. Guarantees finite points,
/// exact rest identity at progress 1, flush Edge-Connected bottom, and zero self-intersection
/// (every top sample remains at or above its corresponding bottom baseline).
/// </summary>
public static class LiquidDockFormationMorph
{
    /// <summary>
    /// Writes morphed top and bottom contours into caller-owned destination buffers.
    /// </summary>
    public static void ApplyMorph(
        IReadOnlyList<LiquidDockPoint> restTop,
        IReadOnlyList<LiquidDockPoint> restBottom,
        LiquidDockPoint[] destTop,
        LiquidDockPoint[] destBottom,
        double dockBottomY,
        double stageHeight,
        double edgeMix,
        double scale,
        double progress,
        bool isDisappearing,
        double intensity)
    {
        ArgumentNullException.ThrowIfNull(restTop);
        ArgumentNullException.ThrowIfNull(restBottom);
        ArgumentNullException.ThrowIfNull(destTop);
        ArgumentNullException.ThrowIfNull(destBottom);

        var topCount = Math.Min(restTop.Count, destTop.Length);
        var bottomCount = Math.Min(restBottom.Count, destBottom.Length);
        if (topCount == 0 || bottomCount == 0)
            return;

        var p = double.IsFinite(progress) ? LiquidDockPhysics.Clamp01(progress) : 1;
        if (p >= 0.9999)
        {
            for (var i = 0; i < topCount; i++) destTop[i] = restTop[i];
            for (var i = 0; i < bottomCount; i++) destBottom[i] = restBottom[i];
            return;
        }

        var safeScale = double.IsFinite(scale) && scale > 0 ? scale : 1;
        var safeEdge = double.IsFinite(edgeMix) ? LiquidDockPhysics.Clamp01(edgeMix) : 1;
        var floatMix = 1.0 - safeEdge;
        var safeIntensity = double.IsFinite(intensity) ? LiquidDockPhysics.Clamp(intensity, 0.5, 1.5) : 1.0;
        var safeStageHeight = double.IsFinite(stageHeight) ? stageHeight : dockBottomY;
        var safeDockBottom = double.IsFinite(dockBottomY) ? dockBottomY : safeStageHeight;
        var centerX = (restTop[0].X + restTop[topCount - 1].X) * 0.5;
        if (!double.IsFinite(centerX)) centerX = 0;

        if (!isDisappearing)
            ApplyAppear(restTop, restBottom, destTop, destBottom, topCount, bottomCount, centerX,
                safeDockBottom, safeStageHeight, safeEdge, floatMix, safeScale, p, safeIntensity);
        else
            ApplyDisappear(restTop, restBottom, destTop, destBottom, topCount, bottomCount, centerX,
                safeDockBottom, safeStageHeight, safeEdge, floatMix, safeScale, p, safeIntensity);
    }

    private static void ApplyAppear(
        IReadOnlyList<LiquidDockPoint> restTop,
        IReadOnlyList<LiquidDockPoint> restBottom,
        LiquidDockPoint[] destTop,
        LiquidDockPoint[] destBottom,
        int topCount,
        int bottomCount,
        double centerX,
        double dockBottomY,
        double stageHeight,
        double edgeMix,
        double floatMix,
        double scale,
        double p,
        double intensity)
    {
        // Cohesive central bead spreads laterally outward along the horizon.
        var spreadX = LiquidDockPhysics.Lerp(0.22, 1.0, EaseOutCubic(Remap01(p, 0.06, 0.84)));
        var baseDropY = floatMix * (1.0 - EaseOutCubic(Remap01(p, 0.0, 0.65))) * 18.0 * scale * intensity;
        var baselineY = Math.Min(stageHeight, dockBottomY + baseDropY);
        if (edgeMix >= 0.999) baselineY = stageHeight;

        var rippleBaseEnv = Math.Sin(Math.PI * p) * (1.0 - SmoothStep(Remap01(p, 0.62, 1.0)));
        var topDenom = topCount > 1 ? (double)(topCount - 1) : 1.0;
        for (var i = 0; i < topCount; i++)
        {
            var rest = restTop[i];
            var u = (i / topDenom) * 2.0 - 1.0;
            var absU = Math.Abs(u);

            var x = centerX + (rest.X - centerX) * spreadX;
            // Center swells up first, flowing smoothly outward along the meniscus.
            var localFront = SmoothStep(Remap01(p, absU * 0.28, 0.42 + absU * 0.46));
            var rippleEnv = rippleBaseEnv * (1.0 - absU * absU * absU);
            var ripple = (Math.Sin(absU * 6.5 - p * 9.5) * 0.65 + Math.Cos(u * 3.8 + p * 6.0) * 0.35)
                * (6.5 * scale * intensity) * rippleEnv;

            var localH = Math.Max(0, dockBottomY - rest.Y);
            var deformedH = Math.Max(0, localH * localFront + ripple);
            var y = Math.Min(baselineY, baselineY - deformedH);
            destTop[i] = new LiquidDockPoint(FiniteOr(x, rest.X), FiniteOr(y, baselineY));
        }

        for (var j = 0; j < bottomCount; j++)
        {
            var rest = restBottom[j];
            var x = centerX + (rest.X - centerX) * spreadX;
            var y = edgeMix >= 0.999 ? stageHeight : Math.Min(stageHeight, rest.Y + baseDropY);
            destBottom[j] = new LiquidDockPoint(FiniteOr(x, rest.X), FiniteOr(y, stageHeight));
        }
    }

    private static void ApplyDisappear(
        IReadOnlyList<LiquidDockPoint> restTop,
        IReadOnlyList<LiquidDockPoint> restBottom,
        LiquidDockPoint[] destTop,
        LiquidDockPoint[] destBottom,
        int topCount,
        int bottomCount,
        double centerX,
        double dockBottomY,
        double stageHeight,
        double edgeMix,
        double floatMix,
        double scale,
        double p,
        double intensity)
    {
        // Intentional surface-tension retraction: u progresses 0 (visible) -> 1 (hidden).
        var uTime = 1.0 - p;
        var retractX = LiquidDockPhysics.Lerp(1.0, 0.20, EaseInOutCubic(Remap01(uTime, 0.10, 0.94)));
        var baseDropY = floatMix * EaseInCubic(Remap01(uTime, 0.20, 1.0)) * 16.0 * scale * intensity;
        var baselineY = Math.Min(stageHeight, dockBottomY + baseDropY);
        if (edgeMix >= 0.999) baselineY = stageHeight;

        var rippleBaseEnv = Math.Sin(Math.PI * uTime) * (1.0 - SmoothStep(Remap01(uTime, 0.72, 1.0)));
        var topDenom = topCount > 1 ? (double)(topCount - 1) : 1.0;
        for (var i = 0; i < topCount; i++)
        {
            var rest = restTop[i];
            var u = (i / topDenom) * 2.0 - 1.0;
            var absU = Math.Abs(u);

            var x = centerX + (rest.X - centerX) * retractX;
            // Outer edges subside first while the center holds a soft liquid droplet crest
            // before smoothly absorbing downward.
            var start = (1.0 - absU) * 0.22;
            var end = 0.72 + (1.0 - absU) * 0.28;
            var localRemain = 1.0 - EaseInCubic(Remap01(uTime, start, end));
            var rippleEnv = rippleBaseEnv * (1.0 - absU * absU);
            var ripple = Math.Sin(absU * 5.2 + uTime * 7.5) * (4.2 * scale * intensity) * rippleEnv;

            var localH = Math.Max(0, dockBottomY - rest.Y);
            var deformedH = Math.Max(0, localH * localRemain + ripple);
            var y = Math.Min(baselineY, baselineY - deformedH);
            destTop[i] = new LiquidDockPoint(FiniteOr(x, rest.X), FiniteOr(y, baselineY));
        }

        for (var j = 0; j < bottomCount; j++)
        {
            var rest = restBottom[j];
            var x = centerX + (rest.X - centerX) * retractX;
            var y = edgeMix >= 0.999 ? stageHeight : Math.Min(stageHeight, rest.Y + baseDropY);
            destBottom[j] = new LiquidDockPoint(FiniteOr(x, rest.X), FiniteOr(y, stageHeight));
        }
    }

    private static double Remap01(double value, double start, double end)
    {
        if (end <= start) return value >= end ? 1 : 0;
        return LiquidDockPhysics.Clamp01((value - start) / (end - start));
    }

    private static double SmoothStep(double t)
    {
        t = LiquidDockPhysics.Clamp01(t);
        return t * t * (3 - 2 * t);
    }

    private static double EaseOutCubic(double t)
    {
        t = LiquidDockPhysics.Clamp01(t);
        var inv = 1 - t;
        return 1 - inv * inv * inv;
    }

    private static double EaseInCubic(double t)
    {
        t = LiquidDockPhysics.Clamp01(t);
        return t * t * t;
    }

    private static double EaseInOutCubic(double t)
    {
        t = LiquidDockPhysics.Clamp01(t);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    private static double FiniteOr(double value, double fallback) =>
        double.IsFinite(value) ? value : fallback;
}
