using System.Windows;
using GameShelf.App.Views;

namespace GameShelf.App.Hosting;

/// <summary>Adapter that exposes a <see cref="ShelfView"/> to the desktop host without changing the view.</summary>
internal sealed class ShelfDesktopContentView : IDesktopContentView, IDisposable
{
    private readonly ShelfView _view;
    private bool _disposed;

    public ShelfDesktopContentView(ShelfView view)
    {
        _view = view;
        // Shelf views have a fixed Height; top alignment keeps the 8-DIP drawing gutter below the row.
        _view.VerticalAlignment = VerticalAlignment.Top;
        _view.InteractiveBoundsInvalidated += ForwardInteractiveBoundsInvalidated;
    }

    public FrameworkElement View => _view;

    // At least the original 1040 * ItemScale, widened to fit an expanded cover; Height plus the 8-DIP drawing gutter.
    public Size PreferredWindowSize => new(_view.PreferredWidth, _view.Height + 8);

    public bool UsesTransformMotion => false;

    public bool IsSuspended => _view.IsSuspended;

    public Point Anchor { get => new(0, 0); set { } }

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
