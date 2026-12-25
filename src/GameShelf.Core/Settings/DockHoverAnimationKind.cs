namespace GameShelf.Core.Settings;

/// <summary>
/// How the Dock reacts when a cover is hovered or focused.
/// Explicit values are persisted in settings; do not renumber.
/// </summary>
public enum DockHoverAnimationKind
{
    LiquidSwell = 0,
    Tidal = 1,
    Ripple = 2,
    Accordion = 3,
    Jelly = 4,
    SpotlightSweep = 5,
    None = 6
}
