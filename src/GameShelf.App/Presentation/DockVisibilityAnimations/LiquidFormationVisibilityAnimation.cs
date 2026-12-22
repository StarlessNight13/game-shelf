using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Redesigned Liquid Formation visibility style: zero blur and zero rainbow Aurora blobs.
/// On the live Liquid Dock, <c>LiquidDockFormationMorph</c> analytically deforms the
/// 128-node surface contour outward from a central droplet on appear and draws it smoothly
/// inward via surface tension on disappear. This definition coordinates cohesive outer
/// fade, a crisp silhouette-clipped specular sheen on the tray layer, and buoyant
/// center-outward (or edges-inward on hide) item motion.
/// </summary>
public sealed class LiquidFormationVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.LiquidFormation;
    public override string DisplayName => "Liquid Formation";
    public override string Description => "The dock forms and retracts with natural surface-tension liquid movement.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(520);
    public override TimeSpan NominalDisappearDuration => TimeSpan.FromMilliseconds(420);
    public override bool UsesStagger => true;
    public override bool UsesTrayLayer => true;
    public override bool UsesAmbientLayer => false;
    public override double EarlyInputProgressThreshold => 1.0;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            // Hold full opacity while the contour visibly retracts inward into a central droplet,
            // then softly absorb downward near the end so nothing vanishes prematurely.
            var u = 1 - p;
            var hideOpacity = 1 - SmoothStep(Remap01(u, 0.68, 1.0));
            return new DockVisibilityFrame(p, Clamp01(hideOpacity), 1, 1, 0, 0, null);
        }

        var opacity = SmoothStep(Remap01(p, 0.0, 0.30));
        return new DockVisibilityFrame(p, Clamp01(opacity), 1, 1, 0, 0, null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityTrayFrame.Hidden;
        if (p >= 1) return DockVisibilityTrayFrame.Visible;

        // Crisp 1:1 scale, zero blur, and a gentle specular liquid sheen clipped to the live silhouette.
        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            var u = 1 - p;
            var sheenT = Remap01(u, 0.10, 0.65);
            var sheenOpacity = context.HighContrast ? 0 : BellCurve(sheenT, peakAt: 0.45) * 0.12;
            var sheenOffset = Lerp(0.82, 0.18, SmoothStep(sheenT));
            return new DockVisibilityTrayFrame(
                new DockVisibilityFrame(p, 1.0, 1.0, 1.0, 0, 0, null),
                SoftBlurRadius: 0,
                SheenOpacity: sheenOpacity,
                SheenOffset: sheenOffset);
        }

        var appearSheenT = Remap01(p, 0.25, 0.85);
        var appearSheenOpacity = context.HighContrast ? 0 : BellCurve(appearSheenT, peakAt: 0.45) * 0.16;
        var appearSheenOffset = Lerp(0.15, 0.85, SmoothStep(appearSheenT));
        return new DockVisibilityTrayFrame(
            new DockVisibilityFrame(p, 1.0, 1.0, 1.0, 0, 0, null),
            SoftBlurRadius: 0,
            SheenOpacity: appearSheenOpacity,
            SheenOffset: appearSheenOffset);
    }

    public override DockVisibilityFrame GetItemFrame(
        double progress,
        int itemIndex,
        int itemCount,
        DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        var center = itemCount <= 1 ? 0 : (itemCount - 1) * 0.5;
        var maxDist = Math.Max(0.5, center);
        var distNorm = itemCount <= 1 ? 0 : Math.Clamp(Math.Abs(itemIndex - center) / maxDist, 0, 1);

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            // Outer items gently submerge first as the liquid surface draws inward.
            var u = 1 - p;
            var window = Remap01(u, 0.0, 0.60);
            var start = (1.0 - distNorm) * 0.34;
            var itemU = Remap01(window, start, Math.Min(1.0, start + 0.66));
            var opacity = 1 - SmoothStep(Remap01(itemU, 0.0, 0.80));
            var driftY = itemU * itemU * 8.0 * context.Intensity;
            var scale = Lerp(1.0, 0.94, SmoothStep(itemU));
            return new DockVisibilityFrame(p, Clamp01(opacity), scale, scale, 0, driftY, null);
        }

        // Center-outward buoyant emergence synced with the flowing liquid front.
        var appearWindow = Remap01(p, 0.18, 0.92);
        var itemT = StaggeredProgress(appearWindow, itemIndex, itemCount, staggerSpan: 0.38, fromCenter: true);
        if (itemT <= 0)
            return DockVisibilityFrame.Hidden with { Progress = p };
        if (itemT >= 1)
            return DockVisibilityFrame.Visible;

        var eased = EaseOutCubic(itemT);
        var appearOpacity = SmoothStep(Remap01(itemT, 0.0, 0.72));
        var riseY = (1 - eased) * 10.0 * context.Intensity;
        var appearScale = Lerp(0.92, 1.0, eased);
        return new DockVisibilityFrame(p, Clamp01(appearOpacity), appearScale, appearScale, 0, riseY, null);
    }
}
