namespace GameShelf.Core.Settings;

/// <summary>
/// Dock visibility-animation choice. Explicit values are persisted in settings
/// and define the selector order; do not renumber.
/// </summary>
public enum DockVisibilityAnimationKind
{
    Unfold = 0,
    Glide = 1,
    SpringRise = 2,
    Cascade = 3,
    MagneticAssembly = 4,
    LiquidFormation = 5,
    AuroraFormation = 6,
    Bloom = 7,
    CurtainReveal = 8,
    GlassFormation = 9,
    Materialize = 10,
    Wave = 11,
    None = 12
}
