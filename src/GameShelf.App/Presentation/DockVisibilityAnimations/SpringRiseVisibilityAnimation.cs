using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Spring Rise: the dock rises from below its baseline (toward the taskbar), fading in
/// while an underdamped analytic spring supplies a subtle, bounded overshoot and settle.
/// Only the whole-dock vertical translation and opacity animate; content scale stays 1
/// so icons and text remain crisp and full-size. The timeline is a pure function of
/// normalized progress, so same-style disappearance replays it backward exactly.
/// </summary>
public sealed class SpringRiseVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.SpringRise;
    public override string DisplayName => "Spring Rise";
    public override string Description => "The dock rises with a light spring settle.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(420);

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityFrame.Visible;

        var travel = RiseTravel(context);
        if (p <= 0) return new DockVisibilityFrame(0, 0, 1, 1, 0, travel, null);

        // Analytic underdamped spring tuned for ~4% overshoot: enough to read as a light
        // settle without rocking the dock. Negative translation after crossing is the
        // brief upward overshoot above the resting baseline.
        var spring = DampedSpring(p, frequency: 2.0, damping: 7.5);
        var translateY = (1 - spring) * travel;
        var opacity = SmoothStep(Remap01(p, 0, 0.42));
        return new DockVisibilityFrame(p, Clamp01(opacity), 1, 1, 0, translateY, null);
    }

    private static double RiseTravel(DockVisibilityAnimationContext context)
    {
        var bounds = context.Geometry.LayoutBounds;
        var height = bounds.Height;
        if (!double.IsFinite(height) || height <= 0) height = 160;

        // Start far enough below the resting baseline to read as rising up from the
        // taskbar, even when the layout box includes title/overlay headroom.
        var nominal = Math.Max(44, height * 0.72);
        var trayHeight = context.Geometry.EffectiveTrayBounds.Height;
        if (double.IsFinite(trayHeight) && trayHeight > 0)
            nominal = Math.Max(nominal, trayHeight * 0.85);

        var intensity = Math.Clamp(context.Intensity, 0.5, 1.5);
        return nominal * intensity;
    }
}
