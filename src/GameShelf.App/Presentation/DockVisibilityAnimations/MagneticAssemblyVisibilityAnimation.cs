using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Magnetic Assembly visibility effect (400 ms nominal): the tray material leads in
/// early, then icons are drawn along coordinated, index-symmetric paths that fan in
/// from the lower left/right toward their resting places. Edge icons carry a lateral
/// approach while center icons rise more vertically; all share one subtle analytical
/// damped spring and reach their final local progress together at timeline end.
/// Pure and reversible, with translate/opacity only (no icon/text scaling).
/// </summary>
public sealed class MagneticAssemblyVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    private const double TrayRevealSpan = 0.32;
    private const double EdgeItemStart = 0.10;
    private const double CenterItemStart = 0.22;
    private const double FallbackDockHeight = 160;
    private const double SpringFrequency = 2.0;
    private const double SpringDamping = 6.0;

    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.MagneticAssembly;
    public override string DisplayName => "Magnetic Assembly";
    public override string Description => "Icons drift into place and settle together.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(400);
    public override bool UsesStagger => true;
    public override bool UsesTrayLayer => true;
    public override double EarlyInputProgressThreshold => 0.9;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        return new DockVisibilityFrame(p, EaseOutQuart(p), 1, 1, 0, 0, null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityTrayFrame.Hidden;
        if (p >= 1) return DockVisibilityTrayFrame.Visible;

        var reveal = Remap01(p, 0, TrayRevealSpan);
        if (reveal >= 1)
        {
            // The tray finishes early and stays settled while the icons converge.
            return new DockVisibilityTrayFrame(new DockVisibilityFrame(p, 1, 1, 1, 0, 0, null));
        }

        var opacity = EaseOutQuad(reveal);
        var eased = EaseOutCubic(reveal);
        var translateY = (1 - eased) * TrayRiseDistance(context);
        return new DockVisibilityTrayFrame(new DockVisibilityFrame(p, opacity, 1, 1, 0, translateY, null));
    }

    public override DockVisibilityFrame GetItemFrame(double progress, int itemIndex, int itemCount,
        DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        var count = Math.Max(1, itemCount);
        var index = Math.Clamp(itemIndex, 0, count - 1);
        var center = (count - 1) / 2.0;
        var side = count <= 1 || center <= 0 ? 0 : (index - center) / center;
        var edgeDistance = Math.Abs(side);

        // Edge icons start first and center icons slightly later; every icon's
        // local progress reaches 1 at the same final timeline endpoint.
        var start = EdgeItemStart + (1 - edgeDistance) * (CenterItemStart - EdgeItemStart);
        if (p <= start) return DockVisibilityFrame.Hidden with { Progress = p };

        var local = Clamp01((p - start) / (1 - start));
        if (local >= 1) return DockVisibilityFrame.Visible with { Progress = p };

        var height = ResolveDockHeight(context);
        var intensity = context.Intensity;
        var lateral = Math.Clamp(height * 0.15, 8, 32) * intensity;
        var rise = Math.Clamp(height * 0.18, 10, 42) * intensity;
        var verticalWeight = 0.65 + 0.35 * (1 - side * side);
        var offsetX = side * lateral;
        var offsetY = rise * verticalWeight;

        var spring = DampedSpring(local, SpringFrequency, SpringDamping);
        var residual = 1 - spring;
        var translateX = residual * offsetX;
        var translateY = residual * offsetY;
        var opacity = EaseOutQuad(Clamp01(local / 0.58));
        return new DockVisibilityFrame(p, opacity, 1, 1, translateX, translateY, null);
    }

    private static double TrayRiseDistance(DockVisibilityAnimationContext context)
    {
        var height = ResolveDockHeight(context);
        return Math.Clamp(height * 0.055, 4, 12) * context.Intensity;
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
