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
    /// <summary>The first load shows the finished sources while slower ones are still being read.</summary>
    public bool IsShowingPartial { get; private set; }
    /// <summary>The current snapshot completes a partial one of the same load.</summary>
    public bool SnapshotContinuesLoad { get; private set; }
    /// <summary>How long the first load waits for every source before showing the finished ones.</summary>
    internal static readonly TimeSpan PartialGrace = TimeSpan.FromMilliseconds(200);
    public GameLibrarySnapshot Snapshot { get; private set; } = new([], []);
    public string Status { get; private set; } = "Demo data · no launching";
    public event EventHandler? Changed;

    public Task RefreshAsync(bool useInstalledLibrary) => LoadAsync(useInstalledLibrary, null, null);

    /// <summary>
    /// For the first load only: completes once there is a library to show, either partial or final.
    /// The returned task is the rest of the load. Later refreshes keep the previous library until they finish.
    /// </summary>
    internal async Task<Task> LoadFirstAsync(bool useInstalledLibrary, TimeSpan? partialGrace = null)
    {
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var load = LoadAsync(useInstalledLibrary, partialGrace ?? PartialGrace, shown);
        await await Task.WhenAny(load, shown.Task); // Surfaces a failure from before anything could be shown.
        return load;
    }

    private async Task LoadAsync(bool useInstalledLibrary, TimeSpan? partialGrace, TaskCompletionSource? shown)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _scan?.Cancel();
        var generation = ++_generation;
        using var scan = new CancellationTokenSource();
        _scan = scan;
        IsRefreshing = true;
        IsShowingPartial = false;
        Status = "Reading local game libraries…";
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            var catalog = useInstalledLibrary ? installed : new GameLibraryCatalog([new DemoGameLibrarySource()]);
            var snapshot = partialGrace is { } grace && useInstalledLibrary
                ? await catalog.RefreshAsync(grace, ShowPartial, scan.Token)
                : await catalog.RefreshAsync(scan.Token);
            if (!useInstalledLibrary) snapshot = snapshot with { Games = snapshot.Games.OrderBy(g => g.Id, StringComparer.Ordinal).ToArray() };
            if (_disposed || generation != _generation) return;
            Publish(snapshot, useInstalledLibrary, partial: false);
            var warnings = snapshot.Providers.Sum(p => p.Issues.Count(i => i.Severity != LibraryIssueSeverity.Information));
            Status = useInstalledLibrary
                ? $"{snapshot.Games.Count} library entries · {warnings} warnings · click or Enter/Space to launch"
                : $"{snapshot.Games.Count} demo cases · no launching";
        }
        catch (OperationCanceledException) when (scan.IsCancellationRequested)
        { if (!_disposed && generation == _generation) Status = "Refresh cancelled · previous library retained"; }
        finally
        {
            if (generation == _generation)
            {
                _scan = null;
                IsRefreshing = false;
                IsShowingPartial = false;
                if (!_disposed) Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        void ShowPartial(GameLibrarySnapshot snapshot)
        {
            if (_disposed || generation != _generation) return;
            Publish(snapshot, useInstalledLibrary, partial: true);
            Status = $"{snapshot.Games.Count} library entries · still reading other sources…";
            Changed?.Invoke(this, EventArgs.Empty);
            shown?.TrySetResult();
        }
    }

    private void Publish(GameLibrarySnapshot snapshot, bool useInstalledLibrary, bool partial)
    {
        SnapshotContinuesLoad = IsShowingPartial;
        IsShowingPartial = partial;
        Snapshot = snapshot;
        UsesInstalledLibrary = useInstalledLibrary;
    }

    /// <param name="showInstalled">True switches to installed games after adding; false refreshes in the current mode.</param>
    public async Task AddExecutableAsync(string selectedPath, bool showInstalled = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Validation/storage is file I/O and must not run on the dispatcher either.
        await Task.Run(() => manual.AddExecutableAsync(selectedPath));
        if (!_disposed) await RefreshAsync(showInstalled || UsesInstalledLibrary);
    }

    /// <summary>Removes a manual catalog entry, then refreshes in the current library mode. Returns false when the id was absent.</summary>
    public async Task<bool> RemoveManualAsync(string id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Catalog file I/O stays off the dispatcher, like AddExecutableAsync.
        var removed = await Task.Run(() => manual.RemoveAsync(id));
        if (!_disposed) await RefreshAsync(UsesInstalledLibrary);
        return removed;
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
