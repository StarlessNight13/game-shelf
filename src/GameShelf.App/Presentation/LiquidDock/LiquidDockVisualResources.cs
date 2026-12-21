using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Resolved frozen brush and pen bundle for one Liquid Dock render pass.
/// Contains zero white glow, white rim, or specular overlay brushes for Liquid Bleed mode.
/// </summary>
internal readonly struct LiquidDockPalette
{
    public required Brush CirclesBodyFill { get; init; }
    public required Pen CirclesTopArcPen { get; init; }
    public required Pen CirclesBottomArcPen { get; init; }
    public required Brush BleedBackdropFill { get; init; }
    public required Brush BleedVeilFill { get; init; }
    public required Brush BleedScrimFill { get; init; }
    public required Pen BleedDividerPen { get; init; }
    public required Brush ArtworkFallbackFill { get; init; }
    public required Pen MedallionRunningRingPen { get; init; }
    public required Pen MedallionFocusRingPen { get; init; }
    public required Brush TitleBrush { get; init; }
    public required Brush? TitleHighContrastBackdropBrush { get; init; }
    public required Brush TitleFocusBackdropBrush { get; init; }
    public required Pen TitleFocusBorderPen { get; init; }
    public required Color TitleColor { get; init; }
    public required Brush RunningPillFill { get; init; }
    public required Brush ShadowBaseFill { get; init; }
    public required Brush RunningHaloInnerFill { get; init; }
    public required Brush RunningHaloOuterFill { get; init; }
    public required bool HighContrast { get; init; }

    public Pen ResolveMedallionRingPen(bool isRunning, bool isFocused, double hoverProgress)
    {
        if (HighContrast)
        {
            if (isRunning || isFocused || hoverProgress > 0.3)
                return MedallionRunningRingPen;
            return CirclesTopArcPen;
        }

        if (isRunning)
            return MedallionRunningRingPen;

        if (isFocused)
            return MedallionFocusRingPen;

        return LiquidDockVisualResources.GetMedallionNeutralRingPen(hoverProgress);
    }
}

/// <summary>
/// Shared frozen brushes, pens, gradients, and bounded <see cref="FormattedText"/> caching
/// used by <see cref="LiquidDockRenderer"/> to keep animated frames allocation-free and
/// completely free of blur or shader effects.
/// </summary>
internal sealed class LiquidDockVisualResources
{
    private const int MaxFormattedTextCacheEntries = 128;
    private const int MedallionRingSteps = 16;

    private static readonly FontFamily TitleFontFamily = new("Inter, Segoe UI");
    private static readonly Typeface TitleTypeface = new(
        TitleFontFamily,
        FontStyles.Normal,
        FontWeights.Medium,
        FontStretches.Normal);

    // Normal dark obsidian palette matching the authoritative HTML reference exactly.
    // Note: Liquid Bleed has zero white shadow, glow, rim, or specular overlay brushes.
    private static readonly Color TitleColorNormal = Color.FromRgb(0xF3, 0xF5, 0xFA);
    private static readonly Color RunningEmerald = Color.FromRgb(0x34, 0xD3, 0x99);

    private static readonly SolidColorBrush ObsidianFill = FrozenSolid(Color.FromRgb(0x11, 0x13, 0x18));
    private static readonly SolidColorBrush BleedBackdrop = FrozenSolid(Color.FromRgb(0x0D, 0x0E, 0x13));
    private static readonly SolidColorBrush BleedVeil = FrozenSolid(Color.FromRgb(0x08, 0x0A, 0x0F));
    private static readonly SolidColorBrush ArtworkFallback = FrozenSolid(Color.FromRgb(0x14, 0x17, 0x20));
    private static readonly SolidColorBrush TitleBrushNormal = FrozenSolid(TitleColorNormal);
    private static readonly SolidColorBrush TitleFocusBackdropNormal = FrozenSolid(Color.FromArgb(0xC8, 0x09, 0x0A, 0x0D));
    private static readonly SolidColorBrush FocusAccentBrushNormal = FrozenSolid(Color.FromArgb(0xCC, 0xE1, 0x14, 0x21));
    private static readonly SolidColorBrush RunningPillNormal = FrozenSolid(RunningEmerald);
    private static readonly SolidColorBrush ShadowBlack = FrozenSolid(Colors.Black);

    // Subtle concentric emerald halo (strictly #34D399, zero white, zero blur shader).
    private static readonly SolidColorBrush RunningHaloInner = FrozenSolid(Color.FromArgb(0x38, 0x34, 0xD3, 0x99));
    private static readonly SolidColorBrush RunningHaloOuter = FrozenSolid(Color.FromArgb(0x18, 0x34, 0xD3, 0x99));

    private static readonly LinearGradientBrush BleedScrimNormal = CreateBleedScrimBrush();

    private static readonly Pen ArcStrokePenNormal = FrozenPen(
        FrozenSolid(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)), // rgba(255, 255, 255, 0.12)
        LiquidDockRenderMetrics.ArcStrokeThickness,
        PenLineCap.Round);

    private static readonly Pen ArcBottomStrokePenNormal = FrozenPen(
        FrozenSolid(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)),
        LiquidDockRenderMetrics.ArcStrokeThickness,
        PenLineCap.Flat);

    private static readonly Pen BleedDividerPenNormal = FrozenPen(
        FrozenSolid(Color.FromArgb(0x8F, 0x06, 0x08, 0x0C)), // rgba(6, 8, 12, 0.56)
        LiquidDockRenderMetrics.DividerThickness,
        PenLineCap.Flat);

    private static readonly Pen MedallionRunningPenNormal = FrozenPen(
        FrozenSolid(Color.FromArgb(0xEB, 0x34, 0xD3, 0x99)), // rgba(52, 211, 153, 0.92)
        LiquidDockRenderMetrics.MedallionRunningRingThickness,
        PenLineCap.Flat);

    private static readonly Pen MedallionFocusPenNormal = FrozenPen(
        FocusAccentBrushNormal,
        LiquidDockRenderMetrics.MedallionRunningRingThickness,
        PenLineCap.Flat);

    private static readonly Pen TitleFocusBorderPenNormal = FrozenPen(
        FocusAccentBrushNormal,
        1.0,
        PenLineCap.Round);

    // Pre-frozen quantized ring pens interpolating smoothly from 0.18 idle to 0.42 hover alpha.
    private static readonly Pen[] MedallionNeutralRingPens = CreateMedallionNeutralRingPens();
    private static readonly SolidColorBrush?[] ShadowAlphaFills = new SolidColorBrush?[256];
    private static readonly SolidColorBrush?[] BleedVeilAlphaFills = new SolidColorBrush?[256];

    private static readonly LiquidDockPalette NormalPalette = new()
    {
        CirclesBodyFill = ObsidianFill,
        CirclesTopArcPen = ArcStrokePenNormal,
        CirclesBottomArcPen = ArcBottomStrokePenNormal,
        BleedBackdropFill = BleedBackdrop,
        BleedVeilFill = BleedVeil,
        BleedScrimFill = BleedScrimNormal,
        BleedDividerPen = BleedDividerPenNormal,
        ArtworkFallbackFill = ArtworkFallback,
        MedallionRunningRingPen = MedallionRunningPenNormal,
        MedallionFocusRingPen = MedallionFocusPenNormal,
        TitleBrush = TitleBrushNormal,
        TitleHighContrastBackdropBrush = null,
        TitleFocusBackdropBrush = TitleFocusBackdropNormal,
        TitleFocusBorderPen = TitleFocusBorderPenNormal,
        TitleColor = TitleColorNormal,
        RunningPillFill = RunningPillNormal,
        ShadowBaseFill = ShadowBlack,
        RunningHaloInnerFill = RunningHaloInner,
        RunningHaloOuterFill = RunningHaloOuter,
        HighContrast = false
    };

    private readonly Dictionary<FormattedTextCacheKey, LinkedListNode<TitleCacheEntry>> _titleCache = new();
    private readonly LinkedList<TitleCacheEntry> _titleLru = new();
    private HighContrastBundle? _highContrastBundle;
    private ScaledPenCache? _scaledPenCache;

    internal int TitleCacheCount => _titleCache.Count;
    internal long TitleCacheHits { get; private set; }
    internal long TitleCacheMisses { get; private set; }
    internal long TitleCacheEvictions { get; private set; }

    public LiquidDockPalette ResolvePalette(bool highContrast)
    {
        if (!highContrast)
            return NormalPalette;

        var window = SystemColors.WindowColor;
        var text = SystemColors.WindowTextColor;
        var highlight = SystemColors.HighlightColor;

        if (_highContrastBundle is { } cached &&
            cached.WindowColor == window &&
            cached.TextColor == text &&
            cached.HighlightColor == highlight)
        {
            return cached.Palette;
        }

        var windowBrush = FrozenSolid(window);
        var textBrush = FrozenSolid(text);
        var highlightBrush = FrozenSolid(highlight);
        var textPen = FrozenPen(textBrush, 1.0, PenLineCap.Round);
        var textBottomPen = FrozenPen(textBrush, 1.0, PenLineCap.Flat);
        var highlightPen = FrozenPen(highlightBrush, 2.0, PenLineCap.Flat);
        var titleFocusBorderPen = FrozenPen(highlightBrush, 1.0, PenLineCap.Round);

        var palette = new LiquidDockPalette
        {
            CirclesBodyFill = windowBrush,
            CirclesTopArcPen = textPen,
            CirclesBottomArcPen = textBottomPen,
            BleedBackdropFill = windowBrush,
            BleedVeilFill = windowBrush,
            BleedScrimFill = windowBrush,
            BleedDividerPen = textBottomPen,
            ArtworkFallbackFill = windowBrush,
            MedallionRunningRingPen = highlightPen,
            MedallionFocusRingPen = highlightPen,
            TitleBrush = textBrush,
            TitleHighContrastBackdropBrush = windowBrush,
            TitleFocusBackdropBrush = windowBrush,
            TitleFocusBorderPen = titleFocusBorderPen,
            TitleColor = text,
            RunningPillFill = highlightBrush,
            ShadowBaseFill = Brushes.Transparent,
            RunningHaloInnerFill = Brushes.Transparent,
            RunningHaloOuterFill = Brushes.Transparent,
            HighContrast = true
        };

        _highContrastBundle = new HighContrastBundle(window, text, highlight, palette);
        return palette;
    }

    public static Pen GetMedallionNeutralRingPen(double hoverProgress)
    {
        var t = double.IsFinite(hoverProgress) ? Math.Clamp(hoverProgress, 0.0, 1.0) : 0.0;
        var index = (int)Math.Round(t * MedallionRingSteps);
        return MedallionNeutralRingPens[Math.Clamp(index, 0, MedallionRingSteps)];
    }

    public static SolidColorBrush? GetShadowFill(double alpha) =>
        GetQuantizedAlphaFill(ShadowAlphaFills, alpha, 0x00, 0x00, 0x00);

    public static SolidColorBrush? GetBleedVeilFill(double alpha) =>
        GetQuantizedAlphaFill(BleedVeilAlphaFills, alpha, 0x08, 0x0A, 0x0F);

    private static SolidColorBrush? GetQuantizedAlphaFill(SolidColorBrush?[] cache, double alpha, byte r, byte g, byte b)
    {
        if (!double.IsFinite(alpha) || alpha <= 0.0) return null;
        var quantized = (int)Math.Round(Math.Clamp(alpha, 0.0, 1.0) * 255.0);
        if (quantized <= 0) return null;
        var existing = Volatile.Read(ref cache[quantized]);
        if (existing is not null) return existing;
        var created = FrozenSolid(Color.FromArgb((byte)quantized, r, g, b));
        return Interlocked.CompareExchange(ref cache[quantized], created, null) ?? created;
    }

    public Pen GetScaledPen(Pen basePen, double visualScale)
    {
        if (!double.IsFinite(visualScale) || visualScale <= 0.0 || Math.Abs(visualScale - 1.0) < 0.01)
            return basePen;

        var quantizedScale = Math.Round(visualScale, 3);
        if (_scaledPenCache is null || Math.Abs(_scaledPenCache.Scale - quantizedScale) > 1e-9)
        {
            _scaledPenCache = new ScaledPenCache(quantizedScale);
        }

        if (_scaledPenCache.Pens.TryGetValue(basePen, out var cached))
            return cached;

        var scaled = FrozenPen(basePen.Brush, Math.Max(0.4, basePen.Thickness * quantizedScale), basePen.StartLineCap);
        _scaledPenCache.Pens[basePen] = scaled;
        return scaled;
    }

    public FormattedText GetTitleText(
        string title,
        double pixelsPerDip,
        in LiquidDockPalette palette,
        double maxWidth,
        FlowDirection? explicitFlowDirection = null,
        CultureInfo? culture = null,
        double fontSize = LiquidDockRenderMetrics.TitleFontSize)
    {
        var safeTitle = title ?? string.Empty;
        var safePixelsPerDip = double.IsFinite(pixelsPerDip) && pixelsPerDip > 0.0
            ? pixelsPerDip
            : 1.0;
        var safeFontSize = double.IsFinite(fontSize) && fontSize > 0.0
            ? Math.Max(1.0, Math.Round(fontSize, 3))
            : LiquidDockRenderMetrics.TitleFontSize;
        var layoutScale = safeFontSize / LiquidDockRenderMetrics.TitleFontSize;
        var quantStep = Math.Max(4.0, 16.0 * layoutScale);
        var minQuantWidth = Math.Max(16.0, 48.0 * layoutScale);
        var quantizedWidth = double.IsFinite(maxWidth)
            ? Math.Max(minQuantWidth, Math.Ceiling(maxWidth / quantStep) * quantStep)
            : minQuantWidth;
        var resolvedCulture = culture ?? CultureInfo.CurrentUICulture ?? CultureInfo.InvariantCulture;
        var flowDirection = ResolveTitleFlowDirection(safeTitle, explicitFlowDirection);

        var key = new FormattedTextCacheKey(
            safeTitle,
            safePixelsPerDip,
            safeFontSize,
            palette.TitleColor,
            quantizedWidth,
            flowDirection,
            resolvedCulture.Name);

        if (_titleCache.TryGetValue(key, out var existingNode))
        {
            TitleCacheHits++;
            if (!ReferenceEquals(_titleLru.First, existingNode))
            {
                _titleLru.Remove(existingNode);
                _titleLru.AddFirst(existingNode);
            }

            return existingNode.Value.Text;
        }

        TitleCacheMisses++;

        while (_titleCache.Count >= MaxFormattedTextCacheEntries && _titleLru.Last is { } lruNode)
        {
            _titleLru.RemoveLast();
            _titleCache.Remove(lruNode.Value.Key);
            TitleCacheEvictions++;
        }

        var formatted = new FormattedText(
            safeTitle,
            resolvedCulture,
            flowDirection,
            TitleTypeface,
            safeFontSize,
            palette.TitleBrush,
            safePixelsPerDip)
        {
            TextAlignment = TextAlignment.Center,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = 1,
            MaxTextWidth = quantizedWidth
        };

        var node = new LinkedListNode<TitleCacheEntry>(new TitleCacheEntry(key, formatted));
        _titleLru.AddFirst(node);
        _titleCache[key] = node;
        return formatted;
    }

    internal static FlowDirection ResolveTitleFlowDirection(
        string? title,
        FlowDirection? explicitDirection = null)
    {
        if (explicitDirection is { } explicitDir)
            return explicitDir;

        if (string.IsNullOrEmpty(title))
            return FlowDirection.LeftToRight;

        var isolateDepth = 0;
        foreach (var rune in title.EnumerateRunes())
        {
            var value = rune.Value;

            if (value is 0x2066 or 0x2067 or 0x2068) // LRI, RLI, FSI
            {
                isolateDepth++;
                continue;
            }

            if (value == 0x2069) // PDI
            {
                if (isolateDepth > 0)
                    isolateDepth--;
                continue;
            }

            if (isolateDepth > 0)
                continue;

            if (value == 0x200E) // LRM
                return FlowDirection.LeftToRight;

            if (value is 0x200F or 0x061C) // RLM, ALM
                return FlowDirection.RightToLeft;

            if (!Rune.IsLetter(rune))
                continue;

            return IsRtlScriptLetter(value)
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight;
        }

        return FlowDirection.LeftToRight;
    }

    public void ClearTextCache()
    {
        _titleCache.Clear();
        _titleLru.Clear();
    }

    private static bool IsRtlScriptLetter(int codePoint) =>
        codePoint is
            (>= 0x05D0 and <= 0x05F2) or   // Hebrew
            (>= 0x0620 and <= 0x064A) or   // Arabic letters
            (>= 0x066E and <= 0x06D5) or   // Arabic letters/extensions
            (>= 0x06E5 and <= 0x06EF) or   // Arabic small/extended letters
            (>= 0x06FA and <= 0x06FF) or   // Arabic extended letters
            (>= 0x0710 and <= 0x074F) or   // Syriac
            (>= 0x0750 and <= 0x077F) or   // Arabic Supplement
            (>= 0x0780 and <= 0x07B1) or   // Thaana
            (>= 0x07CA and <= 0x07FA) or   // NKo letters
            (>= 0x0800 and <= 0x086F) or   // Samaritan, Mandaic, Syriac Supplement
            (>= 0x0870 and <= 0x08FF) or   // Arabic Extended-B/A
            (>= 0xFB1D and <= 0xFB4F) or   // Hebrew Presentation Forms
            (>= 0xFB50 and <= 0xFDFF) or   // Arabic Presentation Forms-A
            (>= 0xFE70 and <= 0xFEFC) or   // Arabic Presentation Forms-B
            (>= 0x10800 and <= 0x10FFF) or // Historic RTL scripts
            (>= 0x1E800 and <= 0x1EFFF);   // Mende Kikakui, Adlam, Arabic Math, Siyaq

    private static LinearGradientBrush CreateBleedScrimBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x00, 0x07, 0x08, 0x0B), 0.00),
                new GradientStop(Color.FromArgb(0x9E, 0x07, 0x08, 0x0B), 0.48), // 0.62
                new GradientStop(Color.FromArgb(0xF2, 0x07, 0x08, 0x0B), 1.00)  // 0.95
            }
        };
        brush.Freeze();
        return brush;
    }

    private static Pen[] CreateMedallionNeutralRingPens()
    {
        var pens = new Pen[MedallionRingSteps + 1];
        for (var i = 0; i <= MedallionRingSteps; i++)
        {
            var t = (double)i / MedallionRingSteps;
            var alpha = (byte)Math.Round((0.18 + (0.42 - 0.18) * t) * 255.0);
            pens[i] = FrozenPen(
                FrozenSolid(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF)),
                LiquidDockRenderMetrics.MedallionIdleRingThickness,
                PenLineCap.Flat);
        }

        return pens;
    }

    private static SolidColorBrush FrozenSolid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Brush brush, double thickness, PenLineCap cap)
    {
        var pen = new Pen(brush, thickness)
        {
            StartLineCap = cap,
            EndLineCap = cap,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();
        return pen;
    }

    private sealed class ScaledPenCache(double scale)
    {
        public double Scale { get; } = scale;
        public Dictionary<Pen, Pen> Pens { get; } = new();
    }

    private sealed record HighContrastBundle(
        Color WindowColor,
        Color TextColor,
        Color HighlightColor,
        LiquidDockPalette Palette);

    private readonly record struct FormattedTextCacheKey(
        string Title,
        double PixelsPerDip,
        double FontSize,
        Color TextColor,
        double MaxWidth,
        FlowDirection FlowDirection,
        string CultureName);

    private readonly record struct TitleCacheEntry(
        FormattedTextCacheKey Key,
        FormattedText Text);
}
