using System.Windows;
using System.Windows.Media;

namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Reference layout constants from the authoritative Shape Morph Dock HTML specification.
/// Shared as neutral defaults so rendering remains decoupled from the numeric physics engine.
/// </summary>
public static class LiquidDockRenderMetrics
{
    public const double StageWidth = 1040.0;
    public const double StageHeight = 280.0;
    public const double FloatingHeight = 74.0;
    public const double FloatingGap = 26.0;
    public const double FloatingBleedBottomWaveFraction = 0.5;
    public const double EdgeBleedHeight = 78.0;
    public const double EdgeFlankWidth = 148.0;
    public const double WaveLiftBleed = 21.0;

    public const double DividerThickness = 1.0;

    public const double TitleFontSize = 11.0;
    public const double MinimumReadableTitleFontSize = 9.0;
    /// <summary>Largest box for a logo at 100% title size; the width grows with a wider cover.</summary>
    public const double LogoMaximumWidth = 120.0;
    public const double LogoMaximumHeight = 40.0;
    public const double TitleBaselineOffset = 10.0;
    public const double TitleHiddenSlideOffset = 4.0;

    public const double RunningPillBleedWidth = 14.0;
    public const double RunningPillHeight = 2.8;
    public const double RunningPillRadius = 1.4;
    public const double RunningPillTopOffset = 4.5;

    public const double BleedVeilOpacity = 0.30;
    public const double BleedScrimHeight = 58.0;
    public const double BleedScrimTopOffset = 52.0;
    public const double BleedScrimOpacity = 0.95;

    public const double OuterCoverCenterInset = 92.0;
    public const double BleedImageHorizontalPadding = 32.0;
    public const double BleedImageVerticalPadding = 68.0;
    public const double BleedWaveScaleBoost = 0.06;
}

/// <summary>
/// Sampled dock contour geometry for one rendered frame. Coordinates live in the logical
/// stage space defined by <see cref="StageWidth"/> × <see cref="StageHeight"/>.
/// Accepts neutral <see cref="IReadOnlyList{T}"/> point sequences so the renderer has no
/// compile-time dependency on any physics or geometry engine type.
/// </summary>
public sealed record LiquidDockContourSnapshot
{
    /// <summary>Upper contour samples ordered from left to right.</summary>
    public required IReadOnlyList<Point> TopContour { get; init; }

    /// <summary>
    /// Lower contour samples. Typically ordered from right to left to match the HTML path;
    /// the geometry builder automatically reverses them if ordered left to right.
    /// </summary>
    public required IReadOnlyList<Point> BottomContour { get; init; }

    /// <summary>
    /// Optional closed silhouette override. When null, the silhouette is stitched cleanly
    /// from <see cref="TopContour"/> and <see cref="BottomContour"/>.
    /// </summary>
    public IReadOnlyList<Point>? FullContour { get; init; }

    /// <summary>
    /// When true (default), renders contours with quadratic midpoint interpolation matching
    /// the HTML SVG path smoothing; when false, connects consecutive samples with segments.
    /// </summary>
    public bool UseSmoothMidpointCurves { get; init; } = true;

    /// <summary>Logical stage width in DIPs.</summary>
    public double StageWidth { get; init; } = LiquidDockRenderMetrics.StageWidth;

    /// <summary>Logical stage height in DIPs.</summary>
    public double StageHeight { get; init; } = LiquidDockRenderMetrics.StageHeight;

    /// <summary>
    /// Baseline Y coordinate of the dock bottom in stage space (for example,
    /// <c>StageHeight - FloatingGap * (1 - EdgeMix)</c>).
    /// </summary>
    public double BottomY { get; init; } = LiquidDockRenderMetrics.StageHeight;
}

/// <summary>
/// Transient per-item transform/opacity/dim override fed from launch or visibility animations
/// into <see cref="LiquidDockRenderer"/> so covers and medallions animate cohesively inside the
/// shared surface.
/// </summary>
public readonly record struct LiquidDockItemEffectState(
    double TranslateX = 0,
    double TranslateY = 0,
    double ScaleX = 1,
    double ScaleY = 1,
    double Opacity = 1,
    double DimFactor = 1)
{
    public static LiquidDockItemEffectState Identity { get; } = new(
        TranslateX: 0, TranslateY: 0, ScaleX: 1, ScaleY: 1, Opacity: 1, DimFactor: 1);

    public bool IsIdentityTransform =>
        Math.Abs(TranslateX) < 0.01
        && Math.Abs(TranslateY) < 0.01
        && Math.Abs(ScaleX - 1.0) < 0.001
        && Math.Abs(ScaleY - 1.0) < 0.001;

    public bool IsIdentity =>
        IsIdentityTransform
        && Math.Abs(Opacity - 1.0) < 0.001
        && Math.Abs(DimFactor - 1.0) < 0.001;
}

/// <summary>
/// Neutral per-item visual descriptor for one dock entry. Never contains launch commands,
/// provider identities, or artwork download instructions. The renderer borrows
/// <see cref="Artwork"/> and never disposes or replaces caller-owned images.
/// </summary>
public sealed record LiquidDockItemRenderState
{
    /// <summary>Opaque display identifier for matching/diagnostics only (never launched).</summary>
    public required string Id { get; init; }

    /// <summary>Display title shown beneath the dock cover when hovered or focused.</summary>
    public required string Title { get; init; }

    /// <summary>
    /// Optional explicit text flow direction for <see cref="Title"/>. When null (default),
    /// direction is derived from the title's first strong bidirectional character so Latin titles
    /// are not inverted solely because the UI culture is RTL.
    /// </summary>
    public FlowDirection? TitleFlowDirection { get; init; }

    /// <summary>Caller-owned artwork image reused across frames without cloning or disposal.</summary>
    public ImageSource? Artwork { get; init; }

    /// <summary>True for a wide hero, which fills the slot's own shape instead of the square used for covers.</summary>
    public bool IsHero { get; init; }

    /// <summary>Optional transparent image drawn in place of <see cref="Title"/>, except in High Contrast.</summary>
    public ImageSource? Logo { get; init; }

    /// <summary>Left edge of this item's horizontal slot in stage space.</summary>
    public required double SlotLeft { get; init; }

    /// <summary>Right edge of this item's horizontal slot in stage space.</summary>
    public required double SlotRight { get; init; }

    /// <summary>Horizontal center of artwork, title, and running pill.</summary>
    public required double CenterX { get; init; }

    /// <summary>
    /// Optional explicit vertical center for the Liquid Bleed artwork. When <see cref="double.NaN"/>,
    /// the renderer centers artwork relative to the dock height and <see cref="LocalWaveLift"/>.
    /// </summary>
    public double BleedImageCenterY { get; init; } = double.NaN;

    /// <summary>
    /// Optional explicit square span (for a hero, the width) for the Liquid Bleed artwork before aspect-fill cropping.
    /// When <see cref="double.NaN"/>, computed from the extended slot width and dock height.
    /// </summary>
    public double BleedImageSpan { get; init; } = double.NaN;

    /// <summary>
    /// Optional subtle zoom multiplier for Liquid Bleed artwork during local wave lift.
    /// Suppressed to <c>1.0</c> when reduced motion is active.
    /// </summary>
    public double BleedImageScale { get; init; } = 1.0;

    /// <summary>Normalized hover/selection amount in <c>[0, 1]</c>.</summary>
    public double HoverProgress { get; init; }

    /// <summary>Position in <c>[0, 1]</c> of the hover light band crossing this cover; see <see cref="SweepOpacity"/>.</summary>
    public double SweepProgress { get; init; } = 1.0;

    /// <summary>Peak opacity of the hover light band, or 0 for none.</summary>
    public double SweepOpacity { get; init; }

    /// <summary>Darkening added to the idle veil while another cover is open.</summary>
    public double ExtraDim { get; init; }

    /// <summary>Normalized title reveal amount in <c>[0, 1]</c>.</summary>
    public double TitleVisibility { get; init; }

    /// <summary>Local upward wave lift in stage DIPs for fallback artwork positioning.</summary>
    public double LocalWaveLift { get; init; }

    /// <summary>True when this game should display its separated running indicator pill and ring.</summary>
    public bool IsRunning { get; init; }

    /// <summary>True when keyboard focus is currently on this item.</summary>
    public bool IsFocused { get; init; }

    /// <summary>Transient per-item launch/visibility transform and opacity state.</summary>
    public LiquidDockItemEffectState Effect { get; init; } = LiquidDockItemEffectState.Identity;

    /// <summary>Slot width clamped to a non-negative finite value.</summary>
    public double SlotWidth => double.IsFinite(SlotLeft) && double.IsFinite(SlotRight)
        ? Math.Max(0.0, SlotRight - SlotLeft)
        : 0.0;
}

/// <summary>
/// Complete immutable frame snapshot consumed by <see cref="LiquidDockRenderer"/>.
/// Crossfade values are supplied by the caller so no internal animation loop runs in the renderer.
/// </summary>
public sealed record LiquidDockRenderSnapshot
{
    /// <summary>Sampled silhouette contour for this frame.</summary>
    public required LiquidDockContourSnapshot Contour { get; init; }

    /// <summary>Ordered dock items from left to right.</summary>
    public required IReadOnlyList<LiquidDockItemRenderState> Items { get; init; }

    /// <summary>
    /// Anchor morph factor in <c>[0, 1]</c>: <c>0</c> is Floating closed capsule,
    /// <c>1</c> is Edge-Connected open upper arc.
    /// </summary>
    public double EdgeMix { get; init; } = 1.0;

    /// <summary>
    /// Current nominal dock height in stage DIPs (e.g., 74 floating, 78 edge-connected).
    /// When <see cref="double.NaN"/>, derived from <see cref="EdgeMix"/>.
    /// </summary>
    public double DockHeight { get; init; } = double.NaN;

    /// <summary>Maximum expected wave lift in stage DIPs (used for default divider height).</summary>
    public double MaxWaveLift { get; init; } = LiquidDockRenderMetrics.WaveLiftBleed;

    /// <summary>When true, uses high-contrast system colors and suppresses decorative halos.</summary>
    public bool HighContrast { get; init; }

    /// <summary>
    /// When true, suppresses decorative motion accents (title slide offset, bleed scale boost,
    /// and running pill soft halo).
    /// </summary>
    public bool ReducedMotion { get; init; }

    /// <summary>
    /// Optional explicit uniform visual scale factor relative to the 40 DIP reference dock.
    /// When <see cref="double.NaN"/> (default), <see cref="LiquidDockRenderer"/> derives the
    /// effective scale from supplied snapshot metrics (<see cref="RunningPillHeight"/>,
    /// <see cref="TitleBaselineOffset"/>, or <see cref="LiquidDockContourSnapshot.StageHeight"/>).
    /// </summary>
    public double VisualScale { get; init; } = double.NaN;

    /// <summary>
    /// Baseline offset upward from <see cref="LiquidDockContourSnapshot.BottomY"/> for item titles.
    /// </summary>
    public double TitleBaselineOffset { get; init; } = LiquidDockRenderMetrics.TitleBaselineOffset;

    /// <summary>Top offset upward from <see cref="LiquidDockContourSnapshot.BottomY"/> for running pills.</summary>
    public double RunningPillTopOffset { get; init; } = LiquidDockRenderMetrics.RunningPillTopOffset;

    /// <summary>Height of each separated running indicator pill.</summary>
    public double RunningPillHeight { get; init; } = LiquidDockRenderMetrics.RunningPillHeight;

    /// <summary>Maximum idle dark veil opacity over non-hovered Liquid Bleed covers.</summary>
    public double BleedVeilOpacity { get; init; } = LiquidDockRenderMetrics.BleedVeilOpacity;

    /// <summary>Height of the dark bottom scrim shown behind a selected Liquid Bleed title.</summary>
    public double BleedScrimHeight { get; init; } = LiquidDockRenderMetrics.BleedScrimHeight;

    /// <summary>Upward offset from <see cref="LiquidDockContourSnapshot.BottomY"/> for the dark title scrim.</summary>
    public double BleedScrimTopOffset { get; init; } = LiquidDockRenderMetrics.BleedScrimTopOffset;

    /// <summary>Maximum opacity of the dark bottom scrim on a selected Liquid Bleed cover.</summary>
    public double BleedScrimOpacity { get; init; } = LiquidDockRenderMetrics.BleedScrimOpacity;

    /// <summary>
    /// When true (default), extends the first and last Liquid Bleed cover clip regions through
    /// the outer flanks/endcaps to the stage edges so the silhouette is completely filled.
    /// </summary>
    public bool ExtendOuterCoversToStageEdges { get; init; } = true;
}
