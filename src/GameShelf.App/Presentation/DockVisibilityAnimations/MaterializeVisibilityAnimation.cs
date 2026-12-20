using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Materialize: the dock fades in with opacity while the tray-only layer subtly scales up
/// from the bottom baseline and a brief, decreasing softening proxy resolves off the tray
/// background. The proxy blur is applied only to the tray-only host (never icon artwork or
/// text) and is gated off for high contrast and non-accelerated render tiers, where the
/// same opacity + tray scale plays as the lightweight crisp fallback. Pure function of
/// normalized progress for exact reversal.
/// </summary>
public sealed class MaterializeVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    private const double BaseTrayScaleReduction = 0.06;
    private const double BaseMaxSoftBlurRadius = 7.0;

    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.Materialize;
    public override string DisplayName => "Materialize";
    public override string Description => "The dock materializes with a subtle scale and fade.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(320);
    public override bool UsesTrayLayer => true;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityFrame.Visible;
        if (p <= 0) return DockVisibilityFrame.Hidden;

        // Whole-dock opacity only: no outer scale/clip, so icons and text stay crisp and
        // unscaled while the tray layer carries the subtle scale/blur effect.
        var opacity = SmoothStep(Remap01(p, 0, 0.85));
        return new DockVisibilityFrame(p, Clamp01(opacity), 1, 1, 0, 0, null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityTrayFrame.Visible;
        if (p <= 0) return DockVisibilityTrayFrame.Hidden;

        var intensity = Math.Clamp(context.Intensity, 0.5, 1.5);

        // Tray-only subtle scale around its bottom anchor (transform origin 0.5,1).
        var scaleProgress = EaseOutCubic(Remap01(p, 0, 0.85));
        var startScale = 1 - BaseTrayScaleReduction * intensity;
        var scale = Lerp(startScale, 1, scaleProgress);

        // Fast opacity ramp avoids double-fading the tray behind the outer opacity fade
        // while still being continuous from the exact hidden endpoint.
        var trayOpacity = SmoothStep(Remap01(p, 0, 0.12));
        var transform = new DockVisibilityFrame(p, Clamp01(trayOpacity), scale, scale, 0, 0, null);

        // Brief decreasing tray-only proxy blur: appears quickly, then sharpens away by
        // mid-timeline. Gated on full WPF GPU acceleration and off in high contrast; the
        // opacity + tray scale path above remains the lightweight fallback.
        var blur = 0d;
        if (context.LiquidMorphAvailable && !context.HighContrast)
        {
            var rise = SmoothStep(Remap01(p, 0, 0.08));
            var fall = 1 - SmoothStep(Remap01(p, 0.08, 0.50));
            blur = BaseMaxSoftBlurRadius * intensity * rise * fall * fall;
        }

        return new DockVisibilityTrayFrame(transform, SoftBlurRadius: Math.Clamp(blur, 0, 24));
    }
}
