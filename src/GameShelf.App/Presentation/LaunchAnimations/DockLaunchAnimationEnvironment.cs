using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>Dims surrounding elements while a Spotlight animation runs; null key restores.</summary>
public interface IDockSpotlightDimmer
{
    void SetSpotlight(string? spotlightKey);
}

/// <summary>
/// Live visual slot metrics supplied by a rendered Liquid Bleed Dock surface
/// so launch animations adapt their geometry and clipping to the active cover slice
/// silhouette. All coordinates are in the icon button's local DIP space.
/// </summary>
public readonly record struct DockLaunchVisualMetrics(
    bool IsFloating,
    double VisualScale,
    Rect SlotBoundsInButton,
    Geometry? SilhouetteClipInButton);

/// <summary>
/// Per-icon stage supplied by the integration worker. Hookup contract (for DockView and the
/// Settings preview — neither is edited by this foundation):
/// <code>
/// &lt;Grid Width="{baseSize}" Height="{baseSize}"&gt;           (the stage; layout size = base DIP size)
///   &lt;Canvas x:Name="LaunchBackOverlay" IsHitTestVisible="False" ClipToBounds="False"/&gt;  (BEFORE content: halos/glows/ghosts)
///   &lt;!-- existing icon content; its RenderTransform is owned by the OUTER Dock button and
///        must never be touched by launch animations --&gt;
///   &lt;Grid x:Name="LaunchContentHost"&gt; ...icon visual... &lt;/Grid&gt;  (engine owns THIS element's RenderTransform)
///   &lt;Canvas x:Name="LaunchOverlay" IsHitTestVisible="False" ClipToBounds="False"/&gt;       (front: shimmer/particles/orbit dot)
/// &lt;/Grid&gt;
/// </code>
/// Register one environment per game key with the host, then call Play/NotifyState.
/// The stage must not clip (DockView already reserves headroom; keep ClipToBounds off here).
/// </summary>
public sealed class DockLaunchAnimationEnvironment
{
    public DockLaunchAnimationEnvironment(FrameworkElement content, Panel overlayLayer, double baseSize = 0)
    {
        Content = content;
        OverlayLayer = overlayLayer;
        BaseSize = baseSize;
    }

    /// <summary>Icon element whose own RenderTransform the engine owns during playback (restored after).</summary>
    public FrameworkElement Content { get; }

    /// <summary>Canvas (a Panel) stretched over the stage; receives temporary, hit-test-invisible overlays.</summary>
    public Panel OverlayLayer { get; }

    /// <summary>
    /// Optional Canvas placed BEFORE the content host in the stage; receives behind-icon effects
    /// (ripple rings, glow, spotlight/orbit rings, ghost silhouettes) so they render under the
    /// icon. When null, behind effects fall back to <see cref="OverlayLayer"/> (existing callers).
    /// </summary>
    public Panel? BehindOverlayLayer { get; set; }

    /// <summary>The layer behind-effects use: <see cref="BehindOverlayLayer"/> when set, else the front overlay.</summary>
    public Panel EffectiveBehindOverlayLayer => BehindOverlayLayer ?? OverlayLayer;

    /// <summary>Base icon size in DIPs; 0 falls back to <see cref="Func{TResult}"/>/ActualWidth, then 40.</summary>
    public double BaseSize { get; set; }

    public Func<double>? BaseSizeProvider { get; set; }

    /// <summary>Optional scene dimmer for Spotlight; falls back to the host-level callback.</summary>
    public IDockSpotlightDimmer? SpotlightDimmer { get; set; }

    public double EffectiveBaseSize =>
        DockLaunchAnimationBounds.NormalizeBaseSize(
            BaseSizeProvider?.Invoke() is { } provided && provided > 0 ? provided
            : BaseSize > 0 ? BaseSize
            : Content.ActualWidth > 0 ? Content.ActualWidth
            : OverlayLayer.ActualWidth > 0 ? OverlayLayer.ActualWidth
            : DockLaunchAnimationBounds.DefaultBaseSize);

    /// <summary>Optional dock-to-aurora scene shared by both Aurora variants; null in detached/diagnostic fixtures.</summary>
    public IDockAuroraScene? AuroraScene { get; set; }

    /// <summary>
    /// Optional representative game-icon tint for Aurora "Game icon colors" when the content
    /// has no <c>GameCasePresentation</c> DataContext (the Settings preview). The live Dock
    /// leaves this null and supplies the launched game's real tint instead.
    /// </summary>
    public string? AuroraGameTintHex { get; set; }

    /// <summary>
    /// Optional live geometry provider describing the rendered Liquid Bleed cover slice
    /// in button-local DIP coordinates so launch animations adapt across both anchor modes.
    /// </summary>
    public Func<DockLaunchVisualMetrics?>? VisualMetricsProvider { get; set; }

    /// <summary>
    /// Optional callback allowing launch animations to inject a scaled impulse
    /// into the Liquid Dock surface wave field (strength, upwardBias, widthScale).
    /// </summary>
    public Action<double, double, double>? LiquidSurfaceImpulse { get; set; }
}

/// <summary>Everything an animation definition needs; created by the host per playback.</summary>
public sealed class DockLaunchAnimationContext
{
    internal DockLaunchAnimationContext(
        string key,
        DockLaunchAnimationEnvironment environment,
        DockLaunchAnimationSpec spec,
        DockLaunchAnimationMetadata metadata,
        bool isPreview,
        Color effectColor,
        Action<DockLaunchAnimationSessionBase> completed)
    {
        Key = key;
        Environment = environment;
        Spec = spec;
        Metadata = metadata;
        IsPreview = isPreview;
        EffectColor = effectColor;
        Completed = completed;
    }

    public string Key { get; }
    public DockLaunchAnimationEnvironment Environment { get; }
    public DockLaunchAnimationSpec Spec { get; }
    public DockLaunchAnimationMetadata Metadata { get; }
    public bool IsPreview { get; }
    public double BaseSize => Environment.EffectiveBaseSize;

    /// <summary>Current rendered visual slot/silhouette metrics when supplied by the Dock view.</summary>
    public DockLaunchVisualMetrics? VisualMetrics => Environment.VisualMetricsProvider?.Invoke();

    /// <summary>Injects a bounded liquid-surface impulse if supported by the active Dock surface.</summary>
    public void PulseLiquidSurface(double strength, double upwardBias = 1.0, double widthScale = 1.0)
    {
        if (double.IsFinite(strength) && strength > 0)
            Environment.LiquidSurfaceImpulse?.Invoke(strength, upwardBias, widthScale);
    }

    /// <summary>High-contrast-safe effect color: the system highlight color when high contrast is on.</summary>
    public Color EffectColor { get; }

    public SolidColorBrush EffectBrush => FrozenBrush(EffectColor);

    internal Action<DockLaunchAnimationSessionBase> Completed { get; }

    private static readonly Dictionary<Color, SolidColorBrush> Brushes = [];

    public static SolidColorBrush FrozenBrush(Color color)
    {
        if (!Brushes.TryGetValue(color, out var brush))
        {
            brush = new SolidColorBrush(color);
            brush.Freeze();
            Brushes[color] = brush;
        }
        return brush;
    }

    internal void NotifyCompleted(DockLaunchAnimationSessionBase session) => Completed(session);
}

/// <summary>
/// Base session: owns the content element's engine transform (never the Dock magnification
/// TransformGroup on the outer button), overlays, clocks and cleanup. Dispose restores the
/// prior transform/origin/opacity, removes overlays and clears every animation it started.
/// </summary>
public abstract class DockLaunchAnimationSessionBase : IDisposable
{
    private readonly List<(Panel Layer, UIElement Element)> _overlays = [];
    private readonly List<System.Windows.Media.Animation.Storyboard> _storyboards = [];
    private readonly List<(DependencyObject Target, DependencyProperty Property)> _animated = [];
    private readonly Transform? _priorTransform;
    private readonly Point _priorOrigin;
    private readonly double _priorOpacity;
    private bool _completed;
    private bool _disposed;

    protected DockLaunchAnimationSessionBase(DockLaunchAnimationContext context, bool installTransform = true)
    {
        Context = context;
        Content = context.Environment.Content;
        if (installTransform)
        {
            _priorTransform = Content.RenderTransform;
            _priorOrigin = Content.RenderTransformOrigin;
            _priorOpacity = Content.Opacity;
            Scale = new ScaleTransform(1, 1);
            Translate = new TranslateTransform();
            Content.RenderTransform = new TransformGroup { Children = { Scale, Translate } };
            // Bottom-center origin: engine scaling grows upward from the baseline and can never
            // extend below the stage into the Connected style's 8 DIP bottom padding.
            Content.RenderTransformOrigin = new Point(0.5, 1);
        }
        else
        {
            Scale = new ScaleTransform(1, 1);
            Translate = new TranslateTransform();
        }
    }

    public DockLaunchAnimationContext Context { get; }
    public FrameworkElement Content { get; }
    protected ScaleTransform Scale { get; }
    protected TranslateTransform Translate { get; }
    public virtual bool IsPhysicsDriven => false;
    /// <summary>Current Liquid Bleed crest surge displacement in stage DIPs (positive rises upward).</summary>
    public virtual double CrestLiftDip => 0;
    protected bool IsCompleted => _completed;

    /// <summary>Advances a physics (spring) session; return false when settled.</summary>
    public virtual bool StepPhysics(TimeSpan elapsed) => false;

    protected void Complete()
    {
        if (_completed || _disposed) return;
        _completed = true;
        Context.NotifyCompleted(this);
    }

    /// <summary>The layer behind-effects draw into (falls back to the front overlay when unset).</summary>
    protected Panel BehindLayer => Context.Environment.EffectiveBehindOverlayLayer;

    /// <summary>
    /// Adds a temporary overlay to the front layer, or to the behind layer when
    /// <paramref name="behind"/> is true (see <see cref="DockLaunchAnimationEnvironment.BehindOverlayLayer"/>).
    /// Dispose removes it from whichever layer received it.
    /// </summary>
    protected T AddOverlay<T>(T element, bool behind = false) where T : FrameworkElement
    {
        element.IsHitTestVisible = false;
        var layer = behind ? BehindLayer : Context.Environment.OverlayLayer;
        layer.Children.Add(element);
        _overlays.Add((layer, element));
        return element;
    }

    /// <summary>Centers an overlay of the given size over the base-size stage.</summary>
    protected void CenterOverlay(FrameworkElement element, double width, double height, bool behind = false)
    {
        var layer = behind ? BehindLayer : Context.Environment.OverlayLayer;
        if (layer is Canvas)
        {
            var stage = Context.BaseSize;
            Canvas.SetLeft(element, (stage - width) / 2);
            Canvas.SetTop(element, (stage - height) / 2);
        }
        else
        {
            element.HorizontalAlignment = HorizontalAlignment.Center;
            element.VerticalAlignment = VerticalAlignment.Center;
        }
    }

    /// <summary>True when the behind layer (with front fallback) is a Canvas that honors absolute positioning.</summary>
    protected bool BehindLayerIsCanvas => BehindLayer is Canvas;

    /// <summary>Starts a clock and tracks it so Dispose clears it (no clocks survive a visual).</summary>
    protected void Animate(DependencyObject target, DependencyProperty property,
        System.Windows.Media.Animation.AnimationTimeline animation)
    {
        var storyboard = new System.Windows.Media.Animation.Storyboard();
        System.Windows.Media.Animation.Storyboard.SetTarget(storyboard, target);
        System.Windows.Media.Animation.Storyboard.SetTargetProperty(storyboard, new PropertyPath(property));
        storyboard.Children.Add(animation);
        _storyboards.Add(storyboard);
        _animated.Add((target, property));
        storyboard.Begin();
    }

    protected static System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames Keyframes(
        double durationSeconds, double speed, params (double TimeSeconds, double Value)[] keys)
    {
        var anim = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
        foreach (var (time, value) in keys)
            anim.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(
                value, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromSeconds(time / speed))));
        if (durationSeconds > 0 && keys.Length > 0)
            anim.Duration = new Duration(TimeSpan.FromSeconds(keys[^1].TimeSeconds / speed));
        return anim;
    }

    protected static System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames EasedKeyframes(
        TimeSpan duration, params (double Fraction, double Value, System.Windows.Media.Animation.KeySpline Spline)[] keys)
    {
        var anim = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames
        {
            Duration = new Duration(duration)
        };
        foreach (var (fraction, value, spline) in keys)
            anim.KeyFrames.Add(new System.Windows.Media.Animation.SplineDoubleKeyFrame(
                value, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromTicks((long)(duration.Ticks * Math.Clamp(fraction, 0, 1)))), spline));
        return anim;
    }

    /// <summary>Requests a graceful completion fade when the host learns the launched game window appeared.</summary>
    /// <returns>True when the session owns a bounded fade and will complete asynchronously.</returns>
    public virtual bool BeginCompletion() => false;

    /// <summary>
    /// Refreshes adaptive overlay geometry (for example slice paths or medallion rings)
    /// when the Dock resizes, scrolls, hovers, or switches modes mid-animation.
    /// </summary>
    public virtual void RefreshVisualMetrics() { }

    public virtual void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var storyboard in _storyboards)
        {
            try { storyboard.Stop(); } catch { /* target may be detached */ }
        }
        _storyboards.Clear();
        foreach (var (target, property) in _animated)
        {
            // Storyboard.Stop() above releases clocks we started; also explicitly clear via
            // BeginAnimation(property, null) on Animatable/IAnimatable targets (UIElements such
            // as Ellipse/Rectangle/Border are not Animatable) so no clock survives either way.
            try
            {
                switch (target)
                {
                    case System.Windows.Media.Animation.Animatable animatable:
                        animatable.BeginAnimation(property, null);
                        break;
                    case System.Windows.Media.Animation.IAnimatable animatableUi:
                        animatableUi.BeginAnimation(property, null);
                        break;
                }
            }
            catch { /* target may be detached */ }
        }
        _animated.Clear();
        foreach (var (layer, overlay) in _overlays)
            layer.Children.Remove(overlay);
        _overlays.Clear();
        if (Content.RenderTransform is TransformGroup group && group.Children.Contains(Scale))
        {
            Content.RenderTransform = _priorTransform;
            Content.RenderTransformOrigin = _priorOrigin;
            Content.Opacity = _priorOpacity;
        }
    }
}
