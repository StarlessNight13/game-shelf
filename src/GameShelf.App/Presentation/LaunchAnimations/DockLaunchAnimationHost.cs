using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>
/// Shared launch-animation controller for the real Dock and the Settings preview.
/// Multiple keys play simultaneously and independently; nothing here touches the Dock's
/// magnification transforms, motion state, layout, hit-testing or native window region.
/// All effects are WPF retained clocks except spring animations, which share one
/// CompositionTarget.Rendering subscription held only while a physics session is active
/// (native WinUI/Composition is unavailable to this Explorer-child WPF host — see spec docs).
/// A single short DispatcherTimer enforces deadlines only while sessions are active and is
/// stopped at rest; there is no idle polling.
/// </summary>
public sealed class DockLaunchAnimationHost
{
    private sealed class Active(
        DockLaunchAnimationSessionBase session,
        DockLaunchAnimationSpec spec,
        bool isPreview,
        DateTime deadlineUtc)
    {
        public DockLaunchAnimationSessionBase Session { get; } = session;
        public DockLaunchAnimationSpec Spec { get; } = spec;
        public bool IsPreview { get; } = isPreview;
        public DateTime DeadlineUtc { get; } = deadlineUtc;
    }

    private readonly Dictionary<string, DockLaunchAnimationEnvironment> _environments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Active> _active = new(StringComparer.Ordinal);
    private readonly List<Active> _physicsScratch = [];
    private readonly List<(string Key, DockLaunchAnimationKind Kind)> _expiredScratch = [];
    private readonly DispatcherTimer _deadlineTimer;
    private readonly Action<string?, bool>? _spotlightDim;
    private readonly DockLaunchSpotlightTracker _spotlightTracker = new();
    private bool _renderingSubscribed;
    private TimeSpan _lastRenderTime;
    private bool _reducedMotion;

    /// <param name="spotlightDim">
    /// Scene callback: (spotlightKey, true) dims everything except that key;
    /// (null, false) restores exactly. Reference-counted internally across overlapping keys.
    /// </param>
    public DockLaunchAnimationHost(Action<string?, bool>? spotlightDim = null)
    {
        _spotlightDim = spotlightDim;
        _deadlineTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _deadlineTimer.Tick += (_, _) => SweepDeadlines();
    }

    public DockLaunchAnimationSpec DefaultSpec { get; private set; } = DockLaunchAnimationSpec.Default;
    public bool ReducedMotion => _reducedMotion;
    public bool IsAnyActive => _active.Count > 0;
    public int ActiveCount => _active.Count;
    /// <summary>True when no session needs per-frame Dock work: all are Aurora and past ignition.</summary>
    internal bool HasOnlyHoldingAuroraSessions
    {
        get
        {
            foreach (var active in _active.Values)
                if (active.Session.IsPhysicsDriven
                    || !DockLaunchAnimationCatalog.Get(active.Spec.Kind).SupportsAuroraLighting)
                    return false;
            return true;
        }
    }
    public IReadOnlyCollection<string> ActiveKeys => _active.Keys.ToArray();
    public bool IsActive(string key) => _active.ContainsKey(key);
    public DockLaunchAnimationKind? ActiveKind(string key) =>
        _active.TryGetValue(key, out var active) ? active.Spec.Kind : null;

    /// <summary>Raised after a session completes naturally (including Aurora completion fade).</summary>
    public event Action<string, DockLaunchAnimationKind>? SessionCompleted;

    /// <summary>Raised after a session exceeds its bounded deadline and is cleaned up.</summary>
    public event Action<string, DockLaunchAnimationKind>? SessionTimedOut;

    public void SetDefaultSpec(DockLaunchAnimationSpec spec) =>
        DefaultSpec = DockLaunchAnimationSpec.Normalize(spec);

    /// <summary>Stops and cleans up everything now, and suppresses all future playback while true.</summary>
    public void SetReducedMotion(bool reducedMotion)
    {
        _reducedMotion = reducedMotion;
        if (reducedMotion) CancelAll();
    }

    public void Register(string key, DockLaunchAnimationEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A launch key is required.", nameof(key));
        // Replacing an environment cancels any session bound to the previous one first, so no
        // session (or spotlightdim) can outlive the stage it was started against.
        Cancel(key);
        _environments[key] = environment;
    }

    public void Unregister(string key)
    {
        Cancel(key);
        _environments.Remove(key);
    }

    /// <summary>
    /// Starts playback for a key; only on Launching. Returns false for a no-op
    /// (None kind, reduced motion, non-Launching state, or no registered environment).
    /// </summary>
    public bool Play(string key, DockLaunchAnimationSpec spec, CaseLaunchState state = CaseLaunchState.Launching) =>
        TryPlay(key, spec, isPreview: false, state);

    /// <summary>
    /// Replays any kind as a bounded one-shot preview (loading kinds loop until the preview deadline).
    /// Returns false instead of throwing when no environment is registered for the key.
    /// </summary>
    public bool PlayPreview(string key, DockLaunchAnimationSpec spec) =>
        TryPlay(key, spec, isPreview: true, CaseLaunchState.Launching);

    public bool Play(string key, DockLaunchAnimationEnvironment environment, DockLaunchAnimationSpec spec,
        CaseLaunchState state = CaseLaunchState.Launching)
    {
        Register(key, environment);
        return Play(key, spec, state);
    }

    /// <summary>
    /// Routes a launch-state change: Launching starts the default spec if idle; None cleans up
    /// immediately; terminal states stop loading-dependent animations immediately, while finite
    /// ones are left to settle on their natural completion (the per-session deadline guarantees
    /// cleanup even if a clock never fires). Safe for keys with no registered environment
    /// (unrealized/virtualized icons): state notifications are then no-ops.
    /// </summary>
    public void NotifyState(string key, CaseLaunchState state)
    {
        if (state == CaseLaunchState.Launching)
        {
            if (!_active.ContainsKey(key) && _environments.ContainsKey(key)) Play(key, DefaultSpec, state);
            return;
        }
        if (!_active.TryGetValue(key, out var active)) return;
        if (DockLaunchAnimationBounds.ShouldStopImmediately(active.Spec.Kind, state))
            Cancel(key);
        // Finite animations on a terminal state simply settle; nothing to record.
    }

    /// <summary>
    /// Requests the graceful completion fade for a session (used by Aurora once the launched
    /// game window is visible). Returns false when the key has no active session.
    /// </summary>
    public bool Complete(string key)
    {
        if (!_active.TryGetValue(key, out var active)) return false;
        return active.Session.BeginCompletion();
    }

    /// <summary>Refreshes adaptive overlay geometry for all active launch-animation sessions.</summary>
    public void RefreshVisualMetrics()
    {
        if (_active.Count == 0) return;
        foreach (var active in _active.Values)
            active.Session.RefreshVisualMetrics();
    }

    /// <summary>Copies active Liquid Bleed crest displacements into a reusable buffer.</summary>
    public void CopyActiveCrestSurges(List<(string Key, double LiftDip)> destination)
    {
        destination.Clear();
        if (_active.Count == 0) return;
        foreach (var (key, active) in _active)
        {
            var lift = active.Session.CrestLiftDip;
            if (double.IsFinite(lift) && Math.Abs(lift) > 0.01)
                destination.Add((key, lift));
        }
    }

    public void Cancel(string key)
    {
        if (!_active.TryGetValue(key, out var active)) return;
        _active.Remove(key);
        var wasSpotlight = active.Spec.Kind == DockLaunchAnimationKind.Spotlight;
        active.Session.Dispose();
        if (wasSpotlight) NotifySpotlight(_spotlightTracker.Remove(key), key);
        UpdateInfrastructure();
    }

    public void CancelAll()
    {
        foreach (var key in _active.Keys.ToArray()) Cancel(key);
        // Belt and braces: restore the scene exactly once even if bookkeeping ever diverged.
        var previousKey = _spotlightTracker.CurrentKey;
        var transition = _spotlightTracker.Clear();
        if (transition.Changed && previousKey is not null) InvokeDim(previousKey, null, false);
        UpdateInfrastructure();
    }

    private bool TryPlay(string key, DockLaunchAnimationSpec spec, bool isPreview, CaseLaunchState state)
    {
        spec = DockLaunchAnimationSpec.Normalize(spec);
        if (_reducedMotion || spec.IsNone || state != CaseLaunchState.Launching) return false;
        if (!_environments.TryGetValue(key, out var environment)) return false;
        Cancel(key);

        var metadata = DockLaunchAnimationCatalog.Get(spec.Kind);
        var definition = DockLaunchAnimationDefinitions.Get(spec.Kind);
        var color = SystemParameters.HighContrast && metadata.SupportsColor
            ? SystemColors.HighlightColor
            : new Color { A = spec.Color.Alpha, R = spec.Color.Red, G = spec.Color.Green, B = spec.Color.Blue };
        var context = new DockLaunchAnimationContext(key, environment, spec, metadata, isPreview, color, OnSessionCompleted);
        var session = definition.Start(context);

        var deadline = DateTime.UtcNow + (isPreview
            ? DockLaunchAnimationBounds.PreviewDuration(spec)
            : metadata.SupportsAuroraLighting
                ? AuroraLaunchMath.LiveDeadline(spec, spec.Kind)
                : metadata.LoadingDependent
                    ? DockLaunchAnimationBounds.LoadingTimeout(spec)
                    : definition.EstimateDuration(spec) + TimeSpan.FromSeconds(1));
        _active[key] = new Active(session, spec, isPreview, deadline);
        if (spec.Kind == DockLaunchAnimationKind.Spotlight)
            NotifySpotlight(_spotlightTracker.Add(key), key);
        UpdateInfrastructure();
        return true;
    }

    private void OnSessionCompleted(DockLaunchAnimationSessionBase session)
    {
        var pair = _active.FirstOrDefault(pair => ReferenceEquals(pair.Value.Session, session));
        if (pair.Key is null) return;
        var key = pair.Key;
        var kind = pair.Value.Spec.Kind;
        Cancel(key);
        SessionCompleted?.Invoke(key, kind);
    }

    private void SweepDeadlines()
    {
        var now = DateTime.UtcNow;
        _expiredScratch.Clear();
        foreach (var pair in _active)
            if (now >= pair.Value.DeadlineUtc)
                _expiredScratch.Add((pair.Key, pair.Value.Spec.Kind));
        for (var i = 0; i < _expiredScratch.Count; i++)
        {
            var (key, kind) = _expiredScratch[i];
            Cancel(key);
            SessionTimedOut?.Invoke(key, kind);
        }
        _expiredScratch.Clear();
    }

    /// <summary>Routes one tracker transition to the scene callback exactly once per change.</summary>
    private void NotifySpotlight(DockLaunchSpotlightTracker.Transition transition, string affectedKey)
    {
        if (!transition.Changed) return;
        // Dim/switch highlights transition.Key; restore resolves the dimmer via the removed key.
        InvokeDim(transition.Dimmed ? transition.Key! : affectedKey, transition.Key, transition.Dimmed);
    }

    private void InvokeDim(string environmentKey, string? spotlightKey, bool dimmed)
    {
        if (_environments.TryGetValue(environmentKey, out var environment) && environment.SpotlightDimmer is { } dimmer)
            dimmer.SetSpotlight(spotlightKey);
        else
            _spotlightDim?.Invoke(spotlightKey, dimmed);
    }

    private void UpdateInfrastructure()
    {
        if (_active.Count > 0) _deadlineTimer.Start();
        else _deadlineTimer.Stop();

        var needsRendering = _active.Values.Any(active => active.Session.IsPhysicsDriven);
        if (needsRendering && !_renderingSubscribed)
        {
            _renderingSubscribed = true;
            _lastRenderTime = TimeSpan.Zero;
            CompositionTarget.Rendering += OnRendering;
        }
        else if (!needsRendering && _renderingSubscribed)
        {
            _renderingSubscribed = false;
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs args)
    {
        var now = args is RenderingEventArgs rendering ? rendering.RenderingTime : TimeSpan.Zero;
        // A repeated RenderingTime is the same composed frame; do not step physics twice.
        if (args is RenderingEventArgs && now == _lastRenderTime) return;
        var elapsed = now - _lastRenderTime;
        _lastRenderTime = now;
        if (elapsed <= TimeSpan.Zero || elapsed > TimeSpan.FromMilliseconds(100))
            elapsed = TimeSpan.FromMilliseconds(16);
        var countBefore = _active.Count;
        var needsInfraUpdate = false;
        _physicsScratch.Clear();
        foreach (var active in _active.Values)
            if (active.Session.IsPhysicsDriven)
                _physicsScratch.Add(active);
        for (var i = 0; i < _physicsScratch.Count; i++)
        {
            var active = _physicsScratch[i];
            active.Session.StepPhysics(elapsed); // completion routes back through Cancel
            if (!active.Session.IsPhysicsDriven) needsInfraUpdate = true;
        }
        _physicsScratch.Clear();
        if (needsInfraUpdate || _active.Count != countBefore || _active.Count == 0)
            UpdateInfrastructure();
    }
}
