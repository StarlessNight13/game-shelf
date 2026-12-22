using System.Reflection;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Ordered catalog/registry of Dock visibility-animation definitions. Active persisted kinds
/// appear in <see cref="AllKinds"/> in enum order. Retired or unknown persisted kinds fall
/// back safely to Unfold (or Glide if Unfold is unavailable) and report fallback usage.
///
/// Extension point for style implementations: add a concrete class deriving from
/// <see cref="DockVisibilityAnimationDefinitionBase"/> (public or internal, parameterless
/// constructor) in its own file under this namespace. The catalog discovers it from the
/// application assembly on first use.
/// </summary>
public static class DockVisibilityAnimationCatalog
{
    private sealed record Metadata(string DisplayName, string Description);

    private static readonly IReadOnlyDictionary<DockVisibilityAnimationKind, Metadata> MetadataByKind =
        new Dictionary<DockVisibilityAnimationKind, Metadata>
        {
            [DockVisibilityAnimationKind.Unfold] = new("Unfold", "The dock unfolds outward from its center with a clean clip reveal and folds back in when hiding."),
            [DockVisibilityAnimationKind.Glide] = new("Glide", "The dock slides smoothly up into place and tucks downward when hiding."),
            [DockVisibilityAnimationKind.SpringRise] = new("Spring Rise", "The dock rises with a light spring settle and drops cleanly away when hiding."),
            [DockVisibilityAnimationKind.Cascade] = new("Cascade", "Icons cascade into place and retract cohesively right to left when hiding."),
            [DockVisibilityAnimationKind.LiquidFormation] = new("Liquid Formation", "The dock forms and retracts with natural surface-tension liquid movement."),
            [DockVisibilityAnimationKind.AuroraFormation] = new("Aurora Formation", "Soft aurora light rises and converges into the dock, softening it back into light when hiding."),
            [DockVisibilityAnimationKind.CurtainReveal] = new("Curtain Reveal", "The dock reveals upward from its bottom edge and lowers smoothly when hiding."),
            [DockVisibilityAnimationKind.None] = new("None", "No visibility animation.")
        };

    private static readonly object Sync = new();
    private static IReadOnlyDictionary<DockVisibilityAnimationKind, IDockVisibilityAnimationDefinition>? _definitions;

    /// <summary>All active kinds in explicit enum/selector order.</summary>
    public static readonly IReadOnlyList<DockVisibilityAnimationKind> AllKinds =
    [
        DockVisibilityAnimationKind.Unfold,
        DockVisibilityAnimationKind.Glide,
        DockVisibilityAnimationKind.SpringRise,
        DockVisibilityAnimationKind.Cascade,
        DockVisibilityAnimationKind.LiquidFormation,
        DockVisibilityAnimationKind.AuroraFormation,
        DockVisibilityAnimationKind.CurtainReveal,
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
    /// Resolves the definition to play for a persisted kind. Retired, unimplemented or invalid
    /// kinds fall back to Unfold (or Glide if unavailable) and report <paramref name="usedFallback"/>.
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
        if (TryGet(DockVisibilityAnimationKind.Unfold, out definition))
        {
            effectiveKind = DockVisibilityAnimationKind.Unfold;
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
            : "This visibility animation is no longer available and falls back to Unfold.";
    }

    /// <summary>
    /// Explicitly registers or replaces a definition instance. Thread-safe via copy-on-write.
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
                continue;
            }
            if (!Enum.IsDefined(instance.Kind)) continue;
            definitions.TryAdd(instance.Kind, instance);
        }
        return definitions;
    }
}
