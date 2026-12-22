using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>User-facing metadata for one launch-animation kind (WPF-free).</summary>
public sealed record DockLaunchAnimationMetadata(
    DockLaunchAnimationKind Kind,
    string DisplayName,
    string Description,
    bool SupportsSpeed,
    bool SupportsIntensity,
    bool SupportsColor,
    bool LoadingDependent,
    bool SupportsAuroraLighting = false,
    bool SupportsMorphIntensity = false);

/// <summary>
/// Ordered metadata catalog, identical in order to <see cref="DockLaunchAnimationKind"/>.
/// Adding an animation = one definition class plus one entry here (and in the WPF definition
/// registry); the host, DockView and previews need no edits.
/// </summary>
public static class DockLaunchAnimationCatalog
{
    public static IReadOnlyList<DockLaunchAnimationMetadata> All { get; } =
    [
        new(DockLaunchAnimationKind.SpringBounce, "Liquid Surge",
            "Surges the cover's liquid crest upward with a damped spring and radiates a surface wave.", true, true, false, false),
        new(DockLaunchAnimationKind.Ripple, "Liquid Ripple",
            "Sends a colored liquid wave and luminous shockwave across the cover and dock surface.", true, true, true, false),
        new(DockLaunchAnimationKind.EnergyCharge, "Energy Charge",
            "A glowing energy trace orbits the cover silhouette until loading finishes.", true, true, true, true),
        new(DockLaunchAnimationKind.Spotlight, "Spotlight",
            "Dims surrounding covers, lifts the crest and highlights the launched cover silhouette.", true, true, true, false),
        new(DockLaunchAnimationKind.Shimmer, "Shimmer",
            "A crisp diagonal light sweep glides across the cover silhouette.", true, true, true, false),
        new(DockLaunchAnimationKind.None, "None",
            "No launch animation.", false, false, false, false),
        new(DockLaunchAnimationKind.AuroraLiquidMorph, "Aurora — Liquid Morph",
            "The dock liquefies and melts into flowing RGB ambient light.", true, false, false, true,
            SupportsAuroraLighting: true, SupportsMorphIntensity: true),
        new(DockLaunchAnimationKind.AuroraDissolve, "Aurora — Dissolve",
            "The dock fades downward as flowing RGB ambient light rises above the taskbar.", true, false, false, true,
            SupportsAuroraLighting: true)
    ];

    public static DockLaunchAnimationMetadata Get(DockLaunchAnimationKind kind) =>
        All.FirstOrDefault(m => m.Kind == kind)
        ?? throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown launch animation kind.");

    /// <summary>Throws when the catalog does not cover every enum value exactly once, in order.</summary>
    public static void ValidateComplete()
    {
        var kinds = Enum.GetValues<DockLaunchAnimationKind>();
        if (All.Count != kinds.Length)
            throw new InvalidOperationException("Launch animation catalog must cover every kind.");
        for (var i = 0; i < kinds.Length; i++)
            if (All[i].Kind != kinds[i])
                throw new InvalidOperationException($"Launch animation catalog entry {i} must be {kinds[i]}.");
    }
}
