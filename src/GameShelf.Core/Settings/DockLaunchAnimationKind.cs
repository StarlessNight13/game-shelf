namespace GameShelf.Core.Settings;

/// <summary>
/// Dock launch-animation choice. Explicit values are persisted in settings and
/// their order is the user-facing selector order; do not renumber.
/// Retired numeric values (1, 3, 5, 7, 8, 9) migrate to <see cref="SpringBounce"/> on load.
/// </summary>
public enum DockLaunchAnimationKind
{
    SpringBounce = 0,
    Ripple = 2,
    EnergyCharge = 4,
    Spotlight = 6,
    Shimmer = 10,
    None = 11,
    AuroraLiquidMorph = 12,
    AuroraDissolve = 13
}
