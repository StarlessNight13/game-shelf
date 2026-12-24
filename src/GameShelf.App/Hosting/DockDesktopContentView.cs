using System.Windows;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Views;
using GameShelf.Core.Settings;

namespace GameShelf.App.Hosting;

/// <summary>
/// Adapter that exposes a <see cref="DockView"/> to the desktop host without changing its
/// geometry, motion or event contract. The view reports only the stable tray/activation
/// band from <see cref="GetInteractiveBounds"/>; transparent magnified reserve gutters
/// stay outside the native input region.
/// </summary>
internal sealed class DockDesktopContentView : IDesktopContentView, IDockVisibilityAnimationHost, IDisposable
{
    private readonly DockView _view;
    private bool _disposed;

    public DockDesktopContentView(DockView view)
    {
        _view = view;
        _view.InteractiveBoundsInvalidated += ForwardInteractiveBoundsInvalidated;
        _view.VisibilityAnimationChanged += ForwardVisibilityStateChanged;
        _view.IdleAnimationApplied += ForwardIdleAnimationChanged;
    }

    /// <summary>Whether there is idle motion worth pausing while the Dock cannot be seen.</summary>
    public bool HasIdleAnimation => _view.IdleAnimation != DockIdleAnimationKind.None;

    public void SetIdleMotionPaused(bool paused) => _view.SetIdleMotionPaused(paused);

    public event EventHandler? IdleAnimationChanged;

    public FrameworkElement View => _view;

    public Size PreferredWindowSize => _view.PreferredWindowSize;

    public bool UsesTransformMotion => true;

    public bool IsSuspended => _view.IsSuspended;

    // Dock placement uses its fixed bottom-centre work-area placement, never a draggable anchor.
    public Point Anchor { get => _view.Anchor; set { } }

    /// <summary>
    /// DIP work-area width published by the host before it reads
    /// <see cref="PreferredWindowSize"/>; assignment is skipped when unchanged.
    /// </summary>
    public double AvailableWidth
    {
        get => _view.AvailableWidth;
        set
        {
            if (_view.AvailableWidth.Equals(value)) return;
            _view.AvailableWidth = value;
        }
    }

    public IReadOnlyList<Rect> GetInteractiveBounds() => _view.GetInteractiveBounds();

    public void SetSuspended(bool suspended) => _view.SetSuspended(suspended);

    public event EventHandler? InteractiveBoundsInvalidated;

    // Visibility transitions belong to the renderer; the host only gates native input/region.
    // Settings flow into the view's VisibilityAnimation spec directly (MainWindow), so the
    // adapter has no settings surface of its own.

    public bool IsVisibilityAnimationActive => _view.IsVisibilityAnimating;

    /// <summary>
    /// Input returns only when the dock is present, settled visible (not IdleIntermediate or
    /// animating), and visible to hit testing. Consumes DockView's existing visibility state.
    /// </summary>
    public bool IsVisibilityInputReady =>
        _view.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible;

    /// <summary>
    /// Conservative host input gate consuming DockView.IsVisibilityInputSafe and its
    /// VisibilityAnimationChanged notifications. Native desktop input is released early only
    /// for Glide's verified 0.90 tail (EaseOutCubic ~0.999, under 0.2 DIP residual travel, no
    /// secondary layers, inside the host's 8-DIP padding). Other definitions may report
    /// foundation IsVisibilityInputSafe under 1 but remain blocked until IdleVisible.
    /// </summary>
    public bool IsVisibilityInputSafe
    {
        get
        {
            if (_disposed || !_view.IsVisibilityInputSafe) return false;
            var state = _view.VisibilityAnimationState;
            if (state == DockVisibilityAnimationState.IdleVisible) return true;
            return state == DockVisibilityAnimationState.AnimatingAppear
                && _view.VisibilityAnimation.AppearanceKind == DockVisibilityAnimationKind.Glide;
        }
    }

    /// <summary>
    /// A live Settings preview passes through hidden frames before bringing the Dock back. That is not a
    /// host hide: hiding the window here would leave nothing to show it again when the preview ends.
    /// </summary>
    public bool IsVisibilityFullyHidden => _view.IsVisibilityFullyHidden && !_view.IsAnimationPreviewPlaying;

    public event EventHandler? VisibilityStateChanged;

    public void BeginAppearance(bool initialAttach)
    {
        _view.CancelAnimationPreview();
        if (initialAttach) _view.PrepareForShow();
        _view.RequestShowDock();
    }

    /// <summary>Returns false while a launch presentation owns the scene and defers the hide.</summary>
    public bool BeginDisappearance()
    {
        _view.CancelAnimationPreview();
        return _view.RequestHideDock();
    }

    public void PrepareHidden()
    {
        _view.CancelAnimationPreview();
        _view.PrepareForShow();
    }

    /// <summary>Host adapter path for an immediate settled visible frame (never hidden bounds).</summary>
    public void ShowImmediately() => _view.CompleteVisibilityToVisible();

    private void ForwardInteractiveBoundsInvalidated(object? sender, EventArgs e) =>
        InteractiveBoundsInvalidated?.Invoke(this, EventArgs.Empty);

    private void ForwardVisibilityStateChanged(object? sender, EventArgs e) =>
        VisibilityStateChanged?.Invoke(this, EventArgs.Empty);

    private void ForwardIdleAnimationChanged(object? sender, EventArgs e) =>
        IdleAnimationChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _view.InteractiveBoundsInvalidated -= ForwardInteractiveBoundsInvalidated;
        _view.VisibilityAnimationChanged -= ForwardVisibilityStateChanged;
        _view.IdleAnimationApplied -= ForwardIdleAnimationChanged;
    }
}
