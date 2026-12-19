using System.Windows;
using System.Windows.Media;
using GameShelf.App.Presentation;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>One placeholder icon in the illustrative Dock settings preview.</summary>
public readonly record struct DockPreviewItem(int Index, Rect Bounds, double Scale, bool Highlighted);

/// <summary>Illustrative tray and icon bounds for the Dock settings preview.</summary>
public sealed record DockPreviewResult(Rect Tray, IReadOnlyList<DockPreviewItem> Items);

/// <summary>
/// Deterministic layout for the Settings-only Dock illustration. It is not the
/// Dock view geometry or motion model and must not be used for desktop placement.
/// </summary>
public static class DockPreviewLayout
{
    public const int ItemCount = 5;
    public const int HighlightedIndex = 2;
    public const double PeakScale = 2.25;
    public const double GapRatio = 0.3;
    public const double TrayPadding = 8;
    public const double ViewportWidth = 800;
    public const double ViewportHeight = 280;
    public const double BaselineInset = 12;
    private const double BottomOffsetScale = 0.4;
    private static readonly double[] Scales = [1.1, 1.4, 2.25, 1.4, 1.1];

    /// <summary>
    /// Places a five-icon tray inside the illustrative work area. Larger icon sizes
    /// enlarge the tray and icons, horizontal position moves the group, and the bottom
    /// offset raises it. Values outside the supported settings bounds are clamped.
    /// </summary>
    public static DockPreviewResult Calculate(double iconSize, double horizontalPosition, double bottomOffset)
    {
        if (!double.IsFinite(iconSize) || !double.IsFinite(horizontalPosition) || !double.IsFinite(bottomOffset))
            throw new ArgumentOutOfRangeException(nameof(iconSize), "Dock preview values must be finite.");
        var size = Math.Clamp(iconSize, UserSettings.MinimumDockIconSize, UserSettings.MaximumDockIconSize);
        var position = Math.Clamp(horizontalPosition, 0, 1);
        var offset = Math.Clamp(bottomOffset, 0, UserSettings.MaximumDockBottomOffset);
        var gap = size * GapRatio;
        var centers = new double[ItemCount];
        centers[HighlightedIndex] = 0;
        for (var i = HighlightedIndex - 1; i >= 0; i--)
            centers[i] = centers[i + 1] - ((Scales[i] + Scales[i + 1]) / 2 * size + gap);
        for (var i = HighlightedIndex + 1; i < ItemCount; i++)
            centers[i] = centers[i - 1] + ((Scales[i] + Scales[i - 1]) / 2 * size + gap);

        // The magnified group can be wider than the resting tray. Position the whole
        // group so no icon or tray is clipped at either end of the illustration.
        var halfEnvelope = -centers[0] + Scales[0] * size / 2;
        var trayWidth = ItemCount * size + (ItemCount - 1) * gap + TrayPadding * 2;
        var groupWidth = Math.Max(halfEnvelope * 2, trayWidth);
        var groupLeft = position * (ViewportWidth - groupWidth);
        var center = groupLeft + groupWidth / 2;
        var trayBottom = ViewportHeight - BaselineInset - offset * BottomOffsetScale;
        var trayHeight = size + TrayPadding * 2;
        var tray = new Rect(center - trayWidth / 2, trayBottom - trayHeight, trayWidth, trayHeight);
        var items = new DockPreviewItem[ItemCount];
        for (var i = 0; i < ItemCount; i++)
        {
            var width = size * Scales[i];
            items[i] = new(i, new Rect(center + centers[i] - width / 2,
                trayBottom - TrayPadding - width, width, width), Scales[i], i == HighlightedIndex);
        }
        return new(tray, items);
    }
}

/// <summary>Illustrative, noninteractive Dock tray shown in Settings. It accepts no input.</summary>
public sealed class DockSettingsPreview : FrameworkElement
{
    private static readonly Brush HighlightStroke = Frozen(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
    private static readonly Brush BaselineBrush = Frozen(Color.FromArgb(0x44, 0x80, 0x80, 0x80));
    private static readonly Brush[] IconFills =
    [
        Frozen(Color.FromRgb(0x6C, 0x7A, 0x89)), Frozen(Color.FromRgb(0x8E, 0x6E, 0x53)),
        Frozen(Color.FromRgb(0x5B, 0x7B, 0x6A)), Frozen(Color.FromRgb(0x7A, 0x5C, 0x78)),
        Frozen(Color.FromRgb(0x6B, 0x6F, 0x8A))
    ];
    private static readonly Pen HighlightPen = FrozenPen(HighlightStroke, 1.5);
    private static readonly Pen BaselinePen = FrozenPen(BaselineBrush, 1, dashed: true);
    private static readonly Pen TrayBorderPen = FrozenPen(DockAppearance.TrayBorderBrush(), 1);
    // Not frozen: the system brush itself tracks the high-contrast palette.
    private static readonly Pen HighContrastTrayBorderPen = new(SystemColors.WindowTextBrush, 1);

    /// <summary>Tray border brush matching the real tray, including the high-contrast override.</summary>
    internal static Brush ResolveTrayBorderBrush(bool highContrast) =>
        highContrast ? SystemColors.WindowTextBrush : DockAppearance.TrayBorderBrush();
    public bool Connected { get; set; }
    private DockBackgroundSpec _backgroundSpec = DockBackgroundSpec.Default;
    private bool _shadowEnabled = UserSettings.DefaultDockShadow;
    private double _shadowOpacity = UserSettings.DefaultDockShadowOpacity;
    private double _iconSize = UserSettings.DefaultDockIconSize;
    private double _horizontalPosition = UserSettings.DefaultDockHorizontalPosition;
    private double _bottomOffset = UserSettings.DefaultDockBottomOffset;

    public DockSettingsPreview()
    {
        IsHitTestVisible = false;
        Focusable = false;
    }

    public double IconSize
    {
        get => _iconSize;
        set => SetValue(ref _iconSize, value, UserSettings.DefaultDockIconSize);
    }

    public double HorizontalPosition
    {
        get => _horizontalPosition;
        set => SetValue(ref _horizontalPosition, value, UserSettings.DefaultDockHorizontalPosition);
    }

    public double BottomOffset
    {
        get => _bottomOffset;
        set => SetValue(ref _bottomOffset, value, UserSettings.DefaultDockBottomOffset);
    }

    /// <summary>Material drawn for the tray; resolved through the shared DockAppearance API.</summary>
    public DockBackgroundSpec BackgroundSpec
    {
        get => _backgroundSpec;
        set
        {
            if (_backgroundSpec.Equals(value)) return;
            _backgroundSpec = value;
            InvalidateVisual();
        }
    }

    public DockBackgroundKind BackgroundKind => _backgroundSpec.Kind;

    public bool ShadowEnabled
    {
        get => _shadowEnabled;
        set
        {
            if (_shadowEnabled == value) return;
            _shadowEnabled = value;
            InvalidateVisual();
        }
    }

    public double ShadowOpacity
    {
        get => _shadowOpacity;
        set
        {
            var next = ClampOpacity(value);
            if (Math.Abs(_shadowOpacity - next) < 0.0001) return;
            _shadowOpacity = next;
            InvalidateVisual();
        }
    }

    public void Update(double iconSize, double horizontalPosition, double bottomOffset, DockBackgroundSpec background,
        bool shadowEnabled, double shadowOpacity)
    {
        _iconSize = FiniteOr(iconSize, UserSettings.DefaultDockIconSize);
        _horizontalPosition = FiniteOr(horizontalPosition, UserSettings.DefaultDockHorizontalPosition);
        _bottomOffset = FiniteOr(bottomOffset, UserSettings.DefaultDockBottomOffset);
        _backgroundSpec = background;
        _shadowEnabled = shadowEnabled && !Connected;
        _shadowOpacity = ClampOpacity(shadowOpacity);
        InvalidateVisual();
    }

    public void Update(double iconSize, double horizontalPosition, double bottomOffset, DockBackgroundSpec background) =>
        Update(iconSize, horizontalPosition, bottomOffset, background, _shadowEnabled, _shadowOpacity);

    public void Update(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Connected = settings.DockStyle == DockStyle.Connected;
        Update(settings.DockIconSize, settings.DockHorizontalPosition, settings.DockBottomOffset,
            DockBackgroundSpec.From(settings), settings.DockShadow, settings.DockShadowOpacity);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var result = DockPreviewLayout.Calculate(_iconSize, _horizontalPosition, Connected ? 0 : _bottomOffset);
        var baseline = DockPreviewLayout.ViewportHeight - DockPreviewLayout.BaselineInset;
        // Illustrative wallpaper behind the tray so translucent materials read clearly.
        drawingContext.DrawRectangle(DockBackgroundSwatch.IllustrativeWallpaper, null,
            new Rect(0, 0, DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight));
        drawingContext.DrawLine(BaselinePen, new Point(16, baseline), new Point(DockPreviewLayout.ViewportWidth - 16, baseline));
        var highContrast = SystemParameters.HighContrast;
        var trayPen = highContrast ? HighContrastTrayBorderPen : TrayBorderPen;
        var trayBrush = DockAppearance.ResolveBackground(_backgroundSpec, highContrast);
        var trayRadius = result.Tray.Height / 2;
        var shadowVisible = !Connected && _shadowEnabled && _shadowOpacity > 0;
        if (shadowVisible)
        {
            var shadowRect = result.Tray;
            shadowRect.Offset(0, 3);
            shadowRect.Inflate(2, 2);
            var alpha = (byte)Math.Round(0x66 * _shadowOpacity);
            drawingContext.DrawRoundedRectangle(Frozen(Color.FromArgb(alpha, 0, 0, 0)), null,
                shadowRect, trayRadius + 2, trayRadius + 2);
        }
        if (Connected)
        {
            var rect = result.Tray;
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(rect.BottomLeft, true, true);
                context.LineTo(new Point(rect.Left, rect.Top + trayRadius), true, false);
                context.QuadraticBezierTo(rect.TopLeft, new Point(rect.Left + trayRadius, rect.Top), true, false);
                context.LineTo(new Point(rect.Right - trayRadius, rect.Top), true, false);
                context.QuadraticBezierTo(rect.TopRight, new Point(rect.Right, rect.Top + trayRadius), true, false);
                context.LineTo(rect.BottomRight, true, false);
            }
            drawingContext.DrawGeometry(trayBrush, trayPen, geometry);
        }
        else drawingContext.DrawRoundedRectangle(trayBrush, trayPen, result.Tray, trayRadius, trayRadius);
        foreach (var item in result.Items)
        {
            var radius = Math.Min(item.Bounds.Width, item.Bounds.Height) / 2;
            drawingContext.DrawRoundedRectangle(IconFills[item.Index % IconFills.Length],
                item.Highlighted ? HighlightPen : null, item.Bounds, radius, radius);
        }
    }

    private void SetValue(ref double field, double value, double fallback)
    {
        var next = FiniteOr(value, fallback);
        if (field.Equals(next)) return;
        field = next;
        InvalidateVisual();
    }

    private static double FiniteOr(double value, double fallback) => double.IsFinite(value) ? value : fallback;

    private static double ClampOpacity(double value) => Math.Clamp(FiniteOr(value, UserSettings.DefaultDockShadowOpacity),
        UserSettings.MinimumDockShadowOpacity, UserSettings.MaximumDockShadowOpacity);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Brush brush, double thickness, bool dashed = false)
    {
        var pen = new Pen(brush, thickness);
        if (dashed) pen.DashStyle = new DashStyle(new double[] { 4, 4 }, 0);
        pen.Freeze();
        return pen;
    }
}
