using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using GameShelf.App.Presentation;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>
/// One modular launch animation. Register a new definition in <see cref="DockLaunchAnimationDefinitions"/>
/// and add its metadata; the host and views need no edits. Playback uses WPF retained clocks
/// (storyboard-style keyframe animations on render transforms/opacity/brushes) wherever possible —
/// this is a WPF app with no Windows App SDK, and native WinUI/Composition cannot reach the layered
/// Explorer-child WPF host. Physics/crest-driven animations use the host's shared
/// CompositionTarget.Rendering ticker only while active.
/// </summary>
public interface IDockLaunchAnimationDefinition
{
    DockLaunchAnimationKind Kind { get; }
    /// <summary>Nominal (speed 1) natural duration; the host uses it as a cleanup deadline.</summary>
    TimeSpan EstimateDuration(DockLaunchAnimationSpec spec);
    DockLaunchAnimationSessionBase Start(DockLaunchAnimationContext context);
}

public abstract class DockLaunchAnimationDefinitionBase : IDockLaunchAnimationDefinition
{
    public abstract DockLaunchAnimationKind Kind { get; }
    protected abstract TimeSpan NominalDuration { get; }
    public TimeSpan EstimateDuration(DockLaunchAnimationSpec spec) => spec.Duration(NominalDuration);
    public DockLaunchAnimationSessionBase Start(DockLaunchAnimationContext context) => StartSession(context);
    protected abstract DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context);

    protected static double Lift(DockLaunchAnimationContext c) =>
        DockLaunchAnimationBounds.LiftDip(c.BaseSize, c.Spec.Intensity);
    protected static double Excess(DockLaunchAnimationContext c, double nominal) =>
        DockLaunchAnimationBounds.ScaleExcess(nominal, c.Spec.Intensity);
}

/// <summary>Ordered definition registry; None is registered and is a strict no-op.</summary>
public static class DockLaunchAnimationDefinitions
{
    public static IReadOnlyDictionary<DockLaunchAnimationKind, IDockLaunchAnimationDefinition> All { get; } =
        new Dictionary<DockLaunchAnimationKind, IDockLaunchAnimationDefinition>
        {
            [DockLaunchAnimationKind.SpringBounce] = new SpringBounceAnimation(),
            [DockLaunchAnimationKind.Ripple] = new RippleAnimation(),
            [DockLaunchAnimationKind.EnergyCharge] = new EnergyChargeAnimation(),
            [DockLaunchAnimationKind.Spotlight] = new SpotlightAnimation(),
            [DockLaunchAnimationKind.Shimmer] = new ShimmerAnimation(),
            [DockLaunchAnimationKind.None] = new NoneAnimation(),
            [DockLaunchAnimationKind.AuroraLiquidMorph] = new AuroraLiquidMorphAnimation(),
            [DockLaunchAnimationKind.AuroraDissolve] = new AuroraDissolveAnimation(),
        };

    public static IDockLaunchAnimationDefinition Get(DockLaunchAnimationKind kind) =>
        All.TryGetValue(kind, out var definition) ? definition : All[DockLaunchAnimationKind.None];
}

public sealed class NoneAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.None;
    protected override TimeSpan NominalDuration => TimeSpan.Zero;
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new NoOpSession(context);

    private sealed class NoOpSession(DockLaunchAnimationContext context) : DockLaunchAnimationSessionBase(context, installTransform: false);
}

/// <summary>Liquid Surge: surges the cover's liquid crest upward with a damped spring and radiates a surface wave.</summary>
public sealed class SpringBounceAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.SpringBounce;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(0.95);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        private readonly DockSpring _spring;
        private readonly bool _liquidMode;
        private readonly double _maxSurge;
        private double _crestLift;
        private bool _physicsActive = true;

        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var intensity = context.Spec.Intensity;
            if (context.VisualMetrics is { } metrics)
            {
                _liquidMode = true;
                _maxSurge = Math.Max(1.0, DockLaunchAnimationBounds.LiquidCrestLiftDip(metrics.VisualScale, intensity, 30.0));
                _crestLift = _maxSurge * 0.35;
                _spring = new DockSpring(_crestLift, new DockSpringSettings { Stiffness = 200, Damping = 12.5 }, _maxSurge * 11.0);
                _spring.Retarget(0);
                ApplyLiquidTransforms(intensity);
                context.PulseLiquidSurface(1.15 * intensity, upwardBias: 1.0, widthScale: 1.05);
            }
            else
            {
                var lift = DockLaunchAnimationBounds.LiftDip(context.BaseSize, intensity);
                _spring = new DockSpring(lift, new DockSpringSettings { Stiffness = 165, Damping = 11 });
                _spring.Retarget(0);
                Translate.Y = -Math.Max(0.0, _spring.Position);
            }
        }

        public override bool IsPhysicsDriven => _physicsActive;
        public override double CrestLiftDip => _liquidMode ? _crestLift : 0;

        public override bool StepPhysics(TimeSpan elapsed)
        {
            if (!_physicsActive) return false;
            var active = _spring.Step(TimeSpan.FromTicks((long)(elapsed.Ticks * Context.Spec.EffectiveSpeedScale)));
            if (_liquidMode)
            {
                _crestLift = Math.Clamp(_spring.Position, -_maxSurge * 0.25, _maxSurge * 1.25);
                ApplyLiquidTransforms(Context.Spec.Intensity);
            }
            else
            {
                Translate.Y = -Math.Max(0.0, _spring.Position);
            }
            if (!active)
            {
                _crestLift = 0;
                _physicsActive = false;
                Complete();
            }
            return active;
        }

        private void ApplyLiquidTransforms(double intensity)
        {
            var factor = Math.Clamp(_crestLift / _maxSurge, 0.0, 1.2);
            var scale = 1.0 + factor * DockLaunchAnimationBounds.ScaleExcess(0.09, intensity);
            Scale.ScaleX = Scale.ScaleY = scale;
            Translate.Y = -Math.Max(0.0, _crestLift) * 0.22;
        }

        public override void Dispose()
        {
            _crestLift = 0;
            _physicsActive = false;
            base.Dispose();
        }
    }
}

/// <summary>Liquid Ripple: sends a damped liquid wave and expanding luminous shockwaves clipped to the live cover silhouette.</summary>
public sealed class RippleAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.Ripple;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(1.1);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        private readonly Grid[] _containers;
        private readonly Rectangle[] _waves;
        private readonly Path? _rimPath;
        private readonly bool _liquidMode;
        private readonly double _waveAmp;
        private double _elapsedSeconds;
        private double _crestLift;
        private bool _physicsActive;

        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var intensity = context.Spec.Intensity;
            var shockwaveBrush = LaunchOverlayGeometryHelper.CreateShockwaveBrush(context.EffectColor);

            var peakScale = 1.0 + DockLaunchAnimationBounds.ScaleExcess(0.05, intensity);
            var zoomAnim = Keyframes(0.85, speed, (0, 1), (0.22, peakScale), (0.85, 1));
            Animate(Scale, ScaleTransform.ScaleXProperty, zoomAnim);
            Animate(Scale, ScaleTransform.ScaleYProperty, zoomAnim.Clone());

            if (context.VisualMetrics is { } bleed && !bleed.SlotBoundsInButton.IsEmpty)
            {
                _liquidMode = true;
                _waveAmp = DockLaunchAnimationBounds.LiquidCrestLiftDip(bleed.VisualScale, intensity, 16.0);
                _crestLift = -_waveAmp * 0.35;
                _physicsActive = true;
                _containers = new Grid[2];
                _waves = new Rectangle[2];

                var slot = bleed.SlotBoundsInButton;
                var square = Math.Max(slot.Width, slot.Height);
                for (var i = 0; i < 2; i++)
                {
                    var container = new Grid
                    {
                        Width = slot.Width,
                        Height = slot.Height,
                        Background = Brushes.Transparent,
                        Clip = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -slot.Left, -slot.Top),
                        IsHitTestVisible = false
                    };
                    if (BehindLayerIsCanvas)
                    {
                        Canvas.SetLeft(container, slot.Left);
                        Canvas.SetTop(container, slot.Top);
                    }
                    var wave = new Rectangle
                    {
                        Width = square,
                        Height = square,
                        Fill = shockwaveBrush,
                        Opacity = 0,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        IsHitTestVisible = false
                    };
                    var transform = new ScaleTransform(0.25, 0.25);
                    wave.RenderTransform = transform;
                    wave.RenderTransformOrigin = new Point(0.5, 0.5);
                    container.Children.Add(wave);

                    if (i == 1)
                    {
                        var rimPeak = Math.Clamp(0.85 * intensity, 0, 1);
                        _rimPath = new Path
                        {
                            Data = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -slot.Left, -slot.Top),
                            Stroke = context.EffectBrush,
                            StrokeThickness = 2.4,
                            StrokeLineJoin = PenLineJoin.Round,
                            Fill = Brushes.Transparent,
                            Opacity = 0,
                            IsHitTestVisible = false
                        };
                        container.Children.Add(_rimPath);
                        Animate(_rimPath, UIElement.OpacityProperty,
                            Keyframes(0.95, speed, (0, 0), (0.14, rimPeak), (0.95, 0)));
                    }

                    _containers[i] = container;
                    _waves[i] = wave;
                    AddOverlay(container, behind: true);

                    var delay = i * 0.16;
                    var scaleAnim = Keyframes(0.85, speed, (delay, 0.25), (delay + 0.85, 1.65));
                    if (i == 1) scaleAnim.Completed += (_, _) => Complete();
                    Animate(transform, ScaleTransform.ScaleXProperty, scaleAnim);
                    Animate(transform, ScaleTransform.ScaleYProperty, scaleAnim.Clone());
                    var fadePeak = Math.Clamp(0.82 * intensity, 0, 1);
                    Animate(wave, UIElement.OpacityProperty,
                        Keyframes(0.85, speed, (delay, fadePeak), (delay + 0.85, 0)));
                }
                context.PulseLiquidSurface(1.35 * intensity, upwardBias: -0.85, widthScale: 1.35);
                return;
            }

            _containers = [];
            _waves = new Rectangle[2];
            var size = context.BaseSize;
            for (var i = 0; i < 2; i++)
            {
                var wave = new Rectangle
                {
                    Width = size,
                    Height = size,
                    Fill = shockwaveBrush,
                    Opacity = 0,
                    IsHitTestVisible = false
                };
                CenterOverlay(wave, size, size, behind: true);
                var transform = new ScaleTransform(0.35, 0.35);
                wave.RenderTransform = transform;
                wave.RenderTransformOrigin = new Point(0.5, 0.5);
                _waves[i] = wave;
                AddOverlay(wave, behind: true);
                var delay = i * 0.16;
                var scaleAnim = Keyframes(0.85, speed, (delay, 0.35), (delay + 0.85, 1.2));
                if (i == 1) scaleAnim.Completed += (_, _) => Complete();
                Animate(transform, ScaleTransform.ScaleXProperty, scaleAnim);
                Animate(transform, ScaleTransform.ScaleYProperty, scaleAnim.Clone());
                Animate(wave, UIElement.OpacityProperty,
                    Keyframes(0.85, speed, (delay, Math.Clamp(0.75 * intensity, 0, 1)), (delay + 0.85, 0)));
            }
        }

        public override bool IsPhysicsDriven => _physicsActive;
        public override double CrestLiftDip => _liquidMode ? _crestLift : 0;

        public override bool StepPhysics(TimeSpan elapsed)
        {
            if (!_physicsActive) return false;
            var speed = Context.Spec.EffectiveSpeedScale;
            _elapsedSeconds += elapsed.TotalSeconds;
            var duration = 0.95 / speed;
            if (_elapsedSeconds >= duration)
            {
                _crestLift = 0;
                _physicsActive = false;
                return false;
            }
            var t = _elapsedSeconds * speed;
            _crestLift = -_waveAmp * Math.Exp(-5.5 * t) * Math.Cos(13.5 * t);
            return true;
        }

        public override void RefreshVisualMetrics()
        {
            if (!_liquidMode || Context.VisualMetrics is not { } bleed || bleed.SlotBoundsInButton.IsEmpty) return;
            var slot = bleed.SlotBoundsInButton;
            var square = Math.Max(slot.Width, slot.Height);
            for (var i = 0; i < _containers.Length; i++)
            {
                var container = _containers[i];
                container.Width = slot.Width;
                container.Height = slot.Height;
                container.Clip = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -slot.Left, -slot.Top);
                if (BehindLayerIsCanvas)
                {
                    Canvas.SetLeft(container, slot.Left);
                    Canvas.SetTop(container, slot.Top);
                }
                _waves[i].Width = square;
                _waves[i].Height = square;
            }
            if (_rimPath is not null)
                _rimPath.Data = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -slot.Left, -slot.Top);
        }

        public override void Dispose()
        {
            _crestLift = 0;
            _physicsActive = false;
            base.Dispose();
        }
    }
}

/// <summary>Loading-dependent: a dual-layer glowing energy trace orbits the cover silhouette until loading finishes.</summary>
public sealed class EnergyChargeAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.EnergyCharge;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(2.0);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private static readonly DoubleCollection EnergyDashArray = FreezeDashes(6, 4);
    private static readonly DoubleCollection BleedDashArray = FreezeDashes(14, 10);

    private static DoubleCollection FreezeDashes(double on, double off)
    {
        var collection = new DoubleCollection { on, off };
        collection.Freeze();
        return collection;
    }

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        private readonly Grid? _container;
        private readonly Path? _outerGlow;
        private readonly Path? _innerCore;
        private readonly bool _liquidMode;
        private readonly double _baseLift;
        private double _elapsedSeconds;
        private double _crestLift;
        private bool _physicsActive;

        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var intensity = context.Spec.Intensity;
            var zoomPeak = 1.0 + DockLaunchAnimationBounds.ScaleExcess(0.035, intensity);
            var zoomAnim = Keyframes(1.1, speed, (0, 1), (0.55, zoomPeak), (1.1, 1));
            zoomAnim.RepeatBehavior = RepeatBehavior.Forever;
            Animate(Scale, ScaleTransform.ScaleXProperty, zoomAnim);
            Animate(Scale, ScaleTransform.ScaleYProperty, zoomAnim.Clone());

            if (context.VisualMetrics is { SilhouetteClipInButton: not null } bleed && !bleed.SlotBoundsInButton.IsEmpty)
            {
                _liquidMode = true;
                _baseLift = DockLaunchAnimationBounds.LiquidCrestLiftDip(bleed.VisualScale, intensity, 10.0);
                _crestLift = _baseLift * 0.45;
                _physicsActive = true;

                var slot = bleed.SlotBoundsInButton;
                var localClip = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -slot.Left, -slot.Top);
                _container = new Grid
                {
                    Width = slot.Width,
                    Height = slot.Height,
                    Background = Brushes.Transparent,
                    Clip = localClip,
                    IsHitTestVisible = false
                };
                if (Context.Environment.OverlayLayer is Canvas)
                {
                    Canvas.SetLeft(_container, slot.Left);
                    Canvas.SetTop(_container, slot.Top);
                }

                var coreBrush = SystemParameters.HighContrast
                    ? context.EffectBrush
                    : DockLaunchAnimationContext.FrozenBrush(LaunchOverlayGeometryHelper.Blend(context.EffectColor, Colors.White, 0.45));

                _outerGlow = new Path
                {
                    Data = localClip,
                    Stroke = context.EffectBrush,
                    StrokeThickness = 7,
                    StrokeDashArray = BleedDashArray,
                    StrokeDashCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Fill = Brushes.Transparent,
                    Opacity = Math.Clamp(0.35 * intensity, 0, 0.7),
                    IsHitTestVisible = false
                };
                _innerCore = new Path
                {
                    Data = localClip,
                    Stroke = coreBrush,
                    StrokeThickness = 2.6,
                    StrokeDashArray = BleedDashArray,
                    StrokeDashCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Fill = Brushes.Transparent,
                    Opacity = 0.95,
                    IsHitTestVisible = false
                };

                _container.Children.Add(_outerGlow);
                _container.Children.Add(_innerCore);
                AddOverlay(_container);

                var outerTravel = new DoubleAnimation(0, -24, TimeSpan.FromSeconds(0.9 / speed))
                {
                    RepeatBehavior = RepeatBehavior.Forever
                };
                Animate(_outerGlow, Shape.StrokeDashOffsetProperty, outerTravel);
                Animate(_innerCore, Shape.StrokeDashOffsetProperty, outerTravel.Clone());
                context.PulseLiquidSurface(0.45 * intensity, upwardBias: 1.0, widthScale: 0.9);
                return;
            }

            var size = context.BaseSize;
            var border = new Rectangle
            {
                Width = Math.Max(8, size - 3),
                Height = Math.Max(8, size - 3),
                RadiusX = 7,
                RadiusY = 7,
                Stroke = context.EffectBrush,
                StrokeThickness = 2,
                StrokeDashArray = EnergyDashArray,
                Fill = Brushes.Transparent
            };
            CenterOverlay(border, border.Width, border.Height);
            AddOverlay(border);
            var travel = new DoubleAnimation(0, -20, TimeSpan.FromSeconds(0.9 / speed))
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            Animate(border, Shape.StrokeDashOffsetProperty, travel);
        }

        public override bool IsPhysicsDriven => _physicsActive;
        public override double CrestLiftDip => _liquidMode ? _crestLift : 0;

        public override bool StepPhysics(TimeSpan elapsed)
        {
            if (!_physicsActive) return false;
            _elapsedSeconds += elapsed.TotalSeconds;
            var speed = Context.Spec.EffectiveSpeedScale;
            _crestLift = _baseLift * (0.45 + 0.55 * (0.5 + 0.5 * Math.Sin(_elapsedSeconds * 4.5 * speed)));
            return true;
        }

        public override void RefreshVisualMetrics()
        {
            if (!_liquidMode || _container is null || _outerGlow is null || _innerCore is null) return;
            if (Context.VisualMetrics is not { SilhouetteClipInButton: not null } bleed || bleed.SlotBoundsInButton.IsEmpty) return;
            var slot = bleed.SlotBoundsInButton;
            var localClip = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -slot.Left, -slot.Top);
            _container.Width = slot.Width;
            _container.Height = slot.Height;
            _container.Clip = localClip;
            if (Context.Environment.OverlayLayer is Canvas)
            {
                Canvas.SetLeft(_container, slot.Left);
                Canvas.SetTop(_container, slot.Top);
            }
            _outerGlow.Data = localClip;
            _innerCore.Data = localClip;
        }

        public override void Dispose()
        {
            _crestLift = 0;
            _physicsActive = false;
            base.Dispose();
        }
    }
}

/// <summary>Spotlight: dims surrounding covers, lifts the crest and highlights the launched cover silhouette.</summary>
public sealed class SpotlightAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.Spotlight;
    // 1.20 s nominal so even at minimum speed 0.5 it finishes in 2.4 s, before the Dock's clear timer.
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(1.2);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        private readonly Grid? _container;
        private readonly Rectangle? _sheenRect;
        private readonly Path? _outerRim;
        private readonly Path? _innerRim;
        private readonly bool _liquidMode;
        private readonly double _targetLift;
        private double _elapsedSeconds;
        private double _crestLift;
        private bool _physicsActive;

        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var intensity = context.Spec.Intensity;
            var peakScale = 1.0 + DockLaunchAnimationBounds.ScaleExcess(0.07, intensity);
            var anim = Keyframes(1.2, speed, (0, 1), (0.22, peakScale), (0.95, peakScale), (1.2, 1));
            anim.Completed += (_, _) => Complete();
            Animate(Scale, ScaleTransform.ScaleXProperty, anim);
            Animate(Scale, ScaleTransform.ScaleYProperty, anim.Clone());

            if (context.VisualMetrics is { SilhouetteClipInButton: not null } bleed && !bleed.SlotBoundsInButton.IsEmpty)
            {
                _liquidMode = true;
                _targetLift = DockLaunchAnimationBounds.LiquidCrestLiftDip(bleed.VisualScale, intensity, 20.0);
                _crestLift = _targetLift * 0.15;
                _physicsActive = true;

                var slot = bleed.SlotBoundsInButton;
                var localClip = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -slot.Left, -slot.Top);
                var peakOpacity = Math.Clamp(0.9 * intensity, 0, 1);
                _container = new Grid
                {
                    Width = slot.Width,
                    Height = slot.Height,
                    Background = Brushes.Transparent,
                    Clip = localClip,
                    Opacity = 0,
                    IsHitTestVisible = false
                };
                if (BehindLayerIsCanvas)
                {
                    Canvas.SetLeft(_container, slot.Left);
                    Canvas.SetTop(_container, slot.Top);
                }

                _sheenRect = new Rectangle
                {
                    Width = slot.Width,
                    Height = slot.Height,
                    Fill = LaunchOverlayGeometryHelper.CreateSpotlightSheenBrush(context.EffectColor),
                    IsHitTestVisible = false
                };
                _outerRim = new Path
                {
                    Data = localClip,
                    Stroke = context.EffectBrush,
                    StrokeThickness = 6,
                    StrokeLineJoin = PenLineJoin.Round,
                    Fill = Brushes.Transparent,
                    Opacity = 0.32,
                    IsHitTestVisible = false
                };
                _innerRim = new Path
                {
                    Data = localClip,
                    Stroke = context.EffectBrush,
                    StrokeThickness = 2.2,
                    StrokeLineJoin = PenLineJoin.Round,
                    Fill = Brushes.Transparent,
                    IsHitTestVisible = false
                };

                _container.Children.Add(_sheenRect);
                _container.Children.Add(_outerRim);
                _container.Children.Add(_innerRim);
                AddOverlay(_container, behind: true);
                Animate(_container, UIElement.OpacityProperty,
                    Keyframes(1.2, speed, (0, 0), (0.22, peakOpacity), (0.95, peakOpacity), (1.2, 0)));
                context.PulseLiquidSurface(0.5 * intensity, upwardBias: 1.0, widthScale: 0.95);
                return;
            }

            var size = context.BaseSize;
            var c = context.EffectColor;
            var tint = DockLaunchAnimationContext.FrozenBrush(Color.FromArgb(40, c.R, c.G, c.B));
            var highlight = new Border
            {
                Width = size + 2,
                Height = size + 2,
                CornerRadius = new CornerRadius(8),
                BorderBrush = context.EffectBrush,
                BorderThickness = new Thickness(2),
                Background = tint,
                Opacity = 0
            };
            CenterOverlay(highlight, highlight.Width, highlight.Height, behind: true);
            AddOverlay(highlight, behind: true);
            var fallbackPeak = Math.Clamp(0.8 * intensity, 0, 1);
            Animate(highlight, UIElement.OpacityProperty,
                Keyframes(1.2, speed, (0, 0), (0.22, fallbackPeak), (0.95, fallbackPeak), (1.2, 0)));
        }

        public override bool IsPhysicsDriven => _physicsActive;
        public override double CrestLiftDip => _liquidMode ? _crestLift : 0;

        public override bool StepPhysics(TimeSpan elapsed)
        {
            if (!_physicsActive) return false;
            var speed = Context.Spec.EffectiveSpeedScale;
            _elapsedSeconds += elapsed.TotalSeconds;
            var t = _elapsedSeconds * speed;
            if (t >= 1.2)
            {
                _crestLift = 0;
                _physicsActive = false;
                return false;
            }
            if (t < 0.22)
            {
                var u = t / 0.22;
                var easeOut = 1.0 - Math.Pow(1.0 - u, 3);
                _crestLift = _targetLift * easeOut;
            }
            else if (t <= 0.95)
            {
                _crestLift = _targetLift;
            }
            else
            {
                var u = (t - 0.95) / (1.2 - 0.95);
                var easeIn = u * u * u;
                _crestLift = _targetLift * (1.0 - easeIn);
            }
            return true;
        }

        public override void RefreshVisualMetrics()
        {
            if (!_liquidMode || _container is null || _sheenRect is null || _outerRim is null || _innerRim is null) return;
            if (Context.VisualMetrics is not { SilhouetteClipInButton: not null } bleed || bleed.SlotBoundsInButton.IsEmpty) return;
            var slot = bleed.SlotBoundsInButton;
            var localClip = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -slot.Left, -slot.Top);
            _container.Width = slot.Width;
            _container.Height = slot.Height;
            _container.Clip = localClip;
            if (BehindLayerIsCanvas)
            {
                Canvas.SetLeft(_container, slot.Left);
                Canvas.SetTop(_container, slot.Top);
            }
            _sheenRect.Width = slot.Width;
            _sheenRect.Height = slot.Height;
            _outerRim.Data = localClip;
            _innerRim.Data = localClip;
        }

        public override void Dispose()
        {
            _crestLift = 0;
            _physicsActive = false;
            base.Dispose();
        }
    }
}

/// <summary>Shimmer: a crisp glossy diagonal light sweep glides across the live cover silhouette.</summary>
public sealed class ShimmerAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.Shimmer;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(1.2);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        private readonly Grid _clipContainer;
        private readonly Rectangle _sweep;
        private readonly bool _liquidMode;

        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var intensity = context.Spec.Intensity;
            var color = context.EffectColor;
            var coreWhite = LaunchOverlayGeometryHelper.Blend(color, Colors.White, 0.72);
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0.25),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0.0),
                    new GradientStop(Color.FromArgb(60, color.R, color.G, color.B), 0.28),
                    new GradientStop(Color.FromArgb(204, coreWhite.R, coreWhite.G, coreWhite.B), 0.50),
                    new GradientStop(Color.FromArgb(60, color.R, color.G, color.B), 0.72),
                    new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1.0)
                }
            };
            brush.Freeze();

            var zoomPeak = 1.0 + DockLaunchAnimationBounds.ScaleExcess(0.03, intensity);
            var zoomAnim = Keyframes(0.6, speed, (0, 1), (0.28, zoomPeak), (0.6, 1));
            zoomAnim.RepeatBehavior = new RepeatBehavior(2);
            Animate(Scale, ScaleTransform.ScaleXProperty, zoomAnim);
            Animate(Scale, ScaleTransform.ScaleYProperty, zoomAnim.Clone());

            double width, height, left, top;
            Geometry clip;
            if (context.VisualMetrics is { } bleed && !bleed.SlotBoundsInButton.IsEmpty)
            {
                _liquidMode = true;
                var slot = bleed.SlotBoundsInButton;
                width = slot.Width;
                height = slot.Height;
                left = slot.Left;
                top = slot.Top;
                clip = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -left, -top)
                    ?? FreezeRectClip(width, height, 0);
                context.PulseLiquidSurface(0.4 * intensity, upwardBias: 1.0, widthScale: 1.1);
            }
            else
            {
                width = height = context.BaseSize;
                left = top = 0;
                clip = FreezeRectClip(width, height, 6);
            }

            _clipContainer = new Grid
            {
                Width = width,
                Height = height,
                ClipToBounds = true,
                Clip = clip,
                Background = Brushes.Transparent,
                IsHitTestVisible = false
            };
            if (_liquidMode && Context.Environment.OverlayLayer is Canvas)
            {
                Canvas.SetLeft(_clipContainer, left);
                Canvas.SetTop(_clipContainer, top);
            }
            else CenterOverlay(_clipContainer, width, height);
            AddOverlay(_clipContainer);

            var sweepWidth = Math.Max(16, width * 0.56);
            _sweep = new Rectangle
            {
                Width = sweepWidth,
                Height = height * 1.35,
                Fill = brush,
                Opacity = 0,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            var transform = new TranslateTransform();
            var skew = new SkewTransform(-20, 0);
            _sweep.RenderTransformOrigin = new Point(0.5, 0.5);
            _sweep.RenderTransform = new TransformGroup { Children = { skew, transform } };
            _clipContainer.Children.Add(_sweep);

            var ease = new KeySpline(0.25, 0.1, 0.25, 1.0);
            var move = EasedKeyframes(TimeSpan.FromSeconds(0.6 / speed),
                (0, -sweepWidth * 1.25, ease),
                (1, width + sweepWidth * 0.5, ease));
            move.RepeatBehavior = new RepeatBehavior(2);
            move.Completed += (_, _) => Complete();
            Animate(transform, TranslateTransform.XProperty, move);

            var peak = Math.Clamp(0.72 * intensity, 0, 1);
            var fade = Keyframes(0.6, speed, (0, 0), (0.12, peak), (0.5, peak), (0.6, 0));
            fade.RepeatBehavior = new RepeatBehavior(2);
            Animate(_sweep, UIElement.OpacityProperty, fade);
        }

        public override void RefreshVisualMetrics()
        {
            if (!_liquidMode || Context.VisualMetrics is not { } bleed || bleed.SlotBoundsInButton.IsEmpty) return;
            var slot = bleed.SlotBoundsInButton;
            _clipContainer.Width = slot.Width;
            _clipContainer.Height = slot.Height;
            _clipContainer.Clip = LaunchOverlayGeometryHelper.CloneTranslated(bleed.SilhouetteClipInButton, -slot.Left, -slot.Top)
                ?? FreezeRectClip(slot.Width, slot.Height, 0);
            if (Context.Environment.OverlayLayer is Canvas)
            {
                Canvas.SetLeft(_clipContainer, slot.Left);
                Canvas.SetTop(_clipContainer, slot.Top);
            }
            _sweep.Height = slot.Height * 1.35;
        }

        private static Geometry FreezeRectClip(double width, double height, double radius)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
            clip.Freeze();
            return clip;
        }
    }
}

internal static class LaunchOverlayGeometryHelper
{
    public static Color Blend(Color a, Color b, double t)
    {
        var amount = Math.Clamp(t, 0, 1);
        return Color.FromRgb(
            (byte)Math.Clamp((int)Math.Round(a.R + (b.R - a.R) * amount), 0, 255),
            (byte)Math.Clamp((int)Math.Round(a.G + (b.G - a.G) * amount), 0, 255),
            (byte)Math.Clamp((int)Math.Round(a.B + (b.B - a.B) * amount), 0, 255));
    }

    public static RadialGradientBrush CreateShockwaveBrush(Color color)
    {
        var core = Blend(color, Colors.White, 0.55);
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0.0),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0.55),
                new GradientStop(Color.FromArgb(145, color.R, color.G, color.B), 0.74),
                new GradientStop(Color.FromArgb(220, core.R, core.G, core.B), 0.85),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1.0)
            }
        };
        brush.Freeze();
        return brush;
    }

    public static RadialGradientBrush CreateSpotlightSheenBrush(Color color)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.15),
            GradientOrigin = new Point(0.5, 0.15),
            RadiusX = 0.65,
            RadiusY = 0.85,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(56, color.R, color.G, color.B), 0.0),
                new GradientStop(Color.FromArgb(18, color.R, color.G, color.B), 0.55),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1.0)
            }
        };
        brush.Freeze();
        return brush;
    }

    public static Geometry? CloneTranslated(Geometry? source, double dx, double dy)
    {
        if (source is null) return null;
        var clone = source.Clone();
        var translate = new TranslateTransform(dx, dy);
        translate.Freeze();
        if (clone.Transform is null || clone.Transform.Value.IsIdentity)
        {
            clone.Transform = translate;
        }
        else
        {
            var group = new TransformGroup();
            group.Children.Add(clone.Transform.Clone());
            group.Children.Add(translate);
            group.Freeze();
            clone.Transform = group;
        }
        clone.Freeze();
        return clone;
    }
}
