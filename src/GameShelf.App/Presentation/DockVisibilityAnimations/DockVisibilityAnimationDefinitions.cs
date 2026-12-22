using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Convenience base for visibility-animation definitions. Implementations must be pure
/// (no WPF mutation, clocks or retained state); add a concrete derived class in its own
/// file under this namespace with a parameterless constructor and
/// <see cref="DockVisibilityAnimationCatalog"/> discovers it automatically.
/// </summary>
public abstract class DockVisibilityAnimationDefinitionBase : IDockVisibilityAnimationDefinition
{
    public abstract DockVisibilityAnimationKind Kind { get; }
    public abstract string DisplayName { get; }
    public virtual string Description => string.Empty;
    public abstract TimeSpan NominalDuration { get; }
    public virtual TimeSpan NominalDisappearDuration => NominalDuration;
    public virtual bool UsesStagger => false;
    public virtual bool UsesTrayLayer => false;
    public virtual bool UsesAmbientLayer => false;
    /// <summary>
    /// Conservative default (1.0 = settled only). Styles may override to a lower value only
    /// when every layer is visually settled inside the resting interactive band at that progress.
    /// </summary>
    public virtual double EarlyInputProgressThreshold => 1.0;

    public abstract DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context);

    /// <summary>
    /// Per-icon override in icon-local coordinates. The default is the identity visible frame,
    /// not a copy of the whole-dock frame; per-icon effects target each icon's separate
    /// VisibilityItemHost layer without touching hover magnification or launch transforms.
    /// </summary>
    public virtual DockVisibilityFrame GetItemFrame(double progress, int itemIndex, int itemCount,
        DockVisibilityAnimationContext context) => DockVisibilityFrame.Visible;

    /// <summary>
    /// Tray-only override targeting the tray visibility host independently of icons.
    /// Default is identity (<see cref="DockVisibilityTrayFrame.Visible"/>).
    /// </summary>
    public virtual DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context) =>
        DockVisibilityTrayFrame.Visible;

    /// <summary>
    /// Timed shared Aurora/Liquid ambient override. Must return
    /// <see cref="DockVisibilityAmbientFrame.None"/> at progress 0 and 1.
    /// </summary>
    public virtual DockVisibilityAmbientFrame GetAmbientFrame(double progress, DockVisibilityAnimationContext context) =>
        DockVisibilityAmbientFrame.None;

    protected static double Clamp01(double value) => DockVisibilityMath.Clamp01(value);

    protected static double Lerp(double from, double to, double t) => DockVisibilityMath.SafeLerp(from, to, t);

    protected static double Remap01(double progress, double start, double end)
    {
        var p = Clamp01(progress);
        if (end <= start) return p >= end ? 1 : 0;
        return Clamp01((p - start) / (end - start));
    }

    protected static double SmoothStep(double t) => DockVisibilityMath.SmoothStep(t);

    protected static double EaseOutQuad(double t)
    {
        t = Clamp01(t);
        return 1 - (1 - t) * (1 - t);
    }

    protected static double EaseOutCubic(double t)
    {
        t = Clamp01(t);
        var inv = 1 - t;
        return 1 - inv * inv * inv;
    }

    protected static double EaseOutQuart(double t)
    {
        t = Clamp01(t);
        var inv = 1 - t;
        var sq = inv * inv;
        return 1 - sq * sq;
    }

    protected static double EaseInCubic(double t)
    {
        t = Clamp01(t);
        return t * t * t;
    }

    protected static double EaseInOutCubic(double t)
    {
        t = Clamp01(t);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    protected static double EaseOutBack(double t, double overshoot = 1.25)
    {
        t = Clamp01(t);
        var c3 = overshoot + 1;
        var inverse = t - 1;
        return 1 + c3 * inverse * inverse * inverse + overshoot * inverse * inverse;
    }

    /// <summary>
    /// Pure analytical damped spring returning exact 0 at progress 0 and exact 1 at progress 1.
    /// Fully deterministic and reversible along the normalized timeline.
    /// </summary>
    protected static double DampedSpring(double progress, double frequency = 2.5, double damping = 5.5)
    {
        var p = Clamp01(progress);
        if (p <= 0) return 0;
        if (p >= 1) return 1;
        var freq = Math.Max(0.5, DockVisibilityMath.FiniteOr(frequency, 2.5));
        var damp = Math.Max(0.5, DockVisibilityMath.FiniteOr(damping, 5.5));
        var raw = 1 - Math.Exp(-damp * p) * Math.Cos(freq * Math.PI * p);
        var endResidual = Math.Exp(-damp) * Math.Cos(freq * Math.PI);
        return raw + endResidual * p * p;
    }

    /// <summary>
    /// Maps normalized progress [0,1] into an individual item's staggered progress [0,1].
    /// Returns 0 for all items at progress 0 and 1 for all items at progress 1.
    /// </summary>
    protected static double StaggeredProgress(
        double progress,
        int itemIndex,
        int itemCount,
        double staggerSpan = 0.42,
        bool fromCenter = false)
    {
        var p = Clamp01(progress);
        if (p <= 0) return 0;
        if (p >= 1) return 1;
        if (itemCount <= 1) return p;

        var span = Math.Clamp(DockVisibilityMath.FiniteOr(staggerSpan, 0.42), 0, 0.85);
        var idx = Math.Clamp(itemIndex, 0, itemCount - 1);
        double order;
        if (fromCenter)
        {
            var center = (itemCount - 1) / 2.0;
            var maxDistance = Math.Max(0.5, center);
            order = Math.Clamp(Math.Abs(idx - center) / maxDistance, 0, 1);
        }
        else
        {
            order = idx / (double)(itemCount - 1);
        }

        var start = order * span;
        var window = Math.Max(0.05, 1 - span);
        return Clamp01((p - start) / window);
    }

    /// <summary>
    /// Smooth bell envelope peaking at 1 near <paramref name="peakAt"/> and returning exact 0
    /// at both endpoints (0 and 1). Ideal for mid-transition ambient glows, blur and sheen.
    /// </summary>
    protected static double BellCurve(double progress, double peakAt = 0.45)
    {
        var p = Clamp01(progress);
        if (p <= 0 || p >= 1) return 0;
        var peak = Math.Clamp(DockVisibilityMath.FiniteOr(peakAt, 0.45), 0.05, 0.95);
        return p <= peak ? SmoothStep(p / peak) : SmoothStep((1 - p) / (1 - peak));
    }

    /// <summary>Sharp horizontal reveal clip expanding symmetrically from the horizontal center.</summary>
    protected static Rect? CenterHorizontalClip(Rect bounds, double widthFraction)
    {
        if (!DockVisibilityMath.IsFiniteRect(bounds) || bounds.Width <= 0 || bounds.Height <= 0) return null;
        var fraction = Clamp01(widthFraction);
        if (fraction >= 0.9999) return null;
        var width = bounds.Width * fraction;
        var left = bounds.Left + (bounds.Width - width) / 2;
        return new Rect(left, bounds.Top, width, bounds.Height);
    }

    /// <summary>Sharp vertical reveal clip expanding symmetrically from the vertical center.</summary>
    protected static Rect? CenterVerticalClip(Rect bounds, double heightFraction)
    {
        if (!DockVisibilityMath.IsFiniteRect(bounds) || bounds.Width <= 0 || bounds.Height <= 0) return null;
        var fraction = Clamp01(heightFraction);
        if (fraction >= 0.9999) return null;
        var height = bounds.Height * fraction;
        var top = bounds.Top + (bounds.Height - height) / 2;
        return new Rect(bounds.Left, top, bounds.Width, height);
    }

    /// <summary>Sharp bottom-up reveal clip expanding upward from the bottom baseline.</summary>
    protected static Rect? BottomUpClip(Rect bounds, double heightFraction)
    {
        if (!DockVisibilityMath.IsFiniteRect(bounds) || bounds.Width <= 0 || bounds.Height <= 0) return null;
        var fraction = Clamp01(heightFraction);
        if (fraction >= 0.9999) return null;
        var height = bounds.Height * fraction;
        return new Rect(bounds.Left, bounds.Bottom - height, bounds.Width, height);
    }
}

/// <summary>
/// Initial implemented Glide effect: the dock glides up from below its resting baseline
/// while fading in. Reversing (disappearance with Reverse Appearance or same-kind
/// disappearance) replays this exact timeline from 1 back toward 0.
/// </summary>
public sealed class GlideVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.Glide;
    public override string DisplayName => "Glide";
    public override string Description => "The dock slides smoothly up into place and tucks downward when hiding.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(280);
    public override TimeSpan NominalDisappearDuration => TimeSpan.FromMilliseconds(230);
    // At progress 0.90, EaseOutCubic(0.90) = 0.999 (< 0.2 DIP residual travel, well inside 8-DIP region padding),
    // opacity is 0.99, and no clip/tray/item/ambient overhang exists.
    public override double EarlyInputProgressThreshold => 0.90;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityFrame.Visible;
        var slide = SlideDistance(context);
        if (p <= 0)
            return new DockVisibilityFrame(0, 0, 1, 1, 0,
                context.Direction == DockVisibilityDirection.Disappear ? slide * 0.85 : slide, null);

        if (context.Direction == DockVisibilityDirection.Disappear)
        {
            // Intentional smooth downward tuck (no stalling then slamming).
            var u = 1 - p;
            var drop = EaseInCubic(u) * slide * 0.85;
            var hideOpacity = 1 - SmoothStep(Remap01(u, 0.15, 0.95));
            return new DockVisibilityFrame(p, Clamp01(hideOpacity), 1, 1, 0, drop, null);
        }

        // Appearance: smooth upward glide and fade in.
        var eased = EaseOutCubic(p);
        var opacity = EaseOutQuad(p);
        var translateY = (1 - eased) * slide;
        return new DockVisibilityFrame(p, Clamp01(opacity), 1, 1, 0, translateY, null);
    }

    private static double SlideDistance(DockVisibilityAnimationContext context)
    {
        var height = context.Geometry.LayoutBounds.Height;
        if (!double.IsFinite(height) || height <= 0) height = 160;
        var nominal = Math.Max(28, height * 0.55);
        return nominal * context.Spec.EffectiveIntensity;
    }
}

/// <summary>
/// Strict no-op visibility style: no animated frames and no rendering hook; the dock
/// changes directly between hidden and visible endpoints.
/// </summary>
public sealed class NoneVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.None;
    public override string DisplayName => "None";
    public override string Description => "No visibility animation.";
    public override TimeSpan NominalDuration => TimeSpan.Zero;
    public override double EarlyInputProgressThreshold => 0;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context) =>
        progress >= 1 - DockVisibilityMath.Epsilon ? DockVisibilityFrame.Visible : DockVisibilityFrame.Hidden;
}

/// <summary>Stable handles for the built-in definitions; the catalog discovers all defined kinds.</summary>
internal static class DockVisibilityAnimationDefinitions
{
    public static DockVisibilityAnimationDefinitionBase Glide { get; } = new GlideVisibilityAnimation();
    public static DockVisibilityAnimationDefinitionBase None { get; } = new NoneVisibilityAnimation();
}
