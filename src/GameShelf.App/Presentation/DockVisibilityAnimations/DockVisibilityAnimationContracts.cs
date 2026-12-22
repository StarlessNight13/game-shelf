using System.Windows;
using System.Windows.Controls;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>Direction of a dock visibility transition.</summary>
public enum DockVisibilityDirection
{
    Appear = 0,
    Disappear = 1
}

/// <summary>
/// Why a transition completed. Cancelled/Retargeted mean a newer request or policy
/// took over; the controller does not restore or snap to the old end state in those
/// cases (unless the new request itself resolves to an endpoint).
/// </summary>
public enum DockVisibilityAnimationCompletion
{
    Finished = 0,
    Cancelled = 1,
    Retargeted = 2
}

/// <summary>Mutable controller state exposed for tests/hosting diagnostics.</summary>
public enum DockVisibilityAnimationState
{
    IdleVisible = 0,
    IdleHidden = 1,
    AnimatingAppear = 2,
    AnimatingDisappear = 3,
    /// <summary>
    /// An in-flight transition was frozen at a partial frame (CancelKeepCurrentFrame).
    /// No rendering hook remains subscribed, input stays suppressed, and the next request
    /// continues from the retained frame.
    /// </summary>
    IdleIntermediate = 4
}

/// <summary>Ambient/morph overlay style rendered by the shared visibility ambient layer.</summary>
public enum DockVisibilityAmbientKind
{
    None = 0,
    AuroraGlow = 1,
    LiquidBlobs = 2
}

/// <summary>Shared finite math and geometry helpers used across visibility contracts and appliers.</summary>
internal static class DockVisibilityMath
{
    public const double Epsilon = 0.0001;

    public static double Clamp01(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;

    public static double FiniteOr(double value, double fallback) =>
        double.IsFinite(value) ? value : fallback;

    public static bool Near(double left, double right) =>
        Math.Abs(FiniteOr(left, 0) - FiniteOr(right, 0)) < Epsilon;

    public static double SafeLerp(double from, double to, double t)
    {
        if (!double.IsFinite(from)) from = 0;
        if (!double.IsFinite(to)) to = from;
        t = Clamp01(t);
        return from + (to - from) * t;
    }

    public static double SmoothStep(double t)
    {
        t = Clamp01(t);
        return t * t * (3 - 2 * t);
    }

    public static bool IsFiniteRect(Rect rect) =>
        double.IsFinite(rect.X) && double.IsFinite(rect.Y)
        && double.IsFinite(rect.Width) && double.IsFinite(rect.Height)
        && rect.Width >= 0 && rect.Height >= 0;

    public static bool RectNear(Rect left, Rect right) =>
        Near(left.X, right.X) && Near(left.Y, right.Y)
        && Near(left.Width, right.Width) && Near(left.Height, right.Height);

    public static Rect? LerpClip(Rect? from, Rect? to, double t, Rect? unclippedClipBounds)
    {
        if (from is null && to is null) return null;
        if (t <= 0) return from;
        if (t >= 1) return to;

        var a = from ?? unclippedClipBounds;
        var b = to ?? unclippedClipBounds;
        if (a is null && b is null) return null;
        if (a is null) return to;
        if (b is null) return from;

        var rectA = IsFiniteRect(a.Value) ? a.Value : b.Value;
        var rectB = IsFiniteRect(b.Value) ? b.Value : rectA;
        if (!IsFiniteRect(rectA) || !IsFiniteRect(rectB)) return null;
        if (RectNear(rectA, rectB)) return rectA;

        return new Rect(
            SafeLerp(rectA.X, rectB.X, t),
            SafeLerp(rectA.Y, rectB.Y, t),
            Math.Max(0, SafeLerp(rectA.Width, rectB.Width, t)),
            Math.Max(0, SafeLerp(rectA.Height, rectB.Height, t)));
    }
}

/// <summary>
/// Immutable, WPF-free settings snapshot consumed by the visibility animation controller.
/// Normalization clamps values; invalid persisted values degrade to safe defaults.
/// </summary>
public sealed record DockVisibilityAnimationSpec
{
    public DockVisibilityAnimationKind AppearanceKind { get; init; } = DockVisibilityAnimationKind.Unfold;
    /// <summary>null means "Reverse Appearance" (same kind/timeline as Appearance, played backward).</summary>
    public DockVisibilityAnimationKind? DisappearanceKind { get; init; }
    public double SpeedPercent { get; init; } = UserSettings.DefaultDockVisibilityAnimationSpeedPercent;
    public double IntensityPercent { get; init; } = UserSettings.DefaultDockVisibilityAnimationIntensityPercent;
    public bool RespectReducedMotion { get; init; } = true;

    public static DockVisibilityAnimationSpec Default { get; } = new();

    public double EffectiveSpeed => Math.Clamp(double.IsFinite(SpeedPercent) ? SpeedPercent / 100d : 1d, 0.5, 2.0);
    public double EffectiveIntensity => Math.Clamp(double.IsFinite(IntensityPercent) ? IntensityPercent / 100d : 1d, 0.5, 1.5);

    public DockVisibilityAnimationKind ResolvedDisappearanceKind => DisappearanceKind ?? AppearanceKind;
    public bool IsReverseDisappearance => DisappearanceKind is null || DisappearanceKind.Value == AppearanceKind;

    public static DockVisibilityAnimationSpec From(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Normalize(new DockVisibilityAnimationSpec
        {
            AppearanceKind = settings.DockAppearanceAnimation,
            DisappearanceKind = settings.DockDisappearanceAnimation,
            SpeedPercent = settings.DockVisibilityAnimationSpeedPercent,
            IntensityPercent = settings.DockVisibilityAnimationIntensityPercent,
            RespectReducedMotion = settings.DockRespectReducedMotion
        });
    }

    public static DockVisibilityAnimationSpec Normalize(DockVisibilityAnimationSpec? spec)
    {
        spec ??= Default;
        return new DockVisibilityAnimationSpec
        {
            AppearanceKind = Enum.IsDefined(spec.AppearanceKind) ? spec.AppearanceKind : Default.AppearanceKind,
            DisappearanceKind = spec.DisappearanceKind is { } d && Enum.IsDefined(d) ? d : null,
            SpeedPercent = Clamp(spec.SpeedPercent,
                UserSettings.MinimumDockVisibilityAnimationSpeedPercent,
                UserSettings.MaximumDockVisibilityAnimationSpeedPercent,
                UserSettings.DefaultDockVisibilityAnimationSpeedPercent),
            IntensityPercent = Clamp(spec.IntensityPercent,
                UserSettings.MinimumDockVisibilityAnimationIntensityPercent,
                UserSettings.MaximumDockVisibilityAnimationIntensityPercent,
                UserSettings.DefaultDockVisibilityAnimationIntensityPercent),
            RespectReducedMotion = spec.RespectReducedMotion
        };
    }

    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

/// <summary>
/// One frame of a visibility animation, in normalized 0..1 progress space.
/// Progress 0 is the fully hidden state and progress 1 the fully visible state.
/// Opacity/scale/translate/skew/rotation/clip describe the complete visual state so
/// definitions stay pure functions of progress and remain exactly reversible.
/// </summary>
public readonly record struct DockVisibilityFrame(
    double Progress,
    double Opacity,
    double ScaleX,
    double ScaleY,
    double TranslateX,
    double TranslateY,
    /// <summary>Optional sharp or rounded clip rect in the target's local coordinates; null means no clip.</summary>
    Rect? Clip)
{
    /// <summary>Optional skew in degrees (X axis), applied around the target transform origin.</summary>
    public double SkewX { get; init; }
    /// <summary>Optional skew in degrees (Y axis), applied around the target transform origin.</summary>
    public double SkewY { get; init; }
    /// <summary>Optional clockwise rotation in degrees around the target transform origin.</summary>
    public double Rotation { get; init; }
    /// <summary>Optional X corner radius for <see cref="Clip"/> (0 = sharp rectangle clip).</summary>
    public double ClipRadiusX { get; init; }
    /// <summary>Optional Y corner radius for <see cref="Clip"/> (0 = sharp rectangle clip).</summary>
    public double ClipRadiusY { get; init; }

    public static DockVisibilityFrame Visible { get; } = new(1, 1, 1, 1, 0, 0, null);
    public static DockVisibilityFrame Hidden { get; } = new(0, 0, 1, 1, 0, 0, null);

    /// <summary>True when the frame draws the target exactly as its resting visible appearance.</summary>
    public bool IsVisibleIdentity =>
        DockVisibilityMath.Near(Progress, 1) && HasIdentityVisual;

    /// <summary>True when the visual properties (ignoring progress bookkeeping) are identity.</summary>
    public bool HasIdentityVisual =>
        DockVisibilityMath.Near(Opacity, 1)
        && DockVisibilityMath.Near(ScaleX, 1)
        && DockVisibilityMath.Near(ScaleY, 1)
        && DockVisibilityMath.Near(TranslateX, 0)
        && DockVisibilityMath.Near(TranslateY, 0)
        && DockVisibilityMath.Near(SkewX, 0)
        && DockVisibilityMath.Near(SkewY, 0)
        && DockVisibilityMath.Near(Rotation, 0)
        && Clip is null;

    /// <summary>
    /// Compares only the rendered visual properties (not <see cref="Progress"/>).
    /// Used to avoid duplicate target writes and to decide whether an interrupted
    /// transition needs a blend from the captured frame.
    /// </summary>
    public bool VisualEquals(in DockVisibilityFrame other)
    {
        if (!DockVisibilityMath.Near(Opacity, other.Opacity)
            || !DockVisibilityMath.Near(ScaleX, other.ScaleX)
            || !DockVisibilityMath.Near(ScaleY, other.ScaleY)
            || !DockVisibilityMath.Near(TranslateX, other.TranslateX)
            || !DockVisibilityMath.Near(TranslateY, other.TranslateY)
            || !DockVisibilityMath.Near(SkewX, other.SkewX)
            || !DockVisibilityMath.Near(SkewY, other.SkewY)
            || !DockVisibilityMath.Near(Rotation, other.Rotation))
            return false;
        if (Clip is null || other.Clip is null) return Clip is null && other.Clip is null;
        return DockVisibilityMath.RectNear(Clip.Value, other.Clip.Value)
            && DockVisibilityMath.Near(ClipRadiusX, other.ClipRadiusX)
            && DockVisibilityMath.Near(ClipRadiusY, other.ClipRadiusY);
    }

    public static DockVisibilityFrame Lerp(in DockVisibilityFrame from, in DockVisibilityFrame to, double t) =>
        Lerp(from, to, t, unclippedClipBounds: null);

    /// <summary>
    /// Linear blend between two frames. When <paramref name="unclippedClipBounds"/> is supplied,
    /// a null clip is treated as that full rect while <paramref name="t"/> is strictly between 0 and 1
    /// so transitioning to/from a clip stays continuous and cleanly unclips at t = 1.
    /// </summary>
    public static DockVisibilityFrame Lerp(in DockVisibilityFrame from, in DockVisibilityFrame to, double t,
        Rect? unclippedClipBounds)
    {
        t = DockVisibilityMath.Clamp01(t);
        if (t <= 0) return from;
        if (t >= 1) return to;

        var clip = DockVisibilityMath.LerpClip(from.Clip, to.Clip, t, unclippedClipBounds);
        var fromRx = from.Clip is null ? 0 : Math.Max(0, DockVisibilityMath.FiniteOr(from.ClipRadiusX, 0));
        var toRx = to.Clip is null ? 0 : Math.Max(0, DockVisibilityMath.FiniteOr(to.ClipRadiusX, 0));
        var fromRy = from.Clip is null ? 0 : Math.Max(0, DockVisibilityMath.FiniteOr(from.ClipRadiusY, 0));
        var toRy = to.Clip is null ? 0 : Math.Max(0, DockVisibilityMath.FiniteOr(to.ClipRadiusY, 0));

        return new DockVisibilityFrame(
            DockVisibilityMath.SafeLerp(from.Progress, to.Progress, t),
            DockVisibilityMath.SafeLerp(from.Opacity, to.Opacity, t),
            DockVisibilityMath.SafeLerp(from.ScaleX, to.ScaleX, t),
            DockVisibilityMath.SafeLerp(from.ScaleY, to.ScaleY, t),
            DockVisibilityMath.SafeLerp(from.TranslateX, to.TranslateX, t),
            DockVisibilityMath.SafeLerp(from.TranslateY, to.TranslateY, t),
            clip)
        {
            SkewX = DockVisibilityMath.SafeLerp(from.SkewX, to.SkewX, t),
            SkewY = DockVisibilityMath.SafeLerp(from.SkewY, to.SkewY, t),
            Rotation = DockVisibilityMath.SafeLerp(from.Rotation, to.Rotation, t),
            ClipRadiusX = clip is null ? 0 : DockVisibilityMath.SafeLerp(fromRx, toRx, t),
            ClipRadiusY = clip is null ? 0 : DockVisibilityMath.SafeLerp(fromRy, toRy, t)
        };
    }
}

/// <summary>
/// Pure tray-only visibility frame applied to the Dock tray host independently of icons
/// (so tray scale, opacity, sharp clip, soft blur and specular sheen never blur icon artwork/text).
/// </summary>
public readonly record struct DockVisibilityTrayFrame(
    DockVisibilityFrame Transform,
    double SoftBlurRadius = 0,
    double SheenOpacity = 0,
    double SheenOffset = 0.5)
{
    public static DockVisibilityTrayFrame Visible { get; } = new(DockVisibilityFrame.Visible);
    public static DockVisibilityTrayFrame Hidden { get; } = new(DockVisibilityFrame.Hidden);

    public bool HasIdentityVisual =>
        Transform.HasIdentityVisual
        && DockVisibilityMath.FiniteOr(SoftBlurRadius, 0) <= 0.05
        && DockVisibilityMath.FiniteOr(SheenOpacity, 0) <= 0.001;

    public bool VisualEquals(in DockVisibilityTrayFrame other) =>
        Transform.VisualEquals(other.Transform)
        && DockVisibilityMath.Near(SoftBlurRadius, other.SoftBlurRadius)
        && DockVisibilityMath.Near(SheenOpacity, other.SheenOpacity)
        && (DockVisibilityMath.FiniteOr(SheenOpacity, 0) <= 0.001
            || DockVisibilityMath.Near(SheenOffset, other.SheenOffset));

    public static DockVisibilityTrayFrame Lerp(
        in DockVisibilityTrayFrame from,
        in DockVisibilityTrayFrame to,
        double t,
        Rect? unclippedClipBounds = null)
    {
        t = DockVisibilityMath.Clamp01(t);
        if (t <= 0) return from;
        if (t >= 1) return to;

        return new DockVisibilityTrayFrame(
            DockVisibilityFrame.Lerp(from.Transform, to.Transform, t, unclippedClipBounds),
            Math.Clamp(DockVisibilityMath.SafeLerp(from.SoftBlurRadius, to.SoftBlurRadius, t), 0, 24),
            DockVisibilityMath.Clamp01(DockVisibilityMath.SafeLerp(from.SheenOpacity, to.SheenOpacity, t)),
            DockVisibilityMath.SafeLerp(from.SheenOffset, to.SheenOffset, t));
    }
}

/// <summary>
/// Pure timed ambient/morph light frame driven by the visibility controller using shared
/// Aurora palette and blob math (without interfering with Aurora launch sessions or clocks).
/// </summary>
public readonly record struct DockVisibilityAmbientFrame(
    DockVisibilityAmbientKind Kind,
    double Opacity,
    double ScaleX,
    double ScaleY,
    double TranslateY,
    double Phase,
    double GlowHeightDip)
{
    public static DockVisibilityAmbientFrame None { get; } =
        new(DockVisibilityAmbientKind.None, 0, 1, 1, 0, 0, UserSettings.DefaultDockAuroraGlowHeight);

    public bool IsInactive =>
        Kind == DockVisibilityAmbientKind.None
        || !double.IsFinite(Opacity)
        || Opacity <= 0.0005;

    public bool VisualEquals(in DockVisibilityAmbientFrame other)
    {
        if (IsInactive && other.IsInactive) return true;
        return Kind == other.Kind
            && DockVisibilityMath.Near(Opacity, other.Opacity)
            && DockVisibilityMath.Near(ScaleX, other.ScaleX)
            && DockVisibilityMath.Near(ScaleY, other.ScaleY)
            && DockVisibilityMath.Near(TranslateY, other.TranslateY)
            && DockVisibilityMath.Near(Phase, other.Phase)
            && DockVisibilityMath.Near(GlowHeightDip, other.GlowHeightDip);
    }

    public static DockVisibilityAmbientFrame Lerp(
        in DockVisibilityAmbientFrame source,
        in DockVisibilityAmbientFrame to,
        double t)
    {
        if (source.IsInactive && to.IsInactive) return None;
        t = DockVisibilityMath.Clamp01(t);
        if (t <= 0) return source;
        if (t >= 1) return to;

        if (source.IsInactive)
        {
            return to with { Opacity = DockVisibilityMath.SafeLerp(0, to.Opacity, t) };
        }
        if (to.IsInactive)
        {
            return source with { Opacity = DockVisibilityMath.SafeLerp(source.Opacity, 0, t) };
        }
        if (source.Kind != to.Kind)
        {
            // Cross-fade through zero at midpoint so switching between AuroraGlow and LiquidBlobs never pops.
            if (t < 0.5)
                return source with { Opacity = DockVisibilityMath.SafeLerp(source.Opacity, 0, t * 2) };
            return to with { Opacity = DockVisibilityMath.SafeLerp(0, to.Opacity, (t - 0.5) * 2) };
        }

        return new DockVisibilityAmbientFrame(
            to.Kind,
            DockVisibilityMath.Clamp01(DockVisibilityMath.SafeLerp(source.Opacity, to.Opacity, t)),
            DockVisibilityMath.SafeLerp(source.ScaleX, to.ScaleX, t),
            DockVisibilityMath.SafeLerp(source.ScaleY, to.ScaleY, t),
            DockVisibilityMath.SafeLerp(source.TranslateY, to.TranslateY, t),
            DockVisibilityMath.SafeLerp(source.Phase, to.Phase, t),
            Math.Clamp(DockVisibilityMath.SafeLerp(source.GlowHeightDip, to.GlowHeightDip, t), 20, 220));
    }
}

/// <summary>
/// Geometry snapshot used by effects and by hosting. All values are in the target element's
/// local DIP coordinates unless stated otherwise. <see cref="LayoutBounds"/> is the target's
/// layout box (the bottom-centre anchor for visibility transforms);
/// <see cref="VisibleContentBounds"/> is the actual untransformed content envelope.
/// </summary>
public readonly record struct DockVisibilityGeometrySnapshot(
    Rect LayoutBounds,
    Rect VisibleContentBounds,
    DockStyle Style)
{
    /// <summary>Optional tray-local bounds (0,0,width,height) or target-local tray rect for tray-layer clips.</summary>
    public Rect? TrayBounds { get; init; }

    public bool IsEmpty => LayoutBounds.Width <= 0 || LayoutBounds.Height <= 0;
    public Point BottomCenterAnchor => new(LayoutBounds.Left + LayoutBounds.Width / 2, LayoutBounds.Bottom);

    /// <summary>Local bounds (origin 0,0) of the tray layer when available, else local-origin fallback size.</summary>
    public Rect EffectiveTrayBounds
    {
        get
        {
            if (TrayBounds is { } tray && DockVisibilityMath.IsFiniteRect(tray) && tray.Width > 0 && tray.Height > 0)
                return new Rect(0, 0, tray.Width, tray.Height);
            if (DockVisibilityMath.IsFiniteRect(VisibleContentBounds)
                && VisibleContentBounds.Width > 0 && VisibleContentBounds.Height > 0)
                return new Rect(0, 0, VisibleContentBounds.Width, VisibleContentBounds.Height);
            if (DockVisibilityMath.IsFiniteRect(LayoutBounds)
                && LayoutBounds.Width > 0 && LayoutBounds.Height > 0)
                return new Rect(0, 0, LayoutBounds.Width, LayoutBounds.Height);
            return Rect.Empty;
        }
    }
}

/// <summary>
/// Optional scene layer bindings supplied to <see cref="DockVisibilityAnimationController"/>
/// by the live Dock or Settings preview so tray, per-icon and ambient tracks apply automatically.
/// All fields are optional: callers with only an outer scene target can omit this entirely.
/// </summary>
public sealed class DockVisibilitySceneTargets
{
    /// <summary>Tray-only host element (for example DockView's TrayVisibilityHost).</summary>
    public FrameworkElement? TrayTarget { get; init; }

    /// <summary>
    /// Returns the realized per-icon visibility host elements in visual left-to-right order
    /// (for example each icon button's VisibilityItemHost inside DockIconTemplate).
    /// </summary>
    public Func<IReadOnlyList<FrameworkElement>>? ItemTargetsProvider { get; init; }

    /// <summary>Dedicated click-through host panel for timed visibility Aurora/Liquid ambient visuals.</summary>
    public Panel? AmbientHost { get; init; }

    /// <summary>Optional provider for the current Aurora palette/appearance spec reused by ambient frames.</summary>
    public Func<DockLaunchAnimationSpec>? AuroraSpecProvider { get; init; }

    /// <summary>Optional provider returning the tray's actual current corner radii (for Connected vs Separate sheen).</summary>
    public Func<CornerRadius>? TrayCornerRadiusProvider { get; init; }

    /// <summary>Optional predicate returning true when tray specular sheen should be suppressed (e.g. Transparent tray or High Contrast).</summary>
    public Func<bool>? SuppressTraySheenProvider { get; init; }

    /// <summary>Actual surface silhouette in tray-local coordinates; bounds anchor the sheen sweep.</summary>
    public Func<System.Windows.Media.Geometry?>? TraySheenGeometryProvider { get; init; }

    /// <summary>True when running inside the Settings preview illustration.</summary>
    public bool IsPreview { get; init; }
}

/// <summary>Context passed to effect definitions. Effects must treat it as read-only.</summary>
public sealed class DockVisibilityAnimationContext
{
    public DockVisibilityAnimationContext(
        DockVisibilityAnimationKind kind,
        DockVisibilityDirection direction,
        DockVisibilityAnimationSpec spec,
        DockVisibilityGeometrySnapshot geometry,
        bool isPreview)
    {
        Kind = kind;
        Direction = direction;
        Spec = spec;
        Geometry = geometry;
        IsPreview = isPreview;
    }

    public DockVisibilityAnimationKind Kind { get; }
    public DockVisibilityDirection Direction { get; }
    public DockVisibilityAnimationSpec Spec { get; }
    public DockVisibilityGeometrySnapshot Geometry { get; }
    public bool IsPreview { get; }
    public bool HighContrast { get; init; }
    public bool LiquidMorphAvailable { get; init; } = true;

    public bool IsReverseTimeline => Direction == DockVisibilityDirection.Disappear && Spec.IsReverseDisappearance;
    public double Intensity => Spec.EffectiveIntensity;
    public double Speed => Spec.EffectiveSpeed;

    /// <summary>Nominal duration scaled by speed (higher speed = shorter).</summary>
    public TimeSpan ScaleDuration(TimeSpan nominal)
    {
        if (nominal <= TimeSpan.Zero) return TimeSpan.Zero;
        var speed = Spec.EffectiveSpeed;
        var seconds = nominal.TotalSeconds / speed;
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 0.05, 10.0));
    }

    internal DockVisibilityAnimationContext WithLiveState(
        DockVisibilityGeometrySnapshot geometry,
        bool highContrast,
        bool liquidMorphAvailable) =>
        Geometry.Equals(geometry) && HighContrast == highContrast && LiquidMorphAvailable == liquidMorphAvailable
            ? this
            : new DockVisibilityAnimationContext(Kind, Direction, Spec, geometry, IsPreview)
            {
                HighContrast = highContrast,
                LiquidMorphAvailable = liquidMorphAvailable
            };
}

/// <summary>
/// Pure visibility-animation definition contract. For a given context, <see cref="GetFrame"/>,
/// <see cref="GetItemFrame"/>, <see cref="GetTrayFrame"/> and <see cref="GetAmbientFrame"/>
/// must depend only on normalized progress (0 hidden, 1 visible); appearance and disappearance
/// replay the same frame function along the normalized timeline, with disappearance running
/// progress from 1 down to 0 (or reversed mid-flight by the controller). Implementations must
/// not mutate WPF elements, start clocks or hold mutable per-run state.
///
/// New styles belong in their own file under this namespace deriving from
/// <see cref="DockVisibilityAnimationDefinitionBase"/> with a parameterless constructor:
/// <see cref="DockVisibilityAnimationCatalog"/> discovers them automatically without editing
/// the catalog or controller.
/// </summary>
public interface IDockVisibilityAnimationDefinition
{
    DockVisibilityAnimationKind Kind { get; }
    /// <summary>Display name for settings UI/diagnostics.</summary>
    string DisplayName { get; }
    /// <summary>Short user-facing description; empty if the catalog/settings helper owns copy.</summary>
    string Description { get; }
    /// <summary>Nominal appearance duration at 100% speed.</summary>
    TimeSpan NominalDuration { get; }
    /// <summary>Nominal disappearance duration at 100% speed.</summary>
    TimeSpan NominalDisappearDuration { get; }
    /// <summary>True when the effect varies per icon (stagger/delay/individual motion).</summary>
    bool UsesStagger { get; }
    /// <summary>True when the effect drives tray-only scale, opacity, clip or soft effect.</summary>
    bool UsesTrayLayer { get; }
    /// <summary>True when the effect drives timed shared Aurora/Liquid ambient visuals.</summary>
    bool UsesAmbientLayer { get; }
    /// <summary>
    /// Normalized appear progress (clamped to [0.5, 1.0]) at which icons are settled enough
    /// to accept safe early input during appearance. Use 1.0 to wait until full settle.
    /// </summary>
    double EarlyInputProgressThreshold { get; }

    /// <summary>Whole-dock visual frame for normalized progress in [0,1] (0 hidden, 1 visible).</summary>
    DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context);

    /// <summary>
    /// Optional per-icon visual frame in icon-local coordinates. The default is the identity
    /// visible frame, not a duplicate of the whole-dock frame: per-icon effects are applied to
    /// each icon's separate VisibilityItemHost layer, independent of hover magnification and
    /// launch animation transforms.
    /// </summary>
    DockVisibilityFrame GetItemFrame(double progress, int itemIndex, int itemCount,
        DockVisibilityAnimationContext context);

    /// <summary>
    /// Optional tray-only visual frame applied to the tray visibility host without affecting
    /// icon crispness or Tray.Effect shadow ownership. Default is <see cref="DockVisibilityTrayFrame.Visible"/>.
    /// </summary>
    DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context);

    /// <summary>
    /// Optional timed shared Aurora/Liquid ambient frame rendered behind the dock during the
    /// transition. Must return <see cref="DockVisibilityAmbientFrame.None"/> at endpoints 0 and 1.
    /// </summary>
    DockVisibilityAmbientFrame GetAmbientFrame(double progress, DockVisibilityAnimationContext context);
}
