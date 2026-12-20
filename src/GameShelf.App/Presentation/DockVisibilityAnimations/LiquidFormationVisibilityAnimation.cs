using System.Windows;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Liquid Formation visibility style: a cohesive compact shape rises from the taskbar and
/// smoothly morphs into the Dock's actual configured Connected or Separated tray while icons
/// emerge naturally from center outward (no droplets, slime or per-pixel CPU simulation).
/// Reuses the shared <see cref="AuroraMorphMath"/> deformation bounds, GPU tier capability
/// (<see cref="DockVisibilityAnimationContext.LiquidMorphAvailable"/>) and
/// <see cref="DockVisibilityAmbientKind.LiquidBlobs"/> radial-gradient coalescence layer, with
/// a crisp, zero-blur, zero-ambient fallback for lower GPU tiers and Windows High Contrast.
/// Outer and per-icon layers stay strictly at 1:1 scale so icon artwork and text remain sharp;
/// fluid deformation lives on the tray and ambient layers only.
/// </summary>
public sealed class LiquidFormationVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.LiquidFormation;
    public override string DisplayName => "Liquid Formation";
    public override string Description => "A cohesive fluid shape rises from the taskbar and morphs into the dock tray as icons emerge.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(540);
    public override bool UsesStagger => true;
    public override bool UsesTrayLayer => true;
    public override bool UsesAmbientLayer => true;
    public override double EarlyInputProgressThreshold => 1.0;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityFrame.Visible;

        var fallback = UseLightweightFallback(context);
        var amp = AuroraMorphMath.DeformationScale(context.Intensity);
        var connected = context.Geometry.Style == DockStyle.Connected;
        var meltTravel = AuroraMorphMath.MeltTranslateDip(ResolveDockHeight(context), context.Intensity);

        var startTranslateY = connected
            ? meltTravel * (fallback ? 0.16 : 0.22)
            : meltTravel * (fallback ? Lerp(0.45, 0.72, amp) : Lerp(0.65, 0.95, amp));

        // Keep outer scale strictly 1:1 so icons and text stay sharp across every frame.
        if (p <= 0)
            return new DockVisibilityFrame(0, 0, 1, 1, 0, startTranslateY, null);

        var rise = EaseOutCubic(Remap01(p, 0.0, 0.80));
        var opacity = EaseOutQuad(Remap01(p, 0.0, 0.50));
        return new DockVisibilityFrame(
            p,
            opacity,
            1,
            1,
            0,
            Lerp(startTranslateY, 0.0, rise),
            null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityTrayFrame.Visible;

        var fallback = UseLightweightFallback(context);
        var amp = AuroraMorphMath.DeformationScale(context.Intensity);
        var connected = context.Geometry.Style == DockStyle.Connected;
        var dockHeight = ResolveDockHeight(context);
        var meltTravel = AuroraMorphMath.MeltTranslateDip(dockHeight, context.Intensity);

        var startScaleX = ResolveCohesiveBeadScaleX(context, fallback);
        var startScaleY = TrayStartScaleY(context.Intensity, amp, connected, fallback);
        var startTranslateY = connected
            ? meltTravel * (fallback ? 0.04 : 0.08)
            : meltTravel * (fallback ? 0.14 : 0.22);

        if (p <= 0)
        {
            return new DockVisibilityTrayFrame(
                new DockVisibilityFrame(0, 0, startScaleX, startScaleY, 0, startTranslateY, null));
        }

        // Cohesive bead appears quickly from the taskbar, wells upward first, then
        // spreads smoothly into the full Connected or Separated tray width.
        var trayOpacity = SmoothStep(Remap01(p, 0.02, 0.42));
        var riseY = EaseOutCubic(Remap01(p, 0.0, 0.54));
        var spreadX = fallback
            ? EaseOutCubic(Remap01(p, 0.08, 0.80))
            : EaseInOutCubic(Remap01(p, 0.10, 0.72));

        var scaleX = Lerp(startScaleX, 1.0, spreadX);
        var scaleY = Lerp(startScaleY, 1.0, riseY);
        var translateY = Lerp(startTranslateY, 0.0, riseY);

        if (fallback)
        {
            // Distinct lightweight fallback for lower GPU tier or High Contrast: crisp
            // monotonic transform expansion with zero blur, zero sheen, and no overshoot.
            return new DockVisibilityTrayFrame(
                new DockVisibilityFrame(p, trayOpacity, scaleX, scaleY, 0, translateY, null));
        }

        // Subtle volume-preserving poise while the cohesive bead rises and begins spreading,
        // followed by a restrained C1-smooth surface-tension settle at the tray endpoints.
        var poise = BellCurve(Remap01(p, 0.06, 0.56), peakAt: 0.36);
        scaleY += poise * (connected ? 0.025 : 0.040) * (0.55 + 0.45 * amp);

        var settleT = Remap01(p, 0.54, 0.92);
        var settleWave = BellCurve(settleT, peakAt: 0.36);
        var tensionAmp = 0.014 + 0.014 * amp;
        scaleX = Math.Max(0.20, scaleX + settleWave * tensionAmp);
        scaleY = Math.Max(0.20, scaleY - settleWave * tensionAmp * 0.65);

        // Brief coalescence softening strictly on TrayVisibilityHost (never on icons/text),
        // resolving to exact 0 well before settle so tray borders and background stay sharp.
        var softBlur = BellCurve(Remap01(p, 0.04, 0.58), peakAt: 0.34) * Lerp(3.2, 6.4, amp);

        var sheenT = Remap01(p, 0.26, 0.82);
        var sheenOpacity = BellCurve(sheenT, peakAt: 0.44) * (connected ? 0.18 : 0.24);
        var sheenOffset = Lerp(0.18, 0.82, SmoothStep(sheenT));

        return new DockVisibilityTrayFrame(
            new DockVisibilityFrame(p, trayOpacity, scaleX, scaleY, 0, translateY, null),
            softBlur,
            sheenOpacity,
            sheenOffset);
    }

    public override DockVisibilityFrame GetItemFrame(
        double progress,
        int itemIndex,
        int itemCount,
        DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityFrame.Visible;

        var fallback = UseLightweightFallback(context);
        var amp = AuroraMorphMath.DeformationScale(context.Intensity);
        var startTranslateY = fallback ? Lerp(5.0, 9.5, amp) : Lerp(7.0, 13.0, amp);

        // Icons emerge naturally from center outward in lockstep with the expanding tray front,
        // keeping strictly 1:1 scale (opacity + Y rise only) so artwork and text stay sharp.
        if (p <= 0)
            return new DockVisibilityFrame(0, 0, 1, 1, 0, startTranslateY, null);

        var window = Remap01(p, 0.26, 0.94);
        var itemT = StaggeredProgress(window, itemIndex, itemCount, staggerSpan: 0.36, fromCenter: true);
        if (itemT <= 0)
            return new DockVisibilityFrame(p, 0, 1, 1, 0, startTranslateY, null);
        if (itemT >= 1)
            return DockVisibilityFrame.Visible;

        var ease = EaseOutCubic(itemT);
        var opacity = SmoothStep(Remap01(itemT, 0.0, 0.74));
        var translateY = Lerp(startTranslateY, 0.0, ease);
        return new DockVisibilityFrame(p, opacity, 1, 1, 0, translateY, null);
    }

    public override DockVisibilityAmbientFrame GetAmbientFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0 || p >= 1 || UseLightweightFallback(context))
            return DockVisibilityAmbientFrame.None;

        var riseEnvelope = EaseOutCubic(Remap01(p, 0.0, 0.26));
        var fadeEnvelope = 1.0 - EaseInOutCubic(Remap01(p, 0.42, 0.88));
        var envelope = Clamp01(riseEnvelope * fadeEnvelope);
        if (envelope <= 0.0005) return DockVisibilityAmbientFrame.None;

        var amp = AuroraMorphMath.DeformationScale(context.Intensity);
        var connected = context.Geometry.Style == DockStyle.Connected;
        var dockHeight = ResolveDockHeight(context);
        var meltTravel = AuroraMorphMath.MeltTranslateDip(dockHeight, context.Intensity);
        var beadScaleX = ResolveCohesiveBeadScaleX(context, fallback: false);

        var peakOpacity = Lerp(0.56, 0.82, amp);
        var opacity = Clamp01(envelope * peakOpacity);

        // Shared LiquidBlobs radial-gradient coalescence layer starts tightly clustered behind
        // the cohesive taskbar bead, spreads with the morphing tray, and dissolves cleanly.
        var spread = EaseOutCubic(Remap01(p, 0.06, 0.78));
        var scaleX = Lerp(Math.Max(0.28, beadScaleX), 1.02 + 0.04 * amp, spread);

        var riseY = EaseOutCubic(Remap01(p, 0.0, 0.44));
        var recedeY = SmoothStep(Remap01(p, 0.48, 0.88));
        var scaleY = Lerp(Lerp(0.38, 0.94 + 0.08 * amp, riseY), 0.58, recedeY);

        var startY = connected ? meltTravel * 0.22 : meltTravel * 0.78;
        var translateY = Lerp(startY, 0.0, EaseOutCubic(Remap01(p, 0.0, 0.48)));
        var phase = p * (0.32 + 0.18 * amp);
        var glowHeight = Math.Clamp(
            Math.Max(52.0, dockHeight * 0.46) * Lerp(0.86, 1.14, amp),
            UserSettings.MinimumDockAuroraGlowHeight,
            UserSettings.MaximumDockAuroraGlowHeight);

        return new DockVisibilityAmbientFrame(
            DockVisibilityAmbientKind.LiquidBlobs,
            opacity,
            scaleX,
            scaleY,
            translateY,
            phase,
            glowHeight);
    }

    private static bool UseLightweightFallback(DockVisibilityAnimationContext context) =>
        context.HighContrast || !context.LiquidMorphAvailable;

    private static double ResolveDockHeight(DockVisibilityAnimationContext context)
    {
        var height = context.Geometry.LayoutBounds.Height;
        return double.IsFinite(height) && height > 0 ? height : 160.0;
    }

    private static double TrayStartScaleY(double intensity, double amp, bool connected, bool fallback)
    {
        if (fallback)
            return connected ? Lerp(0.68, 0.56, amp) : Lerp(0.74, 0.62, amp);

        // Directly reuse shared AuroraMorphMath.MeltScaleY on the tray-only layer while
        // outer and icon layers remain strictly 1:1.
        var combined = AuroraMorphMath.MeltScaleY(intensity) * (connected ? 0.92 : 1.0);
        return Math.Clamp(combined, 0.28, 0.68);
    }

    private static double ResolveCohesiveBeadScaleX(DockVisibilityAnimationContext context, bool fallback)
    {
        var minScale = fallback ? 0.34 : 0.24;
        var maxScale = fallback ? 0.62 : 0.54;
        var defaultScale = fallback ? 0.46 : 0.36;

        var tray = context.Geometry.EffectiveTrayBounds;
        if (!DockVisibilityMath.IsFiniteRect(tray) || tray.Width <= 0 || tray.Height <= 0)
            return defaultScale;

        // Proportional bead width based on tray aspect ratio, clamped safely between constant
        // bounds so narrow 1–3 icon trays and extreme finite dimensions never invert min/max.
        var multiplier = fallback ? 2.0 : 1.65;
        var proportionalScale = (tray.Height * multiplier) / tray.Width;
        return double.IsFinite(proportionalScale)
            ? Math.Clamp(proportionalScale, minScale, maxScale)
            : defaultScale;
    }
}
