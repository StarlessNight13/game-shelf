using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Cascade visibility effect: icons rise into place in a quick left-to-right
/// staggered sequence over a gentle whole-dock fade. Pure function of normalized
/// progress so Reverse Appearance replays the exact timeline backward. Icons only
/// translate and fade (scale stays 1) so artwork and text remain crisp; movement
/// scales with the dock geometry and configured intensity.
/// </summary>
public sealed class CascadeVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    private const double StaggerSpan = 0.44;
    private const double FallbackDockHeight = 160;

    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.Cascade;
    public override string DisplayName => "Cascade";
    public override string Description => "Icons appear in a quick staggered sequence.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(360);
    public override bool UsesStagger => true;
    public override double EarlyInputProgressThreshold => 0.92;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        return new DockVisibilityFrame(p, EaseOutQuart(p), 1, 1, 0, 0, null);
    }

    public override DockVisibilityFrame GetItemFrame(double progress, int itemIndex, int itemCount,
        DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        var local = StaggeredProgress(p, itemIndex, itemCount, StaggerSpan, fromCenter: false);
        if (local <= 0) return DockVisibilityFrame.Hidden with { Progress = p };
        if (local >= 1) return DockVisibilityFrame.Visible with { Progress = p };

        var rise = EaseOutCubic(local);
        var opacity = EaseOutQuad(Clamp01(local / 0.7));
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
