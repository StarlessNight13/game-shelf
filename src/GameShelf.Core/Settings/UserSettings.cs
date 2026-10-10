using GameShelf.Core.Catalog;

namespace GameShelf.Core.Settings;

/// <summary>Preferences only; never supplies launch commands, credentials or artwork URLs.</summary>
public sealed record UserSettings
{
    public int Version { get; init; } = 1;
    public bool InstalledLibrary { get; init; }
    public bool DesktopMode { get; init; }
    public string? MonitorDevice { get; init; }
    public double HorizontalPosition { get; init; } = 0.5;
    public double BottomOffset { get; init; } = 12;
    public bool LaunchAtLogon { get; init; }
    public string[] GameOrder { get; init; } = [];
    public string[] HiddenGames { get; init; } = [];

    public void Validate()
    {
        if (Version != 1 || !double.IsFinite(HorizontalPosition) || HorizontalPosition is < 0 or > 1
            || !double.IsFinite(BottomOffset) || BottomOffset is < 0 or > 200
            || MonitorDevice is { Length: > 128 } || MonitorDevice?.Any(char.IsControl) == true)
            throw new InvalidDataException("Unsupported settings values.");
        foreach (var ids in new[] { GameOrder, HiddenGames })
            if (ids is null || ids.Length > 10000 || ids.Any(id => string.IsNullOrWhiteSpace(id)
                || id.Length > 256 || id.Any(char.IsControl)) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                throw new InvalidDataException("Invalid game preferences.");
    }

    public IReadOnlyList<GameEntry> Project(IReadOnlyList<GameEntry> games)
    {
        var positions = GameOrder.Select((id, index) => (id, index)).ToDictionary(item => item.id, item => item.index, StringComparer.Ordinal);
        var hidden = HiddenGames.ToHashSet(StringComparer.Ordinal);
        // Stable ordering preserves the catalog order for newly discovered entries.
        return games.Where(game => !hidden.Contains(game.Id))
            .OrderBy(game => positions.GetValueOrDefault(game.Id, int.MaxValue)).ToArray();
    }
}
