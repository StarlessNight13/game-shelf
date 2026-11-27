using GameShelf.Core.Catalog;
using GameShelf.Core.LibraryFiltering;

static GameEntry Game(string id, string title, string? source) => new(
    id, title, "test", "#000000", Installation: source is null ? null
        : new GameInstallation(source, id, ".", InstallationState.Installed));

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var games = new[]
{
    Game("s1", "Alpha Quest", "steam"),
    Game("e1", "ALPHA Other", "epic"),
    Game("x1", "Beta", "xbox"),
    Game("m1", "Alpha Manual", "manual"),
    Game("none", "Alpha Unknown", null),
    Game("s2", "Hidden Alpha", "steam")
};
var hidden = new HashSet<string>(StringComparer.Ordinal) { "s2" };
var favorites = new HashSet<string>(StringComparer.Ordinal) { "e1", "m1", "x1" };

var combined = LibraryFilter.Apply(games, hidden, favorites, "alpha", LibraryProviderFilter.Epic, favoritesOnly: true);
Check(combined.VisibleCount == 5 && combined.MatchingCount == 1 && combined.Games[0].Id == "e1",
    "Combined title/favorite/provider filtering or hidden exclusion failed.");

var all = LibraryFilter.Apply(games, hidden, favorites);
Check(all.VisibleCount == 5 && all.MatchingCount == 5
    && all.Games.Select(game => game.Id).SequenceEqual(new[] { "s1", "e1", "x1", "m1", "none" }),
    "Visible count or stable supplied order failed.");

foreach (var (filter, id) in new[]
{
    (LibraryProviderFilter.Steam, "s1"), (LibraryProviderFilter.Epic, "e1"),
    (LibraryProviderFilter.Xbox, "x1"), (LibraryProviderFilter.Manual, "m1")
})
{
    var result = LibraryFilter.Apply(games, hidden, favorites, provider: filter);
    Check(result.Games.Count == 1 && result.Games[0].Id == id, $"Provider identity mapping failed for {filter}.");
}

var empty = LibraryFilter.Apply(games, hidden, favorites, "no title matches");
Check(empty.VisibleCount == 5 && empty.MatchingCount == 0 && empty.Games.Count == 0,
    "Empty results must retain the visible total.");

Console.WriteLine("Filtering smoke checks passed.");
