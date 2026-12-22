using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Default Dock visibility style: unfolds horizontally outward from the actual center of the
/// dock (using <see cref="DockVisibilityGeometrySnapshot.VisibleContentBounds"/>) spanning the
/// full vertical layout height so headroom never clips the dock. Disappearance folds smoothly
/// inward toward the dock center with outside-in item tuck and a soft late fade.
/// </summary>
public sealed class UnfoldVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    private const double StaggerSpan = 0.42;
    private const double RoundedCornerDip = 16;
    private const double CornerRelaxStart = 0.72;

    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.Unfold;
    public override string DisplayName => "Unfold";
    public override string Description => "The dock unfolds outward from its center with a clean clip reveal and folds back in when hiding.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(300);
    public override TimeSpan NominalDisappearDuration => TimeSpan.FromMilliseconds(250);
    public override bool UsesStagger => true;
    public override bool UsesTrayLayer => true;
    public override double EarlyInputProgressThreshold => 0.9;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityFrame.Hidden;
        if (p >= 1) return DockVisibilityFrame.Visible;

        var layout = ResolveLayoutBounds(context);
        var content = ResolveContentBounds(context, layout);
        var dockCenterX = content.IsEmpty ? 0 : content.Left + content.Width * 0.5;
        var fullHalfSpan = layout.IsEmpty
            ? 0
            : Math.Max(Math.Abs(dockCenterX - layout.Left), Math.Abs(layout.Right - dockCenterX));

        Rect? clip = null;
        var radiusX = 0d;
        var radiusY = 0d;
        double opacity;

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            var u = 1 - p;
            var openFraction = Math.Max(0, 1 - EaseInOutCubic(u));
            if (!layout.IsEmpty && fullHalfSpan > 0)
            {
                var halfW = fullHalfSpan * openFraction;
                var width = halfW * 2;
                if (width > 0)
                {
                    clip = new Rect(dockCenterX - halfW, layout.Top, width, layout.Height);
                    var cornerLimit = Math.Min(width, layout.Height) / 2;
                    var radius = Math.Clamp(Math.Min(RoundedCornerDip, cornerLimit) * SmoothStep(Remap01(u, 0.20, 0.85)), 0, cornerLimit);
                    radiusX = radiusY = radius;
                }
            }
            // Cohesive late fade so the folded center sliver vanishes softly without an abrupt cut.
            opacity = 1 - SmoothStep(Remap01(u, 0.62, 1.0));
        }
        else
        {
            var open = EaseOutCubic(p);
            if (!layout.IsEmpty && fullHalfSpan > 0)
            {
                var halfW = fullHalfSpan * open;
                var width = halfW * 2;
                if (width > 0)
                {
                    clip = new Rect(dockCenterX - halfW, layout.Top, width, layout.Height);
                    var cornerLimit = Math.Min(width, layout.Height) / 2;
                    var baseRadius = Math.Min(RoundedCornerDip, cornerLimit);
                    var relax = SmoothStep(Remap01(open, CornerRelaxStart, 1));
                    var radius = Math.Clamp(baseRadius * (1 - relax), 0, cornerLimit);
                    radiusX = radiusY = radius;
                }
            }
            opacity = SmoothStep(Remap01(p, 0, 0.22));
        }

        return new DockVisibilityFrame(p, Clamp01(opacity), 1, 1, 0, 0, clip)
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

        var center = itemCount <= 1 ? 0 : (itemCount - 1) * 0.5;
        var signFromCenter = itemCount <= 1 || Math.Abs(itemIndex - center) < 0.01
            ? 0
            : Math.Sign(itemIndex - center);
        var maxDist = Math.Max(0.5, center);
        var distNorm = itemCount <= 1 ? 0 : Math.Clamp(Math.Abs(itemIndex - center) / maxDist, 0, 1);

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            // Outside-in fold toward center.
            var u = 1 - p;
            var start = (1 - distNorm) * 0.30;
            var local = Remap01(u, start, Math.Min(1, start + 0.65));
            var tuck = EaseInCubic(local);
            var opacity = 1 - SmoothStep(Remap01(local, 0.15, 0.95));
            var tx = -signFromCenter * tuck * 8 * context.Intensity;
            var ty = tuck * 4 * context.Intensity;
            return new DockVisibilityFrame(p, Clamp01(opacity), 1, 1, tx, ty, null);
        }

        var appearLocal = StaggeredProgress(p, itemIndex, itemCount, StaggerSpan, fromCenter: true);
        if (appearLocal <= 0) return DockVisibilityFrame.Hidden with { Progress = p };
        if (appearLocal >= 1) return DockVisibilityFrame.Visible with { Progress = p };

        var eased = EaseOutCubic(appearLocal);
        var appearOpacity = Clamp01(EaseOutQuad(appearLocal));
        var appearTx = -signFromCenter * (1 - eased) * 8 * context.Intensity;
        var appearTy = (1 - eased) * ItemRise(context);
        return new DockVisibilityFrame(p, appearOpacity, 1, 1, appearTx, appearTy, null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p <= 0) return DockVisibilityTrayFrame.Hidden;
        if (p >= 1) return DockVisibilityTrayFrame.Visible;

        // Subtle uniform vertical settle with zero blur and zero horizontal artwork distortion;
        // opacity stays 1.0 during active frames so outer/tray never double-multiply.
        var scaleY = context.Direction == DockVisibilityDirection.Disappear
            ? Lerp(1.0, 0.96, EaseInCubic(1 - p))
            : Lerp(0.96, 1.0, EaseOutCubic(p));
        var transform = new DockVisibilityFrame(p, 1.0, 1.0, scaleY, 0, 0, null);
        return new DockVisibilityTrayFrame(transform);
    }

    private static double ItemRise(DockVisibilityAnimationContext context)
    {
        var height = context.Geometry.VisibleContentBounds.Height;
        if (!double.IsFinite(height) || height <= 0) height = context.Geometry.LayoutBounds.Height;
        if (!double.IsFinite(height) || height <= 0) height = 96;
        return Math.Clamp(height * 0.05, 4, 8) * context.Intensity;
    }

    private static Rect ResolveLayoutBounds(DockVisibilityAnimationContext context)
    {
        var bounds = context.Geometry.LayoutBounds;
        if (DockVisibilityMath.IsFiniteRect(bounds) && bounds.Width > 0 && bounds.Height > 0)
            return bounds;
        bounds = context.Geometry.VisibleContentBounds;
        if (DockVisibilityMath.IsFiniteRect(bounds) && bounds.Width > 0 && bounds.Height > 0)
            return bounds;
        return Rect.Empty;
    }

    private static Rect ResolveContentBounds(DockVisibilityAnimationContext context, Rect fallback)
    {
        var content = context.Geometry.VisibleContentBounds;
        if (DockVisibilityMath.IsFiniteRect(content) && content.Width > 0 && content.Height > 0)
            return content;
        return fallback;
    }
}
