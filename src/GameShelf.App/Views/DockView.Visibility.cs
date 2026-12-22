using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Views;

public sealed partial class DockView
{
    private static readonly Comparison<(int Index, FrameworkElement Host)> VisibilityItemOrderComparison =
        static (left, right) => left.Index.CompareTo(right.Index);

    private readonly List<FrameworkElement> _visibilityItemHostsCache = [];
    private readonly Dictionary<string, int> _visibilityItemIndexById = new(StringComparer.Ordinal);
    private readonly List<(int Index, FrameworkElement Host)> _visibilityItemHostOrderScratch = [];
    private Geometry? _sheenSourceGeometry;
    private Geometry? _positionedSheenGeometry;
    private Matrix _sheenPlacement;
    private bool _visibilityItemHostsDirty = true;
    private bool _visibilityResetByUnload;
    private bool _launchDeferralPending;
    private DockVisibilityAnimationState _lastNotifiedVisibilityState = DockVisibilityAnimationState.IdleVisible;
    private bool _lastNotifiedVisibilityInputSafe = true;
    private DockVisibilityAnimationKind _lastNotifiedAppearanceKind = DockVisibilityAnimationSpec.Default.AppearanceKind;
    private DockVisibilityAnimationKind _lastNotifiedEffectiveKind = DockVisibilityAnimationSpec.Default.AppearanceKind;

    /// <summary>
    /// Raised whenever the visibility animation state, <see cref="IsVisibilityInputSafe"/>,
    /// configured appearance kind or active effective kind changes (de-duplicated across start,
    /// retarget, early-input threshold crossing in either direction, settle, snap, cancel and
    /// reduced-motion resolution), or when a launch presentation deferral clears.
    /// Hosting uses this to reconcile native input suppression and region state.
    /// </summary>
    public event EventHandler? VisibilityAnimationChanged;

    /// <summary>Current visibility animation settings (normalized and applied live on assignment).</summary>
    public DockVisibilityAnimationSpec VisibilityAnimation
    {
        get => _visibilityAnimation;
        set
        {
            var normalized = DockVisibilityAnimationSpec.Normalize(value);
            if (_visibilityAnimation.Equals(normalized)) return;
            _visibilityAnimation = normalized;
            _visibilityController.UpdateSpec(normalized, ReducedMotionEnabledBySettings());
            NotifyVisibilityStateIfChanged();
        }
    }

    /// <summary>True while a show/hide visibility animation is running.</summary>
    public bool IsVisibilityAnimating => _visibilityController.IsAnimating;

    /// <summary>Current visibility state machine value.</summary>
    public DockVisibilityAnimationState VisibilityAnimationState => _visibilityController.State;

    /// <summary>0 = hidden, 1 = visible (actual current progress, including mid-flight).</summary>
    public double VisibilityProgress => _visibilityController.CurrentProgress;

    /// <summary>
    /// Visible dock bounds in local <see cref="DockVisibilityHost"/> coordinates for the current
    /// visibility frame. Empty when fully hidden.
    /// </summary>
    public Rect VisibilityVisibleBounds => _visibilityController.CurrentVisibleBounds;

    /// <summary>
    /// True when the dock is fully hidden by visibility state (not animating, progress 0).
    /// Hosting may collapse the surface/window only after this becomes true.
    /// </summary>
    public bool IsVisibilityFullyHidden => _visibilityController.State == DockVisibilityAnimationState.IdleHidden;

    /// <summary>
    /// True when the dock is settled visible or actively transitioning. False when fully hidden
    /// OR frozen in <see cref="DockVisibilityAnimationState.IdleIntermediate"/> so a partial
    /// frame can never be promoted to interactive by the host.
    /// </summary>
    public bool IsVisibilityPresent =>
        _visibilityController.State is DockVisibilityAnimationState.IdleVisible
            or DockVisibilityAnimationState.AnimatingAppear
            or DockVisibilityAnimationState.AnimatingDisappear;

    /// <summary>
    /// True when direct input is safe for the view (settled visible, or late in an appear
    /// transition past the active effect's verified early-input threshold).
    /// </summary>
    public bool IsVisibilityInputSafe => _visibilityController.IsInputSafe;

    internal DockVisibilityAnimationController VisibilityController => _visibilityController;

    private bool VisibilityBlocksInput => !_visibilityController.IsInputSafe;

    /// <summary>
    /// Applies explicit reduced-motion policy for visibility animations.
    /// When effective reduced motion is active, in-flight or frozen transitions settle immediately.
    /// </summary>
    public void SetVisibilityReducedMotion(bool reducedMotion)
    {
        _visibilityController.SetReducedMotion(reducedMotion);
        NotifyVisibilityStateIfChanged();
    }

    /// <summary>
    /// Prepares the dock for an animated show: synchronously applies the hidden start frame
    /// without starting animation. Call this before the host shows the child window, then call
    /// <see cref="RequestShowDock"/>.
    /// </summary>
    public void PrepareForShow(DockVisibilityAnimationSpec? spec = null, bool? reducedMotion = null)
    {
        _visibilityResetByUnload = false;
        _launchDeferralPending = false;
        CloseActions();
        CancelPress();
        if (spec is not null) _visibilityAnimation = DockVisibilityAnimationSpec.Normalize(spec);
        _visibilityController.SetReducedMotion(reducedMotion ?? ReducedMotionEnabledBySettings());
        _visibilityController.SnapHidden(_visibilityAnimation);
        NotifyVisibilityStateIfChanged();
    }

    /// <summary>
    /// Requests an appearance animation. If reduced motion is effective or kind is None,
    /// the dock becomes visible immediately. If a disappearance is in flight or frozen, it
    /// reverses continuously from the actual captured frames across all layers.
    /// </summary>
    public void RequestShowDock(DockVisibilityAnimationSpec? spec = null, bool? reducedMotion = null)
    {
        _visibilityResetByUnload = false;
        _launchDeferralPending = false;
        if (spec is not null) _visibilityAnimation = DockVisibilityAnimationSpec.Normalize(spec);
        var reduce = reducedMotion ?? ReducedMotionEnabledBySettings();
        // Launch priority: showing is never delayed by launch animation.
        _visibilityController.RequestAppear(_visibilityAnimation, reduce);
        NotifyVisibilityStateIfChanged();
    }

    /// <summary>
    /// Requests a disappearance animation. If a launch presentation (Aurora or per-icon launch
    /// animation) is actively controlling the scene, returns false so the host defers the hide;
    /// <see cref="VisibilityAnimationChanged"/> is raised once the launch presentation clears.
    /// </summary>
    public bool RequestHideDock(DockVisibilityAnimationSpec? spec = null, bool? reducedMotion = null, bool deferWhileLaunchActive = true)
    {
        _visibilityResetByUnload = false;
        CloseActions();
        CancelPress();
        if (spec is not null) _visibilityAnimation = DockVisibilityAnimationSpec.Normalize(spec);
        if (deferWhileLaunchActive && IsLaunchPresentationActive)
        {
            _launchDeferralPending = true;
            NotifyVisibilityStateIfChanged();
            return false;
        }

        _launchDeferralPending = false;
        var reduce = reducedMotion ?? ReducedMotionEnabledBySettings();
        _visibilityController.RequestDisappear(_visibilityAnimation, reduce);
        NotifyVisibilityStateIfChanged();
        return true;
    }

    /// <summary>
    /// Forces the hide immediately (used by host shutdown/lifecycle when deferral is not possible).
    /// </summary>
    public void ForceHideDockImmediate()
    {
        _visibilityResetByUnload = false;
        _launchDeferralPending = false;
        CloseActions();
        CancelPress();
        _visibilityController.SnapHidden(_visibilityAnimation);
        NotifyVisibilityStateIfChanged();
    }

    /// <summary>Completes any in-flight or frozen visibility transition to visible immediately.</summary>
    public void CompleteVisibilityToVisible()
    {
        _visibilityResetByUnload = false;
        _launchDeferralPending = false;
        _visibilityController.CancelToVisible();
        NotifyVisibilityStateIfChanged();
    }

    /// <summary>Cancels in-flight visibility animation and keeps the current frame (no snap/jump).</summary>
    public void CancelVisibilityAnimationKeepFrame()
    {
        _visibilityResetByUnload = false;
        _visibilityController.CancelKeepCurrentFrame();
        NotifyVisibilityStateIfChanged();
    }

    /// <summary>
    /// Visible interactive bounds for hosting/hit testing. Empty whenever input is gated
    /// (hidden, frozen partial, disappearing, or early appearance before the safe threshold).
    /// </summary>
    public IReadOnlyList<Rect> GetInteractiveBoundsForVisibility()
    {
        if (!IsVisibilityInputSafe) return [];
        var bounds = GetInteractiveBounds();
        if (!_visibilityController.IsAnimating && _visibilityController.State == DockVisibilityAnimationState.IdleVisible)
            return bounds;
        var visible = _visibilityController.CurrentVisibleBounds;
        if (visible.IsEmpty || visible.Width <= 0 || visible.Height <= 0) return [];
        var clipped = new List<Rect>(bounds.Count);
        foreach (var rect in bounds)
        {
            var intersection = Rect.Intersect(rect, visible);
            if (!intersection.IsEmpty && intersection.Width > 0.5 && intersection.Height > 0.5)
                clipped.Add(intersection);
        }
        return clipped;
    }

    /// <summary>
    /// Host-facing visible region bounds (local DIPs) for native window-region cropping.
    /// Uses actual currently painted geometry; empty when fully hidden.
    /// </summary>
    public IReadOnlyList<Rect> GetVisibilityRegionBoundsForHosting()
    {
        if (IsVisibilityFullyHidden) return [];
        if (!_visibilityController.IsAnimating && _visibilityController.State == DockVisibilityAnimationState.IdleVisible)
            return GetInteractiveBounds();
        var visible = _visibilityController.CurrentVisibleBounds;
        if (visible.IsEmpty || visible.Width <= 0 || visible.Height <= 0) return [];
        var source = GetInteractiveBounds();
        if (source.Count == 0) return [visible];
        var clipped = new List<Rect>(source.Count);
        foreach (var rect in source)
        {
            var intersection = Rect.Intersect(rect, visible);
            if (!intersection.IsEmpty && intersection.Width > 0.5 && intersection.Height > 0.5)
                clipped.Add(intersection);
        }
        return clipped.Count > 0 ? clipped : [visible];
    }

    /// <summary>
    /// Measures geometry strictly in <see cref="DockVisibilityHost"/>'s untransformed local
    /// coordinate space (never through <see cref="DockVisibilityHost"/>'s active RenderTransform)
    /// without invoking layout or motion recalculation.
    /// </summary>
    private DockVisibilityGeometrySnapshot GetVisibilityGeometrySnapshot()
    {
        var width = DockVisibilityHost.ActualWidth > 0
            ? DockVisibilityHost.ActualWidth
            : (ActualWidth > 0 ? ActualWidth : (double.IsFinite(Width) && Width > 0 ? Width : _preferredSize.Width));
        var height = DockVisibilityHost.ActualHeight > 0
            ? DockVisibilityHost.ActualHeight
            : (ActualHeight > 0 ? ActualHeight : (double.IsFinite(Height) && Height > 0 ? Height : _preferredSize.Height));
        var layout = new Rect(0, 0, Math.Max(0, width), Math.Max(0, height));
        var visible = ResolveUntransformedContentBounds(layout);
        Rect? trayBounds = null;
        if (Tray.Visibility == Visibility.Visible)
        {
            var trayWidth = Tray.ActualWidth > 0 ? Tray.ActualWidth : (double.IsFinite(Tray.Width) ? Tray.Width : 0);
            var trayHeight = Tray.ActualHeight > 0 ? Tray.ActualHeight : (double.IsFinite(Tray.Height) ? Tray.Height : 0);
            if (trayWidth > 0 && trayHeight > 0)
                trayBounds = new Rect(0, 0, trayWidth, trayHeight);
        }
        return new DockVisibilityGeometrySnapshot(layout, visible, _style)
        {
            TrayBounds = trayBounds
        };
    }

    private Rect ResolveUntransformedContentBounds(Rect layout)
    {
        Rect? union = null;
        void Add(Rect rect)
        {
            if (rect.IsEmpty || !double.IsFinite(rect.X) || !double.IsFinite(rect.Y)
                || !double.IsFinite(rect.Width) || !double.IsFinite(rect.Height)
                || rect.Width <= 0 || rect.Height <= 0)
                return;
            union = union.HasValue ? Rect.Union(union.Value, rect) : rect;
        }

        void AddCanvasElement(FrameworkElement element)
        {
            if (element.Visibility != Visibility.Visible) return;
            var left = Canvas.GetLeft(element);
            var top = Canvas.GetTop(element);
            if (!double.IsFinite(left) || !double.IsFinite(top)) return;
            var w = element.ActualWidth > 0
                ? element.ActualWidth
                : (double.IsFinite(element.Width) && element.Width > 0 ? element.Width : element.DesiredSize.Width);
            var h = element.ActualHeight > 0
                ? element.ActualHeight
                : (double.IsFinite(element.Height) && element.Height > 0 ? element.Height : element.DesiredSize.Height);
            if (w > 0 && h > 0) Add(new Rect(left, top, w, h));
        }

        if (GetLiquidDockBounds() is { } dockBounds)
            Add(dockBounds);

        AddCanvasElement(TitleHost);
        AddCanvasElement(PreviousButton);
        AddCanvasElement(NextButton);

        if (EmptyState.Visibility == Visibility.Visible)
        {
            var renderSize = EmptyState.RenderSize;
            if (renderSize.Width > 0 && renderSize.Height > 0 && DockVisibilityHost.IsAncestorOf(EmptyState))
            {
                Add(EmptyState.TransformToAncestor(DockVisibilityHost).TransformBounds(new Rect(renderSize)));
            }
            else if (EmptyState.DesiredSize.Width > 0 && EmptyState.DesiredSize.Height > 0)
            {
                var w = EmptyState.DesiredSize.Width;
                var h = EmptyState.DesiredSize.Height;
                Add(new Rect((layout.Width - w) / 2, (layout.Height - h) / 2, w, h));
            }
        }

        return union ?? layout;
    }

    private void MarkVisibilityItemHostsDirty() => _visibilityItemHostsDirty = true;

    /// <summary>
    /// Returns realized icon <c>VisibilityItemHost</c> elements in visual left-to-right order.
    /// Cached and invalidated only when realized buttons/order change so 60 Hz ticks allocate nothing.
    /// </summary>
    private IReadOnlyList<FrameworkElement> GetVisibilityItemHosts()
    {
        if (!_visibilityItemHostsDirty)
            return _visibilityItemHostsCache;

        _visibilityItemHostsCache.Clear();
        _visibilityItemIndexById.Clear();
        _visibilityItemHostOrderScratch.Clear();
        if (_buttons.Count > 0)
        {
            foreach (var (id, button) in _buttons)
            {
                var index = IndexOf(id);
                if (index < 0) continue;
                if (button.Template.FindName("VisibilityItemHost", button) is FrameworkElement host)
                    _visibilityItemHostOrderScratch.Add((index, host));
            }
            if (_visibilityItemHostOrderScratch.Count > 1)
                _visibilityItemHostOrderScratch.Sort(VisibilityItemOrderComparison);
            for (var i = 0; i < _visibilityItemHostOrderScratch.Count; i++)
            {
                var (index, host) = _visibilityItemHostOrderScratch[i];
                _visibilityItemHostsCache.Add(host);
                _visibilityItemIndexById[_games[index].Id] = i;
            }
            _visibilityItemHostOrderScratch.Clear();
        }

        _visibilityItemHostsDirty = false;
        return _visibilityItemHostsCache;
    }

    private Geometry? GetTraySheenGeometry()
    {
        var snapshot = LiquidRenderer.Snapshot;
        if (snapshot?.Contour is not { } contour || LiquidRenderer.RenderSize.Width <= 0
            || LiquidRenderer.RenderSize.Height <= 0) return null;
        var geometry = LiquidRenderer.GetSilhouette(contour);
        if (geometry is null || contour.StageWidth <= 0 || contour.StageHeight <= 0) return null;
        // Match the stage mapping, then the renderer's placement inside the tray host.
        var placement = LiquidRenderer.TransformToAncestor(TrayVisibilityHost);
        var origin = placement.Transform(new Point(0, 0));
        var x = placement.Transform(new Point(1, 0));
        var y = placement.Transform(new Point(0, 1));
        var matrix = new Matrix(LiquidRenderer.RenderSize.Width / contour.StageWidth, 0,
            0, LiquidRenderer.RenderSize.Height / contour.StageHeight, 0, 0);
        matrix.Append(new Matrix(x.X - origin.X, x.Y - origin.Y, y.X - origin.X, y.Y - origin.Y, origin.X, origin.Y));
        if (ReferenceEquals(_sheenSourceGeometry, geometry) && _sheenPlacement == matrix)
            return _positionedSheenGeometry;

        var result = geometry.Clone();
        result.Transform = new MatrixTransform(matrix);
        result.Freeze();
        _sheenSourceGeometry = geometry;
        _sheenPlacement = matrix;
        _positionedSheenGeometry = result;
        return result;
    }

    private bool ShouldSuppressTraySheen() => _highContrast || LiquidRenderer.Snapshot is null;

    private bool ReducedMotionEnabledBySettings()
        => _visibilityAnimation.RespectReducedMotion && !SystemParameters.ClientAreaAnimation;

    /// <summary>
    /// True when a dedicated launch presentation owns the scene and visibility hides must defer.
    /// </summary>
    internal bool IsLaunchPresentationActive => _auroraScene.IsInputBlocked || _launchAnimationHost.IsAnyActive;

    private void OnVisibilityControllerFrameApplied()
    {
        if (!IsVisibilityAnimating)
        {
            _sheenSourceGeometry = null;
            _positionedSheenGeometry = null;
            if (_visibilityController.State == DockVisibilityAnimationState.IdleHidden)
            {
                ResetIdleVisualState();
                if (!NeedsFrameLoop) StopLiquidFrames();
            }
            ApplyLiquidAnimationFrame();
        }
        NotifyVisibilityStateIfChanged();
    }

    private void NotifyVisibilityStateIfChanged()
    {
        var state = _visibilityController.State;
        var inputSafe = _visibilityController.IsInputSafe;
        var appearanceKind = _visibilityAnimation.AppearanceKind;
        var effectiveKind = _visibilityController.EffectiveKind;
        if (state == _lastNotifiedVisibilityState
            && inputSafe == _lastNotifiedVisibilityInputSafe
            && appearanceKind == _lastNotifiedAppearanceKind
            && effectiveKind == _lastNotifiedEffectiveKind)
            return;
        _lastNotifiedVisibilityState = state;
        _lastNotifiedVisibilityInputSafe = inputSafe;
        _lastNotifiedAppearanceKind = appearanceKind;
        _lastNotifiedEffectiveKind = effectiveKind;
        InvalidateInteractiveBounds();
        RaiseVisibilityAnimationChanged();
    }

    private void RecordNotifiedVisibilitySnapshot()
    {
        _lastNotifiedVisibilityState = _visibilityController.State;
        _lastNotifiedVisibilityInputSafe = _visibilityController.IsInputSafe;
        _lastNotifiedAppearanceKind = _visibilityAnimation.AppearanceKind;
        _lastNotifiedEffectiveKind = _visibilityController.EffectiveKind;
    }

    private void SyncVisibilityReducedMotion()
    {
        _visibilityController.SetReducedMotion(ReducedMotionEnabledBySettings());
        NotifyVisibilityStateIfChanged();
    }

    private void NotifyIfLaunchDeferralCleared()
    {
        if (!_launchDeferralPending || IsLaunchPresentationActive) return;
        _launchDeferralPending = false;
        RaiseVisibilityAnimationChanged();
    }

    private void HandleVisibilitySuspended(bool suspended)
    {
        _launchDeferralPending = false;
        _visibilityResetByUnload = false;
        if (suspended)
            _visibilityController.SnapHidden(_visibilityAnimation);
        else
            _visibilityController.SnapVisible();
        RecordNotifiedVisibilitySnapshot();
    }

    private void HandleVisibilityUnloaded()
    {
        _launchDeferralPending = false;
        _visibilityResetByUnload = true;
        _visibilityController.ResetForUnload();
        RecordNotifiedVisibilitySnapshot();
    }

    private void HandleVisibilityLoaded()
    {
        SyncVisibilityReducedMotion();
        if (_visibilityResetByUnload)
        {
            _visibilityResetByUnload = false;
            _visibilityController.SnapVisible();
            RecordNotifiedVisibilitySnapshot();
        }
    }

    private void RaiseVisibilityAnimationChanged() =>
        VisibilityAnimationChanged?.Invoke(this, EventArgs.Empty);
}
