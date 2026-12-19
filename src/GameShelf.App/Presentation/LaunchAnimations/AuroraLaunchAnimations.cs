using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GameShelf.App.Presentation;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>Shared Aurora launch session: icon ignition + scene transition + ambient flow/completion.</summary>
public abstract class AuroraAnimationBase : DockLaunchAnimationDefinitionBase
{
    protected override TimeSpan NominalDuration => TimeSpan.FromSeconds(2.6);
    protected abstract DockLaunchAnimationKind AuroraKind { get; }

    protected override DockLaunchAnimationSessionBase StartSession(DockLaunchAnimationContext context) =>
        new AuroraSession(context, AuroraKind);

    /// <summary>
    /// Shared bounded targets for the selected icon's Liquid Morph melt, driven by Morph
    /// Intensity. Travel uses the nominal dock-height basis the scene melt falls back to
    /// (160 DIP, or three icon heights when larger) so the existing tested bounds hold.
    /// </summary>
    internal static (double ScaleX, double ScaleY, double TranslateDip) SelectedMeltTargets(
        double morphIntensity, double baseSizeDip)
    {
        var height = double.IsFinite(baseSizeDip) && baseSizeDip > 0
            ? Math.Max(160, baseSizeDip * 3)
            : 160;
        return (
            AuroraMorphMath.MeltScaleX(morphIntensity),
            AuroraMorphMath.MeltScaleY(morphIntensity),
            AuroraMorphMath.MeltTranslateDip(height, morphIntensity));
    }

    /// <summary>Last selected-icon melt started (targets + timing), for tests/diagnostics.</summary>
    internal static (double ScaleX, double ScaleY, double TranslateDip, TimeSpan Delay, TimeSpan Duration)?
        LastSelectedMeltForTesting { get; private set; }

    private sealed class AuroraSession : DockLaunchAnimationSessionBase
    {
        private readonly DockSpring _spring;
        private readonly AuroraPhases _phases;
        private readonly IDockAuroraSceneHandle? _sceneHandle;
        private readonly List<DispatcherTimer> _timers = [];
        private readonly TimeSpan _nominalFade;
        private bool _ignitionActive = true;
        private TimeSpan _ignitionElapsed;
        private bool _completionStarted;
        private bool _disposed;

        public AuroraSession(DockLaunchAnimationContext context, DockLaunchAnimationKind requestedKind) : base(context)
        {
            var scene = context.Environment.AuroraScene;
            var effective = AuroraLaunchMath.EffectiveKind(requestedKind, scene?.LiquidMorphAvailable ?? true);
            _phases = AuroraLaunchMath.Phases(context.Spec, effective);
            _nominalFade = _phases.CompletionFade;
            var lift = AuroraIgnition.LiftDip(context.BaseSize, context.Spec.Intensity);
            _spring = new DockSpring(0, AuroraIgnition.SpringSettings, AuroraIgnition.InitialVelocity(lift));
            Translate.Y = 0;
            Scale.ScaleX = Scale.ScaleY = 1;
            Content.Opacity = 1;

            // Shared icon ignition: slight compress, one upward spring jump. Other icons stay put.
            var compress = AuroraIgnition.CompressExcess(context.Spec.Intensity);
            var ease = new KeySpline(0.25, 0.1, 0.25, 1);
            var scaleX = EasedKeyframes(_phases.Ignition,
                (0, 1, ease), (0.22, 1 - compress * 0.7, ease), (0.55, 1 + compress * 0.25, ease), (1, 1, ease));
            var scaleY = EasedKeyframes(_phases.Ignition,
                (0, 1, ease), (0.22, 1 - compress, ease), (0.55, 1 + compress * 0.32, ease), (1, 1, ease));
            Animate(Scale, System.Windows.Media.ScaleTransform.ScaleXProperty, scaleX);
            Animate(Scale, System.Windows.Media.ScaleTransform.ScaleYProperty, scaleY);

            _sceneHandle = scene?.Begin(new DockAuroraSceneRequest(
                context.Key, effective, context.Spec,
                context.Environment.Content.DataContext is GameCasePresentation presentation
                    ? presentation.Game.CoverTint
                    : context.Environment.AuroraGameTintHex,
                _phases.TransitionDelay,
                _phases.Transition,
                _phases.EmergenceDelay,
                _phases.Emergence,
                _phases.CompletionFade,
                context.IsPreview));

            if (effective == DockLaunchAnimationKind.AuroraLiquidMorph)
            {
                // Selected game icon melts last, after the rest of the dock has begun liquefying.
                var start = _phases.TransitionDelay + TimeSpan.FromTicks((long)(_phases.Transition.Ticks * 0.55));
                var duration = TimeSpan.FromTicks(Math.Max(TimeSpan.FromSeconds(0.05).Ticks, _phases.Transition.Ticks - (start - _phases.TransitionDelay).Ticks));
                var melt = SelectedMeltTargets(context.Spec.AuroraMorphIntensity, context.BaseSize);
                LastSelectedMeltForTesting = (melt.ScaleX, melt.ScaleY, melt.TranslateDip, start, duration);
                var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
                Animate(Scale, System.Windows.Media.ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(1, melt.ScaleX, duration) { BeginTime = start, EasingFunction = easeIn });
                Animate(Scale, System.Windows.Media.ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(1, melt.ScaleY, duration) { BeginTime = start, EasingFunction = easeIn });
                Animate(Translate, System.Windows.Media.TranslateTransform.YProperty,
                    new DoubleAnimation(0, melt.TranslateDip, duration) { BeginTime = start, EasingFunction = easeIn });
                Animate(Content, UIElement.OpacityProperty,
                    new DoubleAnimation(1, 0, duration) { BeginTime = start, EasingFunction = easeIn });
            }

            if (context.IsPreview)
            {
                var holdEnd = Max(_phases.TransitionDelay + _phases.Transition,
                    _phases.EmergenceDelay + _phases.Emergence) + _phases.PreviewHold;
                StartTimer(holdEnd, () => BeginCompletion());
            }
        }

        public override bool IsPhysicsDriven => _ignitionActive && !_disposed;

        public override bool StepPhysics(TimeSpan elapsed)
        {
            if (_disposed || !_ignitionActive) return false;
            var speed = Context.Spec.EffectiveSpeedScale;
            _ignitionElapsed += elapsed;
            _spring.Step(TimeSpan.FromTicks((long)(elapsed.Ticks * speed)));
            Translate.Y = _spring.Position;
            if (_spring.IsSettled || _ignitionElapsed >= _phases.Ignition)
            {
                Translate.Y = 0;
                _ignitionActive = false;
                return false;
            }
            return true;
        }

        public override bool BeginCompletion()
        {
            if (_disposed) return false;
            if (_completionStarted) return true;
            _completionStarted = true;
            StopTimers();
            if (_ignitionActive)
            {
                _ignitionActive = false;
                Translate.Y = 0;
            }
            // Reveal the selected icon with the restoring scene fade instead of at dispose.
            Content.BeginAnimation(UIElement.OpacityProperty, null);
            Content.Opacity = 1;
            Scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
            Scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
            Scale.ScaleX = Scale.ScaleY = 1;
            Translate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            Translate.Y = 0;
            if (_sceneHandle is not null)
            {
                _sceneHandle.RequestCompletion(() => Complete());
                return true;
            }
            StartTimer(_nominalFade, () => Complete());
            return true;
        }

        private void StartTimer(TimeSpan delay, Action action)
        {
            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
            var timer = new DispatcherTimer(DispatcherPriority.Normal, Content.Dispatcher)
            {
                Interval = delay
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _timers.Remove(timer);
                if (!_disposed) action();
            };
            _timers.Add(timer);
            timer.Start();
        }

        private void StopTimers()
        {
            foreach (var timer in _timers) timer.Stop();
            _timers.Clear();
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _ignitionActive = false;
            StopTimers();
            _sceneHandle?.Dispose();
            base.Dispose();
        }

        private static TimeSpan Max(TimeSpan a, TimeSpan b) => a >= b ? a : b;
    }
}

public sealed class AuroraLiquidMorphAnimation : AuroraAnimationBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.AuroraLiquidMorph;
    protected override DockLaunchAnimationKind AuroraKind => DockLaunchAnimationKind.AuroraLiquidMorph;
}

public sealed class AuroraDissolveAnimation : AuroraAnimationBase
{
    public override DockLaunchAnimationKind Kind => DockLaunchAnimationKind.AuroraDissolve;
    protected override DockLaunchAnimationKind AuroraKind => DockLaunchAnimationKind.AuroraDissolve;
}
