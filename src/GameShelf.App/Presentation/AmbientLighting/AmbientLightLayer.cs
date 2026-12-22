using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace GameShelf.App.Presentation.AmbientLighting;

/// <summary>
/// Reusable, non-hit-testable, non-focusable glow surface for Dynamic Ambient
/// Lighting. It renders up to three retained ellipses with frozen radial-gradient
/// brushes and changes only opacity through WPF animations (plus slot placement
/// when the supplied anchor or radius changes). There is no per-frame pixel
/// processing, timer, shader, blur or clock subscription.
/// <para>
/// Hosting: add this Canvas behind the scene in the same stretched Grid cell (or
/// wrap it in an explicitly sized overlay). Its DesiredSize stays 0 x 0, so it
/// does not expand layout or hit geometry; it also never accepts input. Set
/// <see cref="Anchor"/> in layer-local DIPs and give the layer a Backdrop/behind
/// z-order. The host owns clipping, visibility and suspension.
/// </para>
/// </summary>
public sealed class AmbientLightLayer : Canvas
{
    private const int SlotCount = 3;

    private sealed class Slot
    {
        public required Ellipse Shape { get; init; }
        public int Version { get; set; }
        public double Target { get; set; }
    }

    private readonly Slot[] _slots;
    private AmbientLightOptions _options = AmbientLightOptions.Default;
    private Point _anchor;
    private Point _arrangedAnchor;
    private double _arrangedRadius = double.NaN;
    private Slot? _activeSlot;
    private Color? _currentColor;

    public AmbientLightLayer()
    {
        IsHitTestVisible = false;
        Focusable = false;
        ClipToBounds = false;
        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
        Background = null;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;

        _slots = new Slot[SlotCount];
        for (var i = 0; i < SlotCount; i++)
        {
            var shape = new Ellipse
            {
                IsHitTestVisible = false,
                Focusable = false,
                Visibility = Visibility.Collapsed,
                Opacity = 0,
                SnapsToDevicePixels = false,
                UseLayoutRounding = false,
                Stretch = Stretch.Fill
            };
            Children.Add(shape);
            _slots[i] = new Slot { Shape = shape };
        }

        _arrangedAnchor = new Point(double.NaN, double.NaN);
        Opacity = EffectiveLayerOpacity();
        ArrangeSlots();
    }

    /// <summary>Normalized visual options; assigned values are normalized and bounded.</summary>
    public AmbientLightOptions Options
    {
        get => _options;
        set
        {
            _options = (value ?? AmbientLightOptions.Default).Normalize();
            ApplyOptions();
        }
    }

    /// <summary>Anchor (glow center) in layer-local DIPs.</summary>
    public Point Anchor => _anchor;

    /// <summary>True when the latest activation target is present (before <see cref="Clear"/>).</summary>
    public bool IsLit => _currentColor is not null;

    /// <summary>Target color of the latest activation, or null when cleared.</summary>
    public Color? LitColor => _currentColor;

    /// <summary>Sets the glow center in layer-local DIPs; non-finite values clamp to zero.</summary>
    public void SetAnchor(Point anchorDip)
    {
        var x = double.IsFinite(anchorDip.X) ? Math.Clamp(anchorDip.X, -1_000_000, 1_000_000) : 0;
        var y = double.IsFinite(anchorDip.Y) ? Math.Clamp(anchorDip.Y, -1_000_000, 1_000_000) : 0;
        var next = new Point(x, y);
        if (next == _anchor) return;
        _anchor = next;
        ArrangeSlots();
    }

    /// <summary>
    /// Shows the sampled color, smoothly cross-fading from the current slot.
    /// <see cref="AmbientColorSample.None"/> fades the glow out instead.
    /// </summary>
    public void SetSample(AmbientColorSample sample, bool animate = true)
    {
        if (!sample.HasColor)
        {
            Clear(animate);
            return;
        }
        SetColor(sample.Color, animate);
    }

    /// <summary>
    /// Transitions to an opaque RGB color. A null/transparent fallback is handled by
    /// <see cref="Clear"/>. High Contrast suppresses the glow; reduced motion snaps.
    /// </summary>
    public void SetColor(Color color, bool animate = true)
    {
        if (_options.HighContrast || color.A == 0)
        {
            Clear(animate);
            return;
        }

        var opaque = Color.FromRgb(color.R, color.G, color.B);
        if (_currentColor == opaque)
        {
            if (_activeSlot is { } active && active.Target < 1)
            {
                active.Target = 1;
                AnimateSlot(active, 1, animate);
            }
            return;
        }

        var candidate = SelectReusableSlot();
        var previous = _activeSlot;

        if (previous is not null && !ReferenceEquals(previous, candidate))
        {
            previous.Target = 0;
            AnimateSlot(previous, 0, animate);
        }
        foreach (var slot in _slots)
        {
            if (ReferenceEquals(slot, candidate) || ReferenceEquals(slot, previous)) continue;
            if (slot.Target <= 0 && slot.Shape.Opacity <= 0) continue;
            slot.Target = 0;
            AnimateSlot(slot, 0, animate);
        }

        candidate.Shape.BeginAnimation(OpacityProperty, null);
        candidate.Shape.Opacity = 0;
        candidate.Shape.Fill = CreateGlowBrush(opaque);
        candidate.Shape.Visibility = Visibility.Visible;
        candidate.Target = 1;
        AnimateSlot(candidate, 1, animate, fromOverride: 0);
        _activeSlot = candidate;
        _currentColor = opaque;
    }

    /// <summary>Fades the glow out over the transition duration (or snaps when disabled).</summary>
    public void Clear(bool animate = true)
    {
        _currentColor = null;
        _activeSlot = null;
        if (_options.HighContrast) animate = false;
        foreach (var slot in _slots)
        {
            if (slot.Shape.Opacity <= 0 && slot.Target <= 0)
            {
                slot.Version++;
                slot.Shape.BeginAnimation(OpacityProperty, null);
                slot.Shape.Opacity = 0;
                slot.Shape.Visibility = Visibility.Collapsed;
                slot.Shape.Fill = null;
                slot.Target = 0;
                continue;
            }
            slot.Target = 0;
            AnimateSlot(slot, 0, animate);
        }
    }

    private Slot SelectReusableSlot()
    {
        var candidate = _slots[0];
        var lowest = double.MaxValue;
        foreach (var slot in _slots)
        {
            var opacity = slot.Shape.Opacity;
            if (opacity < lowest)
            {
                lowest = opacity;
                candidate = slot;
            }
        }
        return candidate;
    }

    private void ApplyOptions()
    {
        Opacity = EffectiveLayerOpacity();
        if (_options.HighContrast)
        {
            _currentColor = null;
            _activeSlot = null;
        }
        if (_options.HighContrast || _options.ReducedMotion) SnapSlots();
        ArrangeSlots();
    }

    private double EffectiveLayerOpacity() => _options.HighContrast ? 0 : _options.Intensity;

    private void SnapSlots()
    {
        foreach (var slot in _slots)
        {
            var show = _currentColor is not null && !_options.HighContrast && ReferenceEquals(slot, _activeSlot);
            slot.Version++;
            slot.Shape.BeginAnimation(OpacityProperty, null);
            slot.Shape.Opacity = show ? 1 : 0;
            slot.Shape.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            slot.Target = show ? 1 : 0;
            if (show) continue;
            slot.Shape.Fill = null;
        }
    }

    private void ArrangeSlots()
    {
        if (_arrangedAnchor == _anchor && _arrangedRadius.Equals(_options.RadiusDip)) return;
        _arrangedAnchor = _anchor;
        _arrangedRadius = _options.RadiusDip;
        var diameter = _options.RadiusDip * 2;
        var left = _anchor.X - _options.RadiusDip;
        var top = _anchor.Y - _options.RadiusDip;
        foreach (var slot in _slots)
        {
            slot.Shape.Width = diameter;
            slot.Shape.Height = diameter;
            Canvas.SetLeft(slot.Shape, left);
            Canvas.SetTop(slot.Shape, top);
        }
    }

    private TimeSpan EffectiveDuration => _options.ReducedMotion
        ? TimeSpan.Zero
        : _options.TransitionDuration;

    private void AnimateSlot(Slot slot, double to, bool animate, double? fromOverride = null)
    {
        var shape = slot.Shape;
        double from;
        if (fromOverride is { } overrideValue)
        {
            shape.BeginAnimation(OpacityProperty, null);
            from = overrideValue;
        }
        else
        {
            from = shape.Opacity;
            shape.BeginAnimation(OpacityProperty, null);
        }
        shape.Opacity = from;
        slot.Target = to;
        var version = ++slot.Version;
        var duration = EffectiveDuration;

        if (!animate || duration <= TimeSpan.Zero || Math.Abs(from - to) < 0.0001)
        {
            shape.Opacity = to;
            shape.Visibility = to > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (to <= 0)
            {
                shape.Fill = null;
            }
            return;
        }

        shape.Visibility = Visibility.Visible;
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(duration),
            FillBehavior = FillBehavior.HoldEnd,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        animation.Completed += (_, _) => OnSlotAnimationCompleted(slot, version, to);
        shape.BeginAnimation(OpacityProperty, animation);
    }

    private void OnSlotAnimationCompleted(Slot slot, int version, double to)
    {
        if (slot.Version != version) return;
        slot.Shape.BeginAnimation(OpacityProperty, null);
        slot.Shape.Opacity = to;
        if (to > 0) return;
        slot.Shape.Visibility = Visibility.Collapsed;
        slot.Shape.Fill = null;
        slot.Target = 0;
    }

    private static RadialGradientBrush CreateGlowBrush(Color color)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            SpreadMethod = GradientSpreadMethod.Pad
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xCF, color.R, color.G, color.B), 0.00));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x80, color.R, color.G, color.B), 0.30));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x3A, color.R, color.G, color.B), 0.60));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x12, color.R, color.G, color.B), 0.82));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 1.00));
        brush.Freeze();
        return brush;
    }
}
