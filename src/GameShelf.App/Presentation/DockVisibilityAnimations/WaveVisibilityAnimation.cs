using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Wave visibility effect: a crest travels left-to-right across the row. Each icon
/// reveals as the crest reaches it, rises from below its resting position, and hops
/// through a phased sinusoidal lift before settling. Per-icon motion depends on the
/// shared normalized timeline plus the icon's position (not a fixed per-item timeline
/// duplicate), stays pure/reversible, handles one icon and long rows, and uses only
/// translate/opacity (no icon or text scaling).
/// </summary>
public sealed class WaveVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    private const double StaggerSpan = 0.34;
    private const double FallbackDockHeight = 160;

    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.Wave;
    public override string DisplayName => "Wave";
    public override string Description => "Icons rise in a small wave.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(480);
    public override bool UsesStagger => true;
    public override double EarlyInputProgressThreshold => 0.96;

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

        var reveal = EaseOutQuad(Clamp01(local / 0.36));
        var rise = EaseOutCubic(local);
        var crest = Math.Sin(Math.PI * local);
        var translateY = (1 - rise) * RiseDistance(context) - crest * HopHeight(context);
        return new DockVisibilityFrame(p, reveal, 1, 1, 0, translateY, null);
    }

    private static double RiseDistance(DockVisibilityAnimationContext context)
    {
        var height = ResolveDockHeight(context);
        return Math.Clamp(height * 0.22, 10, 48) * context.Intensity;
    }

    private static double HopHeight(DockVisibilityAnimationContext context)
    {
        var height = ResolveDockHeight(context);
        return Math.Clamp(height * 0.13, 6, 28) * context.Intensity;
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
