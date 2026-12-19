using System.Windows;

namespace GameShelf.App.Hosting;

/// <summary>
/// Minimal host-facing surface shared by every desktop-hosted layout view.
/// Views are adapted to this interface; their geometry and interaction are untouched.
/// </summary>
internal interface IDesktopContentView
{
    /// <summary>The hosted WPF element that becomes the child window's content.</summary>
    FrameworkElement View { get; }

    /// <summary>Preferred child-window size in DIPs.</summary>
    Size PreferredWindowSize { get; }

    /// <summary>
    /// True when the view animates its faces with render transforms instead of layout.
    /// The host consumes <see cref="InteractiveBoundsInvalidated"/> through a coalesced
    /// dispatcher update so animated region changes cannot fall behind visual frames.
    /// </summary>
    bool UsesTransformMotion { get; }

    bool IsSuspended { get; }

    /// <summary>
    /// The view's fixed design point (DIPs) that a normalized desktop anchor maps to.
    /// Shelf views leave this at the origin; Dock uses
    /// its fixed bottom-centre design point. The host positions the window so this point
    /// lands on the normalized anchor; it must not be rewritten after positioning.
    /// </summary>
    Point Anchor { get; set; }

    IReadOnlyList<Rect> GetInteractiveBounds();

    void SetSuspended(bool suspended);

    event EventHandler? InteractiveBoundsInvalidated;
}