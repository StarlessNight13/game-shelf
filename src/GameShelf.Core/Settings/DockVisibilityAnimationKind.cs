namespace GameShelf.Core.Settings;

/// <summary>
/// Dock visibility-animation choice. Explicit values are persisted in settings
/// and define the selector order; do not renumber surviving values.
/// Retired values (MagneticAssembly = 4, Bloom = 7, GlassFormation = 9,
/// Materialize = 10, Wave = 11) are migrated on load.
/// </summary>
public enum DockVisibilityAnimationKind
{
    Unfold = 0,
    Glide = 1,
    SpringRise = 2,
    Cascade = 3,
    LiquidFormation = 5,
    AuroraFormation = 6,
    CurtainReveal = 8,
    None = 12
}
