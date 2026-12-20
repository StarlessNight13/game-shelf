using System.Windows;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Aurora Formation visibility style (500–700 ms nominal): bounded, palette-matched RGB
/// lighting rises from the taskbar and converges into the Dock's actual configured tray
/// background while icons emerge cleanly from the center outward, then the ambient glow
/// fades completely to zero. Reuses the shared <see cref="AuroraPaletteResolver"/> and
/// <see cref="AuroraMorphMath"/> pipeline through <see cref="DockVisibilityAmbientKind.AuroraGlow"/>
/// with pure, reversible, allocation-free frame evaluation. Outer and per-icon layers stay
/// strictly at 1:1 scale so icon artwork and text remain sharp; deformation stays on the
/// tray and ambient layers only.
/// </summary>
public sealed class AuroraFormationVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.AuroraFormation;
    public override string DisplayName => "Aurora Formation";
    public override string Description => "Soft aurora light rises, converges into the dock background as icons emerge, then fades away.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(620);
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

        // Keep outer scale strictly 1:1 so icons and text never soften from outer scaling.
        if (p <= 0)
            return new DockVisibilityFrame(0, 0, 1, 1, 0, travel, null);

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
        var startScaleX = Math.Min(0.92, Lerp(0.80, 0.66, amp) + (connected ? 0.06 : 0.0));
        var startScaleY = Lerp(0.72, 0.50, amp);
        var startTranslateY = AuroraMorphMath.DissolveTranslateDip(ResolveDockHeight(context))
            * (connected ? 0.12 : 0.25);

        if (p <= 0)
        {
            return new DockVisibilityTrayFrame(
                new DockVisibilityFrame(0, 0, startScaleX, startScaleY, 0, startTranslateY, null));
        }

        // The tray background materializes out of the rising aurora glow, preserving
        // its actual configured brush, border, and Connected/Separated corner radii.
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

        // Soft atmospheric transition blur applies strictly to TrayVisibilityHost (never
        // to icons or text) and stays disabled in high contrast or below full GPU tier.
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
        var startTranslateY = Lerp(8.0, 15.0, amp);

        // Icons emerge with crisp 1:1 scale (opacity + Y rise only) so artwork and text stay sharp.
        if (p <= 0)
            return new DockVisibilityFrame(0, 0, 1, 1, 0, startTranslateY, null);

        var window = Remap01(p, 0.24, 0.94);
        var itemT = StaggeredProgress(window, itemIndex, itemCount, staggerSpan: 0.34, fromCenter: true);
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

        var riseEnvelope = EaseOutCubic(Remap01(p, 0.0, 0.38));
        var fadeEnvelope = 1.0 - EaseInOutCubic(Remap01(p, 0.48, 0.98));
        var envelope = Clamp01(riseEnvelope * fadeEnvelope);
        if (envelope <= 0.0005) return DockVisibilityAmbientFrame.None;

        var amp = AuroraMorphMath.DeformationScale(context.Intensity);
        var dockHeight = ResolveDockHeight(context);
        var travel = AuroraMorphMath.DissolveTranslateDip(dockHeight) * 0.75;
        var peakOpacity = context.HighContrast ? 0.46 : Lerp(0.62, 0.90, amp);
        var opacity = Clamp01(envelope * peakOpacity);

        // Soft RGB light expands upward from the taskbar horizon, converges into the tray
        // footprint, and recedes smoothly as the configured background takes over.
        var expandX = EaseOutCubic(Remap01(p, 0.0, 0.50));
        var settleX = SmoothStep(Remap01(p, 0.55, 1.0));
        var scaleX = Lerp(Lerp(0.58 - 0.10 * amp, 1.04 + 0.04 * amp, expandX), 0.92, settleX);

        var expandY = EaseOutCubic(Remap01(p, 0.0, 0.46));
        var settleY = SmoothStep(Remap01(p, 0.52, 1.0));
        var scaleY = Lerp(Lerp(0.32, 1.05 + 0.10 * amp, expandY), 0.62, settleY);

        var translateY = Lerp(travel, 0.0, EaseOutCubic(Remap01(p, 0.0, 0.52)));
        var phase = p * (0.42 + 0.24 * amp);
        var baseGlow = Math.Clamp(
            Math.Max(UserSettings.DefaultDockAuroraGlowHeight, dockHeight * 0.58),
            UserSettings.MinimumDockAuroraGlowHeight,
            UserSettings.MaximumDockAuroraGlowHeight);
        var glowHeight = Math.Clamp(
            baseGlow * Lerp(0.84, 1.16, amp),
            UserSettings.MinimumDockAuroraGlowHeight,
            UserSettings.MaximumDockAuroraGlowHeight);

        return new DockVisibilityAmbientFrame(
            DockVisibilityAmbientKind.AuroraGlow,
            opacity,
            scaleX,
            scaleY,
            translateY,
            phase,
            glowHeight);
    }

    private static double ResolveDockHeight(DockVisibilityAnimationContext context)
    {
        var height = context.Geometry.LayoutBounds.Height;
        return double.IsFinite(height) && height > 0 ? height : 160.0;
    }
}
