using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameShelf.App.Presentation;
using GameShelf.App.Views;

namespace GameShelf.App.Hosting;

internal sealed class DesktopShelfWindow : Window
{
    private static readonly TimeSpan VisibilityWatchdogTimeout = TimeSpan.FromSeconds(75);
    private const uint SwpNoSize = 0x0001u;
    private const uint SwpNoMove = 0x0002u;
    private const uint SwpNoZOrder = 0x0004u;
    private const uint SwpNoActivate = 0x0010u;
    private const uint SwpFrameChanged = 0x0020u;
    private Rect[] _previousFaces = [];
    private Rect[] _previousExclusions = [];
    private Rect[] _iconBounds = [];
    private Rect _regionWindowBounds = Rect.Empty;
    private bool _regionDirty = true;
    private bool _forceRegionApply;
    private DispatcherOperation? _pendingRegionUpdate;
    private DispatcherOperation? _pendingVisibilitySync;
    private HwndSource? _source;
    private EventHandler? _contentRenderedHandler;
    private DependencyPropertyChangedEventHandler? _visibleChangedHandler;
    private bool _closing;
    private bool _activitySuppressed;
    private bool _deferredDisappearance;
    private bool _fullRenderRegionApplied;
    private Rect _fullRenderRegionBounds = Rect.Empty;
    private bool _emptyRegionRequired;
    private bool _hasBeenVisible;
    private bool _visibilityRecoveryFailed;
    private int _visibilityOperationDepth;
    private bool _visibilitySyncPending;
    private int _nativeGeneration;
    private readonly DispatcherTimer _visibilityWatchdog;
    private DateTime _watchdogDeadline;

    internal DesktopShelfWindow(IDesktopContentView content)
    {
        HostedContent = content;
        // Event-driven visibility hosting with one slow bounded watchdog used only to recover
        // missed renderer state events or transient native region/style failures. It never
        // drives per-frame animation or re-requests. One fixed deadline is not extended by
        // renderer events or frames; at the deadline an unrecovered surface escalates to the
        // existing RegionFailed host fallback rather than staying broken.
        _visibilityWatchdog = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1000)
        };
        _visibilityWatchdog.Tick += (_, _) =>
        {
            if (_closing || HostedContent.IsSuspended || _visibilityRecoveryFailed)
            {
                DisarmVisibilityWatchdog();
                return;
            }
            bool reconciled;
            try { reconciled = SyncVisibilityHostingState(); }
            catch (Win32Exception)
            {
                EscalateVisibilityRecoveryFailure();
                return;
            }
            if (reconciled) return;
            if (DateTime.UtcNow >= _watchdogDeadline)
            {
                // Recovery did not actually complete before the fixed deadline: make the surface
                // safe and escalate to the existing host fallback instead of leaving a visible
                // click-through Dock or a hidden active desktop child behind forever.
                EscalateVisibilityRecoveryFailure();
            }
        };
        Style = null; // This transparent physical shelf has its own window surface.
        Title = "Game Shelf - Desktop";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        var size = content.PreferredWindowSize;
        Width = size.Width;
        Height = size.Height;
        // Content alignment is content-specific (shelf = Top, Dock = Stretch) and is
        // configured by each adapter; do not force it here.
        Content = content.View;
        content.InteractiveBoundsInvalidated += OnInteractiveBoundsInvalidated;
        if (content is IDockVisibilityAnimationHost animationHost)
            animationHost.VisibilityStateChanged += OnVisibilityStateChanged;
        _visibleChangedHandler = (_, _) =>
        {
            if (_closing) return;
            if (IsVisible) _hasBeenVisible = true;
            if (HostedContent.IsSuspended)
            {
                DisarmVisibilityWatchdog();
                return;
            }
            if (HostedContent is IDockVisibilityAnimationHost) ScheduleVisibilitySync();
        };
        IsVisibleChanged += _visibleChangedHandler;
        SizeChanged += InvalidateInputRegion;
        LayoutUpdated += OnLayoutUpdated;
        _contentRenderedHandler = (_, _) => SetIconBounds(_iconBounds);
        ContentRendered += _contentRenderedHandler;
    }

    /// <summary>Backward-compatible constructor for the existing Shelf view.</summary>
    internal DesktopShelfWindow(ShelfView shelf) : this(new ShelfDesktopContentView(shelf)) { }


    /// <summary>Constructor for the Dock view.</summary>
    internal DesktopShelfWindow(DockView dock) : this(new DockDesktopContentView(dock)) { }

    internal IDesktopContentView HostedContent { get; }

    /// <summary>Compatibility alias used by existing callers/tests; typed as the content abstraction.</summary>
    internal IDesktopContentView Shelf => HostedContent;

    internal nint Handle { get; private set; }
    internal event EventHandler? SurfaceLost;
    internal event EventHandler? DesktopDpiChanged;
    internal event EventHandler? RegionFailed;

    internal void CreateHandle()
    {
        ++_nativeGeneration;
        Handle = new WindowInteropHelper(this).EnsureHandle();
        _source = HwndSource.FromHwnd(Handle);
        _source?.AddHook(WindowMessage);
        ApplyRegion([]); // Nothing can intercept input before layout/icon checks are ready.
    }

    internal void SetIconBounds(Rect[] bounds)
    {
        _iconBounds = bounds;
        _regionDirty = true;
        UpdateInputRegion(this, EventArgs.Empty);
    }

    internal bool SupportsActivityVisibilityAnimation => HostedContent is IDockVisibilityAnimationHost;

    /// <summary>
    /// Destructive suspension: stops the view's own work (including launch presentation) and
    /// hides the child. Used for non-Dock layouts, host teardown and unsafe fallbacks only.
    /// </summary>
    internal void SetSuspended(bool suspended)
    {
        if (suspended)
        {
            // Guard the whole destructive transition from renderer/layout events raised while
            // the view is being stopped, hidden and cleared.
            BeginVisibilityOperation();
            try
            {
                DisarmVisibilityWatchdog();
                _pendingVisibilitySync?.Abort();
                _pendingVisibilitySync = null;
                _pendingRegionUpdate?.Abort();
                _pendingRegionUpdate = null;
                HostedContent.SetSuspended(true);
                if (IsVisible) Hide();
                _emptyRegionRequired = true;
                _fullRenderRegionApplied = false;
                _fullRenderRegionBounds = Rect.Empty;
                var regionCleared = TryApplyRegion([], []);
                _previousFaces = _previousExclusions = [];
                _regionDirty = !regionCleared;
                ResetTransientVisibilityState();
                // The child is suspended and hidden; it must never regain normal interactive
                // bounds on a late layout/callback until an explicit destructive resume.
                _emptyRegionRequired = true;
            }
            finally { EndVisibilityOperation(); }
        }
        else
        {
            BeginVisibilityOperation();
            try
            {
                ResetTransientVisibilityState();
                if (HostedContent is IDockVisibilityAnimationHost animationHost)
                {
                    // Destructive resume is an immediate visible state, never a hidden frame
                    // exposed with normal interactive bounds.
                    animationHost.ShowImmediately();
                    HostedContent.SetSuspended(false);
                    if (!TrySetInputSuppressedByStyle(false))
                    {
                        EscalateVisibilityRecoveryFailure();
                        return;
                    }
                }
                else
                {
                    HostedContent.SetSuspended(false);
                }
                _emptyRegionRequired = false;
                _fullRenderRegionApplied = false;
                _fullRenderRegionBounds = Rect.Empty;
                _forceRegionApply = true;
                _regionDirty = true;
                if (!IsVisible) Show(); // ShowActivated is false; retain the existing physical placement.
                UpdateLayout();
                SetIconBounds(_iconBounds);
                if (_regionDirty && HostedContent is IDockVisibilityAnimationHost)
                    ArmVisibilityWatchdog(restart: true);
            }
            finally { EndVisibilityOperation(); }
        }
    }

    /// <summary>
    /// Reversible host-activity suppression for Dock renderers: the child keeps painting its
    /// exit transition (so Aurora/launch visuals and the game launch itself keep running) while
    /// native input is suppressed by style and the render region stays full.
    /// Returns false when the caller must use the destructive <see cref="SetSuspended"/> state
    /// instead (non-Dock content, a never-shown child, or a window that cannot be made
    /// click-through safely).
    /// </summary>
    internal bool TrySuppressForHostActivity()
    {
        if (HostedContent is not IDockVisibilityAnimationHost animationHost) return false;
        if (_closing || _visibilityRecoveryFailed || Handle == 0 || !DesktopNative.IsWindow(Handle)) return false;
        // Already suppressed, possibly hidden after its exit or held hidden by Smart Auto-Hide:
        // staying reversible lets resume play the appearance.
        if (_activitySuppressed) return true;
        // A never-shown child (for example the fullscreen monitor pauses synchronously during
        // attach before Show) stays cleanly suspended; resume performs its initial appearance.
        if (!IsVisible) return false;
        if (!TryEnsureClickThroughSupport()) return false;
        // Click-through must be confirmed before expanding the region or starting the exit.
        if (!TrySetInputSuppressedByStyle(true)) return false;

        BeginVisibilityOperation();
        try
        {
            _activitySuppressed = true;
            _deferredDisappearance = false;
            _emptyRegionRequired = false;
            _fullRenderRegionApplied = true;
            _fullRenderRegionBounds = Rect.Empty;
            ApplyFullRenderRegion();
            ArmVisibilityWatchdog(restart: true);
            if (!animationHost.BeginDisappearance()) _deferredDisappearance = true;
            SyncVisibilityHostingState();
            return true;
        }
        finally { EndVisibilityOperation(); }
    }

    /// <summary>
    /// Smart Auto-Hide: puts the Dock out of sight reversibly. A visible Dock exits through
    /// <see cref="TrySuppressForHostActivity"/>; one that is not on screen (never shown, or hidden
    /// by a pause) is held hidden without painting a frame. <see cref="ResumeFromHostActivity"/>
    /// ends both. Returns false, leaving the child as it was, when that cannot be done safely.
    /// </summary>
    internal bool TryHideForAutoHide()
    {
        if (IsVisible) return TrySuppressForHostActivity();
        if (HostedContent is not IDockVisibilityAnimationHost animationHost) return false;
        if (_closing || _visibilityRecoveryFailed || Handle == 0 || !DesktopNative.IsWindow(Handle)) return false;
        if (_activitySuppressed) return true;
        if (!TryEnsureClickThroughSupport() || !TrySetInputSuppressedByStyle(true)) return false;

        BeginVisibilityOperation();
        try
        {
            if (HostedContent.IsSuspended) HostedContent.SetSuspended(false);
            _activitySuppressed = true;
            _deferredDisappearance = false;
            animationHost.PrepareHidden();
            SyncVisibilityHostingState();
            return true;
        }
        finally { EndVisibilityOperation(); }
    }

    /// <summary>
    /// Reverses <see cref="TrySuppressForHostActivity"/> (or a destructive suspend) with the
    /// renderer's appearance transition. Input returns only when the renderer reports its
    /// visible interactive bounds, never before.
    /// </summary>
    internal void ResumeFromHostActivity()
    {
        if (HostedContent is not IDockVisibilityAnimationHost animationHost)
        {
            SetSuspended(false);
            return;
        }
        if (_closing || _visibilityRecoveryFailed) return;
        // Nothing to undo: the Dock is already shown, visible and not suspended.
        if (!_activitySuppressed && !HostedContent.IsSuspended && IsVisible) return;

        BeginVisibilityOperation();
        try
        {
            // Region input suppression is installed before showing or unsuspending the renderer.
            if (!TryEnsureClickThroughSupport() || !TrySetInputSuppressedByStyle(true))
            {
                // Never expose hidden interactive bounds: force a settled visible frame first,
                // then either show immediately with verified normal input or use preview safety.
                RecoverResumeToImmediateVisible(animationHost);
                return;
            }
            // A destructive fallback may have suspended the view before its first show: resume as
            // the initial attach appearance (PrepareForShow places the hidden start frame).
            var initialAttach = !_hasBeenVisible;
            if (HostedContent.IsSuspended) HostedContent.SetSuspended(false);
            _activitySuppressed = false;
            _deferredDisappearance = false;
            _emptyRegionRequired = false;
            _fullRenderRegionApplied = true;
            _fullRenderRegionBounds = Rect.Empty;
            ApplyFullRenderRegion();
            animationHost.BeginAppearance(initialAttach);
            // Only reached on a real resume or initial attach (not fullscreen), so showing is
            // intentional and always after click-through + full render region are in place.
            if (!IsVisible) Show();
            ArmVisibilityWatchdog(restart: true);
            SyncVisibilityHostingState();
        }
        finally { EndVisibilityOperation(); }
    }

    /// <summary>
    /// Used when the animated resume cannot establish click-through suppression (for example
    /// the visual controller is still IdleHidden after a completed exit). The renderer is
    /// snapped to its settled visible frame before any interactive bounds are exposed, and a
    /// failure to verify normal input falls back to the existing preview-safety path.
    /// </summary>
    private void RecoverResumeToImmediateVisible(IDockVisibilityAnimationHost animationHost)
    {
        animationHost.ShowImmediately();
        _activitySuppressed = false;
        _deferredDisappearance = false;
        _fullRenderRegionApplied = false;
        _fullRenderRegionBounds = Rect.Empty;
        _emptyRegionRequired = true;
        if (_closing || Handle == 0 || !DesktopNative.IsWindow(Handle))
        {
            EscalateVisibilityRecoveryFailure();
            return;
        }
        if (HostedContent.IsSuspended) HostedContent.SetSuspended(false);
        // Keep the window input-blocked (empty region) until the settled visible frame is laid
        // out and selective bounds can be installed.
        if (!ApplyEmptyRegion())
        {
            EscalateVisibilityRecoveryFailure();
            return;
        }
        if (!TrySetInputSuppressedByStyle(false))
        {
            EscalateVisibilityRecoveryFailure();
            return;
        }
        _emptyRegionRequired = false;
        _forceRegionApply = true;
        _regionDirty = true;
        if (!IsVisible) Show();
        UpdateLayout();
        UpdateInputRegion(notifyRegionFailed: false);
        if (_regionDirty || _fullRenderRegionApplied || _emptyRegionRequired)
        {
            ArmVisibilityWatchdog(restart: true);
            return;
        }
        DisarmVisibilityWatchdog();
    }

    /// <summary>
    /// Prepares and starts the initial Dock appearance before the first visible frame.
    /// No-op for content without visibility animation; unsafe windows use the immediate state.
    /// </summary>
    internal void BeginInitialAppearanceIfSupported()
    {
        if (HostedContent is not IDockVisibilityAnimationHost animationHost) return;
        if (_closing || _visibilityRecoveryFailed || Handle == 0 || !DesktopNative.IsWindow(Handle)) return;
        // Click-through must be in place before anything animates; otherwise keep the
        // renderer's settled visible state (immediate show, region from the normal path).
        if (!TryEnsureClickThroughSupport() || !TrySetInputSuppressedByStyle(true))
        {
            _ = TrySetInputSuppressedByStyle(false);
            return;
        }
        BeginVisibilityOperation();
        try
        {
            _activitySuppressed = false;
            _deferredDisappearance = false;
            _emptyRegionRequired = false;
            _fullRenderRegionApplied = true;
            _fullRenderRegionBounds = Rect.Empty;
            ApplyFullRenderRegion();
            // Renderer contract: BeginAppearance(initialAttach: true) synchronously places visuals in
            // their hidden initial frame before the host shows the child; the host then animates in.
            animationHost.BeginAppearance(initialAttach: true);
            ArmVisibilityWatchdog(restart: true);
            SyncVisibilityHostingState();
        }
        finally { EndVisibilityOperation(); }
    }

    /// <summary>
    /// Arms the bounded recovery watchdog with a fixed deadline. The deadline is not extended
    /// by renderer events or per-frame updates; restart is used only when a new transition starts.
    /// </summary>
    private void ArmVisibilityWatchdog(bool restart = false)
    {
        if (_closing || HostedContent.IsSuspended || _visibilityRecoveryFailed) return;
        if (HostedContent is not IDockVisibilityAnimationHost) return;
        if (_visibilityWatchdog.IsEnabled && !restart) return;
        _watchdogDeadline = DateTime.UtcNow + VisibilityWatchdogTimeout;
        if (!_visibilityWatchdog.IsEnabled) _visibilityWatchdog.Start();
    }

    private void DisarmVisibilityWatchdog()
    {
        if (_visibilityWatchdog.IsEnabled) _visibilityWatchdog.Stop();
    }

    private void BeginVisibilityOperation()
    {
        ++_visibilityOperationDepth;
    }

    private void EndVisibilityOperation()
    {
        if (--_visibilityOperationDepth > 0) return;
        if (_closing || HostedContent.IsSuspended || _visibilityRecoveryFailed)
        {
            _visibilitySyncPending = false;
            return;
        }
        if (!_visibilitySyncPending) return;
        _visibilitySyncPending = false;
        if (HostedContent is IDockVisibilityAnimationHost) ScheduleVisibilitySync();
        else ScheduleInputRegionUpdate();
    }

    private bool IsVisibilityHostingBlocked =>
        _closing || HostedContent.IsSuspended || _visibilityRecoveryFailed;

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (IsVisibilityHostingBlocked) return;
        if (_visibilityOperationDepth > 0)
        {
            _regionDirty = true;
            _visibilitySyncPending = true;
            return;
        }
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = DesktopRegionDiagnostics.Measure(DesktopRegionDiagnostics.Operation.LayoutUpdated);
#endif
        UpdateInputRegion(sender, e);
    }

    private void UpdateInputRegion(object? sender, EventArgs e) =>
        UpdateInputRegion(notifyRegionFailed: true);

    private void UpdateInputRegion(bool notifyRegionFailed)
    {
        if (!_regionDirty || IsVisibilityHostingBlocked || Handle == 0 || !DesktopNative.IsWindow(Handle)) return;
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = DesktopRegionDiagnostics.Measure(DesktopRegionDiagnostics.Operation.Update);
#endif
        if (!DesktopNative.GetWindowRect(Handle, out var windowRect)) return;
        _regionWindowBounds = windowRect.ToRect();
        _regionDirty = false;
        if (_emptyRegionRequired)
        {
            // Fully hidden or deliberately input-blocked: never shrink to (or apply) the normal
            // interactive bounds while the renderer is hidden or unsafe.
            ApplyEmptyRegion();
            return;
        }
        if (_fullRenderRegionApplied)
        {
            // A visibility transition (or transient suppression) still paints; the region must
            // follow the whole envelope instead of shrinking to the settled interactive bounds.
            ApplyFullRenderRegion();
            return;
        }

        var scale = VisualTreeHelper.GetDpi(this);
        var bounds = HostedContent.GetInteractiveBounds();
        var faces = new Rect[bounds.Count];
        for (var index = 0; index < bounds.Count; index++)
        {
            var rect = bounds[index];
            // Keep the existing focus ring and 10-DIP blur/3-DIP shadow intact.
            // Layered-window pixels with zero alpha still pass input to Explorer.
            rect.Inflate(8, 8);
            var left = Math.Floor(rect.Left * scale.DpiScaleX);
            var top = Math.Floor(rect.Top * scale.DpiScaleY);
            faces[index] = new Rect(left, top,
                Math.Ceiling(rect.Right * scale.DpiScaleX) - left,
                Math.Ceiling(rect.Bottom * scale.DpiScaleY) - top);
        }
        var exclusions = BuildExclusions(windowRect);
        if (!_forceRegionApply && _previousFaces.AsSpan().SequenceEqual(faces) && _previousExclusions.AsSpan().SequenceEqual(exclusions)) return;
        if (!TryApplyRegion(faces, exclusions, notifyRegionFailed))
        {
            _regionDirty = true;
            return;
        }
        _previousFaces = faces;
        _previousExclusions = exclusions;
        _forceRegionApply = false;
    }

    private void InvalidateInputRegion(object? sender, EventArgs e)
    {
        if (IsVisibilityHostingBlocked) return;
        _regionDirty = true;
        if (_visibilityOperationDepth > 0) _visibilitySyncPending = true;
    }

    private void OnInteractiveBoundsInvalidated(object? sender, EventArgs e)
    {
        if (IsVisibilityHostingBlocked) return;
        // Transform-animated views (Dock) move/fade without layout. Consume
        // their rendered bounds through the existing coalesced dispatcher update; keep
        // Shelf's layout-driven path intact.
        if (HostedContent.UsesTransformMotion) ScheduleInputRegionUpdate();
        else InvalidateInputRegion(sender, e);
    }

    private void ScheduleInputRegionUpdate()
    {
        _regionDirty = true;
        if (IsVisibilityHostingBlocked) return;
        if (_visibilityOperationDepth > 0)
        {
            _visibilitySyncPending = true;
            return;
        }
        if (_pendingRegionUpdate is { Status: DispatcherOperationStatus.Pending }) return;
        var generation = _nativeGeneration;
        _pendingRegionUpdate = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _pendingRegionUpdate = null;
            if (IsVisibilityHostingBlocked || generation != _nativeGeneration) return;
            UpdateInputRegion(this, EventArgs.Empty);
        });
    }

    private void OnVisibilityStateChanged(object? sender, EventArgs e)
    {
        if (_closing) return;
        if (HostedContent.IsSuspended)
        {
            DisarmVisibilityWatchdog();
            return;
        }
        if (_visibilityRecoveryFailed) return;
        if (_visibilityOperationDepth > 0)
        {
            _visibilitySyncPending = true;
            return;
        }
        if (_activitySuppressed && _deferredDisappearance
            && HostedContent is IDockVisibilityAnimationHost animationHost
            && !animationHost.IsVisibilityAnimationActive && !animationHost.IsVisibilityFullyHidden)
        {
            // Foundation emits launch-deferral-end: request the deferred hide once here,
            // never from a timer or per-frame tick.
            _deferredDisappearance = false;
            if (!animationHost.BeginDisappearance())
                _deferredDisappearance = true;
            else if (!animationHost.IsVisibilityFullyHidden)
                ArmVisibilityWatchdog();
        }
        ScheduleVisibilitySync();
    }

    /// <summary>Coalesced host sync for renderer visibility changes; drops stale generations.</summary>
    private void ScheduleVisibilitySync()
    {
        if (IsVisibilityHostingBlocked) return;
        if (HostedContent is not IDockVisibilityAnimationHost) return;
        if (_visibilityOperationDepth > 0)
        {
            _visibilitySyncPending = true;
            return;
        }
        if (_pendingVisibilitySync is { Status: DispatcherOperationStatus.Pending }) return;
        var generation = _nativeGeneration;
        _pendingVisibilitySync = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _pendingVisibilitySync = null;
            if (IsVisibilityHostingBlocked || generation != _nativeGeneration) return;
            try { SyncVisibilityHostingState(); }
            catch (Win32Exception) { EscalateVisibilityRecoveryFailure(); }
        });
    }

    /// <summary>
    /// Reconciles native input/region with the renderer's current visibility state.
    /// A settled visible dock, or Glide's verified early-input appearance tail, may regain
    /// selective interactive bounds; all other transitions stay click-through/full-envelope.
    /// Returns true only when the native state is actually stable/recovered and settled so the
    /// bounded watchdog can stop; active-animation early input and failures keep it armed.
    /// </summary>
    private bool SyncVisibilityHostingState()
    {
        if (IsVisibilityHostingBlocked || Handle == 0 || !DesktopNative.IsWindow(Handle)) return false;
        if (HostedContent is not IDockVisibilityAnimationHost animationHost) return false;

        if (animationHost.IsVisibilityFullyHidden)
        {
            // Fully hidden: disable native input and empty the region; never apply normal
            // interactive bounds while hidden. A failed style/region write keeps the watchdog
            // active for bounded retry and deadline escalation.
            _deferredDisappearance = false;
            var inputSuppressed = TrySetInputSuppressedByStyle(true);
            if (IsVisible) Hide();
            _emptyRegionRequired = true;
            _fullRenderRegionApplied = false;
            _fullRenderRegionBounds = Rect.Empty;
            _forceRegionApply = true;
            var regionCleared = ApplyEmptyRegion();
            if (inputSuppressed && regionCleared && !_regionDirty)
            {
                DisarmVisibilityWatchdog();
                return true;
            }
            ArmVisibilityWatchdog();
            return false;
        }

        if (!IsVisible)
        {
            // Before the first shown frame (or while a hidden appearance is being staged):
            // suppress input before preparing the full paint envelope.
            if (!EnsureFullRenderSuppression())
            {
                ClearSurfaceRegionForSafety();
                ArmVisibilityWatchdog();
                return false;
            }
            ArmVisibilityWatchdog();
            return false;
        }

        if (animationHost.IsVisibilityInputSafe && !_activitySuppressed)
        {
            var settled = animationHost.IsVisibilityInputReady;
            // Already interactive (settled, or verified early input during an appearance tail):
            // do not toggle click-through or rewrite the native region for spurious events while
            // input is already enabled. Keep the watchdog armed until the animation settles.
            if (!_fullRenderRegionApplied && !_emptyRegionRequired && !_regionDirty
                && TryGetExStyle(Handle, out var inputStyle)
                && (inputStyle & DesktopNative.WsExTransparent) == 0)
            {
                if (settled)
                {
                    DisarmVisibilityWatchdog();
                    return true;
                }
                ArmVisibilityWatchdog();
                return false;
            }
            // Restore selective bounds while click-through still guards input, then clear the
            // style only after the selective region is confirmed. Never claim interactive input
            // if either step fails.
            if (!TrySetInputSuppressedByStyle(true))
            {
                ClearSurfaceRegionForSafety();
                ArmVisibilityWatchdog();
                return false;
            }
            _emptyRegionRequired = false;
            if (_fullRenderRegionApplied)
            {
                _fullRenderRegionApplied = false;
                _fullRenderRegionBounds = Rect.Empty;
                _forceRegionApply = true;
            }
            _regionDirty = true;
            UpdateInputRegion(notifyRegionFailed: false);
            if (_regionDirty)
            {
                ArmVisibilityWatchdog();
                return false;
            }
            if (!TrySetInputSuppressedByStyle(false))
            {
                ArmVisibilityWatchdog();
                return false;
            }
            if (settled)
            {
                DisarmVisibilityWatchdog();
                return true;
            }
            // Early input is released only inside the verified Glide tail while the appearance
            // transition is still active; keep the watchdog armed for settle/retarget recovery.
            ArmVisibilityWatchdog();
            return false;
        }

        // Appearing/disappearing (or IdleIntermediate, a deferred exit, or activity-suppressed
        // while visible): input suppression must be confirmed before expanding the native region.
        if (!EnsureFullRenderSuppression())
        {
            ClearSurfaceRegionForSafety();
            ArmVisibilityWatchdog();
            return false;
        }
        ArmVisibilityWatchdog();
        return false;
    }

    private bool EnsureFullRenderSuppression()
    {
        if (!TrySetInputSuppressedByStyle(true)) return false;
        _emptyRegionRequired = false;
        _fullRenderRegionApplied = true;
        return ApplyFullRenderRegion();
    }

    private bool ClearSurfaceRegionForSafety()
    {
        _emptyRegionRequired = true;
        _fullRenderRegionApplied = false;
        _fullRenderRegionBounds = Rect.Empty;
        _forceRegionApply = true;
        return ApplyEmptyRegion();
    }

    /// <summary>
    /// Last-resort safe state: stops the renderer, hides the child, empties the region and
    /// clears style suppression. Used only for escalation/preview fallback, never for a
    /// recoverable transition.
    /// </summary>
    private void FallBackToImmediateHidden()
    {
        DisarmVisibilityWatchdog();
        _deferredDisappearance = false;
        _activitySuppressed = false;
        if (HostedContent is IDockVisibilityAnimationHost && !HostedContent.IsSuspended)
            HostedContent.SetSuspended(true);
        if (IsVisible) Hide();
        _emptyRegionRequired = true;
        _fullRenderRegionApplied = false;
        _fullRenderRegionBounds = Rect.Empty;
        var regionCleared = TryClearRegionBestEffort();
        _previousFaces = _previousExclusions = [];
        _regionDirty = !regionCleared;
        _forceRegionApply = true;
        _ = TrySetInputSuppressedByStyle(false);
    }

    private void EscalateVisibilityRecoveryFailure()
    {
        if (_closing || _visibilityRecoveryFailed) return;
        _visibilityRecoveryFailed = true;
        _pendingVisibilitySync?.Abort();
        _pendingVisibilitySync = null;
        _pendingRegionUpdate?.Abort();
        _pendingRegionUpdate = null;
        FallBackToImmediateHidden();
        // Existing host contract: RegionFailed makes WindowsDesktopHost return to Preview
        // fallback with the reason, releasing this child instead of stranding it hidden/active.
        if (RegionFailed is not null) RegionFailed.Invoke(this, EventArgs.Empty);
    }

    private bool TryClearRegionBestEffort()
    {
        try
        {
            ApplyRegion([]);
            return true;
        }
        catch (Win32Exception) { return false; }
    }

    private static bool TryGetExStyle(nint handle, out long style)
    {
        Marshal.SetLastPInvokeError(0);
        style = DesktopNative.GetExStyle(handle);
        return style != 0 || Marshal.GetLastPInvokeError() == 0;
    }

    private bool TryEnsureClickThroughSupport()
    {
        if (_closing || Handle == 0 || !DesktopNative.IsWindow(Handle)) return false;
        if (!AllowsTransparency) return false;
        if (!TryGetExStyle(Handle, out var style)) return false;
        if ((style & DesktopNative.WsExLayered) == 0)
        {
            try { DesktopNative.SetExStyle(Handle, style | DesktopNative.WsExLayered); }
            catch (Win32Exception) { return false; }
            if (!RefreshAfterStyleChange()) return false;
            if (!TryGetExStyle(Handle, out style)) return false;
        }
        return (style & DesktopNative.WsExLayered) != 0;
    }

    private bool TrySetInputSuppressedByStyle(bool suppressed)
    {
        if (Handle == 0 || !DesktopNative.IsWindow(Handle)) return false;
        if (!TryGetExStyle(Handle, out var style)) return false;
        var updated = suppressed ? style | DesktopNative.WsExTransparent : style & ~DesktopNative.WsExTransparent;
        if (updated != style)
        {
            try { DesktopNative.SetExStyle(Handle, updated); }
            catch (Win32Exception) { return false; }
            if (!RefreshAfterStyleChange()) return false;
            // Verify the requested state actually took effect (GetLastError plus readback)
            // before treating input suppression as active/inactive.
            if (!TryGetExStyle(Handle, out style)) return false;
        }
        return suppressed
            ? (style & DesktopNative.WsExTransparent) != 0
            : (style & DesktopNative.WsExTransparent) == 0;
    }

    /// <summary>Flushes cached window styles without moving, resizing, reordering or activating.</summary>
    private bool RefreshAfterStyleChange()
    {
        if (Handle == 0 || !DesktopNative.IsWindow(Handle)) return false;
        return DesktopNative.SetWindowPos(Handle, 0, 0, 0, 0, 0,
            SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    private void ResetTransientVisibilityState()
    {
        DisarmVisibilityWatchdog();
        _activitySuppressed = false;
        _deferredDisappearance = false;
        _fullRenderRegionApplied = false;
        _fullRenderRegionBounds = Rect.Empty;
        _emptyRegionRequired = false;
        _visibilityRecoveryFailed = false;
        _forceRegionApply = true;
        _ = TrySetInputSuppressedByStyle(false);
    }

    private bool ApplyEmptyRegion()
    {
        if (_closing || Handle == 0 || !DesktopNative.IsWindow(Handle))
        {
            _regionDirty = true;
            return false;
        }
        if (DesktopNative.GetWindowRect(Handle, out var windowRect))
            _regionWindowBounds = windowRect.ToRect();
        if (!TryApplyRegion([], [], notifyRegionFailed: false))
        {
            _regionDirty = true;
            _forceRegionApply = true;
            return false;
        }
        _regionDirty = false;
        _forceRegionApply = false;
        _fullRenderRegionBounds = Rect.Empty;
        _previousFaces = [];
        _previousExclusions = [];
        return true;
    }

    /// <summary>
    /// Applies the full window envelope as the native region while preserving desktop-icon
    /// exclusions (RGN_DIFF) so icons keep priority. The envelope still paints under icons.
    /// </summary>
    private bool ApplyFullRenderRegion()
    {
        if (_closing || Handle == 0 || !DesktopNative.IsWindow(Handle))
        {
            _regionDirty = true;
            return false;
        }
        if (!DesktopNative.GetWindowRect(Handle, out var windowRect))
        {
            _regionDirty = true;
            return false;
        }
        var bounds = windowRect.ToRect();
        var exclusions = BuildExclusions(windowRect);
        _regionWindowBounds = bounds;
        if (_fullRenderRegionApplied && _fullRenderRegionBounds == bounds
            && _previousFaces.Length == 0
            && _previousExclusions.AsSpan().SequenceEqual(exclusions))
        {
            _regionDirty = false;
            return true;
        }
        var fullFace = new Rect(0, 0, bounds.Width, bounds.Height);
        if (!TryApplyRegion([fullFace], exclusions, notifyRegionFailed: false))
        {
            _regionDirty = true;
            return false;
        }
        _regionDirty = false;
        _fullRenderRegionBounds = bounds;
        _previousFaces = [];
        _previousExclusions = exclusions;
        _forceRegionApply = false;
        return true;
    }

    private Rect[] BuildExclusions(DesktopNative.NativeRect windowRect)
    {
        if (_iconBounds.Length == 0) return [];
        List<Rect>? exclusions = null;
        for (var index = 0; index < _iconBounds.Length; index++)
        {
            var rect = _iconBounds[index];
            if (rect.Right <= windowRect.Left || rect.Left >= windowRect.Right
                || rect.Bottom <= windowRect.Top || rect.Top >= windowRect.Bottom)
                continue;
            exclusions ??= [];
            exclusions.Add(new Rect(rect.X - windowRect.Left, rect.Y - windowRect.Top, rect.Width, rect.Height));
        }
        return exclusions is null ? [] : exclusions.ToArray();
    }

    private bool TryApplyRegion(Rect[] faces, Rect[] exclusions, bool notifyRegionFailed = true)
    {
        try
        {
            ApplyRegion(faces, exclusions);
            return true;
        }
        catch (Win32Exception)
        {
            // Visibility reconciliation retries through its bounded watchdog and escalates at
            // the fixed deadline; ordinary layout/region updates retain the immediate host
            // fallback contract.
            if (notifyRegionFailed)
            {
                if (RegionFailed is null) throw;
                RegionFailed.Invoke(this, EventArgs.Empty);
            }
            return false;
        }
    }

    private void ApplyRegion(Rect[] faces, Rect[]? exclusions = null)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = DesktopRegionDiagnostics.Measure(DesktopRegionDiagnostics.Operation.Apply);
#endif
        var region = DesktopNative.CreateRectRgn(0, 0, 0, 0);
        if (region == 0) throw new Win32Exception("Could not create the shelf input region.");
        nint part = 0;
        try
        {
            var hasExclusions = exclusions is { Length: > 0 };
            if (faces.Length > 0 || hasExclusions)
            {
                part = DesktopNative.CreateRectRgn(0, 0, 0, 0);
                if (part == 0) throw new Win32Exception("Could not create a shelf region rectangle.");
            }
            // Coalesce horizontally adjacent/overlapping faces with identical vertical spans.
            var hasPending = false;
            int pendingLeft = 0, pendingTop = 0, pendingRight = 0, pendingBottom = 0;
            for (var i = 0; i < faces.Length; i++)
            {
                var rect = faces[i];
                var left = (int)Math.Floor(rect.Left);
                var top = (int)Math.Floor(rect.Top);
                var right = (int)Math.Ceiling(rect.Right);
                var bottom = (int)Math.Ceiling(rect.Bottom);
                if (!hasPending)
                {
                    hasPending = true;
                    pendingLeft = left; pendingTop = top; pendingRight = right; pendingBottom = bottom;
                }
                else if (top == pendingTop && bottom == pendingBottom && left <= pendingRight && right >= pendingLeft)
                {
                    if (left < pendingLeft) pendingLeft = left;
                    if (right > pendingRight) pendingRight = right;
                }
                else
                {
                    Combine(pendingLeft, pendingTop, pendingRight, pendingBottom, 2); // RGN_OR
                    pendingLeft = left; pendingTop = top; pendingRight = right; pendingBottom = bottom;
                }
            }
            if (hasPending) Combine(pendingLeft, pendingTop, pendingRight, pendingBottom, 2); // RGN_OR
            if (hasExclusions)
            {
                for (var i = 0; i < exclusions!.Length; i++)
                {
                    var rect = exclusions[i];
                    Combine((int)Math.Floor(rect.Left), (int)Math.Floor(rect.Top),
                        (int)Math.Ceiling(rect.Right), (int)Math.Ceiling(rect.Bottom), 4); // RGN_DIFF: desktop icons have priority.
                }
            }
            if (DesktopNative.SetWindowRgn(Handle, region, true) == 0) throw new Win32Exception("Could not bound desktop input to the shelf.");
            region = 0; // Ownership transferred to Windows.
        }
        finally
        {
            if (part != 0) DesktopNative.DeleteObject(part);
            if (region != 0) DesktopNative.DeleteObject(region);
        }

        void Combine(int left, int top, int right, int bottom, int operation)
        {
            if (!DesktopNative.SetRectRgn(part, left, top, right, bottom))
                throw new Win32Exception("Could not update a shelf region rectangle.");
            if (DesktopNative.CombineRgn(region, region, part, operation) == 0)
                throw new Win32Exception("Could not combine shelf input regions.");
        }
    }

    private nint WindowMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0047 && !_closing) // WM_WINDOWPOSCHANGED: screen-relative icon exclusions move with the child.
        {
            // SetWindowRgn also sends this message without moving/resizing the child.
            // Only a changed physical window rectangle invalidates those exclusions.
            if (!DesktopNative.GetWindowRect(Handle, out var bounds) || bounds.ToRect() != _regionWindowBounds)
                ScheduleInputRegionUpdate();
        }
        if (message == 0x0082 && !_closing) SurfaceLost?.Invoke(this, EventArgs.Empty); // WM_NCDESTROY
        if (message is 0x02E0 or 0x02E3)
        {
            ScheduleInputRegionUpdate();
            DesktopDpiChanged?.Invoke(this, EventArgs.Empty);
        }
        return 0;
    }

    internal void Release()
    {
        if (_closing) return;
        _closing = true;
        DisarmVisibilityWatchdog();
        ++_nativeGeneration;
        _pendingRegionUpdate?.Abort();
        _pendingRegionUpdate = null;
        _pendingVisibilitySync?.Abort();
        _pendingVisibilitySync = null;
        HostedContent.InteractiveBoundsInvalidated -= OnInteractiveBoundsInvalidated;
        if (HostedContent is IDockVisibilityAnimationHost animationHost)
            animationHost.VisibilityStateChanged -= OnVisibilityStateChanged;
        if (HostedContent is IDisposable disposableContent) disposableContent.Dispose();
        SizeChanged -= InvalidateInputRegion;
        LayoutUpdated -= OnLayoutUpdated;
        if (_visibleChangedHandler is not null)
        {
            IsVisibleChanged -= _visibleChangedHandler;
            _visibleChangedHandler = null;
        }
        if (_contentRenderedHandler is not null)
        {
            ContentRendered -= _contentRenderedHandler;
            _contentRenderedHandler = null;
        }
        if (_source is { IsDisposed: false }) _source.RemoveHook(WindowMessage);
        // Destroy only our HWND; no detach/DPI reset is needed for a window being closed.
        Close();
    }
}
