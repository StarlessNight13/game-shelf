namespace GameShelf.Core.Catalog;

public enum LibraryIssueSeverity { Information, Warning, Error }
public sealed record LibraryIssue(string Code, string Message, LibraryIssueSeverity Severity = LibraryIssueSeverity.Warning);
public sealed record GameLibrarySourceResult(IReadOnlyList<GameEntry> Games, IReadOnlyList<LibraryIssue> Issues);
public sealed record LibraryProviderReport(string SourceId, int GameCount, IReadOnlyList<LibraryIssue> Issues);
public sealed record GameLibrarySnapshot(IReadOnlyList<GameEntry> Games, IReadOnlyList<LibraryProviderReport> Providers);

/// <summary>Schedules providers away from the caller's UI thread and isolates failures.</summary>
public sealed class GameLibraryCatalog
{
    private readonly IGameLibrarySource[] _sources;

    public GameLibraryCatalog(IEnumerable<IGameLibrarySource> sources)
    {
        _sources = sources.ToArray();
        if (_sources.Select(s => s.SourceId).Distinct(StringComparer.Ordinal).Count() != _sources.Length)
            throw new ArgumentException("Library source IDs must be unique.", nameof(sources));
    }

    public async Task<GameLibrarySnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var results = await Task.WhenAll(_sources.Select(source => Task.Run(async () =>
        {
            try
            {
                return await source.ScanWithDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                // Do not expose exception text containing local paths or provider data.
                return new GameLibrarySourceResult([], [new("provider-failed",
                    "This source could not be read. Other sources are still available.", LibraryIssueSeverity.Error)]);
            }
        }, cancellationToken))).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        // Only exact provider-qualified IDs merge. Titles and cross-platform editions never do.
        var games = results.SelectMany(r => r.Games)
            .GroupBy(g => g.Id, StringComparer.Ordinal)
            .Select(group => group.OrderBy(g => g.Installation?.State ?? InstallationState.Installed)
                .ThenBy(g => g.Title, StringComparer.Ordinal)
                .ThenBy(g => g.Installation?.InstallDirectory, StringComparer.OrdinalIgnoreCase).First())
            .OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Id, StringComparer.Ordinal).ToArray();
        var reports = _sources.Select((s, i) => new LibraryProviderReport(s.SourceId,
            results[i].Games.Select(g => g.Id).Distinct(StringComparer.Ordinal).Count(), results[i].Issues)).ToArray();
        return new(games, reports);
    }
}
