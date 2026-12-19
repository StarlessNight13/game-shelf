using System.Windows;
using GameShelf.App.Views;

namespace GameShelf.App.Hosting;

/// <summary>
/// Adapter that exposes a <see cref="DockView"/> to the desktop host without changing its
/// geometry, motion or event contract. The view reports only the stable tray/activation
/// band from <see cref="GetInteractiveBounds"/>; transparent magnified reserve gutters
/// stay outside the native input region.
/// </summary>
internal sealed class DockDesktopContentView : IDesktopContentView, IDisposable
{
    private readonly DockView _view;
    private bool _disposed;

    public DockDesktopContentView(DockView view)
    {
        _view = view;
        _view.InteractiveBoundsInvalidated += ForwardInteractiveBoundsInvalidated;
    }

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

    private void ForwardInteractiveBoundsInvalidated(object? sender, EventArgs e) =>
        InteractiveBoundsInvalidated?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _view.InteractiveBoundsInvalidated -= ForwardInteractiveBoundsInvalidated;
    }
}
