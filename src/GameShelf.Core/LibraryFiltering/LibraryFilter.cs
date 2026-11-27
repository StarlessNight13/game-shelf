using GameShelf.Core.Catalog;

namespace GameShelf.Core.LibraryFiltering;

/// <summary>Provider choice for filtering a library by its discovery identity.</summary>
public enum LibraryProviderFilter
{
    All,
    Steam,
    Epic,
    Xbox,
    Manual
}

/// <summary>Order-preserving library filtering result and counts for the visible, unfiltered set.</summary>
public sealed record LibraryFilterResult(
    IReadOnlyList<GameEntry> Games,
    int VisibleCount,
    int MatchingCount);

/// <summary>Pure, UI-neutral title, favorite, provider, and visibility filtering.</summary>
public static class LibraryFilter
{
    /// <summary>
    /// Filters in the supplied library order. Hidden IDs are excluded before the visible count is
    /// measured; matching count is after title, favorite, and provider filters are applied.
    /// </summary>
    public static LibraryFilterResult Apply(
        IReadOnlyList<GameEntry> games,
        IReadOnlySet<string> hiddenGameIds,
        IReadOnlySet<string> favoriteGameIds,
        string? titleQuery = null,
        LibraryProviderFilter provider = LibraryProviderFilter.All,
        bool favoritesOnly = false)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(hiddenGameIds);
        ArgumentNullException.ThrowIfNull(favoriteGameIds);
        if (!Enum.IsDefined(provider)) throw new ArgumentOutOfRangeException(nameof(provider));

        var visible = games.Where(game => !hiddenGameIds.Contains(game.Id)).ToArray();
        var query = titleQuery?.Trim();
        var matching = visible.Where(game =>
            (string.IsNullOrEmpty(query) || game.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
            && (!favoritesOnly || favoriteGameIds.Contains(game.Id))
            && MatchesProvider(game, provider)).ToArray();

        return new LibraryFilterResult(matching, visible.Length, matching.Length);
    }

    private static bool MatchesProvider(GameEntry game, LibraryProviderFilter provider)
    {
        if (provider == LibraryProviderFilter.All) return true;
        var sourceId = game.Installation?.SourceId;
        return provider switch
        {
            LibraryProviderFilter.Steam => string.Equals(sourceId, "steam", StringComparison.OrdinalIgnoreCase),
            LibraryProviderFilter.Epic => string.Equals(sourceId, "epic", StringComparison.OrdinalIgnoreCase),
            LibraryProviderFilter.Xbox => string.Equals(sourceId, "xbox", StringComparison.OrdinalIgnoreCase),
            LibraryProviderFilter.Manual => string.Equals(sourceId, "manual", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }
}
