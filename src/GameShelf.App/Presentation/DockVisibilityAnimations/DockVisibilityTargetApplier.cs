using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Applies a <see cref="DockVisibilityFrame"/> to one visual layer (the Dock's outer
/// visibility host, an icon's VisibilityItemHost wrapper, the tray host, or the Settings
/// preview scene). Only RenderTransform/RenderTransformOrigin/Opacity/Clip of that target
/// are touched; the captured originals are restored exactly when the frame becomes visually
/// identity or when <see cref="Restore"/> is called.
/// </summary>
internal sealed class DockVisibilityTargetApplier
{
    private readonly FrameworkElement _target;
    private readonly Point _transformOrigin;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly SkewTransform _skew = new(0, 0);
    private readonly RotateTransform _rotate = new(0);
    private readonly TranslateTransform _translate = new(0, 0);
    private readonly TransformGroup _transform;

    private bool _attached;
    private Transform? _priorTransform;
    private Point _priorOrigin;
    private double _priorOpacity = 1;
    private Geometry? _priorClip;
    private RectangleGeometry? _clipGeometry;
    private DockVisibilityFrame? _lastApplied;

    public DockVisibilityTargetApplier(FrameworkElement target, Point? transformOrigin = null)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _transformOrigin = transformOrigin ?? new Point(0.5, 1);
        _transform = new TransformGroup { Children = { _scale, _skew, _rotate, _translate } };
    }

    public FrameworkElement Target => _target;
    public bool IsAttached => _attached;

    /// <summary>
    /// Applies the frame's visual state. Identity-looking frames restore the target's
    /// exact prior state instead of leaving an identity transform group attached.
    /// Returns true when the target was changed.
    /// </summary>
    public bool Apply(in DockVisibilityFrame frame)
    {
        if (frame.HasIdentityVisual) return Restore();
        if (_attached && _lastApplied is { } last && last.VisualEquals(frame)) return false;

        Attach();
        _target.Opacity = DockVisibilityMath.Clamp01(frame.Opacity);
        _scale.ScaleX = DockVisibilityMath.FiniteOr(frame.ScaleX, 1);
        _scale.ScaleY = DockVisibilityMath.FiniteOr(frame.ScaleY, 1);
        _skew.AngleX = DockVisibilityMath.FiniteOr(frame.SkewX, 0);
        _skew.AngleY = DockVisibilityMath.FiniteOr(frame.SkewY, 0);
        _rotate.Angle = DockVisibilityMath.FiniteOr(frame.Rotation, 0);
        _translate.X = DockVisibilityMath.FiniteOr(frame.TranslateX, 0);
        _translate.Y = DockVisibilityMath.FiniteOr(frame.TranslateY, 0);

        if (frame.Clip is { } clip && DockVisibilityMath.IsFiniteRect(clip))
        {
            _clipGeometry ??= new RectangleGeometry();
            _clipGeometry.Rect = clip;
            _clipGeometry.RadiusX = Math.Max(0, DockVisibilityMath.FiniteOr(frame.ClipRadiusX, 0));
            _clipGeometry.RadiusY = Math.Max(0, DockVisibilityMath.FiniteOr(frame.ClipRadiusY, 0));
            _target.Clip = _clipGeometry;
        }
        else
        {
            // No visibility clip for this frame: keep the target's own prior clip while
            // attached so restoring exact state at the end remains lossless.
            _target.Clip = _priorClip;
        }
        _lastApplied = frame;
        return true;
    }

    /// <summary>Restores the exact transform/origin/opacity/clip captured on first attach.</summary>
    public bool Restore()
    {
        if (!_attached)
        {
            _lastApplied = null;
            return false;
        }
        _target.RenderTransform = _priorTransform;
        _target.RenderTransformOrigin = _priorOrigin;
        _target.Opacity = _priorOpacity;
        _target.Clip = _priorClip;
        _scale.ScaleX = 1;
        _scale.ScaleY = 1;
        _skew.AngleX = 0;
        _skew.AngleY = 0;
        _rotate.Angle = 0;
        _translate.X = 0;
        _translate.Y = 0;
        _attached = false;
        _clipGeometry = null;
        _lastApplied = null;
        return true;
    }

    private void Attach()
    {
        if (_attached) return;
        _priorTransform = _target.RenderTransform;
        _priorOrigin = _target.RenderTransformOrigin;
        _priorOpacity = _target.Opacity;
        _priorClip = _target.Clip;
        _target.RenderTransformOrigin = _transformOrigin;
        _target.RenderTransform = _transform;
        _attached = true;
    }
}

/// <summary>
/// Applies a <see cref="DockVisibilityTrayFrame"/> to the tray-only visibility host:
/// scale/opacity/clip plus optional transient soft blur and specular sheen without touching
/// icon crispness or the outer Tray shadow effect. Skips specular sheen in high contrast or
/// when the tray background is transparent, and matches actual tray corner radii.
/// </summary>
internal sealed class DockVisibilityTrayApplier
{
    private readonly FrameworkElement _target;
    private readonly Func<CornerRadius>? _cornerRadiusProvider;
    private readonly Func<bool>? _suppressSheenProvider;
    private readonly Func<Geometry?>? _sheenGeometryProvider;
    private readonly DockVisibilityTargetApplier _transformApplier;
    private bool _effectAttached;
    private Effect? _priorEffect;
    private BlurEffect? _blurEffect;
    private Border? _sheenOverlay;
    private LinearGradientBrush? _sheenBrush;
    private TranslateTransform? _sheenTransform;
    private DockVisibilityTrayFrame? _lastApplied;
    private bool _lastSheenSuppressed;
    private bool _lastAllowSoftBlur = true;
    private CornerRadius _lastCornerRadius;

    public DockVisibilityTrayApplier(
        FrameworkElement target,
        Func<CornerRadius>? cornerRadiusProvider = null,
        Func<bool>? suppressSheenProvider = null,
        Func<Geometry?>? sheenGeometryProvider = null)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _cornerRadiusProvider = cornerRadiusProvider;
        _suppressSheenProvider = suppressSheenProvider;
        _sheenGeometryProvider = sheenGeometryProvider;
        _transformApplier = new DockVisibilityTargetApplier(target, new Point(0.5, 1));
    }

    public bool IsAttached => _transformApplier.IsAttached || _effectAttached || _sheenOverlay is not null;

    public bool Apply(in DockVisibilityTrayFrame frame, DockStyle style, bool highContrast, bool allowSoftBlur = true)
    {
        if (frame.HasIdentityVisual) return Restore();

        var suppressSheen = highContrast || IsSheenSuppressed();
        var effectiveAllowBlur = allowSoftBlur && !highContrast;
        var cornerRadius = ResolveCornerRadius(style);
        if (_lastApplied is { } last
            && _sheenGeometryProvider is null
            && last.VisualEquals(frame)
            && _lastSheenSuppressed == suppressSheen
            && _lastAllowSoftBlur == effectiveAllowBlur
            && _lastCornerRadius.Equals(cornerRadius))
        {
            return false;
        }

        var changed = _transformApplier.Apply(frame.Transform);

        var blurRadius = effectiveAllowBlur
            ? Math.Clamp(DockVisibilityMath.FiniteOr(frame.SoftBlurRadius, 0), 0, 24)
            : 0d;
        if (blurRadius > 0.05)
        {
            if (!_effectAttached)
            {
                _priorEffect = _target.Effect;
                _effectAttached = true;
            }
            _blurEffect ??= new BlurEffect
            {
                KernelType = KernelType.Gaussian,
                RenderingBias = RenderingBias.Performance
            };
            _blurEffect.Radius = blurRadius;
            if (!ReferenceEquals(_target.Effect, _blurEffect))
                _target.Effect = _blurEffect;
            changed = true;
        }
        else if (_effectAttached)
        {
            _target.Effect = _priorEffect;
            _priorEffect = null;
            _effectAttached = false;
            changed = true;
        }

        var sheenOpacity = suppressSheen ? 0 : DockVisibilityMath.Clamp01(frame.SheenOpacity);
        if (sheenOpacity > 0.001 && _target is Panel panel)
        {
            EnsureSheenOverlay(panel);
            if (_sheenOverlay is not null && _sheenTransform is not null)
            {
                _sheenOverlay.Opacity = sheenOpacity;
                _sheenOverlay.CornerRadius = cornerRadius;
                if (_sheenGeometryProvider is not null)
                {
                    var geometry = _sheenGeometryProvider();
                    var bounds = geometry?.Bounds ?? Rect.Empty;
                    if (bounds.IsEmpty || !DockVisibilityMath.IsFiniteRect(bounds) || bounds.Width <= 0 || bounds.Height <= 0)
                    {
                        _sheenOverlay.Opacity = 0;
                    }
                    else
                    {
                        // The renderer occupies a full stage. Anchor brush coordinates to the
                        // actual surface, then clip to its silhouette within that same stage.
                        _sheenOverlay.HorizontalAlignment = HorizontalAlignment.Left;
                        _sheenOverlay.VerticalAlignment = VerticalAlignment.Top;
                        _sheenOverlay.Margin = new Thickness(bounds.X, bounds.Y, 0, 0);
                        _sheenOverlay.Width = bounds.Width;
                        _sheenOverlay.Height = bounds.Height;
                        _sheenOverlay.CornerRadius = new CornerRadius(0);
                        var clip = geometry!.Clone();
                        clip.Transform = new TransformGroup { Children =
                        {
                            geometry.Transform.Clone(), new TranslateTransform(-bounds.X, -bounds.Y)
                        }};
                        clip.Freeze();
                        _sheenOverlay.Clip = clip;
                    }
                }
                var offset = DockVisibilityMath.FiniteOr(frame.SheenOffset, 0.5);
                _sheenTransform.X = (offset - 0.5) * 2.0;
            }
            changed = true;
        }
        else if (_sheenOverlay is not null)
        {
            RemoveSheenOverlay();
            changed = true;
        }

        _lastApplied = frame;
        _lastSheenSuppressed = suppressSheen;
        _lastAllowSoftBlur = effectiveAllowBlur;
        _lastCornerRadius = cornerRadius;
        return changed;
    }

    public bool Restore()
    {
        var changed = _transformApplier.Restore();
        if (_effectAttached)
        {
            _target.Effect = _priorEffect;
            _priorEffect = null;
            _effectAttached = false;
            changed = true;
        }
        if (_sheenOverlay is not null)
        {
            RemoveSheenOverlay();
            changed = true;
        }
        _lastApplied = null;
        _lastSheenSuppressed = false;
        _lastAllowSoftBlur = true;
        _lastCornerRadius = default;
        return changed;
    }

    private bool IsSheenSuppressed()
    {
        if (_suppressSheenProvider is not null)
        {
            try
            {
                if (_suppressSheenProvider()) return true;
            }
            catch
            {
                return true;
            }
        }
        // A custom renderer supplies its own surface; hidden legacy Borders are not its fill.
        return _sheenGeometryProvider is null && IsTargetSurfaceTransparent();
    }

    private bool IsTargetSurfaceTransparent()
    {
        if (_target is Border border)
            return IsBrushTransparent(border.Background);
        if (_target is Panel panel)
        {
            // Check the first non-sheen Border fill (e.g. TraySurface) if present.
            for (var i = 0; i < panel.Children.Count; i++)
            {
                if (panel.Children[i] is Border child && !ReferenceEquals(child, _sheenOverlay))
                    return IsBrushTransparent(child.Background);
            }
        }
        return false;
    }

    private static bool IsBrushTransparent(Brush? brush) => brush switch
    {
        null => true,
        SolidColorBrush solid => solid.Color.A == 0 || solid.Opacity <= 0.005,
        _ => brush.Opacity <= 0.005
    };

    private CornerRadius ResolveCornerRadius(DockStyle style)
    {
        if (_cornerRadiusProvider is not null)
        {
            try
            {
                var supplied = _cornerRadiusProvider();
                if (IsValidCornerRadius(supplied)) return supplied;
            }
            catch { /* fall back below */ }
        }
        if (_target is Border border && IsValidCornerRadius(border.CornerRadius))
            return border.CornerRadius;
        if (_target is Panel panel)
        {
            for (var i = 0; i < panel.Children.Count; i++)
            {
                if (panel.Children[i] is Border child && !ReferenceEquals(child, _sheenOverlay)
                    && IsValidCornerRadius(child.CornerRadius))
                    return child.CornerRadius;
            }
        }
        var height = _target.ActualHeight > 0 ? _target.ActualHeight : _target.Height;
        var radius = double.IsFinite(height) && height > 0 ? height / 2 : 0;
        return style == DockStyle.Connected
            ? new CornerRadius(radius, radius, 0, 0)
            : new CornerRadius(radius);
    }

    private static bool IsValidCornerRadius(CornerRadius radius) =>
        double.IsFinite(radius.TopLeft) && double.IsFinite(radius.TopRight)
        && double.IsFinite(radius.BottomRight) && double.IsFinite(radius.BottomLeft)
        && (radius.TopLeft > 0 || radius.TopRight > 0 || radius.BottomRight > 0 || radius.BottomLeft > 0);

    private void EnsureSheenOverlay(Panel panel)
    {
        if (_sheenOverlay is not null)
        {
            if (!panel.Children.Contains(_sheenOverlay)) panel.Children.Add(_sheenOverlay);
            return;
        }

        _sheenTransform = new TranslateTransform();
        _sheenBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            RelativeTransform = _sheenTransform,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 0),
                new GradientStop(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF), 0.35),
                new GradientStop(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF), 0.5),
                new GradientStop(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF), 0.65),
                new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1)
            }
        };
        _sheenOverlay = new Border
        {
            Background = _sheenBrush,
            IsHitTestVisible = false
        };
        Panel.SetZIndex(_sheenOverlay, 100);
        panel.Children.Add(_sheenOverlay);
    }

    private void RemoveSheenOverlay()
    {
        if (_sheenOverlay is not null && _target is Panel panel)
            panel.Children.Remove(_sheenOverlay);
        _sheenOverlay = null;
        _sheenTransform = null;
        _sheenBrush = null;
    }
}

/// <summary>
/// Pure deterministic bounds math for bounded visibility ambient lobes. Guarantees every
/// lobe quad (and its zero-alpha radial envelope) stays strictly inside the live host's
/// left, right and top bounds across scale, drift, Connected/Separate and preview layouts.
/// </summary>
internal readonly record struct DockVisibilityBoundedLobePlacement(
    double Left,
    double Top,
    double Width,
    double Height,
    double DriftX,
    double DriftY,
    double HostLeft,
    double HostRight,
    double HostTop);

internal static class DockVisibilityAmbientLayout
{
    public static DockVisibilityBoundedLobePlacement ComputeLobePlacement(
        int index,
        int count,
        double delayFraction,
        double heightFraction,
        double hostWidth,
        double hostHeight,
        double glowHeight,
        double scaleX,
        double scaleY,
        double translateY,
        double phase,
        bool compactLiquid)
    {
        var w = double.IsFinite(hostWidth) && hostWidth > 0 ? hostWidth : 240.0;
        var h = double.IsFinite(glowHeight) && glowHeight > 0 ? glowHeight : 80.0;
        var viewportH = double.IsFinite(hostHeight) && hostHeight > 0 ? hostHeight : h;
        var sx = Math.Clamp(DockVisibilityMath.FiniteOr(scaleX, 1), 0.05, 2.5);
        var sy = Math.Clamp(DockVisibilityMath.FiniteOr(scaleY, 1), 0.05, 2.5);
        var ty = DockVisibilityMath.FiniteOr(translateY, 0);

        var edgeMargin = Math.Min(Math.Clamp(w * 0.025, 4.0, 14.0), w * 0.15);
        var effectiveScaleX = Math.Max(1.0, sx);
        var safeHalfSpan = Math.Max(1.0, (w * 0.5 - edgeMargin) / effectiveScaleX);
        var safeLeft = w * 0.5 - safeHalfSpan;
        var safeRight = w * 0.5 + safeHalfSpan;
        var safeWidth = safeRight - safeLeft;

        var widthFraction = count <= 3
            ? 0.52 + 0.04 * Math.Sin(index * 1.7 + 0.5)
            : compactLiquid
                ? 0.28 + 0.05 * Math.Sin(index * 1.7 + 0.5)
                : 0.34 + 0.05 * Math.Sin(index * 1.7 + 0.5);
        var lobeWidth = Math.Clamp(safeWidth * widthFraction, 1.0, safeWidth);
        var maxDriftRoom = Math.Max(0.0, (safeWidth - lobeWidth) * 0.5);
        var driftAmpX = Math.Min(safeWidth * (compactLiquid ? 0.032 : 0.022), maxDriftRoom * 0.25);

        var u = count <= 1 ? 0.5 : Math.Clamp(index, 0, count - 1) / (double)(count - 1);
        var minCenterX = safeLeft + lobeWidth * 0.5 + driftAmpX;
        var maxCenterX = safeRight - lobeWidth * 0.5 - driftAmpX;
        var centerX = minCenterX <= maxCenterX ? minCenterX + (maxCenterX - minCenterX) * u : w * 0.5;
        var left = centerX - lobeWidth * 0.5;

        var angle = (DockVisibilityMath.FiniteOr(phase, 0) + delayFraction) * Math.PI * 2;
        var driftX = Math.Sin(angle) * driftAmpX;

        var effectiveScaleY = Math.Max(1.0, sy);
        var driftAmpY = h * (compactLiquid ? 0.045 : 0.025);
        var nominalHeight = h * (compactLiquid
            ? 0.82 + 0.16 * heightFraction
            : 0.98 + 0.18 * heightFraction);
        var maxUpward = Math.Max(12.0, (viewportH - 2.0 + Math.Min(0.0, ty)) / effectiveScaleY);
        var maxLobeHeight = Math.Max(12.0, (maxUpward - driftAmpY) / AuroraRenderingPrimitives.VisibilityLobeCenterY);
        var lobeHeight = Math.Min(nominalHeight, maxLobeHeight);
        var top = h - lobeHeight * AuroraRenderingPrimitives.VisibilityLobeCenterY;
        var driftY = Math.Cos(angle * 0.85) * driftAmpY;

        var hostLeft = w * 0.5 + (left + driftX - w * 0.5) * sx;
        var hostRight = w * 0.5 + (left + lobeWidth + driftX - w * 0.5) * sx;
        var hostTop = viewportH + (top + driftY - h) * sy + ty;

        return new DockVisibilityBoundedLobePlacement(
            left, top, lobeWidth, lobeHeight, driftX, driftY, hostLeft, hostRight, hostTop);
    }
}

/// <summary>
/// Renders timed, frame-driven Aurora glow or Liquid Morph blobs inside a dedicated
/// click-through ambient panel reusing shared <see cref="AuroraRenderingPrimitives"/> and
/// <see cref="AuroraMorphMath.LiquidBlobs"/>. Each lobe is a bounded rectangle filled with a
/// frozen radial gradient whose X/Y radii reach exact zero strictly inside the quad and
/// strictly inside the live host's left/right/top edges (zero HWND edge clip, zero internal
/// seams, zero opacity masks/shaders, zero idle resources).
/// </summary>
internal sealed class DockVisibilityAmbientApplier
{
    private sealed class BlobVisual
    {
        public required Rectangle Shape { get; init; }
        public required TranslateTransform Drift { get; init; }
        public required (double CenterXFraction, double WidthFraction, double HeightFraction, double DelayFraction) Spec { get; init; }
    }

    private readonly Panel _host;
    private readonly Func<DockLaunchAnimationSpec>? _auroraSpecProvider;
    private readonly Canvas _container;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _translate = new(0, 0);
    private readonly List<BlobVisual> _blobs = [];

    private bool _attached;
    private DockVisibilityAmbientKind _builtKind;
    private bool _builtSoftwareRendering;
    private AuroraPaletteSignature _builtSignature;
    private DockVisibilityAmbientFrame? _lastApplied;
    private double _lastWidth;
    private double _lastHeight;
    private double _lastHostHeight;

    public DockVisibilityAmbientApplier(Panel host, Func<DockLaunchAnimationSpec>? auroraSpecProvider = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _auroraSpecProvider = auroraSpecProvider;
        _container = new Canvas
        {
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Bottom,
            RenderTransformOrigin = new Point(0.5, 1),
            RenderTransform = new TransformGroup { Children = { _scale, _translate } }
        };
    }

    public bool IsAttached => _attached;

    public bool Apply(
        in DockVisibilityAmbientFrame frame,
        DockVisibilityGeometrySnapshot geometry,
        bool highContrast,
        bool softwareRendering = false)
    {
        if (frame.IsInactive) return Restore();

        var width = _host.ActualWidth > 0 ? _host.ActualWidth : geometry.LayoutBounds.Width;
        if (!double.IsFinite(width) || width <= 0) width = 240;
        var height = Math.Clamp(DockVisibilityMath.FiniteOr(frame.GlowHeightDip, 80), 20, 220);
        var hostHeight = _host.ActualHeight > 0 ? _host.ActualHeight : geometry.LayoutBounds.Height;
        if (!double.IsFinite(hostHeight) || hostHeight <= 0) hostHeight = height;

        var spec = _auroraSpecProvider?.Invoke() ?? DockLaunchAnimationSpec.Default;
        var signature = AuroraRenderingPrimitives.CaptureSignature(spec, highContrast);

        if (_attached && _lastApplied is { } last && last.VisualEquals(frame)
            && DockVisibilityMath.Near(_lastWidth, width)
            && DockVisibilityMath.Near(_lastHeight, height)
            && DockVisibilityMath.Near(_lastHostHeight, hostHeight)
            && _builtKind == frame.Kind
            && _builtSoftwareRendering == softwareRendering
            && _builtSignature.Equals(signature))
        {
            return false;
        }

        EnsureBuilt(frame.Kind, spec, highContrast, softwareRendering, signature);
        if (!_attached)
        {
            if (!_host.Children.Contains(_container)) _host.Children.Add(_container);
            _attached = true;
        }

        var scaleX = Math.Clamp(DockVisibilityMath.FiniteOr(frame.ScaleX, 1), 0.05, 2.5);
        var scaleY = Math.Clamp(DockVisibilityMath.FiniteOr(frame.ScaleY, 1), 0.05, 2.5);
        var translateY = DockVisibilityMath.FiniteOr(frame.TranslateY, 0);

        _container.Width = width;
        _container.Height = height;
        _container.Opacity = DockVisibilityMath.Clamp01(frame.Opacity);
        _scale.ScaleX = scaleX;
        _scale.ScaleY = scaleY;
        _translate.Y = translateY;

        var compactLiquid = frame.Kind == DockVisibilityAmbientKind.LiquidBlobs && !softwareRendering;
        var phase = DockVisibilityMath.FiniteOr(frame.Phase, 0);
        var count = _blobs.Count;
        for (var i = 0; i < count; i++)
        {
            var blob = _blobs[i];
            var placement = DockVisibilityAmbientLayout.ComputeLobePlacement(
                i,
                count,
                blob.Spec.DelayFraction,
                blob.Spec.HeightFraction,
                width,
                hostHeight,
                height,
                scaleX,
                scaleY,
                translateY,
                phase,
                compactLiquid);

            blob.Shape.Width = placement.Width;
            blob.Shape.Height = placement.Height;
            Canvas.SetLeft(blob.Shape, placement.Left);
            Canvas.SetTop(blob.Shape, placement.Top);
            blob.Drift.X = placement.DriftX;
            blob.Drift.Y = placement.DriftY;
        }

        _lastWidth = width;
        _lastHeight = height;
        _lastHostHeight = hostHeight;
        _lastApplied = frame;
        return true;
    }

    public bool Restore()
    {
        if (!_attached && _blobs.Count == 0)
        {
            _lastApplied = null;
            return false;
        }
        if (_host.Children.Contains(_container)) _host.Children.Remove(_container);
        _container.Children.Clear();
        _blobs.Clear();
        _scale.ScaleX = 1;
        _scale.ScaleY = 1;
        _translate.X = 0;
        _translate.Y = 0;
        _container.Opacity = 0;
        _attached = false;
        _builtKind = DockVisibilityAmbientKind.None;
        _builtSoftwareRendering = false;
        _builtSignature = default;
        _lastApplied = null;
        _lastWidth = 0;
        _lastHeight = 0;
        _lastHostHeight = 0;
        return true;
    }

    private void EnsureBuilt(
        DockVisibilityAmbientKind kind,
        DockLaunchAnimationSpec spec,
        bool highContrast,
        bool softwareRendering,
        AuroraPaletteSignature signature)
    {
        if (_blobs.Count > 0 && _builtKind == kind && _builtSoftwareRendering == softwareRendering
            && _builtSignature.Equals(signature))
            return;

        _container.Children.Clear();
        _blobs.Clear();

        var palette = AuroraRenderingPrimitives.ResolvePalette(spec, highContrast);
        var compactLiquid = kind == DockVisibilityAmbientKind.LiquidBlobs && !softwareRendering;
        // In software rendering or High Contrast, keep 3 palette-matched lobes to preserve
        // Aurora's multi-color horizon identity while cutting CPU radial-gradient overdraw >55%.
        var count = highContrast || softwareRendering ? 3 : compactLiquid ? 6 : 7;
        var specs = AuroraMorphMath.LiquidBlobs(count);
        var baseAlpha = compactLiquid ? 0.46 : 0.40;
        var midFactor = compactLiquid ? 0.66 : 0.62;

        for (var i = 0; i < specs.Count; i++)
        {
            var blobSpec = specs[i];
            var rgba = palette[i % palette.Count];
            var brush = AuroraRenderingPrimitives.CreateBoundedVisibilityLobeBrush(
                Color.FromRgb(rgba.Red, rgba.Green, rgba.Blue),
                baseAlpha,
                i,
                midFactor,
                alternateLobeAlphaFactor: 0.86);
            var drift = new TranslateTransform();
            var isEdgeLobe = count >= 5 && (i == 0 || i == count - 1);
            var shape = new Rectangle
            {
                Fill = brush,
                Opacity = isEdgeLobe ? 0.74 : 0.84 + 0.12 * Math.Cos(i * 1.1),
                IsHitTestVisible = false,
                RenderTransform = drift
            };
            _container.Children.Add(shape);
            _blobs.Add(new BlobVisual
            {
                Shape = shape,
                Drift = drift,
                Spec = blobSpec
            });
        }

        _builtKind = kind;
        _builtSoftwareRendering = softwareRendering;
        _builtSignature = signature;
    }
}
