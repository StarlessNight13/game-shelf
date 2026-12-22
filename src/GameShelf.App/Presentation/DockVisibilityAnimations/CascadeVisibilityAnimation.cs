using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Cascade visibility effect: icons rise into place in a quick left-to-right staggered
/// sequence over a gentle whole-dock fade. Disappearance cascades right-to-left while the
/// dock background stays cohesive and lowers gently once icons recede.
/// </summary>
public sealed class CascadeVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    private const double StaggerSpan = 0.44;
    private const double FallbackDockHeight = 160;

    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.Cascade;
    public override string DisplayName => "Cascade";
    public override string Description => "Icons cascade into place and retract cohesively right to left when hiding.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(360);
    public override TimeSpan NominalDisappearDuration => TimeSpan.FromMilliseconds(300);
    public override bool UsesStagger => true;
    public override double EarlyInputProgressThreshold => 0.92;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            var u = 1 - p;
            var lowerT = Remap01(u, 0.35, 1.0);
            var lowerY = lowerT * lowerT * 10 * context.Intensity;
            var hideOpacity = 1 - SmoothStep(Remap01(u, 0.42, 1.0));
            return new DockVisibilityFrame(p, Clamp01(hideOpacity), 1, 1, 0, lowerY, null);
        }

        return new DockVisibilityFrame(p, EaseOutQuart(p), 1, 1, 0, 0, null);
    }

    public override DockVisibilityFrame GetItemFrame(double progress, int itemIndex, int itemCount,
        DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            // Reverse right-to-left stagger across u = 0 -> 0.72 so background never disappears first.
            var u = 1 - p;
            var reverseIndex = Math.Max(0, itemCount - 1 - itemIndex);
            var local = StaggeredProgress(Remap01(u, 0.0, 0.72), reverseIndex, itemCount, StaggerSpan, fromCenter: false);
            var drop = EaseInCubic(local);
            var hideOpacity = 1 - SmoothStep(Remap01(local, 0.12, 0.92));
            return new DockVisibilityFrame(p, Clamp01(hideOpacity), 1, 1, 0, drop * RiseDistance(context), null);
        }

        var appearLocal = StaggeredProgress(p, itemIndex, itemCount, StaggerSpan, fromCenter: false);
        if (appearLocal <= 0) return DockVisibilityFrame.Hidden with { Progress = p };
        if (appearLocal >= 1) return DockVisibilityFrame.Visible with { Progress = p };

        var rise = EaseOutCubic(appearLocal);
        var opacity = EaseOutQuad(Clamp01(appearLocal / 0.7));
        var translateY = (1 - rise) * RiseDistance(context);
        return new DockVisibilityFrame(p, opacity, 1, 1, 0, translateY, null);
    }

    private static double RiseDistance(DockVisibilityAnimationContext context)
    {
        var height = ResolveDockHeight(context);
        return Math.Clamp(height * 0.22, 10, 48) * context.Intensity;
    }

    private static double ResolveDockHeight(DockVisibilityAnimationContext context)
    {
        var height = context.Geometry.LayoutBounds.Height;
        if (!double.IsFinite(height) || height <= 0)
        {
            var contentHeight = context.Geometry.VisibleContentBounds.Height;
            height = double.IsFinite(contentHeight) && contentHeight > 0 ? contentHeight : FallbackDockHeight;
        }
        return height;
    }
}
