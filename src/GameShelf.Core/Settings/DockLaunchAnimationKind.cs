namespace GameShelf.Core.Settings;

/// <summary>
/// Dock launch-animation choice. The explicit values are persisted in settings and
/// their order is the user-facing selector order; do not renumber.
/// </summary>
public enum DockLaunchAnimationKind
{
    SpringBounce = 0,
    Pulse = 1,
    Ripple = 2,
    LiftAndGlow = 3,
    EnergyCharge = 4,
    Ignition = 5,
    Spotlight = 6,
    GhostTrail = 7,
    ElasticPop = 8,
    ProgressOrbit = 9,
    Shimmer = 10,
    None = 11,
    AuroraLiquidMorph = 12,
    AuroraDissolve = 13
}
