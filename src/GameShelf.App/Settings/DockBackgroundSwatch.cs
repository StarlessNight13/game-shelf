using System.Windows;
using System.Windows.Media;
using GameShelf.App.Presentation;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>
/// Small material swatch for the Dock Background selector. The material brush
/// from <see cref="DockAppearance.ResolveBackground(DockBackgroundSpec, bool)"/>
/// is drawn over an illustrative wallpaper gradient so Transparent and other
/// translucent materials read clearly. The gradient is illustrative only.
/// </summary>
public sealed class DockBackgroundSwatch : FrameworkElement
{
    private static readonly Pen BorderPen = FrozenPen(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF), 1);
    // Not frozen: the system brush itself tracks the high-contrast palette.
    private static readonly Pen HighContrastBorderPen = new Pen(SystemColors.WindowTextBrush, 1);

    private static readonly Dictionary<(double Width, double Height), RectangleGeometry> ClipGeometryCache = new();
    private static readonly object ClipGeometryCacheLock = new();

    /// <summary>Illustrative wallpaper gradient shown behind translucent materials.</summary>
    internal static readonly Brush IllustrativeWallpaper = CreateWallpaperBrush();

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(DockBackgroundKind), typeof(DockBackgroundSwatch),
        new PropertyMetadata(DockBackgroundKind.Mica, OnVisualChanged));

    // Null means unset: the swatch then renders the defaults for its Kind.
    // A nullable DP keeps default/unset handling on the DP path (XAML and
    // bindings included) instead of a side flag the setter must remember.
    public static readonly DependencyProperty CustomSpecProperty = DependencyProperty.Register(
        nameof(CustomSpec), typeof(DockBackgroundSpec?), typeof(DockBackgroundSwatch),
        new PropertyMetadata(null, OnVisualChanged));

    private bool? _appliedHighContrast;

    public DockBackgroundKind Kind
    {
        get => (DockBackgroundKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>Live custom values applied by the settings editor; keeps <see cref="Kind"/>. Null renders defaults for the kind.</summary>
    public DockBackgroundSpec? CustomSpec
    {
        get => (DockBackgroundSpec?)GetValue(CustomSpecProperty);
        set => SetValue(CustomSpecProperty, value);
    }

    /// <summary>The spec this swatch renders: live custom spec when supplied, otherwise defaults for the kind.</summary>
    public DockBackgroundSpec EffectiveSpec =>
        (CustomSpec ?? DockBackgroundSpec.Default) with { Kind = Kind };

    /// <summary>How many times <see cref="ApplySpec"/> actually changed the rendered material (tests/diagnostics).</summary>
    internal int AppliedSpecCount { get; private set; }

    /// <summary>High-contrast state last applied by <see cref="ApplySpec"/>, or null before the first apply (tests/diagnostics).</summary>
    internal bool? AppliedHighContrast => _appliedHighContrast;

    /// <summary>Border pen for the current theme: the system text brush under high contrast so the swatch edge stays visible.</summary>
    internal static Pen ResolveBorderPen(bool highContrast) =>
        highContrast ? HighContrastBorderPen : BorderPen;

    internal static int CachedClipGeometryCount
    {
        get { lock (ClipGeometryCacheLock) return ClipGeometryCache.Count; }
    }

    /// <summary>
    /// Pushes a live spec for this swatch's kind. No-ops when the material this
    /// kind renders (and the high-contrast state) is unchanged, so field edits
    /// in the settings editor do not re-render every swatch. Fields the kind
    /// does not render are ignored here but retained when a change is applied.
    /// </summary>
    public void ApplySpec(DockBackgroundSpec spec)
    {
        var next = spec with { Kind = Kind };
        var highContrast = SystemParameters.HighContrast;
        if (RenderEquivalent(EffectiveSpec, next) && _appliedHighContrast == highContrast) return;
        _appliedHighContrast = highContrast;
        AppliedSpecCount++;
        if (CustomSpec is { } current && current.Equals(next))
            InvalidateVisual();
        else
            CustomSpec = next;
    }

    internal static RectangleGeometry GetClipGeometry(double width, double height)
    {
        var key = (width, height);
        lock (ClipGeometryCacheLock)
        {
            if (ClipGeometryCache.TryGetValue(key, out var cached)) return cached;
            if (ClipGeometryCache.Count >= 32) ClipGeometryCache.Clear();
            var geometry = new RectangleGeometry(new Rect(0, 0, width, height), 4, 4);
            geometry.Freeze();
            ClipGeometryCache[key] = geometry;
            return geometry;
        }
    }

    private static bool RenderEquivalent(DockBackgroundSpec left, DockBackgroundSpec right)
    {
        if (left.Kind != right.Kind) return false;
        return left.Kind switch
        {
            DockBackgroundKind.CustomColor =>
                left.CustomColor == right.CustomColor && left.CustomOpacity.Equals(right.CustomOpacity),
            DockBackgroundKind.CustomAcrylic =>
                left.CustomTintColor == right.CustomTintColor
                && left.CustomTintOpacity.Equals(right.CustomTintOpacity)
                && left.CustomLuminosity.Equals(right.CustomLuminosity),
            _ => true
        };
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsNaN(Width) ? 36 : Width, double.IsNaN(Height) ? 18 : Height);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth > 0 ? ActualWidth : 36;
        var height = ActualHeight > 0 ? ActualHeight : 18;
        var bounds = new Rect(0, 0, width, height);
        // PushClip returns void in WPF; always pair it with Pop().
        var highContrast = SystemParameters.HighContrast;
        drawingContext.PushClip(GetClipGeometry(width, height));
        try
        {
            drawingContext.DrawRectangle(IllustrativeWallpaper, null, bounds);
            drawingContext.DrawRectangle(
                DockAppearance.ResolveBackground(EffectiveSpec, highContrast), null, bounds);
        }
        finally
        {
            drawingContext.Pop();
        }
        drawingContext.DrawRectangle(null, ResolveBorderPen(highContrast), bounds);
    }

    private static void OnVisualChanged(DependencyObject element, DependencyPropertyChangedEventArgs _) =>
        ((DockBackgroundSwatch)element).InvalidateVisual();

    private static Brush CreateWallpaperBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x3D, 0x2C, 0x8D), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x14, 0x6C, 0x94), 0.5));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xC8, 0x6B, 0x4A), 1));
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Color color, double thickness)
    {
        var pen = new Pen(new SolidColorBrush(color), thickness);
        pen.Freeze();
        return pen;
    }
}
