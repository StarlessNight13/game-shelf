using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Pure, WPF-free, allocation-free organic liquid surface offset generator for the
/// Liquid Dock idle animation. Deforms only the sampled outer dock contour while
/// leaving game item slots, medallions, titles, and running indicators untouched.
/// </summary>
public static class LiquidDockIdleWave
{
    public const double TopAmplitudeDip = 7.5;
    public const double BottomAmplitudeDip = 0.9;
    public const double FlankBreathingDip = 1.4;
    public const double HoverMinAttenuation = 0.30;
    internal const double RippleAmplitudeDip = 7.5;
    internal const double TideAmplitudeDip = 3.5;

    /// <summary>
    /// Evaluates the subtle 3-harmonic idle wave composite in [-1, 1] for normalized
    /// contour coordinate <paramref name="u"/> in [-1, 1] and elapsed seconds <paramref name="timeSeconds"/>.
    /// Irrational-ish frequency ratios prevent obvious looping.
    /// </summary>
    public static double EvaluateComposite(double u, double timeSeconds)
    {
        if (!double.IsFinite(u) || !double.IsFinite(timeSeconds))
            return 0;
        var w1 = Math.Sin(u * 2.85 + timeSeconds * 1.14);
        var w2 = Math.Sin(u * 5.10 - timeSeconds * 0.76 + 1.3);
        var w3 = Math.Sin(u * 7.60 + timeSeconds * 0.47 + 2.7);
        var value = 0.54 * w1 + 0.31 * w2 + 0.15 * w3;
        return double.IsFinite(value) ? LiquidDockPhysics.Clamp(value, -1, 1) : 0;
    }

    /// <summary>
    /// Applies the subtle idle liquid deformation from <paramref name="sourceTop"/> /
    /// <paramref name="sourceBottom"/> into caller-owned destination buffers.
    /// Edge-Connected mode keeps outer flanks pinned and the bottom edge strictly flush at
    /// <paramref name="stageHeight"/>; Floating mode attenuates endcaps smoothly and adds
    /// gentle bottom undulation and flank breathing.
    /// </summary>
    public static void ApplyToContours(
        IReadOnlyList<LiquidDockPoint> sourceTop,
        IReadOnlyList<LiquidDockPoint> sourceBottom,
        LiquidDockPoint[] destTop,
        LiquidDockPoint[] destBottom,
        double timeSeconds,
        double blend,
        double edgeMix,
        double scale,
        double stageHeight,
        double? hoverAttenuationCenterX = null,
        double hoverStrength = 0,
        DockIdleAnimationKind kind = DockIdleAnimationKind.Liquid,
        int rippleIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(sourceTop);
        ArgumentNullException.ThrowIfNull(sourceBottom);
        ArgumentNullException.ThrowIfNull(destTop);
        ArgumentNullException.ThrowIfNull(destBottom);

        var topCount = Math.Min(sourceTop.Count, destTop.Length);
        var bottomCount = Math.Min(sourceBottom.Count, destBottom.Length);
        var safeBlend = double.IsFinite(blend) ? LiquidDockPhysics.Clamp01(blend) : 0;
        var safeScale = double.IsFinite(scale) && scale > 0 ? scale : 1;
        var safeEdge = double.IsFinite(edgeMix) ? LiquidDockPhysics.Clamp01(edgeMix) : 1;
        var floatMix = 1 - safeEdge;
        var safeTime = double.IsFinite(timeSeconds) ? timeSeconds : 0;
        var safeHoverStrength = double.IsFinite(hoverStrength) ? LiquidDockPhysics.Clamp01(hoverStrength) : 0;
        // Keep the crest inside the desktop host's 8-DIP region padding.
        var topAmplitude = (kind switch
        {
            DockIdleAnimationKind.Ripples => RippleAmplitudeDip,
            DockIdleAnimationKind.BreathingTide => TideAmplitudeDip,
            _ => TopAmplitudeDip
        }) * Math.Min(safeScale, 1);

        if (safeBlend <= 0.0001)
        {
            for (var i = 0; i < topCount; i++) destTop[i] = sourceTop[i];
            for (var i = 0; i < bottomCount; i++) destBottom[i] = sourceBottom[i];
            return;
        }

        var liquid = kind == DockIdleAnimationKind.Liquid;
        var leftBreath = liquid ? Math.Sin(safeTime * 0.43) * FlankBreathingDip * safeScale * safeBlend * floatMix : 0;
        var rightBreath = liquid ? Math.Sin(safeTime * 0.61 + 0.9) * FlankBreathingDip * safeScale * safeBlend * floatMix : 0;
        var ripple = kind == DockIdleAnimationKind.Ripples
            ? new LiquidDockIdleRipple(safeTime, LiquidDockIdleRipple.GetOrigin(rippleIndex)) : default;
        var tide = kind == DockIdleAnimationKind.BreathingTide ? LiquidDockIdleTide.TemporalEnvelope(safeTime) : 0;
        var hoverSigma = 110 * safeScale;
        var invTwoSigmaSq = hoverSigma > 0 ? 1.0 / (2.0 * hoverSigma * hoverSigma) : 0;
        var hasHoverCenter = hoverAttenuationCenterX is { } hcx && double.IsFinite(hcx) && safeHoverStrength > 0.001;
        var hoverX = hoverAttenuationCenterX ?? 0;

        var topDenom = topCount > 1 ? (double)(topCount - 1) : 1.0;
        for (var i = 0; i < topCount; i++)
        {
            var p = sourceTop[i];
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y))
            {
                destTop[i] = p;
                continue;
            }

            var t = i / topDenom;
            var u = t * 2 - 1;
            var edgePin = LiquidDockGeometry.PinFactor(u);
            var floatEnv = CapEnvelope(t, LiquidDockGeometry.TopCapFraction);
            var envelope = LiquidDockPhysics.Lerp(floatEnv, edgePin, safeEdge);

            var localAtten = 1.0;
            if (hasHoverCenter)
            {
                var dx = p.X - hoverX;
                var gauss = Math.Exp(-(dx * dx) * invTwoSigmaSq);
                localAtten = 1.0 - safeHoverStrength * gauss * (1.0 - HoverMinAttenuation);
            }

            var sample = kind switch
            {
                DockIdleAnimationKind.Liquid => EvaluateComposite(u, safeTime),
                DockIdleAnimationKind.Ripples => ripple.Evaluate(u),
                DockIdleAnimationKind.BreathingTide => LiquidDockIdleTide.EvaluateWithEnvelope(u, tide),
                _ => 0
            };
            if (sample == 0 && !liquid)
            {
                destTop[i] = p;
                continue;
            }
            var offsetY = sample * topAmplitude * safeBlend * envelope * localAtten;
            var breathX = LiquidDockPhysics.Lerp(leftBreath, rightBreath, t) * (1.0 - 0.35 * Math.Abs(u));
            var outY = p.Y - offsetY;
            if (double.IsFinite(stageHeight) && outY > stageHeight)
                outY = stageHeight;
            destTop[i] = new LiquidDockPoint(p.X + breathX, outY);
        }

        var bottomDenom = bottomCount > 1 ? (double)(bottomCount - 1) : 1.0;
        for (var i = 0; i < bottomCount; i++)
        {
            var p = sourceBottom[i];
            if (!liquid || !double.IsFinite(p.X) || !double.IsFinite(p.Y))
            {
                destBottom[i] = p;
                continue;
            }

            if (safeEdge >= 0.9999)
            {
                var flushY = double.IsFinite(stageHeight) ? stageHeight : p.Y;
                destBottom[i] = new LiquidDockPoint(p.X, flushY);
                continue;
            }

            var t = i / bottomDenom;
            // Bottom points typically run right-to-left (1 -> 0); map breath horizontally.
            var horizT = 1.0 - t;
            var u = horizT * 2 - 1;
            var floatEnv = CapEnvelope(t, LiquidDockGeometry.BottomCapFraction);
            var bottomWave = -EvaluateComposite(u, safeTime * 0.85 + 1.9) * BottomAmplitudeDip * safeScale * safeBlend * floatEnv * floatMix;
            var breathX = LiquidDockPhysics.Lerp(leftBreath, rightBreath, horizT) * (1.0 - 0.35 * Math.Abs(u));
            var outY = p.Y + bottomWave;
            if (double.IsFinite(stageHeight) && outY > stageHeight)
                outY = stageHeight;
            destBottom[i] = new LiquidDockPoint(p.X + breathX, outY);
        }
    }

    private static double CapEnvelope(double t, double capFraction)
    {
        if (capFraction <= 0) return 1;
        if (t <= capFraction)
        {
            var x = LiquidDockPhysics.Clamp01(t / capFraction);
            return x * x * (3 - 2 * x);
        }
        if (t >= 1 - capFraction)
        {
            var x = LiquidDockPhysics.Clamp01((1 - t) / capFraction);
            return x * x * (3 - 2 * x);
        }
        return 1;
    }
}
