using GameShelf.Core.Catalog;

namespace GameShelf.Core.Settings;

/// <summary>Preferences only; never supplies launch commands, credentials or artwork URLs.</summary>
public sealed record UserSettings
{
    public const double MinimumShelfItemScale = 0.5;
    public const double MaximumShelfItemScale = 1.5;
    public int Version { get; init; } = 1;
    public bool InstalledLibrary { get; init; }
    public bool DesktopMode { get; init; } = true;
    public bool EnableShelfDragging { get; init; }
    public bool AutomaticArtwork { get; init; } = true;
    public string? MonitorDevice { get; init; }
    public double HorizontalPosition { get; init; } = 0.5;
    public double BottomOffset { get; init; } = 12;
    public double ShelfItemScale { get; init; } = 1;
    public LayoutMode Layout { get; init; } = LayoutMode.Shelf;
    public BubbleAppearance BubbleAppearance { get; init; } = BubbleAppearance.Circle;
    public double BubbleHorizontalPosition { get; init; } = 1;
    public double BubbleVerticalPosition { get; init; } = 0;
    public bool LaunchAtLogon { get; init; }
    public string[] GameOrder { get; init; } = [];
    public string[] HiddenGames { get; init; } = [];
    public Dictionary<string, GameMetadata> Metadata { get; init; } = new(StringComparer.Ordinal);

    public void Validate()
    {
        if (Version != 1 || !Enum.IsDefined(Layout) || !Enum.IsDefined(BubbleAppearance)
            || !double.IsFinite(HorizontalPosition) || HorizontalPosition is < 0 or > 1
            || !double.IsFinite(BottomOffset) || BottomOffset is < 0 or > 200
            || !double.IsFinite(ShelfItemScale) || ShelfItemScale is < MinimumShelfItemScale or > MaximumShelfItemScale
            || !double.IsFinite(BubbleHorizontalPosition) || BubbleHorizontalPosition is < 0 or > 1
            || !double.IsFinite(BubbleVerticalPosition) || BubbleVerticalPosition is < 0 or > 1
            || MonitorDevice is { Length: > 128 } || MonitorDevice?.Any(char.IsControl) == true)
            throw new InvalidDataException("Unsupported settings values.");
        foreach (var ids in new[] { GameOrder, HiddenGames })
            if (ids is null || ids.Length > 10000 || ids.Any(id => string.IsNullOrWhiteSpace(id)
                || id.Length > 256 || id.Any(char.IsControl)) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                throw new InvalidDataException("Invalid game preferences.");
        if (Metadata is null || Metadata.Count > 10000)
            throw new InvalidDataException("Invalid metadata preferences.");
        foreach (var (id, metadata) in Metadata)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || id.Any(char.IsControl) || metadata is null)
                throw new InvalidDataException("Invalid metadata preferences.");
            metadata.Validate();
        }
    }

    public GameEntry ApplyMetadata(GameEntry game) => Metadata.TryGetValue(game.Id, out var metadata)
        ? game with { Title = metadata.Title } : game;

    public IReadOnlyList<GameEntry> Project(IReadOnlyList<GameEntry> games)
    {
        var positions = GameOrder.Select((id, index) => (id, index)).ToDictionary(item => item.id, item => item.index, StringComparer.Ordinal);
        var hidden = HiddenGames.ToHashSet(StringComparer.Ordinal);
        // Stable ordering preserves the catalog order for newly discovered entries.
        return games.Where(game => !hidden.Contains(game.Id))
            .OrderBy(game => positions.GetValueOrDefault(game.Id, int.MaxValue)).Select(ApplyMetadata).ToArray();
    }
}
