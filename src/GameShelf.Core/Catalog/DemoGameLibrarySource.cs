namespace GameShelf.Core.Catalog;

/// <summary>
/// Local sample data for visual development. This does not scan or launch games.
/// </summary>
public sealed class DemoGameLibrarySource : IGameLibrarySource
{
    public string SourceId => "demo";

    public Task<IReadOnlyList<GameEntry>> ScanAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<GameEntry> games =
        [
            new("demo-01", "HOLLOW KNIGHT", "STEAM", "#384F63", IsDemo: true),
            new("demo-02", "CELESTE", "STEAM", "#754B67", IsDemo: true),
            new("demo-03", "CONTROL", "EPIC", "#7B343B", IsDemo: true),
            new("demo-04", "HADES", "STEAM", "#8E583A", IsDemo: true),
            new("demo-05", "PORTAL 2", "STEAM", "#46716C", IsDemo: true),
            new("demo-06", "STARDEW VALLEY", "STEAM", "#496B43", IsDemo: true),
            new("demo-07", "DISCO ELYSIUM", "STEAM", "#564C7B", IsDemo: true),
            new("demo-08", "NO MAN'S SKY", "XBOX", "#465F82", IsDemo: true),
        ];
        return Task.FromResult(games);
    }
}
