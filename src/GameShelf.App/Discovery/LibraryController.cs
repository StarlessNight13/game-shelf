using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;

namespace GameShelf.App.Discovery;

/// <summary>Called on the UI thread; provider work runs inside the catalog's worker tasks.</summary>
public sealed class LibraryController(GameLibraryCatalog installed, ManualGameLibrarySource manual) : IDisposable
{
    private CancellationTokenSource? _scan;
    private int _generation;
    private bool _disposed;
    public bool UsesInstalledLibrary { get; private set; }
    public bool IsRefreshing { get; private set; }
    public GameLibrarySnapshot Snapshot { get; private set; } = new([], []);
    public string Status { get; private set; } = "Demo data · no launching";
    public event EventHandler? Changed;

    public async Task RefreshAsync(bool useInstalledLibrary)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _scan?.Cancel();
        var generation = ++_generation;
        using var scan = new CancellationTokenSource();
        _scan = scan;
        IsRefreshing = true;
        Status = "Reading local game libraries…";
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            var catalog = useInstalledLibrary ? installed : new GameLibraryCatalog([new DemoGameLibrarySource()]);
            var snapshot = await catalog.RefreshAsync(scan.Token);
            if (!useInstalledLibrary) snapshot = snapshot with { Games = snapshot.Games.OrderBy(g => g.Id, StringComparer.Ordinal).ToArray() };
            if (_disposed || generation != _generation) return;
            Snapshot = snapshot;
            UsesInstalledLibrary = useInstalledLibrary;
            var warnings = snapshot.Providers.Sum(p => p.Issues.Count(i => i.Severity != LibraryIssueSeverity.Information));
            Status = useInstalledLibrary
                ? $"{snapshot.Games.Count} library entries · {warnings} warnings · placeholder art · no launching"
                : $"{snapshot.Games.Count} demo cases · demo art · no launching";
        }
        catch (OperationCanceledException) when (scan.IsCancellationRequested)
        { if (!_disposed && generation == _generation) Status = "Refresh cancelled · previous library retained"; }
        finally
        {
            if (generation == _generation)
            {
                _scan = null;
                IsRefreshing = false;
                if (!_disposed) Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public async Task AddExecutableAsync(string selectedPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Validation/storage is file I/O and must not run on the dispatcher either.
        await Task.Run(() => manual.AddExecutableAsync(selectedPath));
        if (!_disposed) await RefreshAsync(true);
    }

    public void Cancel() => _scan?.Cancel();
    public void Dispose()
    {
        _disposed = true;
        _generation++;
        _scan?.Cancel();
        _scan = null;
    }
}
