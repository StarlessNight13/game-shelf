using System.Windows;
using System.Windows.Media;

namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Opaque display metadata paired with one <see cref="LiquidDockItemSnapshot"/>.
/// Never contains launch, provider or process information.
/// </summary>
public readonly record struct LiquidDockItemMetadata(
    string Id,
    string Title,
    ImageSource? Artwork,
    bool IsRunning,
    bool IsFocused);

/// <summary>
/// Shared metadata-driven adapter used by the Settings preview and available to other
/// detached Liquid Dock surfaces. Maps numeric snapshots to renderer snapshots without
/// any WPF dependency beyond the borrowed <see cref="ImageSource"/>.
/// </summary>
public static class LiquidDockSnapshotAdapter
{
    public static LiquidDockRenderSnapshot ToRenderSnapshot(
        LiquidDockSnapshot numeric,
        IReadOnlyList<LiquidDockItemMetadata> metadata,
        bool highContrast,
        bool reducedMotion)
    {
        ArgumentNullException.ThrowIfNull(numeric);
        ArgumentNullException.ThrowIfNull(metadata);

        var shape = numeric.Shape;
        var scale = shape.Metrics.Scale;

        var topPoints = new Point[shape.TopPoints.Count];
        for (var i = 0; i < topPoints.Length; i++)
            topPoints[i] = new Point(shape.TopPoints[i].X, shape.TopPoints[i].Y);

        var bottomPoints = new Point[shape.BottomPoints.Count];
        for (var i = 0; i < bottomPoints.Length; i++)
            bottomPoints[i] = new Point(shape.BottomPoints[i].X, shape.BottomPoints[i].Y);

        var count = Math.Min(numeric.Items.Count, metadata.Count);
        var items = new LiquidDockItemRenderState[count];
        for (var i = 0; i < count; i++)
        {
            var item = numeric.Items[i];
            var meta = metadata[i];
            items[i] = new LiquidDockItemRenderState
            {
                Id = meta.Id,
                Title = meta.Title,
                Artwork = meta.Artwork,
                SlotLeft = item.Bounds.Left,
                SlotRight = item.Bounds.Right,
                CenterX = item.CenterX,
                BleedImageCenterY = (item.ImageBounds.Top + item.ImageBounds.Bottom) * 0.5,
                BleedImageSpan = item.ImageBounds.Width,
                // ImageBounds already incorporates the numeric wave zoom multiplier.
                BleedImageScale = 1.0,
                HoverProgress = item.Hover,
                TitleVisibility = item.TitleOpacity,
                LocalWaveLift = item.LocalWaveHeight,
                IsRunning = meta.IsRunning,
                IsFocused = meta.IsFocused
            };
        }

        return new LiquidDockRenderSnapshot
        {
            Contour = new LiquidDockContourSnapshot
            {
                TopContour = topPoints,
                BottomContour = bottomPoints,
                StageWidth = shape.Metrics.StageWidth,
                StageHeight = shape.Metrics.StageHeight,
                BottomY = shape.DockBottomY
            },
            Items = items,
            EdgeMix = shape.EdgeT,
            DockHeight = shape.FloatingDockHeight
                + (shape.EdgeHeight - shape.FloatingDockHeight) * shape.EdgeT,
            MaxWaveLift = shape.PeakHeight,
            HighContrast = highContrast,
            ReducedMotion = reducedMotion,
            VisualScale = scale,
            TitleBaselineOffset = LiquidDockGeometry.LabelVerticalOffset * scale,
            RunningPillTopOffset = LiquidDockGeometry.EdgeLabelBottom * scale,
            RunningPillHeight = LiquidDockRenderMetrics.RunningPillHeight * scale,
            BleedScrimHeight = LiquidDockRenderMetrics.BleedScrimHeight * scale,
            BleedScrimTopOffset = LiquidDockRenderMetrics.BleedScrimTopOffset * scale,
            ExtendOuterCoversToStageEdges = true
        };
    }
}

/// <summary>
/// Neutral display metadata paired with one <see cref="LiquidDockItemSnapshot"/>.
/// Never contains launch, provider or process information.
/// </summary>
public readonly record struct LiquidDockRenderItem(
    string Id,
    string Title,
    ImageSource? Artwork,
    bool IsHero = false,
    ImageSource? Logo = null);

/// <summary>
/// Adapter options shared by the live Dock surface and the Settings illustration.
/// Coordinates are in the numeric snapshot's local stage space; <see cref="OffsetX"/>
/// shifts the complete rendered dock horizontally (for example to scroll a large library).
/// </summary>
public readonly record struct LiquidDockRenderOptions(
    bool HighContrast = false,
    bool ReducedMotion = false,
    double OffsetX = 0,
    int FirstIndex = 0,
    int LastIndex = -1,
    IReadOnlySet<string>? RunningIds = null,
    string? FocusedId = null,
    int FocusedIndex = -1,
    bool ExtendOuterCoversToStageEdges = true,
    IReadOnlyList<LiquidDockItemEffectState>? ItemEffects = null,
    IReadOnlyList<LiquidDockPoint>? ContourTopOverride = null,
    IReadOnlyList<LiquidDockPoint>? ContourBottomOverride = null);

/// <summary>
/// Shared adapter from the WPF-neutral numeric <see cref="LiquidDockSimulation"/> snapshot to
/// the engine-neutral <see cref="LiquidDockRenderSnapshot"/> consumed by
/// <see cref="LiquidDockRenderer"/>. Supports optional horizontal offset and a visible item
/// slice so large libraries stay bounded while the silhouette remains continuous.
/// </summary>
public static class LiquidDockRenderSnapshotAdapter
{
    public static LiquidDockRenderSnapshot ToRenderSnapshot(
        LiquidDockSnapshot numeric,
        IReadOnlyList<LiquidDockRenderItem> items,
        LiquidDockRenderOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(numeric);
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count != numeric.Count)
            throw new ArgumentException("Liquid Dock render items must match the numeric snapshot count.", nameof(items));
        if (!double.IsFinite(options.OffsetX))
            throw new ArgumentOutOfRangeException(nameof(options), options.OffsetX, "Liquid Dock render offset must be finite.");

        var first = options.FirstIndex;
        var last = options.LastIndex < 0 ? numeric.Items.Count - 1 : options.LastIndex;
        if (numeric.Items.Count == 0)
        {
            first = 0;
            last = -1;
        }
        else if (first < 0 || last < first || last >= numeric.Items.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(options),
                $"Liquid Dock render item range {first}..{last} is outside 0..{numeric.Items.Count - 1}.");
        }

        var shape = numeric.Shape;
        var scale = shape.Metrics.Scale;
        var offsetX = options.OffsetX;

        var sourceTop = options.ContourTopOverride is { Count: >= 2 } topOv ? topOv : shape.TopPoints;
        var sourceBottom = options.ContourBottomOverride is { Count: >= 2 } botOv ? botOv : shape.BottomPoints;
        var topPoints = new Point[sourceTop.Count];
        for (var i = 0; i < topPoints.Length; i++)
            topPoints[i] = new Point(sourceTop[i].X + offsetX, sourceTop[i].Y);

        var bottomPoints = new Point[sourceBottom.Count];
        for (var i = 0; i < bottomPoints.Length; i++)
            bottomPoints[i] = new Point(sourceBottom[i].X + offsetX, sourceBottom[i].Y);

        var count = last >= first ? last - first + 1 : 0;
        var renderItems = new LiquidDockItemRenderState[count];
        for (var i = 0; i < count; i++)
        {
            var index = first + i;
            var item = numeric.Items[index];
            var meta = items[index];
            var id = meta.Id ?? string.Empty;
            var effect = options.ItemEffects is not null && i < options.ItemEffects.Count
                ? options.ItemEffects[i]
                : LiquidDockItemEffectState.Identity;
            renderItems[i] = new LiquidDockItemRenderState
            {
                Id = id,
                Title = meta.Title ?? string.Empty,
                Artwork = meta.Artwork,
                IsHero = meta.IsHero,
                Logo = meta.Logo,
                SlotLeft = item.Bounds.Left + offsetX,
                SlotRight = item.Bounds.Right + offsetX,
                CenterX = item.CenterX + offsetX,
                BleedImageCenterY = (item.ImageBounds.Top + item.ImageBounds.Bottom) * 0.5,
                BleedImageSpan = item.ImageBounds.Width,
                // ImageBounds already incorporates the numeric wave zoom multiplier.
                BleedImageScale = 1.0,
                HoverProgress = item.Hover,
                TitleVisibility = item.TitleOpacity,
                LocalWaveLift = item.LocalWaveHeight,
                SweepProgress = item.SweepProgress,
                SweepOpacity = item.SweepOpacity,
                ExtraDim = item.ExtraDim,
                IsRunning = options.RunningIds?.Contains(id) == true,
                IsFocused = (options.FocusedIndex >= 0 && options.FocusedIndex == index)
                    || (options.FocusedId is not null && string.Equals(options.FocusedId, id, StringComparison.Ordinal)),
                Effect = effect
            };
        }

        return new LiquidDockRenderSnapshot
        {
            Contour = new LiquidDockContourSnapshot
            {
                TopContour = topPoints,
                BottomContour = bottomPoints,
                StageWidth = shape.Metrics.StageWidth,
                StageHeight = shape.Metrics.StageHeight,
                BottomY = shape.DockBottomY
            },
            Items = renderItems,
            EdgeMix = shape.EdgeT,
            DockHeight = shape.FloatingDockHeight
                + (shape.EdgeHeight - shape.FloatingDockHeight) * shape.EdgeT,
            MaxWaveLift = shape.PeakHeight,
            HighContrast = options.HighContrast,
            ReducedMotion = options.ReducedMotion,
            VisualScale = scale,
            TitleBaselineOffset = LiquidDockGeometry.LabelVerticalOffset * scale,
            RunningPillTopOffset = LiquidDockGeometry.EdgeLabelBottom * scale,
            RunningPillHeight = LiquidDockRenderMetrics.RunningPillHeight * scale,
            BleedScrimHeight = LiquidDockRenderMetrics.BleedScrimHeight * scale,
            BleedScrimTopOffset = LiquidDockRenderMetrics.BleedScrimTopOffset * scale,
            ExtendOuterCoversToStageEdges = options.ExtendOuterCoversToStageEdges
        };
    }
}
