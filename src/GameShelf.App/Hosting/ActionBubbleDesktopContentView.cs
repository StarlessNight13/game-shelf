using System.Windows;
using GameShelf.App.Views;

namespace GameShelf.App.Hosting;

/// <summary>Adapter that exposes an <see cref="ActionBubbleView"/> to the desktop host without changing the view.</summary>
internal sealed class ActionBubbleDesktopContentView : IDesktopContentView
{
    private readonly ActionBubbleView _view;

    public ActionBubbleDesktopContentView(ActionBubbleView view)
    {
        _view = view;
        _view.InteractiveBoundsInvalidated += (_, _) => InteractiveBoundsInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public FrameworkElement View => _view;

    public Size PreferredWindowSize => _view.PreferredWindowSize;

    public bool IsSuspended => _view.IsSuspended;

    public Point Anchor { get => _view.Anchor; set => _view.Anchor = value; }

    public IReadOnlyList<Rect> GetInteractiveBounds() => _view.GetInteractiveBounds();

    public void SetSuspended(bool suspended) => _view.SetSuspended(suspended);

    public event EventHandler? InteractiveBoundsInvalidated;
}