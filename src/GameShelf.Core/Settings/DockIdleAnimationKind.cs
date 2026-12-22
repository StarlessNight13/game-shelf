namespace GameShelf.Core.Settings;

/// <summary>
/// Dock idle-animation choice while visible and not actively transitioning.
/// Explicit values are persisted in settings; do not renumber.
/// </summary>
public enum DockIdleAnimationKind
{
    None = 0,
    Liquid = 1,
    SurfaceSheen = 2,
    Ripples = 3,
    BreathingTide = 4
}
