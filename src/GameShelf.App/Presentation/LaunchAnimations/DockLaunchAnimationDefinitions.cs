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
/// Explorer-child WPF host. Only spring animations use the host's shared CompositionTarget.Rendering
/// ticker, and only while they are active.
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
            [DockLaunchAnimationKind.Pulse] = new PulseAnimation(),
            [DockLaunchAnimationKind.Ripple] = new RippleAnimation(),
            [DockLaunchAnimationKind.LiftAndGlow] = new LiftAndGlowAnimation(),
            [DockLaunchAnimationKind.EnergyCharge] = new EnergyChargeAnimation(),
            [DockLaunchAnimationKind.Ignition] = new IgnitionAnimation(),
            [DockLaunchAnimationKind.Spotlight] = new SpotlightAnimation(),
            [DockLaunchAnimationKind.GhostTrail] = new GhostTrailAnimation(),
            [DockLaunchAnimationKind.ElasticPop] = new ElasticPopAnimation(),
            [DockLaunchAnimationKind.ProgressOrbit] = new ProgressOrbitAnimation(),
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

/// <summary>Upward jump settling on the reused pure DockSpring; driven by the shared ticker.</summary>
public sealed class SpringBounceAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.SpringBounce;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(0.9);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        private readonly DockSpring _spring;
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var lift = DockLaunchAnimationBounds.LiftDip(context.BaseSize, context.Spec.Intensity);
            _spring = new DockSpring(-lift, new DockSpringSettings { Stiffness = 165, Damping = 11 });
            _spring.Retarget(0);
            Translate.Y = -lift;
        }
        public override bool IsPhysicsDriven => true;
        public override bool StepPhysics(TimeSpan elapsed)
        {
            var active = _spring.Step(TimeSpan.FromTicks((long)(elapsed.Ticks * Context.Spec.EffectiveSpeedScale)));
            Translate.Y = _spring.Position;
            if (!active) Complete();
            return active;
        }
    }
}

public sealed class PulseAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.Pulse;
    // 3 x 0.40 s nominal = 1.20 s, so even at minimum speed 0.5 it finishes in 2.4 s — before
    // the Dock's 2.4 s terminal-feedback clear can snap it mid-animation.
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(1.2);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var peak = 1 + DockLaunchAnimationBounds.ScaleExcess(0.10, context.Spec.Intensity);
            var speed = context.Spec.EffectiveSpeedScale;
            var anim = Keyframes(0.40, speed, (0, 1), (0.16, peak), (0.40, 1));
            anim.RepeatBehavior = new RepeatBehavior(3);
            anim.Completed += (_, _) => Complete();
            Animate(Scale, ScaleTransform.ScaleXProperty, anim);
            Animate(Scale, ScaleTransform.ScaleYProperty, anim.Clone());
        }
    }
}

public sealed class RippleAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.Ripple;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(1.1);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var diameter = DockLaunchAnimationBounds.RippleDiameterDip(context.BaseSize, context.Spec.Intensity);
            for (var i = 0; i < 2; i++)
            {
                var ring = new Ellipse
                {
                    Width = diameter, Height = diameter,
                    Stroke = context.EffectBrush, StrokeThickness = 2,
                    Fill = Brushes.Transparent, Opacity = 0
                };
                CenterOverlay(ring, diameter, diameter, behind: true);
                var transform = new ScaleTransform(0.55, 0.55);
                ring.RenderTransform = transform;
                ring.RenderTransformOrigin = new Point(0.5, 0.5);
                AddOverlay(ring, behind: true);
                var delay = i * 0.18;
                var scaleAnim = Keyframes(0.85, speed, (delay, 0.55), (delay + 0.85, 1));
                // Completion belongs to the last-finishing ring (i == 1 ends at 1.03 s nominal);
                // completing on ring 0 would dispose ring 1 mid-flight.
                if (i == 1) scaleAnim.Completed += (_, _) => Complete();
                Animate(transform, ScaleTransform.ScaleXProperty, scaleAnim);
                Animate(transform, ScaleTransform.ScaleYProperty, scaleAnim.Clone());
                var fade = Keyframes(0.85, speed, (delay, 0.65 * context.Spec.Intensity), (delay + 0.85, 0));
                Animate(ring, UIElement.OpacityProperty, fade);
            }
        }
    }
}

public sealed class LiftAndGlowAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.LiftAndGlow;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(1.0);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var glowWidth = DockLaunchAnimationBounds.GlowWidthDip(context.BaseSize, context.Spec.Intensity);
            var glowHeight = DockLaunchAnimationBounds.GlowHeightDip(glowWidth);
            var glow = new Ellipse
            {
                Width = glowWidth, Height = glowHeight,
                Fill = context.EffectBrush, Opacity = 0
            };
            CenterOverlay(glow, glowWidth, glowHeight, behind: true);
            if (BehindLayerIsCanvas)
            {
                // Bottom edge peeks 2 base DIP below the baseline, under the icon (4.5 displayed
                // DIP at peak, inside the Connected 8 DIP bottom padding).
                Canvas.SetLeft(glow, (context.BaseSize - glowWidth) / 2);
                Canvas.SetTop(glow, context.BaseSize - glowHeight + DockLaunchAnimationBounds.GlowBottomBeyondStageDip);
            }
            AddOverlay(glow, behind: true);
            var glowAnim = Keyframes(1.0, speed, (0, 0), (0.3, 0.45 * context.Spec.Intensity), (1.0, 0));
            glowAnim.Completed += (_, _) => Complete();
            Animate(glow, UIElement.OpacityProperty, glowAnim);

            var lift = DockLaunchAnimationBounds.LiftDip(context.BaseSize, context.Spec.Intensity) * 0.6;
            Animate(Translate, TranslateTransform.YProperty,
                Keyframes(1.0, speed, (0, 0), (0.3, -lift), (0.75, -lift * 0.7), (1.0, 0)));
            var peak = 1 + DockLaunchAnimationBounds.ScaleExcess(0.04, context.Spec.Intensity);
            Animate(Scale, ScaleTransform.ScaleXProperty, Keyframes(1.0, speed, (0, 1), (0.3, peak), (1.0, 1)));
            Animate(Scale, ScaleTransform.ScaleYProperty, Keyframes(1.0, speed, (0, 1), (0.3, peak), (1.0, 1)));
        }
    }
}

/// <summary>Loading-dependent: a dashed border travels around the icon until a terminal state/timeout.</summary>
public sealed class EnergyChargeAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.EnergyCharge;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(2.0);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private static readonly DoubleCollection EnergyDashArray = CreateEnergyDashArray();

    private static DoubleCollection CreateEnergyDashArray()
    {
        var collection = new DoubleCollection { 6, 4 };
        collection.Freeze();
        return collection;
    }

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var size = context.BaseSize;
            var border = new Rectangle
            {
                Width = Math.Max(8, size - 3), Height = Math.Max(8, size - 3),
                RadiusX = 7, RadiusY = 7,
                Stroke = context.EffectBrush, StrokeThickness = 2,
                StrokeDashArray = EnergyDashArray,
                Fill = Brushes.Transparent
            };
            CenterOverlay(border, border.Width, border.Height);
            AddOverlay(border);
            var travel = new DoubleAnimation(0, -20,
                TimeSpan.FromSeconds(0.9 / context.Spec.EffectiveSpeedScale))
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            Animate(border, Shape.StrokeDashOffsetProperty, travel);
        }
    }
}

public sealed class IgnitionAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.Ignition;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(0.9);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var compress = 1 - DockLaunchAnimationBounds.ScaleExcess(0.14, context.Spec.Intensity);
            var expand = 1 + DockLaunchAnimationBounds.ScaleExcess(0.10, context.Spec.Intensity);
            var scaleAnim = Keyframes(0.65, speed, (0, 1), (0.14, compress), (0.3, expand), (0.65, 1));
            scaleAnim.Completed += (_, _) => Complete();
            Animate(Scale, ScaleTransform.ScaleXProperty, scaleAnim);
            Animate(Scale, ScaleTransform.ScaleYProperty, scaleAnim.Clone());

            var travel = DockLaunchAnimationBounds.ParticleTravelDip(context.BaseSize, context.Spec.Intensity);
            var center = context.BaseSize / 2;
            for (var i = 0; i < 6; i++)
            {
                var particle = new Ellipse { Width = 4, Height = 4, Fill = context.EffectBrush, Opacity = 0 };
                if (Context.Environment.OverlayLayer is Canvas)
                {
                    Canvas.SetLeft(particle, center - 2);
                    Canvas.SetTop(particle, context.BaseSize - 6);
                }
                else CenterOverlay(particle, 4, 4);
                var transform = new TranslateTransform();
                particle.RenderTransform = transform;
                AddOverlay(particle);
                var angle = (i / 5.0 - 0.5) * Math.PI * 0.9;
                var dx = Math.Sin(angle) * travel;
                var dy = -Math.Abs(Math.Cos(angle)) * travel;
                var delay = 0.16;
                Animate(transform, TranslateTransform.XProperty,
                    Keyframes(0.4, speed, (delay, 0), (delay + 0.4, dx)));
                Animate(transform, TranslateTransform.YProperty,
                    Keyframes(0.4, speed, (delay, 0), (delay + 0.4, dy)));
                Animate(particle, UIElement.OpacityProperty,
                    Keyframes(0.4, speed, (delay, 0.9), (delay + 0.4, 0)));
            }
        }
    }
}

/// <summary>Finite highlight; the host's dim coordinator dims neighbours for its duration.</summary>
public sealed class SpotlightAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.Spotlight;
    // 1.20 s nominal (same rise/hold/settle phases, compressed): even at minimum speed 0.5 it
    // finishes in 2.4 s, before the Dock's 2.4 s terminal-feedback clear can snap it.
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(1.2);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var peak = 1 + DockLaunchAnimationBounds.ScaleExcess(0.06, context.Spec.Intensity);
            var anim = Keyframes(1.2, speed, (0, 1), (0.22, peak), (0.95, peak), (1.2, 1));
            anim.Completed += (_, _) => Complete();
            Animate(Scale, ScaleTransform.ScaleXProperty, anim);
            Animate(Scale, ScaleTransform.ScaleYProperty, anim.Clone());

            var diameter = DockLaunchAnimationBounds.SpotlightRingDiameterDip(context.BaseSize, context.Spec.Intensity);
            var ring = new Ellipse
            {
                Width = diameter, Height = diameter,
                Stroke = context.EffectBrush, StrokeThickness = 2,
                Fill = Brushes.Transparent, Opacity = 0.7 * context.Spec.Intensity
            };
            CenterOverlay(ring, diameter, diameter, behind: true);
            AddOverlay(ring, behind: true);
            Animate(ring, UIElement.OpacityProperty,
                Keyframes(1.2, speed, (0, 0.7 * context.Spec.Intensity), (0.95, 0.7 * context.Spec.Intensity), (1.2, 0)));
        }
    }
}

public sealed class GhostTrailAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.GhostTrail;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(1.0);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var lift = DockLaunchAnimationBounds.LiftDip(context.BaseSize, context.Spec.Intensity);
            var jump = Keyframes(0.85, speed, (0, 0), (0.22, -lift), (0.6, -lift * 0.35), (0.85, 0));
            jump.Completed += (_, _) => Complete();
            Animate(Translate, TranslateTransform.YProperty, jump);

            // Fading silhouette copies (the generic host cannot clone arbitrary icon visuals).
            // Completion stays on the jump above: it ends at 0.85 s nominal, after the last ghost (0.84 s).
            var size = DockLaunchAnimationBounds.GhostSizeDip(context.BaseSize);
            for (var i = 0; i < 3; i++)
            {
                var ghost = new Border
                {
                    Width = size, Height = size, CornerRadius = new CornerRadius(6),
                    BorderBrush = context.EffectBrush, BorderThickness = new Thickness(1.5),
                    Background = Brushes.Transparent, Opacity = 0
                };
                CenterOverlay(ghost, size, size, behind: true);
                var transform = new TranslateTransform();
                ghost.RenderTransform = transform;
                AddOverlay(ghost, behind: true);
                var delay = 0.08 + i * 0.13;
                var peakOpacity = Math.Max(0.05, 0.5 - i * 0.14) * context.Spec.Intensity;
                Animate(ghost, UIElement.OpacityProperty,
                    Keyframes(0.5, speed, (delay, peakOpacity), (delay + 0.5, 0)));
                Animate(transform, TranslateTransform.YProperty,
                    Keyframes(0.5, speed, (delay, DockLaunchAnimationBounds.GhostStartOffsetDip(lift, i)),
                        (delay + 0.5, DockLaunchAnimationBounds.GhostEndOffsetDip(lift))));
            }
        }
    }
}

/// <summary>Compress then spring back with overshoot on the reused pure DockSpring.</summary>
public sealed class ElasticPopAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.ElasticPop;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(0.9);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        private readonly DockSpring _spring;
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var start = 1 - DockLaunchAnimationBounds.ScaleExcess(0.18, context.Spec.Intensity);
            _spring = new DockSpring(start, new DockSpringSettings { Stiffness = 180, Damping = 4 });
            _spring.Retarget(1);
            Scale.ScaleX = Scale.ScaleY = start;
        }
        public override bool IsPhysicsDriven => true;
        public override bool StepPhysics(TimeSpan elapsed)
        {
            var active = _spring.Step(TimeSpan.FromTicks((long)(elapsed.Ticks * Context.Spec.EffectiveSpeedScale)));
            Scale.ScaleX = Scale.ScaleY = _spring.Position;
            if (!active) Complete();
            return active;
        }
    }
}

/// <summary>Loading-dependent: a thin ring with an orbiting dot until a terminal state/timeout.</summary>
public sealed class ProgressOrbitAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.ProgressOrbit;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(2.0);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var diameter = DockLaunchAnimationBounds.OrbitDiameterDip(context.BaseSize, context.Spec.Intensity);
            var ring = new Ellipse
            {
                Width = diameter, Height = diameter,
                Stroke = context.EffectBrush, StrokeThickness = 1.5,
                Fill = Brushes.Transparent, Opacity = 0.45
            };
            CenterOverlay(ring, diameter, diameter, behind: true);
            AddOverlay(ring, behind: true);

            // The orbiting dot rides in the FRONT overlay so it stays visible over the icon edge.
            var orbit = new Border { Width = diameter, Height = diameter, Background = Brushes.Transparent };
            CenterOverlay(orbit, diameter, diameter);
            var rotate = new RotateTransform(0);
            orbit.RenderTransform = rotate;
            orbit.RenderTransformOrigin = new Point(0.5, 0.5);
            var dot = new Ellipse { Width = 5, Height = 5, Fill = context.EffectBrush };
            dot.HorizontalAlignment = HorizontalAlignment.Center;
            dot.VerticalAlignment = VerticalAlignment.Top;
            dot.IsHitTestVisible = false;
            orbit.Child = dot;
            orbit.IsHitTestVisible = false;
            AddOverlay(orbit);
            var angle = new DoubleAnimation(0, 360,
                TimeSpan.FromSeconds(1.4 / context.Spec.EffectiveSpeedScale))
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            Animate(rotate, RotateTransform.AngleProperty, angle);
        }
    }
}

public sealed class ShimmerAnimation : DockLaunchAnimationDefinitionBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.Shimmer;
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(1.2);
    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new Session(context);

    private sealed class Session : DockLaunchAnimationSessionBase
    {
        public Session(DockLaunchAnimationContext context) : base(context)
        {
            var speed = context.Spec.EffectiveSpeedScale;
            var size = context.BaseSize;
            var sweepWidth = size * 0.5;
            var color = context.EffectColor;
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0),
                    new GradientStop(Color.FromArgb(110, 255, 255, 255), 0.5),
                    new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1)
                }
            };
            brush.Freeze();
            // The clip lives on this static container (stage-sized), so the moving sweep inside
            // is clipped to the icon bounds and can never draw over neighbours. (Clipping the
            // sweep rectangle itself would move with its RenderTransform and contain nothing.)
            var clip = new RectangleGeometry(new Rect(0, 0, size, size), 6, 6);
            clip.Freeze();
            var clipContainer = new Grid
            {
                Width = size, Height = size,
                ClipToBounds = true,
                Clip = clip,
                Background = Brushes.Transparent,
                IsHitTestVisible = false
            };
            CenterOverlay(clipContainer, size, size);
            AddOverlay(clipContainer);
            var sweep = new Rectangle
            {
                Width = sweepWidth, Height = size, Fill = brush, Opacity = 0,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false
            };
            var transform = new TranslateTransform();
            sweep.RenderTransform = transform;
            clipContainer.Children.Add(sweep);
            var move = Keyframes(0.6, speed, (0, -size), (0.6, size));
            move.RepeatBehavior = new RepeatBehavior(2);
            move.Completed += (_, _) => Complete();
            Animate(transform, TranslateTransform.XProperty, move);
            var fade = Keyframes(0.6, speed, (0, 0), (0.12, 0.55 * context.Spec.Intensity), (0.5, 0.55 * context.Spec.Intensity), (0.6, 0));
            fade.RepeatBehavior = new RepeatBehavior(2);
            Animate(sweep, UIElement.OpacityProperty, fade);
        }
    }
}
