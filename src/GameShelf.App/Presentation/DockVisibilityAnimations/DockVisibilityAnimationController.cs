using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Applies dock visibility animations across up to four coordinated visual layers:
/// 1) Outer dock target (DockView's DockVisibilityHost or Settings preview scene)
/// 2) Optional tray-only target (TrayVisibilityHost: scale/opacity/clip/soft blur/sheen)
/// 3) Optional per-icon targets (each icon's VisibilityItemHost inside DockIconTemplate)
/// 4) Optional ambient target (VisibilityAmbientHost: timed shared Aurora/Liquid lobes)
///
/// Contract for callers/integrators:
/// - Single normalized timeline: progress 0 is fully hidden, 1 is fully visible. Definitions
///   are pure functions of progress/context, so same-style reversal traverses the exact same
///   timeline backward with duration proportional to remaining distance (zero double easing).
/// - Mid-flight retargets capture the actual last rendered frames across all four layers
///   (outer, tray, per-icon, ambient) and blend only layers whose pure start frame differs
///   from the captured visual over a smooth handoff window. Fresh endpoint starts never blend.
/// - Per-frame item evaluation and applier synchronization reuse scratch buffers so the
///   60 Hz tick path performs zero list/array/HashSet allocations in steady state.
/// - CompositionTarget.Rendering and one bounded stall-recovery watchdog timer are active
///   ONLY while animating and stopped immediately on settle, cancel, unload or dispose.
/// </summary>
public sealed class DockVisibilityAnimationController : IDisposable
{
    private const double BlendHandoffFraction = 0.45;
    private static readonly TimeSpan MaxFrameDelta = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan WatchdogInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan WatchdogStallThreshold = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan WatchdogCeilingMargin = TimeSpan.FromMilliseconds(250);

    private readonly FrameworkElement _target;
    private readonly Func<DockVisibilityGeometrySnapshot> _geometryProvider;
    private readonly Func<int>? _itemCountProvider;
    private readonly Func<IReadOnlyList<FrameworkElement>>? _itemTargetsProvider;
    private readonly DockVisibilityTargetApplier _targetApplier;
    private readonly DockVisibilityTrayApplier? _trayApplier;
    private readonly DockVisibilityAmbientApplier? _ambientApplier;
    private readonly Dictionary<FrameworkElement, DockVisibilityTargetApplier> _itemAppliers =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<FrameworkElement> _activeItemScratch =
        new(ReferenceEqualityComparer.Instance);
    private readonly List<FrameworkElement> _staleItemScratch = [];
    private readonly bool _isPreview;
    private readonly DispatcherTimer _watchdogTimer;

    private IDockVisibilityAnimationDefinition _definition;
    private DockVisibilityAnimationContext? _context;
    private DockVisibilityAnimationSpec _spec = DockVisibilityAnimationSpec.Default;
    private DockVisibilityAnimationKind _effectiveKind;
    private bool _usedFallback;
    private DockVisibilityDirection _direction = DockVisibilityDirection.Appear;
    private bool _reducedMotion;

    private bool _animating;
    private bool _renderSubscribed;
    private bool _disposed;
    private long _startTimestamp;
    private long _lastTimestamp;
    private TimeSpan _elapsed;
    private TimeSpan _duration;
    private double _fromProgress = 1;
    private double _toProgress = 1;

    private bool _blendOuter;
    private bool _blendTray;
    private bool _blendAmbient;
    private bool _hasItemBlend;
    private DockVisibilityFrame _capturedOuter = DockVisibilityFrame.Visible;
    private DockVisibilityTrayFrame _capturedTray = DockVisibilityTrayFrame.Visible;
    private DockVisibilityFrame[] _capturedItemBuffer = [];
    private int _capturedItemCount;
    private DockVisibilityFrame[] _pureStartItemBuffer = [];
    private bool[] _blendItemFlags = [];
    private DockVisibilityAmbientFrame _capturedAmbient = DockVisibilityAmbientFrame.None;

    private DockVisibilityAnimationState _state = DockVisibilityAnimationState.IdleVisible;
    private double _currentProgress = 1;
    private DockVisibilityFrame _currentFrame = DockVisibilityFrame.Visible;
    private DockVisibilityTrayFrame _currentTrayFrame = DockVisibilityTrayFrame.Visible;
    private DockVisibilityFrame[] _currentItemFrames = [];
    private DockVisibilityAmbientFrame _currentAmbientFrame = DockVisibilityAmbientFrame.None;
    private Rect _currentVisibleBounds;

    public DockVisibilityAnimationController(
        FrameworkElement target,
        Func<DockVisibilityGeometrySnapshot> geometryProvider,
        Func<int>? itemCountProvider = null,
        DockVisibilitySceneTargets? targets = null)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _geometryProvider = geometryProvider ?? throw new ArgumentNullException(nameof(geometryProvider));
        _itemCountProvider = itemCountProvider;
        _itemTargetsProvider = targets?.ItemTargetsProvider;
        _isPreview = targets?.IsPreview == true;
        _targetApplier = new DockVisibilityTargetApplier(_target);
        if (targets?.TrayTarget is { } trayTarget)
        {
            _trayApplier = new DockVisibilityTrayApplier(
                trayTarget,
                targets.TrayCornerRadiusProvider,
                targets.SuppressTraySheenProvider,
                targets.TraySheenGeometryProvider);
        }
        if (targets?.AmbientHost is { } ambientHost)
            _ambientApplier = new DockVisibilityAmbientApplier(ambientHost, targets.AuroraSpecProvider);

        _definition = DockVisibilityAnimationCatalog.Resolve(_spec.AppearanceKind,
            out _effectiveKind, out _usedFallback);

        _watchdogTimer = new DispatcherTimer(DispatcherPriority.Background, _target.Dispatcher)
        {
            Interval = WatchdogInterval
        };
        _watchdogTimer.Tick += OnWatchdogTick;
    }

    /// <summary>Current normalized 0..1 progress (0 hidden, 1 visible).</summary>
    public double CurrentProgress => _currentProgress;
    public bool IsAnimating => _animating;
    public bool IsReducedMotion => _reducedMotion;
    public DockVisibilityAnimationState State => _state;

    /// <summary>
    /// True when the dock is safe to accept direct user input: settled visible, or late in an
    /// appearance transition past the active definition's <see cref="IDockVisibilityAnimationDefinition.EarlyInputProgressThreshold"/>
    /// (conservative default 1.0 unless the definition opts into a verified safe tail).
    /// Always false when hidden, disappearing, frozen in <see cref="DockVisibilityAnimationState.IdleIntermediate"/>, or disposed.
    /// </summary>
    public bool IsInputSafe
    {
        get
        {
            if (_disposed) return false;
            if (_state == DockVisibilityAnimationState.IdleVisible) return true;
            if (_state != DockVisibilityAnimationState.AnimatingAppear) return false;
            var threshold = Math.Clamp(
                DockVisibilityMath.FiniteOr(_definition.EarlyInputProgressThreshold, 1.0), 0.5, 1.0);
            return _currentProgress >= threshold;
        }
    }

    /// <summary>Last rendered whole-target frame.</summary>
    public DockVisibilityFrame CurrentFrame => _currentFrame;

    /// <summary>Last rendered tray-only frame.</summary>
    public DockVisibilityTrayFrame CurrentTrayFrame => _currentTrayFrame;

    /// <summary>
    /// Last rendered per-icon frames (indexed in visual left-to-right order matching the
    /// supplied item targets or item count provider).
    /// </summary>
    public IReadOnlyList<DockVisibilityFrame> CurrentItemFrames => _currentItemFrames;

    /// <summary>Last rendered ambient/morph frame.</summary>
    public DockVisibilityAmbientFrame CurrentAmbientFrame => _currentAmbientFrame;

    /// <summary>Visible geometric bounds (outer target local coordinates) for the current frame.</summary>
    public Rect CurrentVisibleBounds => _currentVisibleBounds;

    /// <summary>Effective definition kind actually played (after unimplemented-kind fallback).</summary>
    public DockVisibilityAnimationKind EffectiveKind => _effectiveKind;

    /// <summary>True when the requested persisted kind was unavailable/invalid and a fallback was used.</summary>
    public bool UsedFallback => _usedFallback;

    internal bool IsRenderHookSubscribedForTesting => _renderSubscribed;
    internal bool IsWatchdogRunningForTesting => _watchdogTimer.IsEnabled;

    public event Action<DockVisibilityDirection, DockVisibilityAnimationCompletion>? Completed;

    // The surface publishes the current contour before the tray queries its sheen clip.
    internal event Action? BeforeTrayFrameApplied;

    /// <summary>
    /// Raised after every applied frame/snap/cancel state update (including immediate
    /// resolutions). Used by the view/host to refresh state and visible bounds.
    /// </summary>
    public event Action? FrameApplied;

    /// <summary>Applies system/user reduced-motion policy. If animating/frozen, snaps to the active direction's end.</summary>
    public void SetReducedMotion(bool reducedMotion)
    {
        if (_disposed)
        {
            _reducedMotion = reducedMotion;
            return;
        }
        _reducedMotion = reducedMotion;
        if (!reducedMotion) return;
        if (!_animating && _state != DockVisibilityAnimationState.IdleIntermediate) return;
        var direction = _direction;
        StopAnimation();
        if (direction == DockVisibilityDirection.Appear) SetVisibleState(raiseEvent: true);
        else SetHiddenState(raiseEvent: true);
        Completed?.Invoke(direction, DockVisibilityAnimationCompletion.Cancelled);
    }

    /// <summary>
    /// Applies updated settings immediately without restarting the dock. Refreshes effective
    /// kind immediately in all states; if animating, retargets smoothly from captured frames
    /// (or snaps immediately if reduced motion/None now applies).
    /// </summary>
    public void UpdateSpec(DockVisibilityAnimationSpec spec, bool reducedMotion)
    {
        if (_disposed) return;
        var normalized = DockVisibilityAnimationSpec.Normalize(spec);
        _reducedMotion = reducedMotion;

        if (reducedMotion && (_animating || _state == DockVisibilityAnimationState.IdleIntermediate))
        {
            _spec = normalized;
            var direction = _direction;
            var requestedKind = direction == DockVisibilityDirection.Appear
                ? normalized.AppearanceKind
                : normalized.ResolvedDisappearanceKind;
            _definition = DockVisibilityAnimationCatalog.Resolve(requestedKind,
                out _effectiveKind, out _usedFallback);
            _context = null;
            StopAnimation();
            if (direction == DockVisibilityDirection.Appear) SetVisibleState(raiseEvent: true);
            else SetHiddenState(raiseEvent: true);
            Completed?.Invoke(direction, DockVisibilityAnimationCompletion.Cancelled);
            return;
        }

        if (_animating)
        {
            if (!_spec.Equals(normalized))
                Request(_direction, normalized, reducedMotion);
            return;
        }

        _spec = normalized;
        var nextKind = _state == DockVisibilityAnimationState.IdleIntermediate
            && _direction == DockVisibilityDirection.Disappear
            ? normalized.ResolvedDisappearanceKind
            : normalized.AppearanceKind;
        _definition = DockVisibilityAnimationCatalog.Resolve(nextKind,
            out _effectiveKind, out _usedFallback);
        _context = null;
    }

    /// <summary>Restores all targets to their exact prior visible state and stops any animation.</summary>
    public void SnapVisible()
    {
        if (_disposed) return;
        SetVisibleState(raiseEvent: true);
    }

    /// <summary>
    /// Stops any animation and applies the hidden start frame for the (optionally updated)
    /// appearance spec. No rendering hook or watchdog timer remains active.
    /// </summary>
    public void SnapHidden(DockVisibilityAnimationSpec? spec = null)
    {
        if (_disposed) return;
        StopAnimation();
        if (spec is not null) _spec = DockVisibilityAnimationSpec.Normalize(spec);
        _definition = DockVisibilityAnimationCatalog.Resolve(_spec.AppearanceKind,
            out _effectiveKind, out _usedFallback);
        _context = null;
        SetHiddenState(raiseEvent: true);
    }

    /// <summary>
    /// Starts or retargets an appearance. If already visible and idle this is a no-op.
    /// If a disappearance is active/frozen this reverses continuously from all captured layer frames.
    /// </summary>
    public void RequestAppear(DockVisibilityAnimationSpec spec, bool reducedMotion) =>
        Request(DockVisibilityDirection.Appear, spec, reducedMotion);

    /// <summary>
    /// Starts or retargets a disappearance. If already hidden and idle this is a no-op.
    /// If an appearance is active/frozen this reverses continuously from all captured layer frames.
    /// </summary>
    public void RequestDisappear(DockVisibilityAnimationSpec spec, bool reducedMotion) =>
        Request(DockVisibilityDirection.Disappear, spec, reducedMotion);

    /// <summary>
    /// Evaluates and applies the frame corresponding to the current monotonic timestamp.
    /// Called on CompositionTarget.Rendering and by stall-recovery/tests.
    /// </summary>
    public void ApplyFrameForCurrentTime()
    {
        if (!_animating || _disposed) return;
        var now = Stopwatch.GetTimestamp();
        var deltaTicks = now - _lastTimestamp;
        _lastTimestamp = now;
        if (deltaTicks < 0) return;

        var wallElapsed = TimeSpan.FromSeconds((now - _startTimestamp) / (double)Stopwatch.Frequency);
        if (wallElapsed >= _duration + WatchdogCeilingMargin)
        {
            _elapsed = _duration;
            ApplyElapsed();
            return;
        }

        if (deltaTicks == 0) return;
        var dt = TimeSpan.FromSeconds(deltaTicks / (double)Stopwatch.Frequency);
        if (dt > MaxFrameDelta) dt = MaxFrameDelta;
        _elapsed += dt;
        ApplyElapsed();
    }

    /// <summary>Deterministic frame advance for noninteractive unit/smoke tests.</summary>
    internal bool AdvanceForTesting(TimeSpan delta)
    {
        if (!_animating || _disposed) return false;
        if (delta > TimeSpan.Zero) _elapsed += delta;
        _lastTimestamp = Stopwatch.GetTimestamp();
        ApplyElapsed();
        return _animating;
    }

    /// <summary>
    /// Re-synchronizes per-icon appliers after virtualized icon controls are added/removed.
    /// Removed icon targets are restored cleanly; newly realized icons receive the current frame.
    /// </summary>
    public void RefreshItemTargets()
    {
        if (_disposed || _itemTargetsProvider is null) return;
        if (_state == DockVisibilityAnimationState.IdleVisible)
        {
            RestoreAllItemAppliers();
            return;
        }

        var itemTargets = GetItemTargets();
        if (_state == DockVisibilityAnimationState.IdleHidden)
        {
            var geometry = GetGeometry();
            var context = EnsureContext(_direction, geometry);
            EvaluateItemsInto(ref _currentItemFrames, 0, _definition, context, itemTargets.Count);
            ApplyItems(itemTargets, _currentItemFrames);
            return;
        }

        if (itemTargets.Count != _currentItemFrames.Length)
        {
            var geometry = GetGeometry();
            var context = EnsureContext(_direction, geometry);
            EvaluateItemsInto(ref _currentItemFrames, _currentProgress, _definition, context, itemTargets.Count);
        }
        ApplyItems(itemTargets, _currentItemFrames);
    }

    /// <summary>
    /// Stops an in-flight animation while keeping the currently rendered outer/tray/item/ambient frames.
    /// Leaves the controller in <see cref="DockVisibilityAnimationState.IdleIntermediate"/>
    /// when frozen between endpoints, with no rendering hook or timer subscribed.
    /// </summary>
    public void CancelKeepCurrentFrame()
    {
        if (_disposed || !_animating) return;
        StopAnimation();
        if (_currentProgress >= 0.999)
        {
            SetVisibleState(raiseEvent: true);
            return;
        }
        if (_currentProgress <= 0.001)
        {
            SetHiddenState(raiseEvent: true);
            return;
        }
        _state = DockVisibilityAnimationState.IdleIntermediate;
        _currentVisibleBounds = ComputeVisibleBounds(
            _currentFrame, _currentTrayFrame, _currentItemFrames, _currentAmbientFrame, GetGeometry(), _state);
        FrameApplied?.Invoke();
    }

    /// <summary>Cancels any animation/frozen partial and restores the stable visible state.</summary>
    public void CancelToVisible()
    {
        if (_disposed) return;
        SetVisibleState(raiseEvent: true);
    }

    /// <summary>
    /// Stops frames/timers and restores every visual layer for control unload without permanently
    /// disposing the controller, leaving state non-interactive (<see cref="DockVisibilityAnimationState.IdleHidden"/>).
    /// </summary>
    public void ResetForUnload()
    {
        if (_disposed) return;
        StopAnimation();
        RestoreAllLayers();
        _direction = DockVisibilityDirection.Disappear;
        _state = DockVisibilityAnimationState.IdleHidden;
        _currentProgress = 0;
        _currentFrame = DockVisibilityFrame.Hidden;
        _currentTrayFrame = DockVisibilityTrayFrame.Hidden;
        _currentItemFrames = [];
        _currentAmbientFrame = DockVisibilityAmbientFrame.None;
        _currentVisibleBounds = Rect.Empty;
        ClearBlendState();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopAnimation();
        RestoreAllLayers();
        _itemAppliers.Clear();
        _activeItemScratch.Clear();
        _staleItemScratch.Clear();
        _direction = DockVisibilityDirection.Disappear;
        _state = DockVisibilityAnimationState.IdleHidden;
        _currentProgress = 0;
        _currentFrame = DockVisibilityFrame.Hidden;
        _currentTrayFrame = DockVisibilityTrayFrame.Hidden;
        _currentItemFrames = [];
        _currentAmbientFrame = DockVisibilityAmbientFrame.None;
        _currentVisibleBounds = Rect.Empty;
        ClearBlendState();
    }

    private void Request(DockVisibilityDirection direction, DockVisibilityAnimationSpec spec, bool reducedMotion)
    {
        if (_disposed) return;
        var normalized = DockVisibilityAnimationSpec.Normalize(spec);
        _reducedMotion = reducedMotion;
        var targetProgress = direction == DockVisibilityDirection.Appear ? 1d : 0d;
        var requestedKind = direction == DockVisibilityDirection.Appear
            ? normalized.AppearanceKind
            : normalized.ResolvedDisappearanceKind;
        var newDefinition = DockVisibilityAnimationCatalog.Resolve(requestedKind,
            out var newEffectiveKind, out var newFallback);

        var wasActive = _animating;
        var wasFrozen = !_animating && _state == DockVisibilityAnimationState.IdleIntermediate;
        var continuation = wasActive || wasFrozen;

        if (!continuation)
        {
            if ((direction == DockVisibilityDirection.Appear && _state == DockVisibilityAnimationState.IdleVisible)
                || (direction == DockVisibilityDirection.Disappear && _state == DockVisibilityAnimationState.IdleHidden))
            {
                _spec = normalized;
                _definition = newDefinition;
                _effectiveKind = newEffectiveKind;
                _usedFallback = newFallback;
                _direction = direction;
                _context = new DockVisibilityAnimationContext(newEffectiveKind, direction, normalized,
                    GetGeometry(), _isPreview)
                {
                    HighContrast = SystemParameters.HighContrast,
                    LiquidMorphAvailable = IsLiquidMorphAvailable()
                };
                return;
            }
        }

        if (reducedMotion || newEffectiveKind == DockVisibilityAnimationKind.None
            || newDefinition.NominalDuration <= TimeSpan.Zero)
        {
            ResolveImmediately(direction, normalized, newDefinition, newEffectiveKind, newFallback, continuation);
            return;
        }

        // Idempotent re-request while already running in the exact same direction and spec.
        if (wasActive && _direction == direction && _definition.Kind == newDefinition.Kind
            && _spec.Equals(normalized))
        {
            return;
        }

        var geometry = GetGeometry();
        var highContrast = SystemParameters.HighContrast;
        var liquidAvailable = IsLiquidMorphAvailable();

        var sameTimeline = continuation && _context is not null
            && _direction == direction
            && _definition.Kind == newDefinition.Kind
            && DockVisibilityMath.Near(_spec.IntensityPercent, normalized.IntensityPercent);

        var definition = sameTimeline ? _definition : newDefinition;
        var context = new DockVisibilityAnimationContext(newEffectiveKind, direction, normalized,
            geometry, _isPreview)
        {
            HighContrast = highContrast,
            LiquidMorphAvailable = liquidAvailable
        };

        var fromProgress = continuation
            ? DockVisibilityMath.Clamp01(_currentProgress)
            : direction == DockVisibilityDirection.Appear ? 0d : 1d;

        _spec = normalized;
        _definition = definition;
        _context = context;
        _effectiveKind = newEffectiveKind;
        _usedFallback = newFallback;
        _direction = direction;

        if (continuation && Math.Abs(targetProgress - fromProgress) < DockVisibilityMath.Epsilon)
        {
            ResolveEndpointWithoutAnimation(direction,
                wasActive ? DockVisibilityAnimationCompletion.Retargeted : DockVisibilityAnimationCompletion.Finished);
            return;
        }

        var capturedOuter = _currentFrame;
        var capturedTray = _currentTrayFrame;
        var capturedAmbient = _currentAmbientFrame;
        CaptureCurrentItems();

        var itemTargets = GetItemTargets();
        var itemCount = ResolveItemCount(itemTargets);
        var pureStartOuter = definition.GetFrame(fromProgress, context);
        var pureStartTray = definition.GetTrayFrame(fromProgress, context);
        EvaluateItemsInto(ref _pureStartItemBuffer, fromProgress, definition, context, itemCount);
        var pureStartAmbient = definition.GetAmbientFrame(fromProgress, context);

        var blendOuter = continuation && !capturedOuter.VisualEquals(pureStartOuter);
        var blendTray = continuation && !capturedTray.VisualEquals(pureStartTray);
        var blendAmbient = continuation && !capturedAmbient.VisualEquals(pureStartAmbient);
        var hasItemBlend = false;
        if (continuation && _capturedItemCount > 0 && itemCount > 0)
        {
            if (_blendItemFlags.Length != itemCount)
                _blendItemFlags = new bool[itemCount];
            else
                Array.Clear(_blendItemFlags);

            var max = Math.Min(itemCount, _capturedItemCount);
            for (var i = 0; i < max; i++)
            {
                if (!_capturedItemBuffer[i].VisualEquals(_pureStartItemBuffer[i]))
                {
                    _blendItemFlags[i] = true;
                    hasItemBlend = true;
                }
            }
        }

        _fromProgress = fromProgress;
        _toProgress = targetProgress;
        _capturedOuter = capturedOuter;
        _capturedTray = capturedTray;
        _capturedAmbient = capturedAmbient;
        _blendOuter = blendOuter;
        _blendTray = blendTray;
        _hasItemBlend = hasItemBlend;
        _blendAmbient = blendAmbient;

        var nominalDuration = direction == DockVisibilityDirection.Disappear
            ? definition.NominalDisappearDuration
            : definition.NominalDuration;
        var baseDuration = context.ScaleDuration(nominalDuration);
        if (baseDuration <= TimeSpan.Zero)
        {
            ResolveEndpointWithoutAnimation(direction,
                continuation ? DockVisibilityAnimationCompletion.Retargeted : DockVisibilityAnimationCompletion.Finished);
            return;
        }

        var remainingFraction = Math.Abs(targetProgress - fromProgress);
        _duration = TimeSpan.FromTicks(Math.Max(1L, (long)Math.Round(baseDuration.Ticks * remainingFraction)));
        _elapsed = TimeSpan.Zero;

        _currentProgress = fromProgress;
        _state = direction == DockVisibilityDirection.Appear
            ? DockVisibilityAnimationState.AnimatingAppear
            : DockVisibilityAnimationState.AnimatingDisappear;
        _animating = true;
        var now = Stopwatch.GetTimestamp();
        _startTimestamp = now;
        _lastTimestamp = now;
        SubscribeRendering();
        ApplyProgress(fromProgress, linearT: 0);
    }

    private void ResolveImmediately(
        DockVisibilityDirection direction,
        DockVisibilityAnimationSpec spec,
        IDockVisibilityAnimationDefinition definition,
        DockVisibilityAnimationKind effectiveKind,
        bool usedFallback,
        bool continuation)
    {
        StopAnimation();
        _spec = spec;
        _definition = definition;
        _effectiveKind = effectiveKind;
        _usedFallback = usedFallback;
        _direction = direction;
        _context = new DockVisibilityAnimationContext(effectiveKind, direction, spec,
            GetGeometry(), _isPreview)
        {
            HighContrast = SystemParameters.HighContrast,
            LiquidMorphAvailable = IsLiquidMorphAvailable()
        };
        ResolveEndpointWithoutAnimation(direction,
            continuation ? DockVisibilityAnimationCompletion.Retargeted : DockVisibilityAnimationCompletion.Finished);
    }

    private void ResolveEndpointWithoutAnimation(DockVisibilityDirection direction, DockVisibilityAnimationCompletion completion)
    {
        if (direction == DockVisibilityDirection.Appear) SetVisibleState(raiseEvent: true);
        else SetHiddenState(raiseEvent: true);
        Completed?.Invoke(direction, completion);
    }

    private void SetVisibleState(bool raiseEvent)
    {
        StopAnimation();
        _direction = DockVisibilityDirection.Appear;
        _state = DockVisibilityAnimationState.IdleVisible;
        _currentProgress = 1;
        var geometry = GetGeometry();
        var itemTargets = GetItemTargets();
        var itemCount = ResolveItemCount(itemTargets);

        _currentFrame = DockVisibilityFrame.Visible;
        _currentTrayFrame = DockVisibilityTrayFrame.Visible;
        FillIdentityItems(ref _currentItemFrames, itemCount);
        _currentAmbientFrame = DockVisibilityAmbientFrame.None;
        ClearBlendState();

        RestoreAllLayers();
        _currentVisibleBounds = ComputeVisibleBounds(
            _currentFrame, _currentTrayFrame, _currentItemFrames, _currentAmbientFrame, geometry, _state);
        if (raiseEvent) FrameApplied?.Invoke();
    }

    private void SetHiddenState(bool raiseEvent)
    {
        StopAnimation();
        _direction = DockVisibilityDirection.Disappear;
        _state = DockVisibilityAnimationState.IdleHidden;
        _currentProgress = 0;
        var geometry = GetGeometry();
        var highContrast = SystemParameters.HighContrast;
        var context = EnsureContext(_direction, geometry, highContrast);
        var itemTargets = GetItemTargets();
        var itemCount = ResolveItemCount(itemTargets);

        var outer = _definition.GetFrame(0, context) with { Progress = 0 };
        var tray = _definition.GetTrayFrame(0, context);
        EvaluateItemsInto(ref _currentItemFrames, 0, _definition, context, itemCount);

        _currentFrame = outer;
        _currentTrayFrame = tray;
        _currentAmbientFrame = DockVisibilityAmbientFrame.None;
        ClearBlendState();

        _targetApplier.Apply(outer);
        _trayApplier?.Apply(tray, geometry.Style, highContrast, allowSoftBlur: context.LiquidMorphAvailable);
        ApplyItems(itemTargets, _currentItemFrames);
        _ambientApplier?.Restore();
        _currentVisibleBounds = Rect.Empty;
        if (raiseEvent) FrameApplied?.Invoke();
    }

    private void ApplyElapsed()
    {
        var t = _duration <= TimeSpan.Zero
            ? 1d
            : DockVisibilityMath.Clamp01(_elapsed.TotalSeconds / _duration.TotalSeconds);
        if (t >= 1)
        {
            var direction = _direction;
            if (direction == DockVisibilityDirection.Appear) SetVisibleState(raiseEvent: true);
            else SetHiddenState(raiseEvent: true);
            Completed?.Invoke(direction, DockVisibilityAnimationCompletion.Finished);
            return;
        }
        var progress = _fromProgress + (_toProgress - _fromProgress) * t;
        ApplyProgress(progress, t);
    }

    private void ApplyProgress(double progress, double linearT)
    {
        progress = DockVisibilityMath.Clamp01(progress);
        linearT = DockVisibilityMath.Clamp01(linearT);
        var blendT = DockVisibilityMath.SmoothStep(DockVisibilityMath.Clamp01(linearT / BlendHandoffFraction));

        var geometry = GetGeometry();
        var highContrast = SystemParameters.HighContrast;
        var context = EnsureContext(_direction, geometry, highContrast);
        var definition = _definition;

        var pureOuter = definition.GetFrame(progress, context);
        var outer = _blendOuter
            ? DockVisibilityFrame.Lerp(_capturedOuter, pureOuter, blendT, geometry.LayoutBounds) with { Progress = progress }
            : pureOuter with { Progress = progress };

        var pureTray = definition.GetTrayFrame(progress, context);
        var tray = _blendTray
            ? DockVisibilityTrayFrame.Lerp(_capturedTray, pureTray, blendT, geometry.EffectiveTrayBounds)
            : pureTray;

        var itemTargets = GetItemTargets();
        var itemCount = ResolveItemCount(itemTargets);
        EvaluateItemsInto(ref _currentItemFrames, progress, definition, context, itemCount);
        if (_hasItemBlend && _capturedItemCount > 0)
        {
            var max = Math.Min(_currentItemFrames.Length, Math.Min(_capturedItemCount, _blendItemFlags.Length));
            for (var i = 0; i < max; i++)
            {
                if (_blendItemFlags[i])
                {
                    var itemBounds = ResolveItemLocalBounds(itemTargets, i);
                    _currentItemFrames[i] = DockVisibilityFrame.Lerp(
                        _capturedItemBuffer[i], _currentItemFrames[i], blendT, itemBounds)
                        with { Progress = progress };
                }
            }
        }

        var pureAmbient = definition.GetAmbientFrame(progress, context);
        var ambient = _blendAmbient
            ? DockVisibilityAmbientFrame.Lerp(_capturedAmbient, pureAmbient, blendT)
            : pureAmbient;

        _currentProgress = progress;
        _currentFrame = outer;
        _currentTrayFrame = tray;
        _currentAmbientFrame = ambient;

        _targetApplier.Apply(outer);
        BeforeTrayFrameApplied?.Invoke();
        _trayApplier?.Apply(tray, geometry.Style, highContrast, allowSoftBlur: context.LiquidMorphAvailable);
        ApplyItems(itemTargets, _currentItemFrames);
        _ambientApplier?.Apply(ambient, geometry, highContrast, softwareRendering: !context.LiquidMorphAvailable);
        _currentVisibleBounds = ComputeVisibleBounds(
            outer, tray, _currentItemFrames, ambient, geometry, _state);
        FrameApplied?.Invoke();
    }

    private void ApplyItems(IReadOnlyList<FrameworkElement> itemTargets, DockVisibilityFrame[] frames)
    {
        if (_itemTargetsProvider is null) return;
        if (itemTargets.Count == 0)
        {
            RestoreAllItemAppliers();
            return;
        }

        // Fast steady-state check: only prune when an existing applier could be stale.
        if (_itemAppliers.Count > 0)
        {
            var needsPrune = _itemAppliers.Count > itemTargets.Count;
            if (!needsPrune)
            {
                var matched = 0;
                for (var i = 0; i < itemTargets.Count; i++)
                {
                    var element = itemTargets[i];
                    if (element is not null && _itemAppliers.ContainsKey(element))
                        matched++;
                }
                needsPrune = matched < _itemAppliers.Count;
            }

            if (needsPrune)
            {
                _activeItemScratch.Clear();
                for (var i = 0; i < itemTargets.Count; i++)
                {
                    var element = itemTargets[i];
                    if (element is not null) _activeItemScratch.Add(element);
                }

                _staleItemScratch.Clear();
                foreach (var element in _itemAppliers.Keys)
                {
                    if (!_activeItemScratch.Contains(element))
                        _staleItemScratch.Add(element);
                }
                for (var i = 0; i < _staleItemScratch.Count; i++)
                {
                    var element = _staleItemScratch[i];
                    _itemAppliers[element].Restore();
                    _itemAppliers.Remove(element);
                }
                _activeItemScratch.Clear();
                _staleItemScratch.Clear();
            }
        }

        for (var i = 0; i < itemTargets.Count; i++)
        {
            var element = itemTargets[i];
            if (element is null) continue;
            var frame = i < frames.Length ? frames[i] : DockVisibilityFrame.Visible;
            if (frame.HasIdentityVisual)
            {
                if (_itemAppliers.TryGetValue(element, out var existing))
                    existing.Restore();
                continue;
            }
            if (!_itemAppliers.TryGetValue(element, out var applier))
            {
                applier = new DockVisibilityTargetApplier(element, new Point(0.5, 1));
                _itemAppliers[element] = applier;
            }
            applier.Apply(frame);
        }
    }

    private void CaptureCurrentItems()
    {
        var count = _currentItemFrames.Length;
        _capturedItemCount = count;
        if (count == 0) return;
        if (_capturedItemBuffer.Length < count)
            _capturedItemBuffer = new DockVisibilityFrame[count];
        Array.Copy(_currentItemFrames, _capturedItemBuffer, count);
    }

    private void RestoreAllLayers()
    {
        _targetApplier.Restore();
        _trayApplier?.Restore();
        RestoreAllItemAppliers();
        _ambientApplier?.Restore();
    }

    private void RestoreAllItemAppliers()
    {
        foreach (var applier in _itemAppliers.Values) applier.Restore();
        _itemAppliers.Clear();
    }

    private void ClearBlendState()
    {
        _capturedOuter = _currentFrame;
        _capturedTray = _currentTrayFrame;
        _capturedItemCount = 0;
        _capturedAmbient = _currentAmbientFrame;
        _blendOuter = false;
        _blendTray = false;
        _hasItemBlend = false;
        _blendAmbient = false;
    }

    private static void EvaluateItemsInto(
        ref DockVisibilityFrame[] buffer,
        double progress,
        IDockVisibilityAnimationDefinition definition,
        DockVisibilityAnimationContext context,
        int count)
    {
        if (count <= 0)
        {
            if (buffer.Length != 0) buffer = [];
            return;
        }
        if (buffer.Length != count)
            buffer = new DockVisibilityFrame[count];
        for (var i = 0; i < count; i++)
            buffer[i] = definition.GetItemFrame(progress, i, count, context);
    }

    private static void FillIdentityItems(ref DockVisibilityFrame[] buffer, int count)
    {
        if (count <= 0)
        {
            if (buffer.Length != 0) buffer = [];
            return;
        }
        if (buffer.Length != count)
            buffer = new DockVisibilityFrame[count];
        Array.Fill(buffer, DockVisibilityFrame.Visible);
    }

    private static Rect? ResolveItemLocalBounds(IReadOnlyList<FrameworkElement> itemTargets, int index)
    {
        if (index < 0 || index >= itemTargets.Count) return null;
        var element = itemTargets[index];
        if (element is null) return null;
        var width = element.ActualWidth > 0 ? element.ActualWidth : (double.IsFinite(element.Width) ? element.Width : 0);
        var height = element.ActualHeight > 0 ? element.ActualHeight : (double.IsFinite(element.Height) ? element.Height : 0);
        return width > 0 && height > 0 ? new Rect(0, 0, width, height) : null;
    }

    private void SubscribeRendering()
    {
        if (!_renderSubscribed)
        {
            CompositionTarget.Rendering += OnRendering;
            _renderSubscribed = true;
        }
        if (!_watchdogTimer.IsEnabled)
            _watchdogTimer.Start();
    }

    private void UnsubscribeRendering()
    {
        if (_renderSubscribed)
        {
            CompositionTarget.Rendering -= OnRendering;
            _renderSubscribed = false;
        }
        if (_watchdogTimer.IsEnabled)
            _watchdogTimer.Stop();
    }

    private void StopAnimation()
    {
        _animating = false;
        UnsubscribeRendering();
        _elapsed = TimeSpan.Zero;
    }

    private void OnRendering(object? sender, EventArgs e) => ApplyFrameForCurrentTime();

    private void OnWatchdogTick(object? sender, EventArgs e)
    {
        if (!_animating || _disposed)
        {
            StopAnimation();
            return;
        }
        var now = Stopwatch.GetTimestamp();
        var sinceLast = TimeSpan.FromSeconds(Math.Max(0, now - _lastTimestamp) / (double)Stopwatch.Frequency);
        var sinceStart = TimeSpan.FromSeconds(Math.Max(0, now - _startTimestamp) / (double)Stopwatch.Frequency);
        if (sinceLast < WatchdogStallThreshold && sinceStart < _duration + WatchdogCeilingMargin)
            return;

        _lastTimestamp = now;
        if (sinceStart >= _duration + WatchdogCeilingMargin)
            _elapsed = _duration;
        else
            _elapsed += sinceLast;
        ApplyElapsed();
    }

    private DockVisibilityAnimationContext EnsureContext(
        DockVisibilityDirection direction,
        DockVisibilityGeometrySnapshot geometry,
        bool? highContrast = null)
    {
        var hc = highContrast ?? SystemParameters.HighContrast;
        var liquid = IsLiquidMorphAvailable();
        if (_context is null)
        {
            _context = new DockVisibilityAnimationContext(
                _effectiveKind, direction, _spec, geometry, _isPreview)
            {
                HighContrast = hc,
                LiquidMorphAvailable = liquid
            };
        }
        else
        {
            _context = _context.WithLiveState(geometry, hc, liquid);
        }
        return _context;
    }

    /// <summary>
    /// True when full WPF hardware acceleration is active for visibility soft-blur/liquid effects.
    /// Explicitly returns false when <see cref="RenderOptions.ProcessRenderMode"/> is
    /// <see cref="RenderMode.SoftwareOnly"/> even if <see cref="RenderCapability.Tier"/> still
    /// reports the adapter's hardware tier 2.
    /// </summary>
    internal static bool IsLiquidMorphAvailable()
    {
        if (DockAuroraScene.LiquidMorphCapabilityOverrideForTesting is { } overrideValue)
            return overrideValue;
        if (RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly)
            return false;
        return AuroraLaunchMath.SupportsLiquidMorphTier(RenderCapability.Tier >> 16);
    }

    private DockVisibilityGeometrySnapshot GetGeometry()
    {
        try
        {
            return _geometryProvider();
        }
        catch
        {
            return new DockVisibilityGeometrySnapshot(Rect.Empty, Rect.Empty, DockStyle.Connected);
        }
    }

    private IReadOnlyList<FrameworkElement> GetItemTargets()
    {
        if (_itemTargetsProvider is null) return Array.Empty<FrameworkElement>();
        try
        {
            return _itemTargetsProvider() ?? Array.Empty<FrameworkElement>();
        }
        catch
        {
            return Array.Empty<FrameworkElement>();
        }
    }

    private int ResolveItemCount(IReadOnlyList<FrameworkElement> itemTargets)
    {
        if (_itemTargetsProvider is not null) return itemTargets.Count;
        if (_itemCountProvider is null) return 0;
        try
        {
            var count = _itemCountProvider();
            return count > 0 ? count : 0;
        }
        catch
        {
            return 0;
        }
    }

    private Rect ComputeVisibleBounds(
        in DockVisibilityFrame frame,
        in DockVisibilityTrayFrame tray,
        DockVisibilityFrame[] items,
        in DockVisibilityAmbientFrame ambient,
        DockVisibilityGeometrySnapshot geometry,
        DockVisibilityAnimationState state)
    {
        if (state == DockVisibilityAnimationState.IdleHidden) return Rect.Empty;

        var layout = geometry.LayoutBounds;
        if (!DockVisibilityMath.IsFiniteRect(layout) || layout.Width <= 0 || layout.Height <= 0) return Rect.Empty;

        var outerBounds = ComputeOuterVisibleBounds(frame, tray, items, geometry, layout);
        var ambientBounds = ComputeAmbientVisibleBounds(ambient, layout);

        if (outerBounds.IsEmpty) return ambientBounds;
        if (ambientBounds.IsEmpty) return outerBounds;
        return Rect.Union(outerBounds, ambientBounds);
    }

    private Rect ComputeOuterVisibleBounds(
        in DockVisibilityFrame frame,
        in DockVisibilityTrayFrame tray,
        DockVisibilityFrame[] items,
        DockVisibilityGeometrySnapshot geometry,
        Rect layout)
    {
        if (!double.IsFinite(frame.Opacity) || frame.Opacity <= DockVisibilityMath.Epsilon)
            return Rect.Empty;

        // If sub-layers are bound and every sub-layer is completely invisible, nothing inside the outer host paints.
        if (_trayApplier is not null && items.Length > 0)
        {
            var trayVisible = double.IsFinite(tray.Transform.Opacity) && tray.Transform.Opacity > DockVisibilityMath.Epsilon;
            if (!trayVisible)
            {
                var anyItemVisible = false;
                for (var i = 0; i < items.Length; i++)
                {
                    if (double.IsFinite(items[i].Opacity) && items[i].Opacity > DockVisibilityMath.Epsilon)
                    {
                        anyItemVisible = true;
                        break;
                    }
                }
                if (!anyItemVisible) return Rect.Empty;
            }
        }

        var content = geometry.VisibleContentBounds;
        var source = DockVisibilityMath.IsFiniteRect(content) && content.Width > 0 && content.Height > 0 ? content : layout;
        var clippedToLayout = Rect.Intersect(source, layout);
        if (clippedToLayout.IsEmpty || clippedToLayout.Width <= 0 || clippedToLayout.Height <= 0)
            return Rect.Empty;
        source = clippedToLayout;

        if (frame.Clip is { } clip)
        {
            if (!DockVisibilityMath.IsFiniteRect(clip) || clip.Width <= 0 || clip.Height <= 0) return Rect.Empty;
            var clipped = Rect.Intersect(source, clip);
            if (clipped.IsEmpty || clipped.Width <= 0 || clipped.Height <= 0) return Rect.Empty;
            source = clipped;
        }

        var scaleX = DockVisibilityMath.FiniteOr(frame.ScaleX, 1);
        var scaleY = DockVisibilityMath.FiniteOr(frame.ScaleY, 1);
        if (Math.Abs(scaleX) < 0.000001 || Math.Abs(scaleY) < 0.000001) return Rect.Empty;

        var skewX = DockVisibilityMath.FiniteOr(frame.SkewX, 0);
        var skewY = DockVisibilityMath.FiniteOr(frame.SkewY, 0);
        var rotation = DockVisibilityMath.FiniteOr(frame.Rotation, 0);
        var translateX = DockVisibilityMath.FiniteOr(frame.TranslateX, 0);
        var translateY = DockVisibilityMath.FiniteOr(frame.TranslateY, 0);

        // RenderTransformOrigin is (0.5, 1) on the target's layout box.
        var originX = layout.Left + layout.Width / 2;
        var originY = layout.Bottom;
        var tanSkewX = Math.Tan(skewX * Math.PI / 180d);
        var tanSkewY = Math.Tan(skewY * Math.PI / 180d);
        var radians = rotation * Math.PI / 180d;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);

        Point Transform(Point point)
        {
            var x = (point.X - originX) * scaleX;
            var y = (point.Y - originY) * scaleY;
            var skewedX = x + y * tanSkewX;
            var skewedY = y + x * tanSkewY;
            var rotatedX = skewedX * cos - skewedY * sin;
            var rotatedY = skewedX * sin + skewedY * cos;
            return new Point(originX + rotatedX + translateX, originY + rotatedY + translateY);
        }

        var topLeft = Transform(new Point(source.Left, source.Top));
        var topRight = Transform(new Point(source.Right, source.Top));
        var bottomRight = Transform(new Point(source.Right, source.Bottom));
        var bottomLeft = Transform(new Point(source.Left, source.Bottom));
        var minX = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomRight.X, bottomLeft.X));
        var maxX = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomRight.X, bottomLeft.X));
        var minY = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomRight.Y, bottomLeft.Y));
        var maxY = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomRight.Y, bottomLeft.Y));
        if (!double.IsFinite(minX) || !double.IsFinite(maxX) || !double.IsFinite(minY) || !double.IsFinite(maxY))
            return Rect.Empty;
        if (maxX <= minX || maxY <= minY) return Rect.Empty;

        var transformed = new Rect(new Point(minX, minY), new Point(maxX, maxY));
        var visible = Rect.Intersect(transformed, layout);
        return !visible.IsEmpty && visible.Width > 0 && visible.Height > 0 ? visible : Rect.Empty;
    }

    private Rect ComputeAmbientVisibleBounds(in DockVisibilityAmbientFrame ambient, Rect layout)
    {
        if (_ambientApplier is null || ambient.IsInactive) return Rect.Empty;
        var glowHeight = Math.Clamp(DockVisibilityMath.FiniteOr(ambient.GlowHeightDip, 80), 20, 220);
        var scaleX = Math.Clamp(DockVisibilityMath.FiniteOr(ambient.ScaleX, 1), 0.05, 2.5);
        var scaleY = Math.Clamp(DockVisibilityMath.FiniteOr(ambient.ScaleY, 1), 0.05, 2.5);
        var translateY = DockVisibilityMath.FiniteOr(ambient.TranslateY, 0);

        var width = layout.Width * scaleX;
        var height = glowHeight * scaleY;
        var left = layout.Left + (layout.Width - width) / 2;
        var bottom = layout.Bottom + translateY;
        var band = new Rect(left, bottom - height, Math.Max(0, width), Math.Max(0, height));
        var visible = Rect.Intersect(band, layout);
        return !visible.IsEmpty && visible.Width > 0 && visible.Height > 0 ? visible : Rect.Empty;
    }
}
