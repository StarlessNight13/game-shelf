using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Curtain Reveal appearance style: a bottom-anchored clip lifts upward across the full
/// dock width while the whole host fades in gently. No scale, translation, rotation or
/// per-icon transform is applied, so the dock anchor, DPI-scaled DIP geometry and icon/tray
/// proportions are preserved. Pure function of progress for reversible sampling.
/// </summary>
public sealed class CurtainRevealVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.CurtainReveal;
    public override string DisplayName => "Curtain Reveal";
    public override string Description => "The dock reveals upward from its bottom edge with a clip.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(320);
    public override bool UsesStagger => false;
    public override bool UsesTrayLayer => false;
    public override double EarlyInputProgressThreshold => 0.9;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        Rect? clip = null;
        var bounds = ClipBounds(context);
        if (!bounds.IsEmpty)
        {
            // SmoothStep gives a soft lift-off/settle; intensity slightly changes the curve
            // slope while keeping exact endpoints. Clamp protects against any numeric drift.
            var smooth = SmoothStep(p);
            var exponent = 1.35 - 0.35 * context.Spec.EffectiveIntensity;
            var fraction = smooth <= 0 ? 0 : Math.Pow(smooth, Math.Clamp(exponent, 0.5, 1.5));
            clip = BottomUpClip(bounds, Clamp01(fraction));
        }

        var opacity = Clamp01(EaseOutQuad(p));
        // Identity transform only: the bottom-anchored clip reveals without stretching.
        return new DockVisibilityFrame(p, opacity, 1, 1, 0, 0, clip);
    }

    public override DockVisibilityFrame GetItemFrame(double progress, int itemIndex, int itemCount,
        DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;
        // No per-icon transform: icons stay at their exact geometry and are revealed by the
        // host clip. A quick continuous opacity ramp keeps the layer's own endpoints exact.
        var opacity = Clamp01(SmoothStep(Remap01(p, 0, 0.12)));
        return opacity >= 1
            ? DockVisibilityFrame.Visible
            : new DockVisibilityFrame(p, opacity, 1, 1, 0, 0, null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityTrayFrame.Hidden;
        if (p >= 1) return DockVisibilityTrayFrame.Visible;
        // No tray transform or clip: the tray is revealed by the host clip without scaling.
        var opacity = Clamp01(SmoothStep(Remap01(p, 0, 0.12)));
        return opacity >= 1
            ? DockVisibilityTrayFrame.Visible
            : new DockVisibilityTrayFrame(new DockVisibilityFrame(p, opacity, 1, 1, 0, 0, null));
    }

    private static Rect ClipBounds(DockVisibilityAnimationContext context)
    {
        var bounds = context.Geometry.LayoutBounds;
        if (DockVisibilityMath.IsFiniteRect(bounds) && bounds.Width > 0 && bounds.Height > 0)
            return bounds;
        bounds = context.Geometry.VisibleContentBounds;
        if (DockVisibilityMath.IsFiniteRect(bounds) && bounds.Width > 0 && bounds.Height > 0)
            return bounds;
        return Rect.Empty;
    }
}
