namespace GameShelf.Core.Catalog;

/// <summary>
/// A discoverer of game entries. Concrete platform adapters belong in Phase 3.
/// </summary>
public interface IGameLibrarySource
{
    string SourceId { get; }

    Task<IReadOnlyList<GameEntry>> ScanAsync(CancellationToken cancellationToken = default);
}
