namespace GameShelf.Core.Catalog;

/// <summary>
/// A discoverer of inert game entries, with optional per-scan diagnostics.
/// </summary>
public interface IGameLibrarySource
{
    string SourceId { get; }

    Task<IReadOnlyList<GameEntry>> ScanAsync(CancellationToken cancellationToken = default);

    async Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
        => new(await ScanAsync(cancellationToken).ConfigureAwait(false), []);
}
