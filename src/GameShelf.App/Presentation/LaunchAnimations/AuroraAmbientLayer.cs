using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>
/// Reusable, GPU-friendly Aurora ambient lighting surface. Diffusion is approximated with
/// frozen radial-gradient lobes and retained transform/opacity clocks (no per-pixel CPU work,
/// no real-time blur): overlapping colors fade to transparent on every side, brightest at
/// the taskbar edge. Flow/breathing loops exist only while a session is active.
/// </summary>
public sealed class AuroraAmbientLayer : Grid
{
    private sealed class Lobe
    {
        public required Ellipse Shape { get; init; }
        public required TranslateTransform Drift { get; init; }
        public required double Phase { get; init; }
        public required double Amplitude { get; init; }
        public required double DurationSeconds { get; init; }
    }

    private const int BaseLobeCount = 7;
    private readonly Canvas _field;
    private readonly Canvas _content;
    private readonly ScaleTransform _emergenceScale = new(1, 1);
    private readonly ScaleTransform _breatheScale = new(1, 1);
    private readonly TranslateTransform _offset = new();
    private readonly RotateTransform _orientation = new();
    private readonly ScaleTransform _flip = new(1, 1);
    private readonly List<Lobe> _lobes = [];
    private readonly List<(DependencyObject Target, DependencyProperty Property)> _clocks = [];
    private readonly List<Action> _completionCallbacks = [];
    private bool _flowRunning;
    private bool _disposed;
    private bool _fadeInProgress;
    private double _targetOpacity;
    private double _speedScale = 1;
    private double _originFraction = 0.5;
    private AuroraGlowEdge _edge = AuroraGlowEdge.Bottom;
    private DockAuroraColorMovement _movement = DockAuroraColorMovement.Flowing;
    private double _localWidth = 1;
    private double _localHeight = 80;

    public AuroraAmbientLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        SnapsToDevicePixels = false;
        Visibility = Visibility.Collapsed;
        _content = new Canvas { IsHitTestVisible = false, Opacity = 1 };
        _content.RenderTransformOrigin = new Point(0.5, 0.5);
        _content.RenderTransform = _breatheScale;
        _field = new Canvas
        {
            IsHitTestVisible = false,
            Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 1),
            RenderTransform = new TransformGroup
            {
                Children = { _emergenceScale, _flip, _orientation, _offset }
            }
        };
        _field.Children.Add(_content);
        Children.Add(_field);
        _field.SizeChanged += (_, _) => ArrangeField();
    }

    internal int LobeCount => _lobes.Count;
    internal int ActiveClockCount => _clocks.Count;
    internal bool IsFlowRunning => _flowRunning;
    internal AuroraGlowEdge Edge => _edge;
    internal DockAuroraColorMovement Movement => _movement;
    internal double TargetOpacity => _targetOpacity;
    internal Canvas FieldForTesting => _field;
    internal Canvas ContentForTesting => _content;
    internal bool IsActive => _lobes.Count > 0 && !_disposed && Visibility == Visibility.Visible;

    /// <summary>Builds frozen gradient lobes for a spec/palette; hidden until <see cref="BeginEmergence"/>.</summary>
    public void Configure(
        DockLaunchAnimationSpec spec,
        IReadOnlyList<DockLaunchRgba> palette,
        AuroraGlowEdge edge,
        double originFraction,
        Color? highContrastColor = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        spec = DockLaunchAnimationSpec.Normalize(spec);
        ReleaseClocks();
        ClearLobes();
        _movement = spec.AuroraColorMovement;
        _speedScale = spec.EffectiveSpeedScale;
        _edge = edge;
        _originFraction = edge is AuroraGlowEdge.Left or AuroraGlowEdge.Right
            ? 0.5 : Math.Clamp(double.IsFinite(originFraction) ? originFraction : 0.5, 0, 1);
        _targetOpacity = Math.Clamp(0.42 + 0.38 * spec.AuroraBrightness, 0.42, 0.95);

        var brightness = Math.Clamp(spec.AuroraBrightness, 0.5, 1.5);
        var baseAlpha = Math.Clamp(0.42 * brightness, 0.18, 0.64);
        var colors = highContrastColor is { } hc
            ? new[] { new DockLaunchRgba(hc.A, hc.R, hc.G, hc.B), new DockLaunchRgba(hc.A, hc.R, hc.G, hc.B) }
            : palette.Count > 0 ? palette.ToArray() : AuroraPaletteResolver.RgbDefault.ToArray();
        var count = highContrastColor is null ? BaseLobeCount : 3;
        var specs = AuroraMorphMath.LiquidBlobs(count);
        var localW = Math.Max(1, ActualWidth > 0 ? ActualWidth : _localWidth);
        var localH = Math.Max(1, ActualHeight > 0 ? ActualHeight : _localHeight);
        if (edge is AuroraGlowEdge.Left or AuroraGlowEdge.Right)
        {
            localW = Math.Max(1, ActualWidth > 0 ? ActualWidth : _localWidth);
            localH = Math.Max(1, ActualHeight > 0 ? ActualHeight : _localHeight);
        }
        _localWidth = localW;
        _localHeight = localH;
        for (var i = 0; i < specs.Count; i++)
        {
            var blob = specs[i];
            var rgba = colors[i % colors.Length];
            var color = Color.FromRgb(rgba.Red, rgba.Green, rgba.Blue);
            var width = localW * (0.34 + 0.32 * blob.WidthFraction);
            var height = localH * (0.92 + 0.36 * blob.HeightFraction);
            var centerX = localW * blob.CenterXFraction;
            var top = edge == AuroraGlowEdge.Top ? -height * 0.22 : localH - height * 0.78;
            var brush = BuildLobeBrush(color, baseAlpha, i, edge);
            var drift = new TranslateTransform();
            var shape = new Ellipse
            {
                Width = width,
                Height = height,
                Fill = brush,
                Opacity = 0.74 + 0.22 * Math.Cos(i * 1.1),
                IsHitTestVisible = false,
                RenderTransform = drift
            };
            Canvas.SetLeft(shape, centerX - width / 2);
            Canvas.SetTop(shape, top);
            _content.Children.Add(shape);
            _lobes.Add(new Lobe
            {
                Shape = shape,
                Drift = drift,
                Phase = blob.DelayFraction,
                Amplitude = 0.035 + 0.02 * (i % 3),
                DurationSeconds = 7.5 + 1.3 * (i % 4)
            });
        }
        _field.Opacity = 0;
        _content.Opacity = 1;
        ArrangeField();
        Visibility = Visibility.Visible;
    }

    private static RadialGradientBrush BuildLobeBrush(Color color, double baseAlpha, int index, AuroraGlowEdge edge)
    {
        // Slight per-lobe falloff variation keeps the horizon organic without saturation spikes.
        var alpha = (byte)Math.Clamp((int)Math.Round(255 * baseAlpha * (index % 2 == 0 ? 1.0 : 0.82)), 0, 255);
        var mid = (byte)Math.Clamp((int)Math.Round(alpha * 0.46), 0, 255);
        var tail = (byte)Math.Clamp((int)Math.Round(alpha * 0.12), 0, 255);
        var centerY = edge == AuroraGlowEdge.Top ? 0.24 : 0.82;
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, centerY),
            GradientOrigin = new Point(0.5, centerY),
            RadiusX = 0.62,
            RadiusY = 0.62,
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(alpha, color.R, color.G, color.B), 0),
                new GradientStop(Color.FromArgb(mid, color.R, color.G, color.B), 0.44),
                new GradientStop(Color.FromArgb(tail, color.R, color.G, color.B), 0.76),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    private void ArrangeField()
    {
        if (_disposed) return;
        var w = Math.Max(1, ActualWidth);
        var h = Math.Max(1, ActualHeight);
        var side = _edge is AuroraGlowEdge.Left or AuroraGlowEdge.Right;
        _localWidth = side ? h : w;
        _localHeight = side ? w : h;
        _field.Width = _localWidth;
        _field.Height = _localHeight;
        // Side edges: the field is wider (monitor-height) than the narrow strip is thick, so
        // origin must be its exact centre. The field is centre-aligned in the strip, hence a
        // +/-90 degree rotation about the centre maps its long axis onto the strip height and
        // its thin axis onto the strip thickness, filling the strip under ClipToBounds.
        // Bottom/top keep the taskbar-edge-anchored origin for emergence scaling.
        _field.RenderTransformOrigin = side
            ? new Point(0.5, 0.5)
            : new Point(_originFraction, _edge == AuroraGlowEdge.Top ? 0 : 1);
        _orientation.Angle = _edge switch
        {
            AuroraGlowEdge.Left => 90,
            AuroraGlowEdge.Right => -90,
            _ => 0
        };
        _flip.ScaleY = 1;
        if (_lobes.Count == 0) return;
        var blobs = AuroraMorphMath.LiquidBlobs(_lobes.Count);
        for (var i = 0; i < _lobes.Count && i < blobs.Count; i++)
        {
            var lobe = _lobes[i];
            var blob = blobs[i];
            var width = _localWidth * (0.34 + 0.32 * blob.WidthFraction);
            var height = _localHeight * (0.92 + 0.36 * blob.HeightFraction);
            lobe.Shape.Width = width;
            lobe.Shape.Height = height;
            Canvas.SetLeft(lobe.Shape, _localWidth * blob.CenterXFraction - width / 2);
            Canvas.SetTop(lobe.Shape, _edge == AuroraGlowEdge.Top ? -height * 0.22 : _localHeight - height * 0.78);
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var result = base.ArrangeOverride(finalSize);
        ArrangeField();
        return result;
    }

    /// <summary>Fades in and expands upward/horizontally from the dock origin; starts flow loops if configured.</summary>
    public void BeginEmergence(TimeSpan duration)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_lobes.Count == 0) return;
        StopClocksOnly();
        _fadeInProgress = false;
        _field.Opacity = 0;
        _emergenceScale.ScaleX = 0.18;
        _emergenceScale.ScaleY = 0.52;
        _offset.Y = _localHeight * 0.12;
        _content.Opacity = 1;
        _breatheScale.ScaleX = _breatheScale.ScaleY = 1;
        var seconds = Math.Max(0.01, duration.TotalSeconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0, _targetOpacity, TimeSpan.FromSeconds(seconds)) { EasingFunction = ease };
        _field.BeginAnimation(OpacityProperty, fade);
        _clocks.Add((_field, OpacityProperty));
        var scaleX = new DoubleAnimation(0.18, 1, TimeSpan.FromSeconds(seconds)) { EasingFunction = ease };
        var scaleY = new DoubleAnimation(0.52, 1, TimeSpan.FromSeconds(seconds)) { EasingFunction = ease };
        var rise = new DoubleAnimation(_localHeight * 0.12, 0, TimeSpan.FromSeconds(seconds)) { EasingFunction = ease };
        _emergenceScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
        _emergenceScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
        _offset.BeginAnimation(TranslateTransform.YProperty, rise);
        _clocks.Add((_emergenceScale, ScaleTransform.ScaleXProperty));
        _clocks.Add((_emergenceScale, ScaleTransform.ScaleYProperty));
        _clocks.Add((_offset, TranslateTransform.YProperty));
        StartMovementLoops();
    }

    private void StartMovementLoops()
    {
        if (_movement == DockAuroraColorMovement.Static || _lobes.Count == 0) return;
        _flowRunning = true;
        var speed = Math.Clamp(_speedScale, 0.5, 2.0);
        if (_movement == DockAuroraColorMovement.Breathing)
        {
            var duration = TimeSpan.FromSeconds(Math.Clamp(2.8 / speed, 1.2, 5.6));
            var low = Math.Clamp(0.68, 0, 1);
            var opacity = new DoubleAnimation(1, low, duration)
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            _content.BeginAnimation(OpacityProperty, opacity);
            _clocks.Add((_content, OpacityProperty));
            var scale = new DoubleAnimation(1, 1.035, duration)
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            _breatheScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
            _breatheScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale.Clone());
            _clocks.Add((_breatheScale, ScaleTransform.ScaleXProperty));
            _clocks.Add((_breatheScale, ScaleTransform.ScaleYProperty));
            return;
        }
        var direction = 1;
        foreach (var lobe in _lobes)
        {
            var seconds = Math.Clamp(lobe.DurationSeconds / speed, 2.5, 18);
            var dx = _localWidth * lobe.Amplitude * direction;
            var dy = _localHeight * 0.055 * (direction >= 0 ? 1 : -1);
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            var x = new DoubleAnimation(-dx, dx, TimeSpan.FromSeconds(seconds))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(lobe.Phase * seconds * 0.2),
                EasingFunction = ease
            };
            var y = new DoubleAnimation(-dy * 0.5, dy * 0.5, TimeSpan.FromSeconds(seconds * 1.17))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(lobe.Phase * seconds * 0.3),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            lobe.Drift.BeginAnimation(TranslateTransform.XProperty, x);
            lobe.Drift.BeginAnimation(TranslateTransform.YProperty, y);
            _clocks.Add((lobe.Drift, TranslateTransform.XProperty));
            _clocks.Add((lobe.Drift, TranslateTransform.YProperty));
            direction = -direction;
        }
    }

    /// <summary>Stops flow loops and smoothly fades the light away; completion fires once after cleanup.</summary>
    public void CompleteFade(TimeSpan duration, Action? completed = null)
    {
        if (_disposed)
        {
            completed?.Invoke();
            return;
        }
        if (completed is not null) _completionCallbacks.Add(completed);
        if (_fadeInProgress) return;
        _fadeInProgress = true;
        StopFlowLoops();
        if (_lobes.Count == 0)
        {
            CompleteFadeCore();
            return;
        }
        var current = _field.Opacity;
        var seconds = Math.Max(0.02, duration.TotalSeconds);
        var fade = new DoubleAnimation(current, 0, TimeSpan.FromSeconds(seconds))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) => CompleteFadeCore();
        _field.BeginAnimation(OpacityProperty, fade);
        _clocks.Add((_field, OpacityProperty));
    }

    private void CompleteFadeCore()
    {
        if (_disposed) return;
        _fadeInProgress = false;
        StopClocksOnly();
        _field.Opacity = 0;
        Visibility = Visibility.Collapsed;
        var callbacks = _completionCallbacks.ToArray();
        _completionCallbacks.Clear();
        foreach (var callback in callbacks) callback();
    }

    /// <summary>Cancels immediately: no clocks, no visible shapes, restored transforms.</summary>
    public void Cancel()
    {
        if (_disposed) return;
        _fadeInProgress = false;
        _completionCallbacks.Clear();
        StopClocksOnly();
        ClearLobes();
        _field.Opacity = 0;
        Visibility = Visibility.Collapsed;
        _emergenceScale.ScaleX = _emergenceScale.ScaleY = 1;
        _breatheScale.ScaleX = _breatheScale.ScaleY = 1;
        _content.Opacity = 1;
        _offset.X = _offset.Y = 0;
    }

    private void StopFlowLoops()
    {
        _flowRunning = false;
        for (var i = _clocks.Count - 1; i >= 0; i--)
        {
            var (target, property) = _clocks[i];
            if (ReferenceEquals(target, _content) ||
                ReferenceEquals(target, _breatheScale) ||
                _lobes.Any(lobe => ReferenceEquals(lobe.Drift, target)))
            {
                if (target is IAnimatable animatable) animatable.BeginAnimation(property, null);
                _clocks.RemoveAt(i);
            }
        }
        foreach (var lobe in _lobes)
        {
            lobe.Drift.X = lobe.Drift.Y = 0;
        }
        _content.Opacity = 1;
        _breatheScale.ScaleX = _breatheScale.ScaleY = 1;
    }

    private void StopClocksOnly()
    {
        _flowRunning = false;
        foreach (var (target, property) in _clocks)
        {
            try { if (target is IAnimatable animatable) animatable.BeginAnimation(property, null); } catch { /* visual detached */ }
        }
        _clocks.Clear();
    }

    private void ReleaseClocks()
    {
        StopClocksOnly();
        _completionCallbacks.Clear();
    }

    private void ClearLobes()
    {
        _content.Children.Clear();
        _lobes.Clear();
    }

    /// <summary>Permanently releases all clocks/children for a closing overlay or preview.</summary>
    public void Release()
    {
        if (_disposed) return;
        _disposed = true;
        _fadeInProgress = false;
        _completionCallbacks.Clear();
        StopClocksOnly();
        ClearLobes();
        _field.Opacity = 0;
        Visibility = Visibility.Collapsed;
    }
}
