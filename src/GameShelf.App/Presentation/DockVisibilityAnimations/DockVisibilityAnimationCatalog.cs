using System.Reflection;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Ordered catalog/registry of Dock visibility-animation definitions. All persisted kinds
/// appear in <see cref="AllKinds"/> in enum order; only kinds with a concrete definition are
/// reported as implemented. Unimplemented kinds fall back safely to Glide at runtime and are
/// reported as unavailable by the Settings preview instead of pretending to animate.
///
/// Extension point for style implementations: add a concrete class deriving from
/// <see cref="DockVisibilityAnimationDefinitionBase"/> (public or internal, parameterless
/// constructor) in its own file under this namespace. The catalog discovers it from the
/// application assembly on first use; implementers must not edit the catalog, controller or host.
/// Explicit <see cref="Register"/> is also available for tests and dynamic overrides.
/// </summary>
public static class DockVisibilityAnimationCatalog
{
    private sealed record Metadata(string DisplayName, string Description);

    private static readonly IReadOnlyDictionary<DockVisibilityAnimationKind, Metadata> MetadataByKind =
        new Dictionary<DockVisibilityAnimationKind, Metadata>
        {
            [DockVisibilityAnimationKind.Unfold] = new("Unfold", "The dock reveals from its center with a clip and fade."),
            [DockVisibilityAnimationKind.Glide] = new("Glide", "The dock slides up into place and fades in."),
            [DockVisibilityAnimationKind.SpringRise] = new("Spring Rise", "The dock rises with a light spring settle."),
            [DockVisibilityAnimationKind.Cascade] = new("Cascade", "Icons appear in a quick staggered sequence."),
            [DockVisibilityAnimationKind.MagneticAssembly] = new("Magnetic Assembly", "Icons drift into place and settle together."),
            [DockVisibilityAnimationKind.LiquidFormation] = new("Liquid Formation", "The dock forms with a soft fluid ease."),
            [DockVisibilityAnimationKind.AuroraFormation] = new("Aurora Formation", "The dock appears with a soft aurora-style reveal."),
            [DockVisibilityAnimationKind.Bloom] = new("Bloom", "The dock gently blooms into place."),
            [DockVisibilityAnimationKind.CurtainReveal] = new("Curtain Reveal", "The dock reveals from center outward."),
            [DockVisibilityAnimationKind.GlassFormation] = new("Glass Formation", "The dock fades in as a glass-like surface."),
            [DockVisibilityAnimationKind.Materialize] = new("Materialize", "The dock materializes with a subtle scale and fade."),
            [DockVisibilityAnimationKind.Wave] = new("Wave", "Icons rise in a small wave."),
            [DockVisibilityAnimationKind.None] = new("None", "No visibility animation.")
        };

    private static readonly object Sync = new();
    private static IReadOnlyDictionary<DockVisibilityAnimationKind, IDockVisibilityAnimationDefinition>? _definitions;

    /// <summary>All persisted kinds in explicit enum/selector order.</summary>
    public static readonly IReadOnlyList<DockVisibilityAnimationKind> AllKinds =
    [
        DockVisibilityAnimationKind.Unfold,
        DockVisibilityAnimationKind.Glide,
        DockVisibilityAnimationKind.SpringRise,
        DockVisibilityAnimationKind.Cascade,
        DockVisibilityAnimationKind.MagneticAssembly,
        DockVisibilityAnimationKind.LiquidFormation,
        DockVisibilityAnimationKind.AuroraFormation,
        DockVisibilityAnimationKind.Bloom,
        DockVisibilityAnimationKind.CurtainReveal,
        DockVisibilityAnimationKind.GlassFormation,
        DockVisibilityAnimationKind.Materialize,
        DockVisibilityAnimationKind.Wave,
        DockVisibilityAnimationKind.None
    ];

    /// <summary>Implemented kinds in selector order.</summary>
    public static IReadOnlyList<DockVisibilityAnimationKind> ImplementedKinds
    {
        get
        {
            var definitions = Definitions;
            var result = new List<DockVisibilityAnimationKind>(definitions.Count);
            foreach (var kind in AllKinds)
                if (definitions.ContainsKey(kind)) result.Add(kind);
            return result;
        }
    }

    private static IReadOnlyDictionary<DockVisibilityAnimationKind, IDockVisibilityAnimationDefinition> Definitions
    {
        get
        {
            var definitions = Volatile.Read(ref _definitions);
            if (definitions is not null) return definitions;
            lock (Sync)
            {
                definitions = _definitions;
                if (definitions is null)
                {
                    definitions = DiscoverDefinitions();
                    Volatile.Write(ref _definitions, definitions);
                }
                return definitions;
            }
        }
    }

    public static bool IsImplemented(DockVisibilityAnimationKind kind) =>
        Enum.IsDefined(kind) && Definitions.ContainsKey(kind);

    public static bool TryGet(DockVisibilityAnimationKind kind, out IDockVisibilityAnimationDefinition definition)
    {
        if (Enum.IsDefined(kind) && Definitions.TryGetValue(kind, out var found))
        {
            definition = found;
            return true;
        }
        definition = null!;
        return false;
    }

    /// <summary>
    /// Resolves the definition to play for a persisted kind. Unimplemented or invalid kinds fall
    /// back to the implemented Glide definition and report <paramref name="usedFallback"/>.
    /// </summary>
    public static IDockVisibilityAnimationDefinition Resolve(
        DockVisibilityAnimationKind kind,
        out DockVisibilityAnimationKind effectiveKind,
        out bool usedFallback)
    {
        var defined = Enum.IsDefined(kind);
        if (defined && TryGet(kind, out var definition))
        {
            effectiveKind = kind;
            usedFallback = false;
            return definition;
        }

        usedFallback = true;
        if (!defined && TryGet(DockVisibilityAnimationSpec.Default.AppearanceKind, out definition))
        {
            effectiveKind = DockVisibilityAnimationSpec.Default.AppearanceKind;
            return definition;
        }
        if (TryGet(DockVisibilityAnimationKind.Glide, out definition))
        {
            effectiveKind = DockVisibilityAnimationKind.Glide;
            return definition;
        }
        if (TryGet(DockVisibilityAnimationKind.None, out definition))
        {
            effectiveKind = DockVisibilityAnimationKind.None;
            return definition;
        }
        // Last-resort safety: the built-in no-op definition is pure and always constructible.
        effectiveKind = DockVisibilityAnimationKind.None;
        return DockVisibilityAnimationDefinitions.None;
    }

    public static IDockVisibilityAnimationDefinition GetOrFallback(DockVisibilityAnimationKind kind) =>
        Resolve(kind, out _, out _);

    public static string DisplayName(DockVisibilityAnimationKind kind)
    {
        if (TryGet(kind, out var definition) && !string.IsNullOrWhiteSpace(definition.DisplayName))
            return definition.DisplayName;
        return MetadataByKind.TryGetValue(kind, out var metadata) ? metadata.DisplayName : kind.ToString();
    }

    public static string DescriptionFor(DockVisibilityAnimationKind kind)
    {
        if (TryGet(kind, out var definition) && !string.IsNullOrWhiteSpace(definition.Description))
            return definition.Description;
        return MetadataByKind.TryGetValue(kind, out var metadata)
            ? metadata.Description
            : "This visibility animation is not implemented yet and falls back to Glide.";
    }

    /// <summary>
    /// Explicitly registers or replaces a definition instance. Thread-safe via copy-on-write.
    /// Intended for tests and for callers that construct definitions with non-default state;
    /// normal styles in this assembly are discovered automatically without calling this.
    /// </summary>
    public static void Register(IDockVisibilityAnimationDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!Enum.IsDefined(definition.Kind))
            throw new ArgumentOutOfRangeException(nameof(definition), "Unknown visibility animation kind.");
        lock (Sync)
        {
            var current = _definitions ?? DiscoverDefinitions();
            var next = new Dictionary<DockVisibilityAnimationKind, IDockVisibilityAnimationDefinition>(current)
            {
                [definition.Kind] = definition
            };
            Volatile.Write(ref _definitions, next);
        }
    }

    /// <summary>Resets any test overrides and re-discovers assembly definitions on next access.</summary>
    internal static void ResetForTesting()
    {
        lock (Sync)
        {
            Volatile.Write(ref _definitions, null);
        }
    }

    private static Dictionary<DockVisibilityAnimationKind, IDockVisibilityAnimationDefinition> DiscoverDefinitions()
    {
        var definitions = new Dictionary<DockVisibilityAnimationKind, IDockVisibilityAnimationDefinition>();
        Type[] types;
        try
        {
            types = typeof(DockVisibilityAnimationCatalog).Assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            types = exception.Types.Where(type => type is not null).ToArray()!;
        }

        foreach (var type in types
                     .Where(type => type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false }
                         && typeof(DockVisibilityAnimationDefinitionBase).IsAssignableFrom(type)
                         && type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                             binder: null, Type.EmptyTypes, modifiers: null) is not null)
                     .OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            DockVisibilityAnimationDefinitionBase instance;
            try
            {
                if (Activator.CreateInstance(type, nonPublic: true) is not DockVisibilityAnimationDefinitionBase created)
                    continue;
                instance = created;
            }
            catch
            {
                // A broken optional style must not take the catalog/live dock down; skip it.
                continue;
            }
            if (!Enum.IsDefined(instance.Kind)) continue;
            // Deterministic first registration wins; explicit Register can override afterwards.
            definitions.TryAdd(instance.Kind, instance);
        }
        return definitions;
    }
}
