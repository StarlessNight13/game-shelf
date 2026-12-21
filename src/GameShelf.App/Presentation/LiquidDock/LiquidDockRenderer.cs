using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Retained custom-drawing WPF renderer for the Liquid Dock surface.
/// Accepts immutable, engine-neutral <see cref="LiquidDockRenderSnapshot"/> frames containing
/// sampled contours, item slots, borrowed artwork, titles, and running flags.
/// Renders crisp analytical <see cref="StreamGeometry"/> clipping for full Liquid Bleed,
/// smooth crossfade to dark obsidian Circles mode, open upper arc edge hairline, closed
/// floating capsule hairline, separated running pills, zero blur/metaballs, and zero white
/// shadow/glow/rim/specular overlay in bleed mode.
/// Contains no timers, launch logic, discovery providers, or artwork ownership.
/// </summary>
public sealed class LiquidDockRenderer : FrameworkElement
{
    public static readonly DependencyProperty SnapshotProperty = DependencyProperty.Register(
        nameof(Snapshot),
        typeof(LiquidDockRenderSnapshot),
        typeof(LiquidDockRenderer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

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

    // Zero-blur ambient floating dark shadow stack reproducing a soft ~14px Gaussian falloff
    // purely via concentric rounded-rectangle fills using a single frozen black brush.
    private static readonly (double PadX, double PadTop, double PadBottom, double Opacity)[] FloatingShadowLayers =
    [
        (24.0, 14.0, 24.0, 0.035),
        (17.0, 9.0, 18.0, 0.055),
        (11.0, 5.0, 13.0, 0.080),
        (6.0, 2.0, 8.0, 0.110),
        (2.0, 0.0, 4.0, 0.130),
        (-2.0, -2.0, 1.0, 0.120)
    ];

    private readonly LiquidDockVisualResources _resources = new();
    private bool _subscribedSystemEvents;
    private RectangleGeometry? _cachedStageClip;
    private double _cachedStageW = double.NaN;
    private double _cachedStageH = double.NaN;
    private ScaleTransform? _cachedScaleTransform;
    private double _cachedScaleX = double.NaN;
    private double _cachedScaleY = double.NaN;

    internal int TitleCacheCount => _resources.TitleCacheCount;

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
        Snapshot = snapshot;
    }

    /// <summary>Clears cached title text shaping objects (for example, on DPI/theme transitions).</summary>
    public void ClearTextCache()
    {
        _resources.ClearTextCache();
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

        var modeT = Clamp01(snapshot.BleedMix);
        var edgeT = Clamp01(snapshot.EdgeMix);
        var floatT = 1.0 - edgeT;
        var visualScale = ResolveVisualScale(snapshot);

        var highContrast = HighContrastOverride ?? (snapshot.HighContrast || SystemParameters.HighContrast);
        var reducedMotion = ReducedMotionOverride ?? (snapshot.ReducedMotion || !SystemParameters.ClientAreaAnimation);
        var palette = _resources.ResolvePalette(highContrast);

        var circlesOpacity = 1.0 - modeT;
        var fullGeometry = LiquidDockGeometryBuilder.BuildClosedSilhouetteGeometry(contour);
        var topGeometry = circlesOpacity > 0.001
            ? LiquidDockGeometryBuilder.BuildOpenContourGeometry(contour.TopContour, contour.UseSmoothMidpointCurves)
            : null;
        var bottomGeometry = circlesOpacity > 0.001 && floatT > 0.001
            ? LiquidDockGeometryBuilder.BuildOpenContourGeometry(contour.BottomContour, contour.UseSmoothMidpointCurves)
            : null;
        var contourBounds = LiquidDockGeometryBuilder.ComputeContourBounds(contour);

        var nominalEdgeH = Lerp(LiquidDockRenderMetrics.EdgeCirclesHeight, LiquidDockRenderMetrics.EdgeBleedHeight, modeT) * visualScale;
        var dockHeight = double.IsFinite(snapshot.DockHeight) && snapshot.DockHeight > 0
            ? snapshot.DockHeight
            : Lerp(LiquidDockRenderMetrics.FloatingHeight * visualScale, nominalEdgeH, edgeT);
        var bottomY = double.IsFinite(contour.BottomY)
            ? contour.BottomY
            : stageH - LiquidDockRenderMetrics.FloatingGap * visualScale * floatT;
        var maxWaveLift = double.IsFinite(snapshot.MaxWaveLift) && snapshot.MaxWaveLift >= 0
            ? snapshot.MaxWaveLift
            : Lerp(LiquidDockRenderMetrics.WaveLiftCircles, LiquidDockRenderMetrics.WaveLiftBleed, modeT) * visualScale;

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

            // Layer 1: Subtle dark ambient shadow while floating (never white, never in edge/HC).
            var shadowStrength = Clamp01(snapshot.FloatingShadowOpacity) * floatT * (1.0 - modeT);
            if (!palette.HighContrast && shadowStrength > 0.002)
            {
                DrawFloatingAmbientShadow(dc, contour, contourBounds, stageW, bottomY, shadowStrength, visualScale, palette);
            }

            // Layer 2: Circles obsidian body + open upper arc (edge) / closed capsule (floating).
            if (circlesOpacity > 0.001 && fullGeometry is not null)
            {
                var pushOpacity = circlesOpacity < 0.999;
                if (pushOpacity)
                    dc.PushOpacity(circlesOpacity);

                dc.DrawGeometry(palette.CirclesBodyFill, null, fullGeometry);

                if (topGeometry is not null)
                    dc.DrawGeometry(null, _resources.GetScaledPen(palette.CirclesTopArcPen, visualScale), topGeometry);

                if (bottomGeometry is not null && floatT > 0.001)
                {
                    var pushBotOpacity = floatT < 0.999;
                    if (pushBotOpacity)
                        dc.PushOpacity(floatT);

                    dc.DrawGeometry(null, _resources.GetScaledPen(palette.CirclesBottomArcPen, visualScale), bottomGeometry);

                    if (pushBotOpacity)
                        dc.Pop();
                }

                if (pushOpacity)
                    dc.Pop();
            }

            // Layer 3: Full Liquid Bleed clipped crisply by analytical silhouette StreamGeometry.
            // Zero white shadow, zero white glow, zero white rim, zero specular overlay.
            if (modeT > 0.001 && fullGeometry is not null)
            {
                DrawBleedLayer(
                    dc,
                    snapshot,
                    items,
                    fullGeometry,
                    contourBounds,
                    stageW,
                    stageH,
                    bottomY,
                    dockHeight,
                    maxWaveLift,
                    modeT,
                    visualScale,
                    reducedMotion,
                    palette);
            }

            // Layer 4: Dark obsidian Circles medallions + subtle inner rings.
            if (circlesOpacity > 0.001 && items.Count > 0)
            {
                DrawCirclesMedallions(dc, items, circlesOpacity, visualScale, palette);
            }

            // Layer 5: Centered item titles sitting under the cover on the dock.
            if (items.Count > 0)
            {
                DrawTitlesLayer(dc, snapshot, items, stageW, bottomY, pixelsPerDip, visualScale, reducedMotion, palette);
            }

            // Layer 6: Separated emerald running indicator pills.
            if (items.Count > 0)
            {
                DrawRunningPillsLayer(dc, snapshot, items, bottomY, modeT, visualScale, reducedMotion, palette);
            }
        }
        finally
        {
            dc.Pop(); // stageClip
            if (needsScale)
                dc.Pop(); // scale transform
        }
    }

    private static void DrawFloatingAmbientShadow(
        DrawingContext dc,
        LiquidDockContourSnapshot contour,
        Rect contourBounds,
        double stageW,
        double bottomY,
        double strength,
        double visualScale,
        in LiquidDockPalette palette)
    {
        double left;
        double right;

        if (double.IsFinite(contour.FloatingShadowLeft) &&
            double.IsFinite(contour.FloatingShadowRight) &&
            contour.FloatingShadowRight > contour.FloatingShadowLeft)
        {
            left = contour.FloatingShadowLeft;
            right = contour.FloatingShadowRight;
        }
        else if (!contourBounds.IsEmpty && contourBounds.Width > 0)
        {
            left = contourBounds.Left;
            right = contourBounds.Right;
        }
        else
        {
            return;
        }

        var centerX = (left + right) * 0.5;
        var coreWidth = Math.Max(
            LiquidDockRenderMetrics.FloatingShadowMinWidth * visualScale,
            (right - left) - LiquidDockRenderMetrics.FloatingShadowHorizontalInset * 2.0 * visualScale);
        if (coreWidth <= 0)
            return;

        var coreLeft = Math.Clamp(centerX - coreWidth * 0.5, 0.0, stageW);
        var coreTop = bottomY - LiquidDockRenderMetrics.FloatingShadowTopOffset * visualScale;
        var coreHeight = LiquidDockRenderMetrics.FloatingShadowCoreHeight * visualScale;
        var coreRadius = LiquidDockRenderMetrics.FloatingShadowCoreRadius * visualScale;

        // Concentric translucent black rounded pills approximate a soft ambient drop shadow
        // with zero BlurEffect/DropShadowEffect overhead and zero white pixels.
        for (var i = 0; i < FloatingShadowLayers.Length; i++)
        {
            var layer = FloatingShadowLayers[i];
            var alpha = strength * layer.Opacity;
            if (alpha <= 0.001)
                continue;

            var padX = layer.PadX * visualScale;
            var padTop = layer.PadTop * visualScale;
            var padBottom = layer.PadBottom * visualScale;
            var rect = new Rect(
                coreLeft - padX,
                coreTop - padTop,
                Math.Max(1.0, coreWidth + padX * 2.0),
                Math.Max(1.0, coreHeight + padTop + padBottom));
            var radius = Math.Max(0.0, coreRadius + Math.Max(padX, padBottom) * 0.55);

            var shadowFill = LiquidDockVisualResources.GetShadowFill(alpha);
            if (shadowFill is not null)
                dc.DrawRoundedRectangle(shadowFill, null, rect, radius, radius);
        }
    }

    private void DrawBleedLayer(
        DrawingContext dc,
        LiquidDockRenderSnapshot snapshot,
        IReadOnlyList<LiquidDockItemRenderState> items,
        StreamGeometry fullGeometry,
        Rect contourBounds,
        double stageW,
        double stageH,
        double bottomY,
        double dockHeight,
        double maxWaveLift,
        double modeT,
        double visualScale,
        bool reducedMotion,
        in LiquidDockPalette palette)
    {
        var pushLayerOpacity = modeT < 0.999;
        if (pushLayerOpacity)
            dc.PushOpacity(modeT);

        dc.PushClip(fullGeometry);

        // Opaque dark backing prevents transparent seams during rapid slot expansion.
        dc.DrawRectangle(palette.BleedBackdropFill, null, new Rect(0.0, 0.0, stageW, stageH + 10.0 * visualScale));

        var veilBaseOpacity = Clamp01(snapshot.BleedVeilOpacity);
        var scrimHeight = SanitizePositive(snapshot.BleedScrimHeight, LiquidDockRenderMetrics.BleedScrimHeight * visualScale);
        var scrimTop = bottomY - SanitizeNonNegative(snapshot.BleedScrimTopOffset, LiquidDockRenderMetrics.BleedScrimTopOffset * visualScale);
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
            var slotClip = new RectangleGeometry(slotRect);
            slotClip.Freeze();

            dc.PushClip(slotClip);

            DrawBleedArtwork(dc, item, i, count, colL, colR, slotW, slotRect, bottomY, dockHeight, visualScale, reducedMotion, palette);

            // Idle darkening veil fades cleanly to zero on the hovered cover.
            var veilOpacity = veilBaseOpacity * (1.0 - hover);
            if (veilOpacity > 0.001 && !palette.HighContrast)
            {
                var veilFill = LiquidDockVisualResources.GetBleedVeilFill(veilOpacity);
                if (veilFill is not null)
                    dc.DrawRectangle(veilFill, null, slotRect);
            }

            // Dark bottom scrim ONLY behind the selected/hovered bleed title.
            // High Contrast uses a tight backing pill directly behind the title instead.
            var scrimOpacity = hover * scrimMaxOpacity;
            if (scrimOpacity > 0.001 && !palette.HighContrast)
            {
                var scrimRect = new Rect(colL, scrimTop, slotW, scrimHeight);
                dc.PushOpacity(scrimOpacity);
                dc.DrawRectangle(palette.BleedScrimFill, null, scrimRect);
                dc.Pop();
            }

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

        dc.Pop(); // silhouette clip

        if (pushLayerOpacity)
            dc.Pop();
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
            : (bottomY - dockHeight * 0.5) - localLift * 0.62;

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

        var targetSquare = new Rect(centerX - span * 0.5, centerY - span * 0.5, span, span);
        var drawRect = LiquidDockGeometryBuilder.ComputeAspectFillRect(item.Artwork, targetSquare);
        if (!drawRect.IsEmpty)
            dc.DrawImage(item.Artwork, drawRect);
    }

    private void DrawCirclesMedallions(
        DrawingContext dc,
        IReadOnlyList<LiquidDockItemRenderState> items,
        double circlesOpacity,
        double visualScale,
        in LiquidDockPalette palette)
    {
        var pushLayerOpacity = circlesOpacity < 0.999;
        if (pushLayerOpacity)
            dc.PushOpacity(circlesOpacity);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!double.IsFinite(item.CenterX) || !double.IsFinite(item.CircleCenterY))
                continue;

            var radius = SanitizePositive(item.CircleRadius, LiquidDockRenderMetrics.MedallionRadius * visualScale);
            var scale = SanitizePositive(item.CircleScale, 1.0);
            var scaledRadius = radius * scale;
            if (scaledRadius <= 0.5)
                continue;

            var center = new Point(item.CenterX, item.CircleCenterY);
            var clipGeometry = new EllipseGeometry(center, scaledRadius, scaledRadius);
            clipGeometry.Freeze();
            var targetRect = new Rect(
                center.X - scaledRadius,
                center.Y - scaledRadius,
                scaledRadius * 2.0,
                scaledRadius * 2.0);

            dc.PushClip(clipGeometry);
            dc.DrawRectangle(palette.ArtworkFallbackFill, null, targetRect);

            if (item.Artwork is not null)
            {
                var drawRect = LiquidDockGeometryBuilder.ComputeAspectFillRect(item.Artwork, targetRect);
                if (!drawRect.IsEmpty)
                    dc.DrawImage(item.Artwork, drawRect);
            }

            dc.Pop();

            // Subtle inner medallion ring sits 0.5px (scaled) inside the artwork edge.
            var ringRadius = Math.Max(0.5, scaledRadius - 0.5 * scale * visualScale);
            var baseRingPen = palette.ResolveMedallionRingPen(item.IsRunning, item.IsFocused, item.HoverProgress);
            var ringPen = _resources.GetScaledPen(baseRingPen, visualScale);
            dc.DrawEllipse(null, ringPen, center, ringRadius, ringRadius);
        }

        if (pushLayerOpacity)
            dc.Pop();
    }

    private void DrawTitlesLayer(
        DrawingContext dc,
        LiquidDockRenderSnapshot snapshot,
        IReadOnlyList<LiquidDockItemRenderState> items,
        double stageW,
        double bottomY,
        double pixelsPerDip,
        double visualScale,
        bool reducedMotion,
        in LiquidDockPalette palette)
    {
        var baselineOffset = SanitizeNonNegative(
            snapshot.TitleBaselineOffset,
            LiquidDockRenderMetrics.TitleBaselineOffset * visualScale);
        var rawFontSize = LiquidDockRenderMetrics.TitleFontSize * visualScale;
        var fontSize = Math.Max(LiquidDockRenderMetrics.MinimumReadableTitleFontSize, rawFontSize);
        var isClampedFont = fontSize > rawFontSize + 1e-6;
        var fontLayoutScale = fontSize / LiquidDockRenderMetrics.TitleFontSize;
        var useNarrowReadabilityBacking = visualScale < 0.70;
        var pillTopY = bottomY - SanitizeNonNegative(
            snapshot.RunningPillTopOffset,
            LiquidDockRenderMetrics.RunningPillTopOffset * visualScale);
        var pillTopFromBottom = Math.Max(0.0, bottomY - pillTopY);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var visibility = Clamp01(item.TitleVisibility);
            if (visibility <= 0.002 || string.IsNullOrEmpty(item.Title) || !double.IsFinite(item.CenterX))
                continue;

            var edgeMargin = Math.Min(4.0, stageW * 0.02);
            var usableStageW = Math.Max(16.0, stageW - edgeMargin * 2.0);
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

            var slideOffset = reducedMotion
                ? 0.0
                : (1.0 - visibility) * LiquidDockRenderMetrics.TitleHiddenSlideOffset * visualScale;

            var hasFocusChip = item.IsFocused;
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
            var maxBaselineOffset = Math.Max(0.0, bottomY - formatted.Baseline - padY);
            if (effectiveBaselineOffset > maxBaselineOffset)
                effectiveBaselineOffset = maxBaselineOffset;

            var baselineY = bottomY - effectiveBaselineOffset + slideOffset;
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
                    if (hasFocusChip)
                    {
                        var focusPen = _resources.GetScaledPen(palette.TitleFocusBorderPen, fontLayoutScale);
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

    private static void DrawRunningPillsLayer(
        DrawingContext dc,
        LiquidDockRenderSnapshot snapshot,
        IReadOnlyList<LiquidDockItemRenderState> items,
        double bottomY,
        double modeT,
        double visualScale,
        bool reducedMotion,
        in LiquidDockPalette palette)
    {
        var pillWidth =
            (LiquidDockRenderMetrics.RunningPillBleedWidth * modeT +
             LiquidDockRenderMetrics.RunningPillCircleWidth * (1.0 - modeT)) * visualScale;
        var pillHeight = SanitizePositive(
            snapshot.RunningPillHeight,
            LiquidDockRenderMetrics.RunningPillHeight * visualScale);
        var pillRadius = Math.Min(LiquidDockRenderMetrics.RunningPillRadius * visualScale, pillHeight * 0.5);
        var pillY = bottomY - SanitizeNonNegative(
            snapshot.RunningPillTopOffset,
            LiquidDockRenderMetrics.RunningPillTopOffset * visualScale);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!item.IsRunning || !double.IsFinite(item.CenterX))
                continue;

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

        if (snapshot.Items.Count > 0)
        {
            var radius = snapshot.Items[0].CircleRadius;
            if (double.IsFinite(radius) && radius > 0.0
                && Math.Abs(radius - LiquidDockRenderMetrics.MedallionRadius) > 1e-6)
            {
                return radius / LiquidDockRenderMetrics.MedallionRadius;
            }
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
        if (_subscribedSystemEvents)
            return;

        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        _subscribedSystemEvents = true;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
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

    private static double Clamp01(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static double SanitizePositive(double value, double fallback) =>
        double.IsFinite(value) && value > 0.0 ? value : fallback;

    private static double SanitizeNonNegative(double value, double fallback) =>
        double.IsFinite(value) && value >= 0.0 ? value : fallback;
}
