using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Aurora Formation visibility style: bounded, palette-matched RGB lighting rises from
/// the taskbar and converges into the Dock while icons emerge cleanly from the center
/// outward, then the ambient glow fades to zero. Disappearance intentionally awakens the
/// aurora beneath the dock, dissolves icons edges-inward, and softens the dock into light
/// without double-multiplying outer and tray opacities.
/// </summary>
public sealed class AuroraFormationVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.AuroraFormation;
    public override string DisplayName => "Aurora Formation";
    public override string Description => "Soft aurora light rises and converges into the dock, softening it back into light when hiding.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(620);
    public override TimeSpan NominalDisappearDuration => TimeSpan.FromMilliseconds(480);
    public override bool UsesStagger => true;
    public override bool UsesTrayLayer => true;
    public override bool UsesAmbientLayer => true;
    public override double EarlyInputProgressThreshold => 1.0;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityFrame.Visible;

        var amp = AuroraMorphMath.DeformationScale(context.Intensity);
        var travel = AuroraMorphMath.DissolveTranslateDip(ResolveDockHeight(context)) * Lerp(0.45, 0.80, amp);

        if (p <= 0)
            return new DockVisibilityFrame(0, 0, 1, 1, 0,
                context.Direction == DockVisibilityDirection.Disappear ? travel * 0.65 : travel, null);

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            var u = 1 - p;
            var driftT = Remap01(u, 0.12, 0.85);
            var driftY = driftT * driftT * travel * 0.65;
            var hideOpacity = 1 - SmoothStep(Remap01(u, 0.22, 0.78));
            return new DockVisibilityFrame(p, Clamp01(hideOpacity), 1, 1, 0, driftY, null);
        }

        var rise = EaseOutCubic(Remap01(p, 0.0, 0.78));
        var opacity = EaseOutCubic(Remap01(p, 0.0, 0.62));
        return new DockVisibilityFrame(
            p,
            opacity,
            1,
            1,
            0,
            Lerp(travel, 0.0, rise),
            null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityTrayFrame.Visible;

        var amp = AuroraMorphMath.DeformationScale(context.Intensity);
        var connected = context.Geometry.Style == DockStyle.Connected;

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            // Keep tray opacity at 1.0 while outer opacity handles fade-out (zero double-multiply).
            var u = 1 - p;
            var softBlurHide = !context.HighContrast && context.LiquidMorphAvailable
                ? BellCurve(Remap01(u, 0.10, 0.80), peakAt: 0.45) * Lerp(3.0, 6.5, amp)
                : 0.0;
            var sheenHideT = Remap01(u, 0.0, 0.55);
            var sheenHidePeak = context.HighContrast ? 0.14 : connected ? 0.18 : 0.24;
            var sheenHideOpacity = BellCurve(sheenHideT, peakAt: 0.42) * sheenHidePeak;
            var sheenHideOffset = Lerp(0.85, 0.15, SmoothStep(sheenHideT));
            return new DockVisibilityTrayFrame(
                new DockVisibilityFrame(p, 1.0, 1.0, 1.0, 0, 0, null),
                softBlurHide,
                sheenHideOpacity,
                sheenHideOffset);
        }

        var startScaleX = Math.Min(0.92, Lerp(0.80, 0.66, amp) + (connected ? 0.06 : 0.0));
        var startScaleY = Lerp(0.72, 0.50, amp);
        var startTranslateY = AuroraMorphMath.DissolveTranslateDip(ResolveDockHeight(context))
            * (connected ? 0.12 : 0.25);

        if (p <= 0)
        {
            return new DockVisibilityTrayFrame(
                new DockVisibilityFrame(0, 0, startScaleX, startScaleY, 0, startTranslateY, null));
        }

        var trayT = Remap01(p, 0.14, 0.76);
        var trayEase = EaseOutCubic(trayT);
        var trayOpacity = SmoothStep(trayT);
        var transform = new DockVisibilityFrame(
            p,
            trayOpacity,
            Lerp(startScaleX, 1.0, trayEase),
            Lerp(startScaleY, 1.0, trayEase),
            0,
            Lerp(startTranslateY, 0.0, trayEase),
            null);

        var softBlur = !context.HighContrast && context.LiquidMorphAvailable
            ? BellCurve(Remap01(p, 0.12, 0.78), peakAt: 0.38) * Lerp(4.0, 8.5, amp)
            : 0.0;

        var sheenT = Remap01(p, 0.22, 0.86);
        var sheenPeak = context.HighContrast ? 0.16 : connected ? 0.20 : 0.28;
        var sheenOpacity = BellCurve(sheenT, peakAt: 0.45) * sheenPeak;
        var sheenOffset = Lerp(0.15, 0.85, SmoothStep(sheenT));

        return new DockVisibilityTrayFrame(transform, softBlur, sheenOpacity, sheenOffset);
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

        var amp = AuroraMorphMath.DeformationScale(context.Intensity);
        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            // Icons dissolve smoothly edges-inward before the dock finishes melting into light.
            var u = 1 - p;
            var center = itemCount <= 1 ? 0 : (itemCount - 1) * 0.5;
            var distNorm = itemCount <= 1 ? 0 : Math.Clamp(Math.Abs(itemIndex - center) / Math.Max(0.5, center), 0, 1);
            var window = Remap01(u, 0.06, 0.56);
            var start = (1.0 - distNorm) * 0.30;
            var itemU = Remap01(window, start, Math.Min(1.0, start + 0.70));
            var hideOpacity = 1 - SmoothStep(Remap01(itemU, 0.0, 0.90));
            var driftY = itemU * itemU * 8.0 * context.Intensity;
            return new DockVisibilityFrame(p, Clamp01(hideOpacity), 1, 1, 0, driftY, null);
        }

        var startTranslateY = Lerp(8.0, 15.0, amp);
        if (p <= 0)
            return new DockVisibilityFrame(0, 0, 1, 1, 0, startTranslateY, null);

        var appearWindow = Remap01(p, 0.24, 0.94);
        var itemT = StaggeredProgress(appearWindow, itemIndex, itemCount, staggerSpan: 0.34, fromCenter: true);
        if (itemT <= 0)
            return new DockVisibilityFrame(p, 0, 1, 1, 0, startTranslateY, null);
        if (itemT >= 1)
            return DockVisibilityFrame.Visible;

        var ease = EaseOutCubic(itemT);
        var opacity = SmoothStep(Remap01(itemT, 0.0, 0.78));
        var translateY = Lerp(startTranslateY, 0.0, ease);
        return new DockVisibilityFrame(p, opacity, 1, 1, 0, translateY, null);
    }

    public override DockVisibilityAmbientFrame GetAmbientFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0 || p >= 1) return DockVisibilityAmbientFrame.None;

        var amp = AuroraMorphMath.DeformationScale(context.Intensity);
        var dockHeight = ResolveDockHeight(context);
        var travel = AuroraMorphMath.DissolveTranslateDip(dockHeight) * 0.75;
        var baseGlow = Math.Clamp(
            Math.Max(UserSettings.DefaultDockAuroraGlowHeight, dockHeight * 0.58),
            UserSettings.MinimumDockAuroraGlowHeight,
            UserSettings.MaximumDockAuroraGlowHeight);
        var glowHeight = Math.Clamp(
            baseGlow * Lerp(0.84, 1.16, amp),
            UserSettings.MinimumDockAuroraGlowHeight,
            UserSettings.MaximumDockAuroraGlowHeight);

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            var u = 1 - p;
            var awaken = EaseOutCubic(Remap01(u, 0.0, 0.34));
            var exhale = 1.0 - EaseInOutCubic(Remap01(u, 0.48, 1.0));
            var hideEnv = Clamp01(awaken * exhale);
            if (hideEnv <= 0.0005) return DockVisibilityAmbientFrame.None;

            var hidePeak = context.HighContrast ? 0.44 : Lerp(0.58, 0.86, amp);
            var hideOpacity = Clamp01(hideEnv * hidePeak);
            var sx = Lerp(0.95, 0.55, EaseInOutCubic(Remap01(u, 0.30, 1.0)));
            var sy = Lerp(Lerp(0.60, 1.04 + 0.08 * amp, awaken), 0.25, SmoothStep(Remap01(u, 0.48, 1.0)));
            var ty = Lerp(0.0, travel, EaseInCubic(Remap01(u, 0.42, 1.0)));
            var hidePhase = (1 - u) * (0.36 + 0.22 * amp);
            return new DockVisibilityAmbientFrame(
                DockVisibilityAmbientKind.AuroraGlow,
                hideOpacity, sx, sy, ty, hidePhase, glowHeight);
        }

        var riseEnvelope = EaseOutCubic(Remap01(p, 0.0, 0.38));
        var fadeEnvelope = 1.0 - EaseInOutCubic(Remap01(p, 0.48, 0.98));
        var envelope = Clamp01(riseEnvelope * fadeEnvelope);
        if (envelope <= 0.0005) return DockVisibilityAmbientFrame.None;

        var peakOpacity = context.HighContrast ? 0.46 : Lerp(0.62, 0.90, amp);
        var opacity = Clamp01(envelope * peakOpacity);

        var expandX = EaseOutCubic(Remap01(p, 0.0, 0.50));
        var settleX = SmoothStep(Remap01(p, 0.55, 1.0));
        var scaleX = Lerp(Lerp(0.58 - 0.10 * amp, 1.04 + 0.04 * amp, expandX), 0.92, settleX);

        var expandY = EaseOutCubic(Remap01(p, 0.0, 0.46));
        var settleY = SmoothStep(Remap01(p, 0.52, 1.0));
        var scaleY = Lerp(Lerp(0.32, 1.05 + 0.10 * amp, expandY), 0.62, settleY);

        var translateY = Lerp(travel, 0.0, EaseOutCubic(Remap01(p, 0.0, 0.52)));
        var phase = p * (0.42 + 0.24 * amp);

        return new DockVisibilityAmbientFrame(
            DockVisibilityAmbientKind.AuroraGlow,
            opacity, scaleX, scaleY, translateY, phase, glowHeight);
    }

    private static double ResolveDockHeight(DockVisibilityAnimationContext context)
    {
        var height = context.Geometry.LayoutBounds.Height;
        return double.IsFinite(height) && height > 0 ? height : 160.0;
    }
}
