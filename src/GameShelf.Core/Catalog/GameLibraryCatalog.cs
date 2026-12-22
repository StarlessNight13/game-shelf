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
        var results = await Task.WhenAll(Scan(cancellationToken)).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return Merge(results);
    }

    /// <summary>
    /// Like <see cref="RefreshAsync(CancellationToken)"/>, but when a source is still running after
    /// <paramref name="partialAfter"/>, <paramref name="partial"/> first receives the finished sources, at most once.
    /// It never receives an empty library: until a finished source has games the wait continues.
    /// It is called on the caller's synchronization context.
    /// </summary>
    public async Task<GameLibrarySnapshot> RefreshAsync(TimeSpan partialAfter, Action<GameLibrarySnapshot> partial,
        CancellationToken cancellationToken = default)
    {
        var scans = Scan(cancellationToken);
        var all = Task.WhenAll(scans);
        await Task.WhenAny(all, Task.Delay(partialAfter, cancellationToken));
        while (!all.IsCompleted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Taken before reading the results, so a source finishing in between is not waited for.
            var running = scans.Where(scan => !scan.IsCompleted).ToArray();
            var finished = Merge(scans.Select(scan => scan.IsCompletedSuccessfully ? scan.Result : null).ToArray());
            if (finished.Games.Count > 0)
            {
                partial(finished);
                break;
            }
            if (running.Length == 0) break;
            await Task.WhenAny(running);
        }
        var results = await all;
        cancellationToken.ThrowIfCancellationRequested();
        return Merge(results);
    }

    private Task<GameLibrarySourceResult>[] Scan(CancellationToken cancellationToken) =>
        _sources.Select(source => Task.Run(async () =>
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
        }, cancellationToken)).ToArray();

    /// <param name="results">One per source, in source order; null for a source that has not finished.</param>
    private GameLibrarySnapshot Merge(IReadOnlyList<GameLibrarySourceResult?> results)
    {
        // Only exact provider-qualified IDs merge. Titles and cross-platform editions never do.
        var games = results.SelectMany(r => r?.Games ?? [])
            .GroupBy(g => g.Id, StringComparer.Ordinal)
            .Select(group => group.OrderBy(g => g.Installation?.State ?? InstallationState.Installed)
                .ThenBy(g => g.Title, StringComparer.Ordinal)
                .ThenBy(g => g.Installation?.InstallDirectory, StringComparer.OrdinalIgnoreCase).First())
            .OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Id, StringComparer.Ordinal).ToArray();
        var reports = _sources.Select((s, i) => results[i] is not { } result ? null : new LibraryProviderReport(s.SourceId,
            result.Games.Select(g => g.Id).Distinct(StringComparer.Ordinal).Count(), result.Issues))
            .OfType<LibraryProviderReport>().ToArray();
        return new(games, reports);
    }
}
