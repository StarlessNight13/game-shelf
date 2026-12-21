using System.Windows.Threading;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Artwork;

/// <summary>Dispatcher-owned changed-ID batching. No timer or retained bitmap history.</summary>
internal sealed class ArtworkRefreshController(
    Func<string, CancellationToken, Task<CachedGameArtwork>> loadArtwork,
    Action<IReadOnlyDictionary<string, CachedGameArtwork>> applyArtwork) : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<string, CachedGameArtwork> _artwork = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _versions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private CancellationTokenSource? _load;
    private Task? _pump;
    private long _generation;
    private bool _disposed, _suspended;

    internal IReadOnlyDictionary<string, CachedGameArtwork> Artwork => _artwork;
    internal Task WhenIdle => _pump ?? Task.CompletedTask;

    internal void SetGames(IReadOnlyList<GameEntry> games, bool reloadExisting = true)
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        ++_generation;
        _load?.Cancel();
        var previouslyPending = reloadExisting || _pending.Count == 0
            ? null
            : new HashSet<string>(_pending, StringComparer.Ordinal);
        _pending.Clear();
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var game in games)
        {
            if (!present.Add(game.Id)) continue;
            if (!_versions.ContainsKey(game.Id)) _versions[game.Id] = 0;
            else if (reloadExisting) _versions[game.Id] = 0;
            if (reloadExisting || previouslyPending?.Contains(game.Id) == true
                || !_artwork.TryGetValue(game.Id, out var existing) || existing.HasError)
                _pending.Add(game.Id);
        }
        foreach (var id in _versions.Keys.Where(id => !present.Contains(id)).ToArray()) _versions.Remove(id);
        foreach (var id in _artwork.Keys.Where(id => !present.Contains(id)).ToArray()) _artwork.Remove(id);
        Start();
    }

    internal void Invalidate(string gameId)
    {
        _dispatcher.VerifyAccess();
        if (_disposed || !_versions.TryGetValue(gameId, out var version)) return;
        _versions[gameId] = version + 1;
        _pending.Add(gameId);
        Start();
    }

    internal void SetSuspended(bool suspended)
    {
        _dispatcher.VerifyAccess();
        if (_disposed || _suspended == suspended) return;
        _suspended = suspended;
        if (suspended) _load?.Cancel(); else Start();
    }

    private void Start()
    {
        if (!_disposed && !_suspended && _pending.Count > 0 && _pump is not { IsCompleted: false })
            _pump = PumpAsync();
    }

    private async Task PumpAsync()
    {
        // Yield once per burst so notifications already queued on the dispatcher can merge.
        // Versions also reject a change that arrives while another ID is being read.
        await Dispatcher.Yield(DispatcherPriority.Background);
        while (!_disposed && !_suspended && _pending.Count > 0)
        {
            var generation = _generation;
            var batch = _pending.Take(16).Select(id => (Id: id, Version: _versions[id])).ToArray();
            foreach (var item in batch) _pending.Remove(item.Id);
            using var load = new CancellationTokenSource();
            _load = load;
            try
            {
                var changes = new Dictionary<string, CachedGameArtwork>(StringComparer.Ordinal);
                if (batch.Length == 1)
                {
                    var item = batch[0];
                    var artwork = await loadArtwork(item.Id, load.Token);
                    load.Token.ThrowIfCancellationRequested();
                    if (_versions.GetValueOrDefault(item.Id, -1) == item.Version) changes[item.Id] = artwork;
                }
                else
                {
                    var inFlight = new List<Task<( (string Id, long Version) Item, CachedGameArtwork Artwork )>>(4);
                    foreach (var item in batch)
                    {
                        load.Token.ThrowIfCancellationRequested();
                        if (_disposed || generation != _generation) break;
                        inFlight.Add(LoadItemAsync(item, loadArtwork(item.Id, load.Token)));
                        if (inFlight.Count == 4)
                        {
                            var done = await Task.WhenAny(inFlight);
                            inFlight.Remove(done);
                            var (doneItem, doneArtwork) = await done;
                            load.Token.ThrowIfCancellationRequested();
                            if (_versions.GetValueOrDefault(doneItem.Id, -1) == doneItem.Version)
                                changes[doneItem.Id] = doneArtwork;
                        }
                    }
                    while (inFlight.Count > 0)
                    {
                        var done = await Task.WhenAny(inFlight);
                        inFlight.Remove(done);
                        var (doneItem, doneArtwork) = await done;
                        load.Token.ThrowIfCancellationRequested();
                        if (_versions.GetValueOrDefault(doneItem.Id, -1) == doneItem.Version)
                            changes[doneItem.Id] = doneArtwork;
                    }
                    load.Token.ThrowIfCancellationRequested();
                }
                if (_disposed || generation != _generation) continue;
                foreach (var item in batch)
                    if (_versions.GetValueOrDefault(item.Id, -1) != item.Version) changes.Remove(item.Id);
                foreach (var (id, artwork) in changes) _artwork[id] = artwork;
                if (changes.Count > 0) applyArtwork(changes);
            }
            catch (OperationCanceledException) when (load.IsCancellationRequested)
            {
                // Suspension retries unfinished visible IDs on resume. Catalog replacement
                // already supplied its own pending IDs; disposal retains nothing.
                if (!_disposed && generation == _generation)
                    foreach (var item in batch) _pending.Add(item.Id);
            }
            finally { if (ReferenceEquals(_load, load)) _load = null; }
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
    }

    private static async Task<((string Id, long Version) Item, CachedGameArtwork Artwork)> LoadItemAsync(
        (string Id, long Version) item,
        Task<CachedGameArtwork> loadTask)
        => (item, await loadTask);

    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        ++_generation;
        _load?.Cancel();
        _pending.Clear(); _versions.Clear(); _artwork.Clear();
    }
}
