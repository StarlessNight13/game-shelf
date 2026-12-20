using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Default Dock appearance style: a small rounded centre clip opens outward while a muted
/// tray-only spring settles onto the resting layout. Icons reveal from the centre outward
/// with staggered opacity and a small vertical offset. The outer host transform stays
/// neutral at all times and per-icon frames never scale, so icon artwork and text are never
/// resampled or distorted; only the tray background layer carries the uniform spring. The
/// host opacity also stays neutral for active frames: the rounded clip plus the tray/item
/// opacity ramps carry the reveal without forcing a whole-scene WPF opacity layer. The
/// clip relaxes to the full layout box with zero corner radius before releasing to no clip,
/// so navigation controls, tray shadow, and all other live geometry appear without a pop.
/// The timeline is a pure function of progress for seamless disappearance/reversal.
/// </summary>
public sealed class UnfoldVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    private const double StaggerSpan = 0.42;
    private const double TraySpringAmount = 0.03;
    private const double SpringFrequency = 1.5;
    private const double SpringDamping = 4.6;
    private const double IntroSpan = 0.16;
    private const double RoundedCornerDip = 16;
    private const double CornerRelaxStart = 0.7;

    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.Unfold;
    public override string DisplayName => "Unfold";
    public override string Description => "The dock reveals from its center with a clip and fade.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(300);
    public override bool UsesStagger => true;
    public override bool UsesTrayLayer => true;
    public override double EarlyInputProgressThreshold => 0.9;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        // Keep the whole-scene opacity neutral on active frames. The shrinking rounded clip
        // already hides everything outside the centre, while the tray and per-icon opacity
        // ramps handle the fade; avoiding outer Opacity < 1 keeps WPF from allocating a
        // full-scene opacity intermediate surface alongside the rounded clip. At 0 the exact
        // Hidden frame is returned and the clip radius/area and item/tray opacity collapse
        // continuously toward zero.
        const double opacity = 1d;

        Rect? clip = null;
        var radiusX = 0d;
        var radiusY = 0d;
        var bounds = ClipBounds(context);
        if (!bounds.IsEmpty)
        {
            // Ease-out keeps the opening centred and monotonic while ending with zero
            // velocity at the full box. The rounded pill-like start relaxes to square corners
            // as the clip approaches full LayoutBounds, so replacing the finite clip with
            // null at 1 never pops nav buttons, tray shadow or corner pixels.
            var open = EaseOutQuad(p);
            var width = bounds.Width * open;
            var height = bounds.Height * open;
            if (width > 0 && height > 0)
            {
                var left = bounds.Left + (bounds.Width - width) / 2;
                var top = bounds.Top + (bounds.Height - height) / 2;
                clip = new Rect(left, top, width, height);
                var cornerLimit = Math.Min(width, height) / 2;
                var baseRadius = Math.Min(RoundedCornerDip, cornerLimit);
                var relax = SmoothStep(Remap01(open, CornerRelaxStart, 1));
                var radius = Math.Clamp(baseRadius * (1 - relax), 0, cornerLimit);
                radiusX = radius;
                radiusY = radius;
            }
        }

        // Outer ScaleX/ScaleY stay exactly 1: clipping does not resample icon/text pixels
        // and the subtle spring lives only on the independent tray layer below.
        return new DockVisibilityFrame(p, opacity, 1, 1, 0, 0, clip)
        {
            ClipRadiusX = radiusX,
            ClipRadiusY = radiusY
        };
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
        // No scale channel on icons: only opacity/offset so icon artwork and text are crisp
        // and their horizontal geometry is never stretched.
        return new DockVisibilityFrame(p, opacity, 1, 1, 0, translateY, null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityTrayFrame.Hidden;
        if (p >= 1) return DockVisibilityTrayFrame.Visible;

        // Tray-only uniform spring around its bottom-centre anchor (aspect ratio preserved;
        // icon/text layers are independent); opacity ramps in quickly while the host owns
        // the main scene fade.
        var scale = SpringScale(p, TraySpringAmount * context.Spec.EffectiveIntensity);
        var opacity = Clamp01(SmoothStep(Remap01(p, 0, 0.12)));
        var transform = new DockVisibilityFrame(p, opacity, scale, scale, 0, 0, null);
        return new DockVisibilityTrayFrame(transform);
    }

    private static double SpringScale(double progress, double amount)
    {
        var spring = DampedSpring(progress, SpringFrequency, SpringDamping);
        // Fade the geometric spring in over the first frames so the hidden endpoint is an
        // exact identity transform as well as zero opacity.
        var intro = SmoothStep(Remap01(progress, 0, IntroSpan));
        var deviation = (1 - spring) * amount * intro;
        var scale = 1 - deviation;
        return double.IsFinite(scale) && scale > 0.01 ? scale : 1;
    }

    private static double ItemRise(DockVisibilityAnimationContext context)
    {
        var height = context.Geometry.LayoutBounds.Height;
        if (!double.IsFinite(height) || height <= 0) height = context.Geometry.VisibleContentBounds.Height;
        if (!double.IsFinite(height) || height <= 0) height = 96;
        var rise = Math.Clamp(height * 0.05, 4, 10);
        return rise * context.Spec.EffectiveIntensity;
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
