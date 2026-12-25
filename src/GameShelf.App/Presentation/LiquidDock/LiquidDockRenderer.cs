using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Retained custom-drawing WPF renderer for the Liquid Bleed Dock surface.
/// Accepts immutable, engine-neutral <see cref="LiquidDockRenderSnapshot"/> frames containing
/// sampled contours, item slots, borrowed artwork, titles, and running flags.
/// Renders crisp analytical <see cref="StreamGeometry"/> clipping for full Liquid Bleed,
/// separated running pills, zero blur/metaballs, and no static white shadow/glow/rim
/// overlay. The only specular touch is the opt-in idle surface sheen
/// (<see cref="UpdateIdleSheen"/>): a retained, silhouette-clipped gradient sweep over
/// the cover fill, suppressed in high contrast and reduced motion. Sheen motion is a
/// retained composition clock, not per-frame UI rendering. Contains no launch logic,
/// discovery providers, or artwork ownership.
/// </summary>
public sealed class LiquidDockRenderer : FrameworkElement
{
    public static readonly DependencyProperty SnapshotProperty = DependencyProperty.Register(
        nameof(Snapshot),
        typeof(LiquidDockRenderSnapshot),
        typeof(LiquidDockRenderer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSnapshotPropertyChanged));

    public static readonly DependencyProperty HighContrastOverrideProperty = DependencyProperty.Register(
        nameof(HighContrastOverride),
        typeof(bool?),
        typeof(LiquidDockRenderer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ReducedMotionOverrideProperty = DependencyProperty.Register(
        nameof(ReducedMotionOverride),
        typeof(bool?),
        typeof(LiquidDockRenderer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly LiquidDockVisualResources _resources = new();
    private bool _subscribedSystemEvents;
    private RectangleGeometry? _cachedStageClip;
    private double _cachedStageW = double.NaN;
    private double _cachedStageH = double.NaN;
    private ScaleTransform? _cachedScaleTransform;
    private double _cachedScaleX = double.NaN;
    private double _cachedScaleY = double.NaN;

    private LiquidDockContourSnapshot? _geometryContour;
    private StreamGeometry? _silhouette;
    private LiquidDockRenderSnapshot? _retainedFrame;
    private LiquidDockRenderSnapshot? _drawingSource;
    private DrawingGroup? _coverDrawing;
    private DrawingGroup? _labelDrawing;
    private (double Left, double Right) _coverEdges;
    private (LiquidDockPalette Palette, bool ReducedMotion, double Dpi) _drawingStyle;

    private bool _idleSheenRequested;
    private LinearGradientBrush? _idleSheenBrush;

    private string? _titleFont;

    private double _titleScale = 1.0;

    /// <summary>Installed font for game titles (null keeps the Dock's own) and their size relative to 100%.</summary>
    internal void SetTitleFont(string? name, double scale)
    {
        if (_titleFont == name && _titleScale == scale) return;
        _titleFont = name;
        _titleScale = scale;
        _resources.SetTitleFont(name);
        _labelDrawing = null;
        InvalidateVisual();
    }

    internal int TitleCacheCount => _resources.TitleCacheCount;
    internal bool IsIdleSheenAnimating => _idleSheenBrush is not null;

    public LiquidDockRenderer()
    {
        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>Current frame snapshot rendered by this element.</summary>
    public LiquidDockRenderSnapshot? Snapshot
    {
        get => (LiquidDockRenderSnapshot?)GetValue(SnapshotProperty);
        set => SetValue(SnapshotProperty, value);
    }

    /// <summary>
    /// Optional explicit High Contrast override for deterministic previews/tests.
    /// When null, tracks the live snapshot flag or <see cref="SystemParameters.HighContrast"/>.
    /// </summary>
    public bool? HighContrastOverride
    {
        get => (bool?)GetValue(HighContrastOverrideProperty);
        set => SetValue(HighContrastOverrideProperty, value);
    }

    /// <summary>
    /// Optional explicit Reduced Motion override for deterministic previews/tests.
    /// When null, tracks the live snapshot flag or <c>!SystemParameters.ClientAreaAnimation</c>.
    /// </summary>
    public bool? ReducedMotionOverride
    {
        get => (bool?)GetValue(ReducedMotionOverrideProperty);
        set => SetValue(ReducedMotionOverrideProperty, value);
    }

    /// <summary>Updates the displayed frame snapshot and schedules a repaint.</summary>
    public void Update(LiquidDockRenderSnapshot? snapshot)
    {
        UpdateFrame(snapshot, null);
    }

    internal void UpdateIdleSheen(bool active)
    {
        if (_idleSheenRequested == active) return;
        _idleSheenRequested = active;
        if (!active) StopIdleSheen();
        InvalidateVisual();
    }

    internal void UpdateFrame(LiquidDockRenderSnapshot? snapshot, LiquidDockRenderSnapshot? drawingSource)
    {
        if (snapshot is null || ReferenceEquals(snapshot, drawingSource))
            drawingSource = null;

        if (!ReferenceEquals(_drawingSource, drawingSource))
        {
            _drawingSource = drawingSource;
            _coverDrawing = null;
            _labelDrawing = null;
        }
        _retainedFrame = drawingSource is not null ? snapshot : null;
        if (snapshot is null)
        {
            _geometryContour = null;
            _silhouette = null;
        }
        Snapshot = snapshot;
    }

    internal StreamGeometry? GetSilhouette(LiquidDockContourSnapshot contour)
    {
        if (!ReferenceEquals(_geometryContour, contour))
        {
            _silhouette = LiquidDockGeometryBuilder.BuildClosedSilhouetteGeometry(contour);
            _geometryContour = contour;
        }
        return _silhouette;
    }

    private static void OnSnapshotPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is null)
            ((LiquidDockRenderer)d).UpdateIdleSheen(false);
    }

    private void StopIdleSheen()
    {
        if (_idleSheenBrush?.RelativeTransform is not TranslateTransform sweep) return;
        sweep.BeginAnimation(TranslateTransform.XProperty, null);
        _idleSheenBrush = null;
    }

    private void DrawIdleSheen(DrawingContext dc, Rect bounds)
    {
        if (_idleSheenBrush is null)
        {
            // The retained draw command references the animated transform. The composition
            // clock moves the band without invalidating the rest of the Dock each frame.
            const double offstage = 0.85;
            var sweep = new TranslateTransform(-offstage, 0);
            var stops = new GradientStopCollection
            {
                new(Color.FromArgb(0, 255, 255, 255), 0.18),
                new(Color.FromArgb(13, 255, 255, 255), 0.35),
                new(Color.FromArgb(26, 255, 255, 255), 0.50),
                new(Color.FromArgb(13, 255, 255, 255), 0.65),
                new(Color.FromArgb(0, 255, 255, 255), 0.82)
            };
            stops.Freeze();
            _idleSheenBrush = new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 0))
            {
                RelativeTransform = sweep
            };
            var animation = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(9),
                RepeatBehavior = RepeatBehavior.Forever,
                KeyFrames =
                {
                    new LinearDoubleKeyFrame(-offstage, TimeSpan.Zero),
                    new EasingDoubleKeyFrame(offstage, TimeSpan.FromSeconds(6),
                        new CubicEase { EasingMode = EasingMode.EaseInOut }),
                    new LinearDoubleKeyFrame(offstage, TimeSpan.FromSeconds(9))
                }
            };
            // A slow, faint band: 30 fps is indistinguishable and halves its composition cost.
            Timeline.SetDesiredFrameRate(animation, 30);
            animation.Freeze();
            sweep.BeginAnimation(TranslateTransform.XProperty, animation);
        }
        dc.DrawRectangle(_idleSheenBrush, null, bounds);
    }

    /// <summary>Clears cached title text shaping objects (for example, on DPI/theme transitions).</summary>
    public void ClearTextCache()
    {
        _resources.ClearTextCache();
        _labelDrawing = null;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var snapshot = Snapshot;
        var stageW = snapshot is { Contour.StageWidth: > 0 } s && double.IsFinite(s.Contour.StageWidth)
            ? s.Contour.StageWidth
            : LiquidDockRenderMetrics.StageWidth;
        var stageH = snapshot is { Contour.StageHeight: > 0 } s2 && double.IsFinite(s2.Contour.StageHeight)
            ? s2.Contour.StageHeight
            : LiquidDockRenderMetrics.StageHeight;

        var width = double.IsInfinity(availableSize.Width) ? stageW : availableSize.Width;
        var height = double.IsInfinity(availableSize.Height) ? stageH : availableSize.Height;
        return new Size(Math.Max(0.0, width), Math.Max(0.0, height));
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var snapshot = Snapshot;
        if (snapshot?.Contour is null)
            return;

        var contour = snapshot.Contour;
        var stageW = SanitizePositive(contour.StageWidth, LiquidDockRenderMetrics.StageWidth);
        var stageH = SanitizePositive(contour.StageHeight, LiquidDockRenderMetrics.StageHeight);
        if (RenderSize.Width <= 0 || RenderSize.Height <= 0)
            return;

        var edgeT = Clamp01(snapshot.EdgeMix);
        var floatT = 1.0 - edgeT;
        var visualScale = ResolveVisualScale(snapshot);

        var highContrast = HighContrastOverride ?? (snapshot.HighContrast || SystemParameters.HighContrast);
        var reducedMotion = ReducedMotionOverride ?? (snapshot.ReducedMotion || !SystemParameters.ClientAreaAnimation);
        var palette = _resources.ResolvePalette(highContrast);
        var showIdleSheen = _idleSheenRequested && !highContrast && !reducedMotion;
        if (!showIdleSheen) StopIdleSheen();

        var fullGeometry = GetSilhouette(contour);
        var contourBounds = LiquidDockGeometryBuilder.ComputeContourBounds(contour);

        var nominalEdgeH = LiquidDockRenderMetrics.EdgeBleedHeight * visualScale;
        var dockHeight = double.IsFinite(snapshot.DockHeight) && snapshot.DockHeight > 0
            ? snapshot.DockHeight
            : Lerp(LiquidDockRenderMetrics.FloatingHeight * visualScale, nominalEdgeH, edgeT);
        var bottomY = double.IsFinite(contour.BottomY)
            ? contour.BottomY
            : stageH - LiquidDockRenderMetrics.FloatingGap * visualScale * floatT;
        var maxWaveLift = double.IsFinite(snapshot.MaxWaveLift) && snapshot.MaxWaveLift >= 0
            ? snapshot.MaxWaveLift
            : LiquidDockRenderMetrics.WaveLiftBleed * visualScale;

        var needsScale =
            Math.Abs(RenderSize.Width - stageW) > 0.01 ||
            Math.Abs(RenderSize.Height - stageH) > 0.01;
        if (needsScale)
        {
            var scaleX = RenderSize.Width / stageW;
            var scaleY = RenderSize.Height / stageH;
            if (_cachedScaleTransform is null || _cachedScaleX != scaleX || _cachedScaleY != scaleY)
            {
                _cachedScaleTransform = new ScaleTransform(scaleX, scaleY);
                _cachedScaleTransform.Freeze();
                _cachedScaleX = scaleX;
                _cachedScaleY = scaleY;
            }
            dc.PushTransform(_cachedScaleTransform);
        }

        // Strict stage clip matches <clipPath id="stageClip"> in the HTML reference.
        if (_cachedStageClip is null || _cachedStageW != stageW || _cachedStageH != stageH)
        {
            _cachedStageClip = new RectangleGeometry(new Rect(0.0, 0.0, stageW, stageH));
            _cachedStageClip.Freeze();
            _cachedStageW = stageW;
            _cachedStageH = stageH;
        }
        dc.PushClip(_cachedStageClip);

        try
        {
            var items = snapshot.Items;
            var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            // Only contour-only frames share drawings. DIPs, artwork and all item state
            // come from the same base snapshot, but the outer slot extents can still move.
            var retainDrawings = ReferenceEquals(snapshot, _retainedFrame);
            var style = (palette, reducedMotion, pixelsPerDip);
            if (retainDrawings && !_drawingStyle.Equals(style))
            {
                _coverDrawing = null;
                _labelDrawing = null;
                _drawingStyle = style;
            }

            if (fullGeometry is not null)
            {
                dc.PushClip(fullGeometry);
                if (retainDrawings)
                {
                    var edges = ResolveOuterEdges(snapshot, items, stageW, contourBounds);
                    if (_coverDrawing is null || _coverEdges != edges)
                    {
                        _coverDrawing = new DrawingGroup();
                        using var covers = _coverDrawing.Open();
                        DrawBleedLayer(covers, snapshot, items, contourBounds, stageW, stageH,
                            bottomY, dockHeight, maxWaveLift, edgeT, visualScale, reducedMotion, palette);
                        _coverEdges = edges;
                    }
                    dc.DrawDrawing(_coverDrawing);
                }
                else
                {
                    DrawBleedLayer(dc, snapshot, items, contourBounds, stageW, stageH,
                        bottomY, dockHeight, maxWaveLift, edgeT, visualScale, reducedMotion, palette);
                }

                // Idle surface sheen over the cover fill, inside the same silhouette
                // clip (stage clip already applies) and below titles/running pills.
                if (showIdleSheen)
                    DrawIdleSheen(dc, new Rect(0, 0, stageW, stageH));
                dc.Pop();
            }

            if (items.Count > 0)
            {
                if (retainDrawings)
                {
                    if (_labelDrawing is null)
                    {
                        _labelDrawing = new DrawingGroup();
                        using var labels = _labelDrawing.Open();
                        DrawLabels(labels);
                    }
                    dc.DrawDrawing(_labelDrawing);
                }
                else
                {
                    DrawLabels(dc);
                }
            }

            void DrawLabels(DrawingContext labels)
            {
                DrawTitlesLayer(labels, snapshot, items, stageW, stageH, bottomY, edgeT, pixelsPerDip, visualScale, reducedMotion, palette);
                DrawRunningPillsLayer(labels, snapshot, items, stageH, bottomY, edgeT, visualScale, reducedMotion, palette);
            }
        }
        finally
        {
            dc.Pop(); // stageClip
            if (needsScale)
                dc.Pop(); // scale transform
        }
    }

    private static (double Left, double Right) ResolveOuterEdges(
        LiquidDockRenderSnapshot snapshot,
        IReadOnlyList<LiquidDockItemRenderState> items,
        double stageWidth,
        Rect contourBounds)
    {
        if (items.Count == 0) return default;
        var first = items[0];
        var last = items[^1];
        var (left, _) = LiquidDockGeometryBuilder.ComputeExtendedSlotBounds(
            0, items.Count, first.SlotLeft, first.SlotRight, stageWidth, contourBounds, snapshot.ExtendOuterCoversToStageEdges);
        var (_, right) = LiquidDockGeometryBuilder.ComputeExtendedSlotBounds(
            items.Count - 1, items.Count, last.SlotLeft, last.SlotRight, stageWidth, contourBounds, snapshot.ExtendOuterCoversToStageEdges);
        return (left, right);
    }

    private void DrawBleedLayer(
        DrawingContext dc,
        LiquidDockRenderSnapshot snapshot,
        IReadOnlyList<LiquidDockItemRenderState> items,
        Rect contourBounds,
        double stageW,
        double stageH,
        double bottomY,
        double dockHeight,
        double maxWaveLift,
        double edgeT,
        double visualScale,
        bool reducedMotion,
        in LiquidDockPalette palette)
    {
        // Opaque dark backing prevents transparent seams during rapid slot expansion.
        dc.DrawRectangle(palette.BleedBackdropFill, null, new Rect(0.0, 0.0, stageW, stageH + 10.0 * visualScale));

        var veilBaseOpacity = Clamp01(snapshot.BleedVeilOpacity);
        var scrimHeight = SanitizePositive(snapshot.BleedScrimHeight, LiquidDockRenderMetrics.BleedScrimHeight * visualScale);
        var scrimTopOffset = SanitizeNonNegative(snapshot.BleedScrimTopOffset, LiquidDockRenderMetrics.BleedScrimTopOffset * visualScale);
        var scrimMaxOpacity = Clamp01(snapshot.BleedScrimOpacity);

        var count = items.Count;
        for (var i = 0; i < count; i++)
        {
            var item = items[i];
            if (!double.IsFinite(item.SlotLeft) || !double.IsFinite(item.SlotRight) || !double.IsFinite(item.CenterX))
                continue;

            var (colL, colR) = LiquidDockGeometryBuilder.ComputeExtendedSlotBounds(
                i,
                count,
                item.SlotLeft,
                item.SlotRight,
                stageW,
                contourBounds,
                snapshot.ExtendOuterCoversToStageEdges);

            var slotW = colR - colL;
            if (slotW <= 0.01)
                continue;

            var slotRect = new Rect(colL, 0.0, slotW, stageH + 10.0 * visualScale);
            var hover = Clamp01(item.HoverProgress);
            var effect = item.Effect;
            var effOpacity = Clamp01(effect.Opacity);
            if (effOpacity <= 0.001)
                continue;

            var slotClip = new RectangleGeometry(slotRect);
            slotClip.Freeze();

            dc.PushClip(slotClip);

            var pushEffOpacity = effOpacity < 0.999;
            if (pushEffOpacity)
                dc.PushOpacity(effOpacity);

            var pushedTransform = false;
            if (!effect.IsIdentityTransform)
            {
                var anchorX = item.CenterX;
                var anchorY = bottomY - dockHeight * 0.5;
                var tx = SanitizeFinite(effect.TranslateX);
                var ty = SanitizeFinite(effect.TranslateY);
                var sx = SanitizePositive(effect.ScaleX, 1.0);
                var sy = SanitizePositive(effect.ScaleY, 1.0);
                var transformGroup = new TransformGroup();
                transformGroup.Children.Add(new ScaleTransform(sx, sy, anchorX, anchorY));
                transformGroup.Children.Add(new TranslateTransform(tx, ty));
                transformGroup.Freeze();
                dc.PushTransform(transformGroup);
                pushedTransform = true;
            }

            DrawBleedArtwork(dc, item, i, count, colL, colR, slotW, slotRect, bottomY, dockHeight, edgeT, visualScale, reducedMotion, palette);

            if (pushedTransform)
                dc.Pop();

            // Idle darkening veil fades cleanly to zero on the hovered cover.
            var veilOpacity = Clamp01(veilBaseOpacity * (1.0 - hover) + Clamp01(item.ExtraDim));
            if (veilOpacity > 0.001 && !palette.HighContrast)
            {
                var veilFill = LiquidDockVisualResources.GetBleedVeilFill(veilOpacity);
                if (veilFill is not null)
                    dc.DrawRectangle(veilFill, null, slotRect);
            }

            if (item.SweepOpacity > 0.001 && item.SweepProgress is > 0.0 and < 1.0 && !palette.HighContrast && !reducedMotion)
                DrawHoverSweep(dc, item, slotRect);

            // Spotlight dim overlay for neighboring slices during Spotlight launch animations.
            var dimFactor = Clamp01(effect.DimFactor);
            if (dimFactor < 0.999)
            {
                var dimAlpha = (1.0 - dimFactor) * (palette.HighContrast ? 0.60 : 0.72);
                var dimFill = LiquidDockVisualResources.GetBleedVeilFill(dimAlpha);
                if (dimFill is not null)
                    dc.DrawRectangle(dimFill, null, slotRect);
            }

            // Dark bottom scrim ONLY behind the selected/hovered bleed title.
            // High Contrast uses a tight backing pill directly behind the title instead.
            var scrimOpacity = hover * scrimMaxOpacity;
            if (scrimOpacity > 0.001 && !palette.HighContrast)
            {
                var itemBottomY = bottomY + ComputeItemBottomDrop(item, bottomY, stageH, edgeT);
                var scrimRect = new Rect(colL, itemBottomY - scrimTopOffset, slotW, scrimHeight);
                dc.PushOpacity(scrimOpacity);
                dc.DrawRectangle(palette.BleedScrimFill, null, scrimRect);
                if (1.0 - edgeT > 0.001 && scrimRect.Bottom < stageH)
                {
                    var extRect = new Rect(colL, scrimRect.Bottom, slotW, stageH - scrimRect.Bottom);
                    dc.DrawRectangle(palette.BleedScrimExtensionFill, null, extRect);
                }
                dc.Pop();
            }

            if (pushEffOpacity)
                dc.Pop();

            dc.Pop(); // slot clip
        }

        // Single-pixel dark slot dividers (never white).
        var dividerPen = _resources.GetScaledPen(palette.BleedDividerPen, visualScale);
        var dividerTop = bottomY - dockHeight - maxWaveLift - 8.0 * visualScale;
        for (var i = 0; i < count - 1; i++)
        {
            var dividerX = items[i].SlotRight;
            if (!double.IsFinite(dividerX))
                continue;

            dc.DrawLine(
                dividerPen,
                new Point(dividerX, dividerTop),
                new Point(dividerX, stageH));
        }

    }

    /// <summary>One soft, slanted band of light crossing a newly reached cover; the caller clips it to the slot.</summary>
    private static void DrawHoverSweep(DrawingContext dc, LiquidDockItemRenderState item, Rect slotRect)
    {
        // End covers fill the flanks too, so the band runs over the clipped slot, not the item's own width.
        var bandWidth = Math.Max(1.0, slotRect.Width * 0.55);
        var travel = item.SweepProgress * item.SweepProgress * (3.0 - 2.0 * item.SweepProgress);
        var centerX = Lerp(slotRect.Left - bandWidth, slotRect.Right + bandWidth, travel);
        var slant = new SkewTransform(-14.0, 0.0, centerX, slotRect.Bottom);
        slant.Freeze();
        dc.PushOpacity(Clamp01(item.SweepOpacity));
        dc.PushTransform(slant);
        dc.DrawRectangle(HoverSweepBrush, null, new Rect(centerX - bandWidth * 0.5, slotRect.Top, bandWidth, slotRect.Height));
        dc.Pop();
        dc.Pop();
    }

    private static readonly LinearGradientBrush HoverSweepBrush = CreateHoverSweepBrush();

    private static LinearGradientBrush CreateHoverSweepBrush()
    {
        var brush = new LinearGradientBrush(
            [
                new(Color.FromArgb(0, 255, 255, 255), 0.0),
                new(Color.FromArgb(90, 255, 255, 255), 0.3),
                new(Color.FromArgb(255, 255, 255, 255), 0.5),
                new(Color.FromArgb(90, 255, 255, 255), 0.7),
                new(Color.FromArgb(0, 255, 255, 255), 1.0)
            ],
            new Point(0, 0), new Point(1, 0));
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Height a hero has to fill. A cover's square grows with the slot width, so a wide slot would crop a hero to a thin,
    /// enlarged strip; this keeps the height that narrow slots already use, with the same wave zoom.
    /// </summary>
    internal static double ComputeHeroTargetHeight(double span, double slotWidth, double visualScale)
    {
        var height = (LiquidDockGeometry.EdgeHeightBleed + LiquidDockRenderMetrics.BleedImageVerticalPadding) * visualScale;
        var restSpan = Math.Max(slotWidth + LiquidDockRenderMetrics.BleedImageHorizontalPadding * visualScale, height);
        var zoom = Math.Clamp(span / restSpan, 1.0, 1.0 + 1.2 * LiquidDockRenderMetrics.BleedWaveScaleBoost);
        return Math.Min(span, height * zoom);
    }

    private static void DrawBleedArtwork(
        DrawingContext dc,
        LiquidDockItemRenderState item,
        int index,
        int count,
        double colL,
        double colR,
        double slotW,
        Rect slotRect,
        double bottomY,
        double dockHeight,
        double edgeT,
        double visualScale,
        bool reducedMotion,
        in LiquidDockPalette palette)
    {
        if (item.Artwork is null)
        {
            dc.DrawRectangle(palette.ArtworkFallbackFill, null, slotRect);
            return;
        }

        var scale = reducedMotion ? 1.0 : SanitizePositive(item.BleedImageScale, 1.0);
        var baseSpan = double.IsFinite(item.BleedImageSpan) && item.BleedImageSpan > 0
            ? item.BleedImageSpan
            : Math.Max(
                slotW + LiquidDockRenderMetrics.BleedImageHorizontalPadding * visualScale,
                dockHeight + LiquidDockRenderMetrics.BleedImageVerticalPadding * visualScale);
        var span = baseSpan * scale;

        var localLift = double.IsFinite(item.LocalWaveLift) ? Math.Max(0.0, item.LocalWaveLift) : 0.0;
        var centerY = double.IsFinite(item.BleedImageCenterY)
            ? item.BleedImageCenterY
            : (bottomY - dockHeight * 0.5) - localLift * 0.62 * edgeT;

        // Outer covers shift their focal center inward from the divider so artwork spans
        // smoothly across the flanks/endcaps matching the HTML reference.
        double centerX;
        var outerInset = LiquidDockRenderMetrics.OuterCoverCenterInset * visualScale;
        if (count >= 2 && index == 0)
        {
            centerX = colR - Math.Max(item.SlotWidth * 0.5, outerInset);
        }
        else if (count >= 2 && index == count - 1)
        {
            centerX = colL + Math.Max(item.SlotWidth * 0.5, outerInset);
        }
        else
        {
            centerX = item.CenterX;
        }

        var targetHeight = item.IsHero ? ComputeHeroTargetHeight(span, slotW, visualScale) : span;
        var target = new Rect(centerX - span * 0.5, centerY - targetHeight * 0.5, span, targetHeight);
        var drawRect = LiquidDockGeometryBuilder.ComputeAspectFillRect(item.Artwork, target);
        if (!drawRect.IsEmpty)
            dc.DrawImage(item.Artwork, drawRect);
    }

    private void DrawTitlesLayer(
        DrawingContext dc,
        LiquidDockRenderSnapshot snapshot,
        IReadOnlyList<LiquidDockItemRenderState> items,
        double stageW,
        double stageH,
        double bottomY,
        double edgeT,
        double pixelsPerDip,
        double visualScale,
        bool reducedMotion,
        in LiquidDockPalette palette)
    {
        var baselineOffset = SanitizeNonNegative(
            snapshot.TitleBaselineOffset,
            LiquidDockRenderMetrics.TitleBaselineOffset * visualScale);
        var rawFontSize = LiquidDockRenderMetrics.TitleFontSize * visualScale;
        var baseFontSize = Math.Max(LiquidDockRenderMetrics.MinimumReadableTitleFontSize, rawFontSize);
        var fontSize = baseFontSize * _titleScale;
        // Text larger than the Dock's own proportions needs its descenders kept clear of the running pill.
        var isClampedFont = Math.Max(baseFontSize, fontSize) > rawFontSize + 1e-6;
        var fontLayoutScale = fontSize / LiquidDockRenderMetrics.TitleFontSize;
        var useNarrowReadabilityBacking = visualScale < 0.70;
        var runningPillTopOffset = SanitizeNonNegative(
            snapshot.RunningPillTopOffset,
            LiquidDockRenderMetrics.RunningPillTopOffset * visualScale);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var visibility = Clamp01(item.TitleVisibility * item.Effect.Opacity * item.Effect.DimFactor);
            if (visibility <= 0.002 || string.IsNullOrEmpty(item.Title) || !double.IsFinite(item.CenterX))
                continue;

            var itemBottomY = bottomY + ComputeItemBottomDrop(item, bottomY, stageH, edgeT);
            var pillTopY = itemBottomY - runningPillTopOffset;
            var pillTopFromBottom = Math.Max(0.0, itemBottomY - pillTopY);

            var edgeMargin = Math.Min(4.0, stageW * 0.02);
            var usableStageW = Math.Max(16.0, stageW - edgeMargin * 2.0);
            var slideOffset = reducedMotion
                ? 0.0
                : (1.0 - visibility) * LiquidDockRenderMetrics.TitleHiddenSlideOffset * visualScale;

            if (item.Logo is { } logo && !palette.HighContrast)
            {
                var bottomOffset = Math.Max(baselineOffset, pillTopFromBottom + 3.0 * visualScale);
                var logoRect = ComputeLogoRect(logo, item.CenterX, itemBottomY - bottomOffset + slideOffset,
                    item.SlotWidth, stageW, edgeMargin, visualScale, _titleScale);
                if (!logoRect.IsEmpty)
                {
                    // Logos are drawn well below their own size, where the default scaling looks jagged.
                    var drawing = new DrawingGroup { Opacity = visibility, Children = { new ImageDrawing(logo, logoRect) } };
                    RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
                    dc.DrawDrawing(drawing);
                    continue;
                }
            }

            var maxWidth = Math.Clamp(
                Math.Max(item.SlotWidth + 48.0 * visualScale, 140.0 * fontLayoutScale),
                Math.Max(16.0, 48.0 * fontLayoutScale),
                usableStageW);
            var formatted = _resources.GetTitleText(
                item.Title,
                pixelsPerDip,
                palette,
                maxWidth,
                item.TitleFlowDirection,
                fontSize: fontSize);
            var layoutWidth = formatted.MaxTextWidth > 0.0 ? formatted.MaxTextWidth : maxWidth;

            // The enlarged cover and its title already mark the focused game; only High Contrast outlines it.
            var hasFocusChip = item.IsFocused && palette.TitleFocusBorderPen is not null;
            var hasHcBackdrop = !hasFocusChip && palette.TitleHighContrastBackdropBrush is not null;
            var hasNarrowBacking = !hasFocusChip && !hasHcBackdrop && useNarrowReadabilityBacking;
            var padX = (hasFocusChip || hasHcBackdrop || hasNarrowBacking) ? 5.0 * fontLayoutScale : 0.0;
            var padY = hasHcBackdrop ? 1.5 * fontLayoutScale : (hasFocusChip || hasNarrowBacking ? 1.0 * fontLayoutScale : 0.0);

            // Reserve descender + backdrop + >= 1.5 DIP gap above the running pill whenever the
            // title font is raised to MinimumReadableTitleFontSize, while leaving normal icon40/64
            // reference placement untouched.
            var minPillGap = isClampedFont ? 1.5 : 0.75 * visualScale;
            var descent = Math.Max(0.0, formatted.Height - formatted.Baseline);
            var requiredBaselineOffset = pillTopFromBottom + descent + padY + minPillGap;
            var effectiveBaselineOffset = isClampedFont
                ? Math.Max(baselineOffset, requiredBaselineOffset)
                : baselineOffset;
            var maxBaselineOffset = Math.Max(0.0, itemBottomY - formatted.Baseline - padY);
            if (effectiveBaselineOffset > maxBaselineOffset)
                effectiveBaselineOffset = maxBaselineOffset;

            var baselineY = itemBottomY - effectiveBaselineOffset + slideOffset;
            var textTopY = Math.Max(padY, baselineY - formatted.Baseline);
            var textCenterX = item.CenterX;
            var textHalfW = formatted.WidthIncludingTrailingWhitespace * 0.5;
            var minCenterX = edgeMargin + textHalfW + padX;
            var maxCenterX = stageW - edgeMargin - textHalfW - padX;
            if (minCenterX <= maxCenterX)
                textCenterX = Math.Clamp(textCenterX, minCenterX, maxCenterX);
            else
                textCenterX = stageW * 0.5;
            var textLeftX = textCenterX - layoutWidth * 0.5;

            var pushOpacity = visibility < 0.999;
            if (pushOpacity)
                dc.PushOpacity(visibility);

            if (hasFocusChip || hasHcBackdrop || hasNarrowBacking)
            {
                var radius = (hasHcBackdrop ? 2.0 : 2.5) * fontLayoutScale;
                var bgTop = Math.Max(0.0, textTopY - padY);
                var bgBottomLimit = pillTopY - minPillGap;
                var bgBottom = Math.Min(textTopY + formatted.Height + padY, bgBottomLimit);
                if (bgBottom < textTopY + formatted.Height && bgBottomLimit > formatted.Height)
                    bgTop = Math.Max(0.0, bgBottomLimit - formatted.Height - padY * 2.0);
                if (bgBottom > bgTop)
                {
                    var bgLeft = Math.Max(edgeMargin, textCenterX - textHalfW - padX);
                    var bgRight = Math.Min(stageW - edgeMargin, textCenterX + textHalfW + padX);
                    var bgRect = new Rect(bgLeft, bgTop, Math.Max(1.0, bgRight - bgLeft), bgBottom - bgTop);
                    if (hasFocusChip && palette.TitleFocusBorderPen is { } focusBorder)
                    {
                        var focusPen = _resources.GetScaledPen(focusBorder, fontLayoutScale);
                        dc.DrawRoundedRectangle(palette.TitleFocusBackdropBrush, focusPen, bgRect, radius, radius);
                    }
                    else if (hasHcBackdrop)
                    {
                        dc.DrawRoundedRectangle(palette.TitleHighContrastBackdropBrush, null, bgRect, radius, radius);
                    }
                    else
                    {
                        dc.DrawRoundedRectangle(palette.TitleFocusBackdropBrush, null, bgRect, radius, radius);
                    }
                }
            }

            dc.DrawText(formatted, new Point(textLeftX, textTopY));

            if (pushOpacity)
                dc.Pop();
        }
    }

    /// <summary>The whole logo at its own shape, standing on <paramref name="bottomY"/> and kept inside the stage.</summary>
    internal static Rect ComputeLogoRect(ImageSource logo, double centerX, double bottomY, double slotWidth, double stageWidth,
        double edgeMargin, double visualScale, double titleScale)
    {
        if (!(logo.Width > 0.0) || !(logo.Height > 0.0) || !(bottomY > 0.0)) return Rect.Empty;
        var usableWidth = Math.Max(16.0, stageWidth - edgeMargin * 2.0);
        var baseWidth = LiquidDockRenderMetrics.LogoMaximumWidth * visualScale;
        // A larger title size grows the logo only up to its own cover, so it never runs onto the neighbouring game.
        var maximumWidth = Math.Min(usableWidth,
            Math.Min(Math.Max(slotWidth * 0.8, baseWidth) * titleScale, Math.Max(slotWidth * 0.92, baseWidth)));
        var maximumHeight = Math.Min(bottomY, LiquidDockRenderMetrics.LogoMaximumHeight * visualScale * titleScale);
        var scale = Math.Min(maximumWidth / logo.Width, maximumHeight / logo.Height);
        var (width, height) = (logo.Width * scale, logo.Height * scale);
        var left = Math.Clamp(centerX - width * 0.5, edgeMargin, Math.Max(edgeMargin, stageWidth - edgeMargin - width));
        return new Rect(left, bottomY - height, width, height);
    }

    private static void DrawRunningPillsLayer(
        DrawingContext dc,
        LiquidDockRenderSnapshot snapshot,
        IReadOnlyList<LiquidDockItemRenderState> items,
        double stageH,
        double bottomY,
        double edgeT,
        double visualScale,
        bool reducedMotion,
        in LiquidDockPalette palette)
    {
        var pillWidth = LiquidDockRenderMetrics.RunningPillBleedWidth * visualScale;
        var pillHeight = SanitizePositive(
            snapshot.RunningPillHeight,
            LiquidDockRenderMetrics.RunningPillHeight * visualScale);
        var pillRadius = Math.Min(LiquidDockRenderMetrics.RunningPillRadius * visualScale, pillHeight * 0.5);
        var runningPillTopOffset = SanitizeNonNegative(
            snapshot.RunningPillTopOffset,
            LiquidDockRenderMetrics.RunningPillTopOffset * visualScale);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!item.IsRunning || !double.IsFinite(item.CenterX))
                continue;
            var pillOpacity = Clamp01(item.Effect.Opacity * item.Effect.DimFactor);
            if (pillOpacity <= 0.002)
                continue;
            var pushPillOpacity = pillOpacity < 0.999;
            if (pushPillOpacity)
                dc.PushOpacity(pillOpacity);

            var itemBottomY = bottomY + ComputeItemBottomDrop(item, bottomY, stageH, edgeT);
            var pillY = itemBottomY - runningPillTopOffset;
            var pillX = item.CenterX - pillWidth * 0.5;
            var pillRect = new Rect(pillX, pillY, pillWidth, pillHeight);

            // Subtle non-blur emerald halo (strictly #34D399, zero white pixels, suppressed in HC/RM).
            if (!palette.HighContrast && !reducedMotion)
            {
                var ox = 2.6 * visualScale;
                var oy = 2.0 * visualScale;
                var ix = 1.3 * visualScale;
                var iy = 1.0 * visualScale;
                var outerRect = new Rect(pillX - ox, pillY - oy, pillWidth + ox * 2.0, pillHeight + oy * 2.0);
                var innerRect = new Rect(pillX - ix, pillY - iy, pillWidth + ix * 2.0, pillHeight + iy * 2.0);
                dc.DrawRoundedRectangle(palette.RunningHaloOuterFill, null, outerRect, pillRadius + oy, pillRadius + oy);
                dc.DrawRoundedRectangle(palette.RunningHaloInnerFill, null, innerRect, pillRadius + iy, pillRadius + iy);
            }

            dc.DrawRoundedRectangle(palette.RunningPillFill, null, pillRect, pillRadius, pillRadius);
            if (pushPillOpacity)
                dc.Pop();
        }
    }

    internal static double ResolveVisualScale(LiquidDockRenderSnapshot snapshot)
    {
        if (double.IsFinite(snapshot.VisualScale) && snapshot.VisualScale > 0.0)
            return snapshot.VisualScale;

        if (double.IsFinite(snapshot.RunningPillHeight) && snapshot.RunningPillHeight > 0.0
            && Math.Abs(snapshot.RunningPillHeight - LiquidDockRenderMetrics.RunningPillHeight) > 1e-6)
        {
            return snapshot.RunningPillHeight / LiquidDockRenderMetrics.RunningPillHeight;
        }

        if (double.IsFinite(snapshot.TitleBaselineOffset) && snapshot.TitleBaselineOffset > 0.0
            && Math.Abs(snapshot.TitleBaselineOffset - LiquidDockRenderMetrics.TitleBaselineOffset) > 1e-6)
        {
            return snapshot.TitleBaselineOffset / LiquidDockRenderMetrics.TitleBaselineOffset;
        }

        if (snapshot.Contour is { StageHeight: > 0 } c && double.IsFinite(c.StageHeight)
            && Math.Abs(c.StageHeight - LiquidDockRenderMetrics.StageHeight) > 1e-6)
        {
            return c.StageHeight / LiquidDockRenderMetrics.StageHeight;
        }

        return 1.0;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribedSystemEvents)
        {
            SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
            _subscribedSystemEvents = true;
        }

    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        UpdateIdleSheen(false);

        if (!_subscribedSystemEvents)
            return;

        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        _subscribedSystemEvents = false;
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
        {
            InvalidateVisual();
        }
    }

    private static double ComputeItemBottomDrop(
        LiquidDockItemRenderState item,
        double bottomY,
        double stageH,
        double edgeT)
    {
        var floatMix = 1.0 - edgeT;
        if (floatMix <= 0.0001)
            return 0.0;
        var localLift = double.IsFinite(item.LocalWaveLift) ? Math.Max(0.0, item.LocalWaveLift) : 0.0;
        var maxDrop = Math.Max(0.0, stageH - bottomY);
        return Math.Min(localLift * LiquidDockRenderMetrics.FloatingBleedBottomWaveFraction * floatMix, maxDrop);
    }

    private static double Clamp01(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static double SanitizePositive(double value, double fallback) =>
        double.IsFinite(value) && value > 0.0 ? value : fallback;

    private static double SanitizeFinite(double value) =>
        double.IsFinite(value) ? value : 0.0;

    private static double SanitizeNonNegative(double value, double fallback) =>
        double.IsFinite(value) && value >= 0.0 ? value : fallback;
}
