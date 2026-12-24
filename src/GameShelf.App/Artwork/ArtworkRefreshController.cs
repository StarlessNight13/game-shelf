using System.Windows.Threading;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Artwork;

/// <summary>Dispatcher-owned changed-ID batching. No retained bitmap history; the only timer delays shrinking.</summary>
internal sealed class ArtworkRefreshController : IDisposable
{
    private readonly Func<string, ArtworkDecodeTarget, CancellationToken, Task<CachedGameArtwork>> _loadArtwork;
    private readonly Action<IReadOnlyDictionary<string, CachedGameArtwork>> _applyArtwork;
    private readonly TimeSpan _shrinkDelay;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<string, ArtworkDecodeTarget> _loadedFor = new(StringComparer.Ordinal);
    private ArtworkDecodeTarget _target, _requested; // Loads use _target; _requested waits out a shrink.
    private DispatcherTimer? _shrink;
    private readonly Dictionary<string, CachedGameArtwork> _artwork = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _versions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reading = new(StringComparer.Ordinal); // The batch in flight.
    private CancellationTokenSource? _load;
    private Task? _pump;
    private long _generation;
    private bool _disposed, _suspended;

    /// <summary>Always loads full size; <see cref="SetDecodeTarget"/> needs <see cref="Sized"/>.</summary>
    internal ArtworkRefreshController(Func<string, CancellationToken, Task<CachedGameArtwork>> loadArtwork,
        Action<IReadOnlyDictionary<string, CachedGameArtwork>> applyArtwork)
        : this((id, _, token) => loadArtwork(id, token), applyArtwork, TimeSpan.Zero) { }

    private ArtworkRefreshController(Func<string, ArtworkDecodeTarget, CancellationToken, Task<CachedGameArtwork>> loadArtwork,
        Action<IReadOnlyDictionary<string, CachedGameArtwork>> applyArtwork, TimeSpan shrinkDelay)
        => (_loadArtwork, _applyArtwork, _shrinkDelay) = (loadArtwork, applyArtwork, shrinkDelay);

    /// <summary>A controller that decodes to the current target.</summary>
    internal static ArtworkRefreshController Sized(
        Func<string, ArtworkDecodeTarget, CancellationToken, Task<CachedGameArtwork>> loadArtwork,
        Action<IReadOnlyDictionary<string, CachedGameArtwork>> applyArtwork, TimeSpan? shrinkDelay = null)
        => new(loadArtwork, applyArtwork, shrinkDelay ?? TimeSpan.FromSeconds(1.5));

    internal ArtworkDecodeTarget DecodeTarget => _requested;

    /// <summary>
    /// Sets the decode size. Growth reloads at once; a pure shrink waits until the value has settled, so
    /// dragging a slider back and forth does not reload. Published images stay until replaced.
    /// </summary>
    internal void SetDecodeTarget(ArtworkDecodeTarget target)
    {
        _dispatcher.VerifyAccess();
        if (_disposed || target == _requested) return;
        _requested = target;
        _shrink?.Stop();
        if (target == _target) return;
        // A shrink waits for a load in flight too, instead of restarting it.
        if ((_artwork.Count == 0 && _load is null) || target.Exceeds(_target)) { ApplyDecodeTarget(); return; }
        if (_shrink is null)
        {
            _shrink = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = _shrinkDelay };
            _shrink.Tick += (_, _) => ApplyDecodeTarget();
        }
        _shrink.Start();
    }

    private void ApplyDecodeTarget()
    {
        _shrink?.Stop();
        if (_disposed) return;
        _target = _requested;
        foreach (var (id, artwork) in _artwork)
            if (NeedsResize(id, artwork)) _pending.Add(id);
        _load?.Cancel(); // The batch in flight is reading the old size; the pump queues it again.
        Start();
    }

    private bool NeedsResize(string id, CachedGameArtwork artwork)
    {
        var loaded = _loadedFor.GetValueOrDefault(id);
        // A load without heroes and logos cannot tell whether the game has them, so entering Dock reads every game again.
        return (artwork.Cover is not null || artwork.Spine is not null || artwork.Hero is not null || artwork.Logo is not null) && loaded != _target
            || _target.IncludesHero && !loaded.IncludesHero;
    }

    internal IReadOnlyDictionary<string, CachedGameArtwork> Artwork => _artwork;
    internal Task WhenIdle => _pump ?? Task.CompletedTask;

    internal void SetGames(IReadOnlyList<GameEntry> games, bool reloadExisting = true)
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        var present = games.Select(game => game.Id).ToHashSet(StringComparer.Ordinal);
        // Only additions: the batch being read is still wanted, so let it finish.
        var keepLoad = !reloadExisting && _load is not null && _versions.Keys.All(present.Contains);
        if (!keepLoad)
        {
            ++_generation;
            _load?.Cancel();
        }
        var previouslyPending = reloadExisting || _pending.Count == 0
            ? null
            : new HashSet<string>(_pending, StringComparer.Ordinal);
        _pending.Clear();
        foreach (var game in games)
        {
            if (keepLoad && _reading.Contains(game.Id) && previouslyPending?.Contains(game.Id) != true) continue;
            if (!_versions.ContainsKey(game.Id)) _versions[game.Id] = 0;
            else if (reloadExisting) _versions[game.Id] = 0;
            if (reloadExisting || previouslyPending?.Contains(game.Id) == true
                || !_artwork.TryGetValue(game.Id, out var existing) || existing.HasError || NeedsResize(game.Id, existing))
                _pending.Add(game.Id);
        }
        foreach (var id in _versions.Keys.Where(id => !present.Contains(id)).ToArray()) _versions.Remove(id);
        foreach (var id in _artwork.Keys.Where(id => !present.Contains(id)).ToArray()) { _artwork.Remove(id); _loadedFor.Remove(id); }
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
            var target = _target;
            var batch = _pending.Take(16).Select(id => (Id: id, Version: _versions[id])).ToArray();
            foreach (var item in batch) _pending.Remove(item.Id);
            _reading.UnionWith(batch.Select(item => item.Id));
            using var load = new CancellationTokenSource();
            _load = load;
            try
            {
                var changes = new Dictionary<string, CachedGameArtwork>(StringComparer.Ordinal);
                if (batch.Length == 1)
                {
                    var item = batch[0];
                    var artwork = await _loadArtwork(item.Id, target, load.Token);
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
                        inFlight.Add(LoadItemAsync(item, _loadArtwork(item.Id, target, load.Token)));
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
                foreach (var (id, artwork) in changes) { _artwork[id] = artwork; _loadedFor[id] = target; }
                if (changes.Count > 0) _applyArtwork(changes);
            }
            catch (OperationCanceledException) when (load.IsCancellationRequested)
            {
                // Suspension retries unfinished visible IDs on resume. Catalog replacement
                // already supplied its own pending IDs; disposal retains nothing.
                if (!_disposed && generation == _generation)
                    foreach (var item in batch) _pending.Add(item.Id);
            }
            finally
            {
                if (ReferenceEquals(_load, load)) _load = null;
                _reading.Clear();
            }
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
        _shrink?.Stop();
        _pending.Clear(); _versions.Clear(); _artwork.Clear(); _loadedFor.Clear();
    }
}
