using GameShelf.App.Presentation;
using GameShelf.App.Presentation.LiquidDock;
using GameShelf.Core.Settings;

namespace GameShelf.App.Artwork;

/// <summary>
/// Pure layout-to-decode-size math. Every result is at least the largest device-pixel size the layout can draw,
/// rounded up to a few steps so small preference changes keep the same value. Unusable input means a full decode.
/// </summary>
internal static class ArtworkDecodeSizing
{
    // Item size × DPI scale. Anything above the last step is within reach of the 660×930 cap.
    private static readonly double[] ShelfSteps = [0.75, 1, 1.25, 1.5, 1.75, 2];
    // Side of the Liquid Bleed artwork square in device pixels.
    private static readonly int[] DockSteps = [192, 256, 320, 384, 448, 512, 640, 768];

    /// <summary>Largest wave zoom of a Dock cover: the wave ratio is clamped to 1.2.</summary>
    internal const double DockWaveZoom = 1 + 1.2 * LiquidDockRenderMetrics.BleedWaveScaleBoost;
    /// <summary>Covers the transient item transforms: launch zoom (at most 1.18) and Aurora melt width (at most 1.24).</summary>
    internal const double DockMagnification = 1.25;

    /// <param name="maximumDpiScale">Largest DPI scale of any monitor (1 = 96 DPI).</param>
    /// <param name="maximumWorkAreaWidth">Widest monitor work area in DIPs; only used by Dock.</param>
    /// <param name="gameCount">Games shown; only used by Dock, where fewer games mean wider covers.</param>
    internal static ArtworkDecodeTarget For(LayoutMode layout, UserSettings settings, double maximumDpiScale,
        double maximumWorkAreaWidth, int gameCount) => layout == LayoutMode.Dock
        ? Dock(settings.DockHeight, settings.DockWidthPercent, maximumWorkAreaWidth, gameCount, maximumDpiScale)
        : Shelf(settings.ShelfItemScale, maximumDpiScale);

    internal static ArtworkDecodeTarget Shelf(double itemScale, double maximumDpiScale)
    {
        var scale = itemScale * maximumDpiScale;
        if (!IsPositive(itemScale) || !IsPositive(maximumDpiScale)) return ArtworkDecodeTarget.ShelfFull;
        foreach (var step in ShelfSteps)
            if (scale <= step + 1e-6)
                return new(Pixels((ShelfMetrics.CoverWidth - 2 * ShelfMetrics.CaseBorderThickness) * step),
                    Pixels(ShelfMetrics.CaseInnerHeight * step),
                    Pixels(ShelfMetrics.SpineInnerWidth * step), Pixels(ShelfMetrics.CaseInnerHeight * step));
        return ArtworkDecodeTarget.ShelfFull;
    }

    internal static ArtworkDecodeTarget Dock(double dockHeight, double widthPercent, double workAreaWidth,
        int gameCount, double maximumDpiScale)
    {
        if (!IsPositive(dockHeight) || !IsPositive(widthPercent) || !IsPositive(workAreaWidth) || !IsPositive(maximumDpiScale))
            return ArtworkDecodeTarget.Full;
        // Same sizing as DockView: icon from height, then a responsive column per game across the stage.
        var icon = Math.Clamp(dockHeight * LiquidDockMetrics.ReferenceIconSize / LiquidDockMetrics.ReferenceStageHeight,
            UserSettings.MinimumDockIconSize, UserSettings.MaximumDockIconSize);
        var scale = icon / LiquidDockMetrics.ReferenceIconSize;
        var stageWidth = workAreaWidth * Math.Min(widthPercent, 100) / 100;
        var count = Math.Max(1, gameCount);
        var metrics = new LiquidDockMetrics
        {
            IconSize = icon,
            StageWidth = stageWidth,
            StageHeight = LiquidDockMetrics.ReferenceStageHeight * scale,
            BleedColumnWidth = Math.Max(30 * scale, (stageWidth - 12 * scale) / count)
        };
        // The widest cover is a hovered end cover, which also spans up to 6 units of stage slack.
        var hovered = LiquidDockLayout.ColumnWidthUnchecked(0, 0, 1, metrics, count) + 6 * scale;
        var span = Math.Max(hovered + LiquidDockRenderMetrics.BleedImageHorizontalPadding * scale,
            (LiquidDockGeometry.EdgeHeightBleed + LiquidDockRenderMetrics.BleedImageVerticalPadding) * scale);
        var pixels = span * DockWaveZoom * DockMagnification * maximumDpiScale;
        foreach (var step in DockSteps)
            if (pixels <= step) return new(step, step);
        return ArtworkDecodeTarget.Full;
    }

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0;
    private static int Pixels(double value) => (int)Math.Ceiling(value - 1e-6);
}
