using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Bloom appearance style: the tray grows outward on both axes (uniform scale around its
/// bottom-centre origin) with a gentle ease and a short specular sheen, while icons emerge
/// with staggered opacity and a small vertical offset. Scale is confined to the tray/decor
/// layer so crisp icon artwork and text are never stretched; the shared host fade covers
/// the whole scene. Pure function of progress for seamless disappearance/reversal.
/// </summary>
public sealed class BloomVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    private const double StaggerSpan = 0.45;
    private const double TrayGrowthBase = 0.24;
    private const double SheenBaseOpacity = 0.28;

    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.Bloom;
    public override string DisplayName => "Bloom";
    public override string Description => "The dock gently blooms into place.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(320);
    public override bool UsesStagger => true;
    public override bool UsesTrayLayer => true;
    public override double EarlyInputProgressThreshold => 0.95;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        // Host fade only; scale belongs to the tray/decor layer so nothing stretches icons.
        var opacity = Clamp01(EaseOutQuad(p));
        return new DockVisibilityFrame(p, opacity, 1, 1, 0, 0, null);
    }

    public override DockVisibilityFrame GetItemFrame(double progress, int itemIndex, int itemCount,
        DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        var local = StaggeredProgress(p, itemIndex, itemCount, StaggerSpan, fromCenter: true);
        if (local <= 0) return DockVisibilityFrame.Hidden with { Progress = p };
        if (local >= 1) return DockVisibilityFrame.Visible with { Progress = p };

        var eased = EaseOutCubic(local);
        var opacity = Clamp01(EaseOutQuad(local));
        var translateY = (1 - eased) * ItemRise(context);
        return new DockVisibilityFrame(p, opacity, 1, 1, 0, translateY, null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityTrayFrame.Hidden;
        if (p >= 1) return DockVisibilityTrayFrame.Visible;

        var intensity = context.Spec.EffectiveIntensity;
        var growth = Math.Clamp(TrayGrowthBase * intensity, 0.08, 0.42);
        var scale = Lerp(1 - growth, 1, SmoothStep(p));
        scale = double.IsFinite(scale) && scale > 0.01 ? scale : 1;

        // Uniform X/Y growth expands radially around the bottom-centre tray anchor while
        // preserving tray proportions. Opacity ramps in fast so the host fade is not doubled.
        var opacity = Clamp01(SmoothStep(Remap01(p, 0, 0.14)));
        var transform = new DockVisibilityFrame(p, opacity, scale, scale, 0, 0, null);
        var sheenOpacity = context.HighContrast
            ? 0
            : Clamp01(SheenBaseOpacity * intensity * BellCurve(p, 0.42));
        var sheenOffset = Lerp(0.18, 0.82, p);
        return new DockVisibilityTrayFrame(transform, 0, sheenOpacity, sheenOffset);
    }

    private static double ItemRise(DockVisibilityAnimationContext context)
    {
        var height = context.Geometry.LayoutBounds.Height;
        if (!double.IsFinite(height) || height <= 0) height = context.Geometry.VisibleContentBounds.Height;
        if (!double.IsFinite(height) || height <= 0) height = 96;
        var rise = Math.Clamp(height * 0.04, 3, 8);
        return rise * context.Spec.EffectiveIntensity;
    }
}
