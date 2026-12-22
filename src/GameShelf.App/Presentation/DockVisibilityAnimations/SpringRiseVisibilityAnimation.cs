using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Spring Rise: the dock rises from below its baseline (toward the taskbar), fading in
/// while an underdamped analytic spring supplies a subtle, bounded overshoot and settle.
/// Disappearance uses a brief anticipation lift followed by a weighted gravity drop with
/// no backward spring wobble.
/// </summary>
public sealed class SpringRiseVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.SpringRise;
    public override string DisplayName => "Spring Rise";
    public override string Description => "The dock rises with a light spring settle and drops cleanly away when hiding.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(420);
    public override TimeSpan NominalDisappearDuration => TimeSpan.FromMilliseconds(280);

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityFrame.Visible;

        var travel = RiseTravel(context);
        if (p <= 0)
            return new DockVisibilityFrame(0, 0, 1, 1, 0,
                context.Direction == DockVisibilityDirection.Disappear ? travel * 0.90 : travel, null);

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            var u = 1 - p;
            var intensity = Math.Clamp(context.Intensity, 0.5, 1.5);
            var anticipation = -4.0 * intensity * BellCurve(Remap01(u, 0, 0.22), peakAt: 0.5);
            var drop = EaseInCubic(Remap01(u, 0.14, 1.0)) * travel * 0.90;
            var hideOpacity = 1 - SmoothStep(Remap01(u, 0.25, 0.96));
            return new DockVisibilityFrame(p, Clamp01(hideOpacity), 1, 1, 0, anticipation + drop, null);
        }

        // Analytic underdamped spring tuned for ~4% overshoot.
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

        var nominal = Math.Max(44, height * 0.72);
        var trayHeight = context.Geometry.EffectiveTrayBounds.Height;
        if (double.IsFinite(trayHeight) && trayHeight > 0)
            nominal = Math.Max(nominal, trayHeight * 0.85);

        var intensity = Math.Clamp(context.Intensity, 0.5, 1.5);
        return nominal * intensity;
    }
}
