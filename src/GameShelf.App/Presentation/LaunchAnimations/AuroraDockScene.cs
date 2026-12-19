using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>Scene request for a dock-to-aurora transition. Timing values are already speed-scaled.</summary>
public sealed record DockAuroraSceneRequest(
    string Key,
    DockLaunchAnimationKind Kind,
    DockLaunchAnimationSpec Spec,
    string? GameTintHex,
    TimeSpan TransitionDelay,
    TimeSpan TransitionDuration,
    TimeSpan EmergenceDelay,
    TimeSpan EmergenceDuration,
    TimeSpan CompletionFade,
    bool IsPreview);

public interface IDockAuroraSceneHandle : IDisposable
{
    DockLaunchAnimationKind EffectiveKind { get; }
    bool IsCompletionRequested { get; }
    bool RequestCompletion(Action? completed = null);
}

public interface IDockAuroraScene
{
    bool LiquidMorphAvailable { get; }
    IDockAuroraSceneHandle Begin(DockAuroraSceneRequest request);
}

/// <summary>
/// Shared dock-to-aurora transition coordinator used by the live Dock and Settings preview.
/// It owns one scene transform/opacity transition (Dissolve or Liquid Morph) and one shared
/// ambient session with keyed reference counting so overlapping launches never stack
/// overlays. All animations use retained WPF clocks on a bounded region; cleanup always
/// restores the scene and releases clocks/children.
/// </summary>
public sealed class DockAuroraScene : IDockAuroraScene
{
    public static bool? LiquidMorphCapabilityOverrideForTesting { get; set; }

    private readonly FrameworkElement _scene;
    private readonly Panel _overlayHost;
    private readonly IDockAuroraAmbientPresenter _ambientPresenter;
    private readonly Func<double> _originFraction;
    private readonly Func<IEnumerable<(string GameId, FrameworkElement Content)>>? _iconProvider;
    private readonly List<MeltedIcon> _meltedIcons = [];
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly SkewTransform _skew = new(0, 0);
    private readonly TranslateTransform _translate = new(0, 0);
    private readonly List<(DependencyObject Target, DependencyProperty Property)> _clocks = [];
    private readonly HashSet<SceneHandle> _handles = [];
    private readonly List<DispatcherTimer> _pendingTimers = [];
    private readonly List<AuroraLiquidOverlay> _liquidOverlays = [];
    private readonly Transform? _priorTransform;
    private readonly Point _priorOrigin;
    private readonly double _priorOpacity;
    private readonly bool _priorHitTestVisible;
    private IDockAuroraAmbientSession? _ambient;
    private IDockAuroraAmbientSession? _fadingAmbient;
    private DispatcherTimer? _fadeTimer;
    private TimeSpan _activeFade;
    private bool _fading;
    private bool _active;
    private bool _disposed;

    private sealed class MeltedIcon
    {
        public required FrameworkElement Content { get; init; }
        public required Transform? PriorTransform { get; init; }
        public required Point PriorOrigin { get; init; }
        public required double PriorOpacity { get; init; }
    }

    public DockAuroraScene(FrameworkElement scene, Panel overlayHost, IDockAuroraAmbientPresenter ambientPresenter,
        Func<double>? originFraction = null,
        Func<IEnumerable<(string GameId, FrameworkElement Content)>>? iconProvider = null)
    {
        _scene = scene;
        _overlayHost = overlayHost;
        _ambientPresenter = ambientPresenter;
        _originFraction = originFraction ?? (() => 0.5);
        _iconProvider = iconProvider;
        _priorTransform = scene.RenderTransform;
        _priorOrigin = scene.RenderTransformOrigin;
        _priorOpacity = scene.Opacity;
        _priorHitTestVisible = scene.IsHitTestVisible;
    }

    internal int MeltedIconCount => _meltedIcons.Count;

    public bool LiquidMorphAvailable => LiquidMorphCapabilityOverrideForTesting
        ?? AuroraLaunchMath.SupportsLiquidMorphTier(RenderCapability.Tier >> 16);

    internal bool IsSceneTransitionActive => _active;
    internal bool IsFading => _fading;

    /// <summary>True while a transition/ambient session owns the (invisible) dock; input must be suppressed.</summary>
    internal bool IsInputBlocked => _active || _fading;

    /// <summary>Raised when the scene becomes active/inactive so hosts can suppress/restore input.</summary>
    internal event Action<bool>? ActiveStateChanged;

    internal IReadOnlyList<DockLaunchRgba>? LastPaletteForTesting { get; private set; }
    internal string? LastGameTintHexForTesting { get; private set; }
    internal double? LastNonSelectedMeltScaleXForTesting { get; private set; }
    internal double? LastNonSelectedMeltScaleYForTesting { get; private set; }

    private void SetSceneActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        // The dock is visually dissolved while Aurora runs, so it must not receive input
        // either. Restoring the captured value preserves suspension/preview semantics
        // (a suspended DockView or the always-invisible preview scene stays invisible).
        _scene.IsHitTestVisible = active ? false : _priorHitTestVisible;
        ActiveStateChanged?.Invoke(active);
    }
    internal int AttachedHandleCount => _handles.Count;
    internal bool HasAmbientSession => _ambient is not null;
    internal int ActiveAmbientSessions => _handles.Count(handle => handle.IsCompletionRequested);
    internal AuroraOverlayPlacement? LastPlacement { get; private set; }
    internal int TransitionStartCount { get; private set; }
    internal DockLaunchAnimationKind? LastEffectiveKind { get; private set; }

    public IDockAuroraSceneHandle Begin(DockAuroraSceneRequest request)
    {
        if (_disposed) return new DetachedHandle(request.Kind);
        if (_fading) FinishSharedFade();
        var effective = AuroraLaunchMath.EffectiveKind(request.Kind, LiquidMorphAvailable);
        var handle = new SceneHandle(this, request, effective);
        var alreadyActive = _active;
        _handles.Add(handle);
        if (alreadyActive)
        {
            // Joining an in-flight transform/ambient session: no second dock melt or overlay.
            if (_ambient is null && !_fading) StartAmbient(request, effective);
            return handle;
        }
        SetSceneActive(true);
        // The first launch owns the shared transition/ambient kind; later overlapping
        // Aurora launches join it instead of replacing the effective kind.
        LastEffectiveKind = effective;
        _fading = false;
        _activeFade = request.CompletionFade;
        TransitionStartCount++;
        ApplySceneTransform();
        StartTransition(request, effective);
        StartAmbient(request, effective);
        return handle;
    }

    private void StartAmbient(DockAuroraSceneRequest request, DockLaunchAnimationKind effective)
    {
        var palette = ResolvePalette(request.Spec, request.GameTintHex);
        LastPaletteForTesting = palette;
        LastGameTintHexForTesting = request.GameTintHex;
        var origin = _originFraction();
        var ambientRequest = new DockAuroraAmbientRequest(request.Key, request.Spec with { Kind = effective },
            palette, request.GameTintHex, SystemParameters.HighContrast, origin,
            request.EmergenceDuration);
        var ambient = _ambientPresenter.Begin(ambientRequest);
        _ambient = ambient;
        // Overlap the dock transition and Aurora emergence rather than sequencing them.
        if (request.EmergenceDelay <= TimeSpan.Zero)
        {
            ambient.BeginEmergence(request.EmergenceDuration);
            return;
        }
        Schedule(request.EmergenceDelay, () =>
        {
            if (!_disposed && ReferenceEquals(_ambient, ambient))
                ambient.BeginEmergence(request.EmergenceDuration);
        });
    }

    private static IReadOnlyList<DockLaunchRgba> ResolvePalette(DockLaunchAnimationSpec spec, string? gameTintHex)
    {
        DockLaunchRgba? tint = DockLaunchRgba.TryParse(gameTintHex, out var parsed) ? parsed : null;
        var accentColor = SystemParameters.WindowGlassColor;
        var accent = accentColor.A == 0 && accentColor.R == 0 && accentColor.G == 0 && accentColor.B == 0
            ? (DockLaunchRgba?)null
            : new DockLaunchRgba(255, accentColor.R, accentColor.G, accentColor.B);
        return AuroraPaletteResolver.Resolve(spec, tint, accent);
    }

    private void StartTransition(DockAuroraSceneRequest request, DockLaunchAnimationKind effective)
    {
        var delay = request.TransitionDelay;
        var duration = request.TransitionDuration;
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        if (effective == DockLaunchAnimationKind.AuroraLiquidMorph)
        {
            var intensity = request.Spec.AuroraMorphIntensity;
            var scaleX = AuroraMorphMath.MeltScaleX(intensity);
            var scaleY = AuroraMorphMath.MeltScaleY(intensity);
            var skew = AuroraMorphMath.MeltSkewDegrees(intensity);
            var travel = AuroraMorphMath.MeltTranslateDip(_scene.ActualHeight > 0 ? _scene.ActualHeight : 160, intensity);
            Animate(_scale, ScaleTransform.ScaleXProperty, new DoubleAnimation(1, scaleX, duration) { BeginTime = delay, EasingFunction = ease });
            Animate(_scale, ScaleTransform.ScaleYProperty, new DoubleAnimation(1, scaleY, duration) { BeginTime = delay, EasingFunction = ease });
            Animate(_skew, SkewTransform.AngleXProperty, new DoubleAnimation(0, skew, duration) { BeginTime = delay, EasingFunction = ease });
            Animate(_translate, TranslateTransform.YProperty, new DoubleAnimation(0, travel, duration) { BeginTime = delay, EasingFunction = ease });
            var fadeDelay = delay + TimeSpan.FromTicks((long)(duration.Ticks * 0.45));
            var fadeDuration = TimeSpan.FromTicks((long)(duration.Ticks * 0.55));
            Animate(_scene, UIElement.OpacityProperty, new DoubleAnimation(1, 0, fadeDuration)
            {
                BeginTime = fadeDelay,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            });
            AddLiquidOverlay(request, duration, delay);
            StartIconMelts(request, duration, delay);
        }
        else
        {
            var travel = AuroraMorphMath.DissolveTranslateDip(_scene.ActualHeight > 0 ? _scene.ActualHeight : 160);
            Animate(_translate, TranslateTransform.YProperty, new DoubleAnimation(0, travel, duration) { BeginTime = delay, EasingFunction = ease });
            Animate(_scene, UIElement.OpacityProperty, new DoubleAnimation(1, 0, duration)
            {
                BeginTime = delay,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            });
        }
    }

    private void AddLiquidOverlay(DockAuroraSceneRequest request, TimeSpan duration, TimeSpan delay)
    {
        var width = Math.Max(1, _scene.ActualWidth);
        var height = Math.Max(1, _scene.ActualHeight);
        var overlay = new AuroraLiquidOverlay(ResolvePalette(request.Spec, request.GameTintHex), width, height,
            request.Spec.AuroraMorphIntensity, duration, delay);
        overlay.HorizontalAlignment = HorizontalAlignment.Stretch;
        overlay.VerticalAlignment = VerticalAlignment.Stretch;
        overlay.IsHitTestVisible = false;
        if (_overlayHost is Grid grid) Panel.SetZIndex(overlay, 50);
        _overlayHost.Children.Add(overlay);
        _liquidOverlays.Add(overlay);
        overlay.Begin();
    }

    private void StartIconMelts(DockAuroraSceneRequest request, TimeSpan duration, TimeSpan delay)
    {
        if (_iconProvider is null) return;
        var icons = _iconProvider().Where(icon => icon.Content is not null
            && !string.Equals(icon.GameId, request.Key, StringComparison.Ordinal)
            && (icon.Content.RenderTransform is null || ReferenceEquals(icon.Content.RenderTransform, Transform.Identity))).ToArray();
        if (icons.Length == 0) return;
        var intensity = request.Spec.AuroraMorphIntensity;
        // Non-selected icons melt toward the same shared, intensity-driven bounds as the
        // whole-scene melt (previously fixed 1.08/0.55 regardless of Morph Intensity).
        var meltScaleX = AuroraMorphMath.MeltScaleX(intensity);
        var meltScaleY = AuroraMorphMath.MeltScaleY(intensity);
        var meltSkew = AuroraMorphMath.MeltSkewDegrees(intensity);
        LastNonSelectedMeltScaleXForTesting = meltScaleX;
        LastNonSelectedMeltScaleYForTesting = meltScaleY;
        var travel = AuroraMorphMath.MeltTranslateDip(_scene.ActualHeight > 0 ? _scene.ActualHeight : 160, intensity) * 0.78;
        for (var i = 0; i < icons.Length; i++)
        {
            var content = icons[i].Content;
            var priorTransform = content.RenderTransform;
            var priorOrigin = content.RenderTransformOrigin;
            var priorOpacity = content.Opacity;
            var iconScale = new ScaleTransform(1, 1);
            var iconSkew = new SkewTransform(0, 0);
            var iconTranslate = new TranslateTransform(0, 0);
            content.RenderTransformOrigin = new Point(0.5, 1);
            content.RenderTransform = new TransformGroup { Children = { iconScale, iconSkew, iconTranslate } };
            var spread = icons.Length <= 1 ? 0 : i / (double)(icons.Length - 1);
            var start = delay + TimeSpan.FromTicks((long)(duration.Ticks * (0.02 + 0.22 * spread)));
            var move = TimeSpan.FromTicks((long)(duration.Ticks * 0.46));
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var direction = i % 2 == 0 ? 1 : -1;
            Animate(iconScale, ScaleTransform.ScaleXProperty, new DoubleAnimation(1, meltScaleX, move) { BeginTime = start, EasingFunction = ease });
            Animate(iconScale, ScaleTransform.ScaleYProperty, new DoubleAnimation(1, meltScaleY, move) { BeginTime = start, EasingFunction = ease });
            Animate(iconSkew, SkewTransform.AngleXProperty, new DoubleAnimation(0, direction * meltSkew, move) { BeginTime = start, EasingFunction = ease });
            Animate(iconTranslate, TranslateTransform.YProperty, new DoubleAnimation(0, travel, move) { BeginTime = start, EasingFunction = ease });
            Animate(content, UIElement.OpacityProperty, new DoubleAnimation(1, 0.25, move) { BeginTime = start, EasingFunction = ease });
            _meltedIcons.Add(new MeltedIcon
            {
                Content = content,
                PriorTransform = priorTransform,
                PriorOrigin = priorOrigin,
                PriorOpacity = priorOpacity
            });
        }
    }

    private void RestoreMeltedIcons()
    {
        foreach (var melted in _meltedIcons)
        {
            try
            {
                if (melted.Content is IAnimatable animatable)
                    animatable.BeginAnimation(UIElement.OpacityProperty, null);
                melted.Content.Opacity = melted.PriorOpacity;
                melted.Content.RenderTransform = melted.PriorTransform;
                melted.Content.RenderTransformOrigin = melted.PriorOrigin;
            }
            catch { /* visual detached */ }
        }
        _meltedIcons.Clear();
    }

    private void ApplySceneTransform()
    {
        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_skew);
        group.Children.Add(_translate);
        _scene.RenderTransform = group;
        _scene.RenderTransformOrigin = new Point(0.5, 1);
    }

    private void Animate(DependencyObject target, DependencyProperty property, AnimationTimeline animation)
    {
        if (target is IAnimatable animatable) animatable.BeginAnimation(property, animation);
        _clocks.Add((target, property));
    }

    private void Schedule(TimeSpan delay, Action action)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal, _scene.Dispatcher) { Interval = delay };
        _pendingTimers.Add(timer);
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _pendingTimers.Remove(timer);
            action();
        };
        timer.Start();
    }

    private void StopScheduledTimers()
    {
        foreach (var timer in _pendingTimers) timer.Stop();
        _pendingTimers.Clear();
    }

    private void RequestCompletion(SceneHandle handle, Action? completed)
    {
        if (_disposed || !_active) { completed?.Invoke(); return; }
        handle.SetCompletion(completed);
        if (_handles.Any(other => !other.IsCompletionRequested))
        {
            return; // Another active launch still needs the ambient light.
        }
        if (_fading) return;
        _fading = true;
        RestoreMeltedIcons();
        var fade = handle.Request.CompletionFade > TimeSpan.Zero ? handle.Request.CompletionFade : _activeFade;
        // Restore dock and fade ambient simultaneously.
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Animate(_scene, UIElement.OpacityProperty, new DoubleAnimation { To = 1, Duration = fade, EasingFunction = ease });
        Animate(_scale, ScaleTransform.ScaleXProperty, new DoubleAnimation { To = 1, Duration = fade, EasingFunction = ease });
        Animate(_scale, ScaleTransform.ScaleYProperty, new DoubleAnimation { To = 1, Duration = fade, EasingFunction = ease });
        Animate(_skew, SkewTransform.AngleXProperty, new DoubleAnimation { To = 0, Duration = fade, EasingFunction = ease });
        Animate(_translate, TranslateTransform.YProperty, new DoubleAnimation { To = 0, Duration = fade, EasingFunction = ease });
        if (_ambient is { } ambient)
        {
            _ambient = null;
            _fadingAmbient = ambient;
            ambient.CompleteFade(fade, () => { });
        }
        _fadeTimer?.Stop();
        _fadeTimer = new DispatcherTimer(DispatcherPriority.Normal, _scene.Dispatcher)
        {
            Interval = fade + TimeSpan.FromMilliseconds(120)
        };
        _fadeTimer.Tick += (_, _) =>
        {
            _fadeTimer?.Stop();
            _fadeTimer = null;
            FinishSharedFade();
        };
        _fadeTimer.Start();
    }

    private void FinishSharedFade()
    {
        if (!_fading) return;
        _fading = false;
        SetSceneActive(false);
        _fadeTimer?.Stop();
        _fadeTimer = null;
        StopScheduledTimers();
        StopSceneAnimations();
        RestoreSceneImmediate();
        DisposeOverlays();
        var ambient = _ambient;
        _ambient = null;
        ambient?.Cancel();
        ambient?.Dispose();
        var fadingAmbient = _fadingAmbient;
        _fadingAmbient = null;
        fadingAmbient?.Dispose();
        var callbacks = _handles.Select(handle => handle.CompletionCallback).Where(callback => callback is not null).ToArray();
        _handles.Clear();
        foreach (var callback in callbacks) callback!.Invoke();
    }

    /// <summary>Test/diagnostic hook to finish a fade deterministically without waiting for rendering.</summary>
    internal void ForceFinishFadeForTesting() => FinishSharedFade();

    private void RemoveHandle(SceneHandle handle)
    {
        if (!_handles.Remove(handle)) return;
        if (_handles.Count == 0)
        {
            if (_fading)
            {
                FinishSharedFade();
                return;
            }
            // Failure/cancel/suspend: remove light and restore the dock immediately.
            SetSceneActive(false);
            _fadeTimer?.Stop();
            _fadeTimer = null;
            StopScheduledTimers();
            StopSceneAnimations();
            RestoreSceneImmediate();
            DisposeOverlays();
            var ambient = _ambient;
            _ambient = null;
            ambient?.Cancel();
            ambient?.Dispose();
            return;
        }
        if (!_fading && _handles.All(other => other.IsCompletionRequested))
        {
            var first = _handles.First();
            RequestCompletion(first, first.CompletionCallback);
        }
    }

    private void StopSceneAnimations()
    {
        foreach (var (target, property) in _clocks)
        {
            try { if (target is IAnimatable animatable) animatable.BeginAnimation(property, null); } catch { /* detached */ }
        }
        _clocks.Clear();
    }

    private void RestoreSceneImmediate()
    {
        StopSceneAnimations();
        RestoreMeltedIcons();
        _scale.ScaleX = _scale.ScaleY = 1;
        _skew.AngleX = _skew.AngleY = 0;
        _translate.X = _translate.Y = 0;
        _scene.Opacity = _priorOpacity;
        _scene.RenderTransform = _priorTransform;
        _scene.RenderTransformOrigin = _priorOrigin;
    }

    private void DisposeOverlays()
    {
        foreach (var overlay in _liquidOverlays)
        {
            overlay.Cancel();
            if (_overlayHost.Children.Contains(overlay)) _overlayHost.Children.Remove(overlay);
        }
        _liquidOverlays.Clear();
    }

    /// <summary>Immediately cancels everything and restores the scene (suspension/unload/close).</summary>
    public void CancelAll()
    {
        _fadeTimer?.Stop();
        _fadeTimer = null;
        StopScheduledTimers();
        _fading = false;
        SetSceneActive(false);
        _fadingAmbient?.Dispose();
        _fadingAmbient = null;
        foreach (var handle in _handles.ToArray()) handle.MarkDisposed();
        _handles.Clear();
        StopSceneAnimations();
        RestoreSceneImmediate();
        DisposeOverlays();
        var ambient = _ambient;
        _ambient = null;
        ambient?.Cancel();
        ambient?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelAll();
    }

    private sealed class SceneHandle : IDockAuroraSceneHandle
    {
        private readonly DockAuroraScene _scene;
        private bool _disposed;
        public SceneHandle(DockAuroraScene scene, DockAuroraSceneRequest request, DockLaunchAnimationKind effective)
        {
            _scene = scene;
            Request = request;
            EffectiveKind = effective;
        }
        public DockAuroraSceneRequest Request { get; }
        public DockLaunchAnimationKind EffectiveKind { get; }
        public bool IsCompletionRequested { get; private set; }
        public Action? CompletionCallback { get; private set; }
        internal void SetCompletion(Action? completed)
        {
            IsCompletionRequested = true;
            CompletionCallback = completed;
        }
        public bool RequestCompletion(Action? completed = null)
        {
            if (_disposed) { completed?.Invoke(); return false; }
            _scene.RequestCompletion(this, completed);
            return true;
        }
        internal void MarkDisposed() => _disposed = true;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _scene.RemoveHandle(this);
        }
    }

    private sealed class DetachedHandle : IDockAuroraSceneHandle
    {
        public DetachedHandle(DockLaunchAnimationKind kind) => EffectiveKind = kind;
        public DockLaunchAnimationKind EffectiveKind { get; }
        public bool IsCompletionRequested => true;
        public bool RequestCompletion(Action? completed = null) { completed?.Invoke(); return false; }
        public void Dispose() { }
    }
}

/// <summary>Soft overlapping blobs that stretch downward and merge during Liquid Morph.</summary>
public sealed class AuroraLiquidOverlay : Canvas
{
    private readonly IReadOnlyList<DockLaunchRgba> _palette;
    private readonly double _width;
    private readonly double _height;
    private readonly double _intensity;
    private readonly TimeSpan _duration;
    private readonly TimeSpan _delay;
    private readonly List<(DependencyObject Target, DependencyProperty Property)> _clocks = [];
    private readonly List<Shape> _shapes = [];
    private bool _started;

    public AuroraLiquidOverlay(IReadOnlyList<DockLaunchRgba> palette, double width, double height,
        double intensity, TimeSpan duration, TimeSpan delay)
    {
        _palette = palette.Count > 0 ? palette : AuroraPaletteResolver.RgbDefault;
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        _intensity = double.IsFinite(intensity) ? Math.Clamp(intensity, UserSettings.MinimumDockAuroraMorphIntensity, UserSettings.MaximumDockAuroraMorphIntensity) : 1;
        _duration = duration > TimeSpan.Zero ? duration : TimeSpan.FromSeconds(0.5);
        _delay = delay >= TimeSpan.Zero ? delay : TimeSpan.Zero;
        IsHitTestVisible = false;
        ClipToBounds = true;
        BuildBlobs();
    }

    internal int BlobCount => _shapes.Count;
    internal int ActiveClockCount => _clocks.Count;
    internal bool IsStarted => _started;

    private void BuildBlobs()
    {
        var blobs = AuroraMorphMath.LiquidBlobs(6);
        for (var i = 0; i < blobs.Count; i++)
        {
            var spec = blobs[i];
            var rgba = _palette[i % _palette.Count];
            var color = Color.FromRgb(rgba.Red, rgba.Green, rgba.Blue);
            var brush = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.55),
                GradientOrigin = new Point(0.5, 0.55),
                RadiusX = 0.6,
                RadiusY = 0.6,
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(120, color.R, color.G, color.B), 0),
                    new GradientStop(Color.FromArgb(55, color.R, color.G, color.B), 0.5),
                    new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1)
                }
            };
            brush.Freeze();
            var w = _width * (0.28 + 0.20 * spec.WidthFraction);
            var h = _height * (0.42 + 0.22 * spec.HeightFraction);
            var ellipse = new Ellipse
            {
                Width = w,
                Height = h,
                Fill = brush,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransform = new TransformGroup
                {
                    Children =
                    {
                        new ScaleTransform(1, 1),
                        new TranslateTransform(0, 0)
                    }
                },
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            Canvas.SetLeft(ellipse, _width * spec.CenterXFraction - w / 2);
            Canvas.SetTop(ellipse, _height * 0.52 + (i % 3) * _height * 0.04);
            Children.Add(ellipse);
            _shapes.Add(ellipse);
        }
    }

    public void Begin()
    {
        if (_started) return;
        _started = true;
        var blobs = AuroraMorphMath.LiquidBlobs(_shapes.Count);
        for (var i = 0; i < _shapes.Count; i++)
        {
            if (_shapes[i] is not Ellipse ellipse || ellipse.RenderTransform is not TransformGroup group) continue;
            var scale = (ScaleTransform)group.Children[0];
            var translate = (TranslateTransform)group.Children[1];
            var blob = blobs[i];
            var delay = _delay + TimeSpan.FromTicks((long)(_duration.Ticks * blob.DelayFraction * 0.55));
            var movement = TimeSpan.FromTicks((long)(_duration.Ticks * 0.72));
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            var opacity = new DoubleAnimationUsingKeyFrames
            {
                Duration = delay + movement + TimeSpan.FromTicks((long)(movement.Ticks * 0.35))
            };
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(delay)));
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0.78, KeyTime.FromTimeSpan(delay + TimeSpan.FromTicks((long)(movement.Ticks * 0.45)))));
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0.78, KeyTime.FromTimeSpan(delay + TimeSpan.FromTicks((long)(movement.Ticks * 0.70)))));
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(delay + movement)));
            var scaleX = new DoubleAnimation(1, 1.35 + 0.25 * (_intensity - 0.5), movement) { BeginTime = delay, EasingFunction = ease };
            var scaleY = new DoubleAnimation(1, 0.30, movement) { BeginTime = delay, EasingFunction = ease };
            var moveY = new DoubleAnimation(0, _height * (0.18 + 0.05 * (i % 3)), movement) { BeginTime = delay, EasingFunction = ease };
            var moveX = new DoubleAnimation(0, (_width / Math.Max(1, _shapes.Count)) * (0.5 - blob.CenterXFraction), movement) { BeginTime = delay, EasingFunction = ease };
            Track(ellipse, UIElement.OpacityProperty, opacity);
            Track(scale, ScaleTransform.ScaleXProperty, scaleX);
            Track(scale, ScaleTransform.ScaleYProperty, scaleY);
            Track(translate, TranslateTransform.YProperty, moveY);
            Track(translate, TranslateTransform.XProperty, moveX);
        }
    }

    private void Track(DependencyObject target, DependencyProperty property, AnimationTimeline animation)
    {
        if (target is IAnimatable animatable) animatable.BeginAnimation(property, animation);
        _clocks.Add((target, property));
    }

    public void Cancel()
    {
        foreach (var (target, property) in _clocks)
        {
            try { if (target is IAnimatable animatable) animatable.BeginAnimation(property, null); } catch { }
        }
        _clocks.Clear();
        _shapes.Clear();
        Children.Clear();
        _started = false;
    }
}
