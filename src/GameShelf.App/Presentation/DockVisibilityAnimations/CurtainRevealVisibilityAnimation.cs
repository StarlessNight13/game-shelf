using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Curtain Reveal visibility style: a bottom-anchored clip lifts upward across the full
/// dock width while fading in gently. Disappearance closes smoothly downward with a light
/// drift and late fade so nothing double-fades or disappears abruptly.
/// </summary>
public sealed class CurtainRevealVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.CurtainReveal;
    public override string DisplayName => "Curtain Reveal";
    public override string Description => "The dock reveals upward from its bottom edge and lowers smoothly when hiding.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(320);
    public override TimeSpan NominalDisappearDuration => TimeSpan.FromMilliseconds(250);
    public override bool UsesStagger => false;
    public override bool UsesTrayLayer => false;
    public override double EarlyInputProgressThreshold => 0.9;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        var bounds = ClipBounds(context);
        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            var u = 1 - p;
            var fraction = Clamp01(1 - EaseInCubic(u));
            var hideClip = !bounds.IsEmpty ? BottomUpClip(bounds, fraction) : null;
            var driftY = u * u * 6.0 * context.Intensity;
            var hideOpacity = 1 - SmoothStep(Remap01(u, 0.40, 1.0));
            return new DockVisibilityFrame(p, Clamp01(hideOpacity), 1, 1, 0, driftY, hideClip);
        }

        Rect? clip = null;
        if (!bounds.IsEmpty)
        {
            var smooth = SmoothStep(p);
            var exponent = 1.35 - 0.35 * context.Spec.EffectiveIntensity;
            var fraction = smooth <= 0 ? 0 : Math.Pow(smooth, Math.Clamp(exponent, 0.5, 1.5));
            clip = BottomUpClip(bounds, Clamp01(fraction));
        }

        var opacity = Clamp01(EaseOutQuad(p));
        return new DockVisibilityFrame(p, opacity, 1, 1, 0, 0, clip);
    }

    public override DockVisibilityFrame GetItemFrame(double progress, int itemIndex, int itemCount,
        DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;
        if (context.Direction == DockVisibilityDirection.Disappear)
            return DockVisibilityFrame.Visible;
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
        if (context.Direction == DockVisibilityDirection.Disappear)
            return DockVisibilityTrayFrame.Visible;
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
