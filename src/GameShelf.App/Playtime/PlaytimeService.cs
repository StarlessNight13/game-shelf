using System.Runtime.InteropServices;
using System.Windows.Threading;
using GameShelf.Core.Catalog;
using GameShelf.Core.Playtime;
using GameShelf.Core.Settings;

namespace GameShelf.App.Playtime;

/// <summary>
/// Watches for running games in every layout and while the desktop view is suspended, and keeps the history.
/// Used from the UI thread; only the process probe and file work run elsewhere.
/// </summary>
public sealed class PlaytimeService : IDisposable
{
    internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan SteamInterval = TimeSpan.FromSeconds(60);
    private readonly PlaytimeStore? _store;
    private readonly IPlaytimeProbe _probe;
    private readonly Func<IReadOnlyList<GameEntry>?> _games;
    private readonly Func<UserSettings> _settings;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan> _awake;
    private readonly Func<Task<IReadOnlyDictionary<string, SteamPlaytime>?>>? _readSteam;
    private IReadOnlyDictionary<string, SteamPlaytime>? _steam;
    private TimeSpan? _steamReadAt;
    private PlaytimeTracker _tracker = new();
    private DispatcherTimer? _timer;
    private Task? _polling;
    private TimeSpan _savedAt;
    private int _saving;
    private bool _dirty, _wasOff, _canSave, _loaded, _disposed;
    private readonly HashSet<string> _sampled = new(StringComparer.Ordinal);
    private bool _samplesCleared;

    /// <param name="store">Null shows invented sessions and saves nothing.</param>
    /// <param name="games">The complete library, or null while it is not known yet.</param>
    /// <param name="settings">Saved preferences; an unsaved dialog preview must not end sessions.</param>
    /// <param name="steam">Steam's own figures by app ID, or null while they cannot be read.</param>
    internal PlaytimeService(PlaytimeStore? store, IPlaytimeProbe probe, Func<IReadOnlyList<GameEntry>?> games,
        Func<UserSettings> settings, TimeProvider? time = null, Func<TimeSpan>? awake = null,
        Func<Task<IReadOnlyDictionary<string, SteamPlaytime>?>>? steam = null)
    {
        (_store, _probe, _games, _settings) = (store, probe, games, settings);
        _time = time ?? TimeProvider.System;
        _awake = awake ?? AwakeTime;
        _readSteam = steam;
    }

    /// <summary>A session started or ended, history was removed, Steam's figures changed, or <see cref="Warning"/> changed.</summary>
    public event EventHandler? Changed;
    public string? Warning { get; private set; }
    public bool IsTracking => _canSave && _settings().TrackPlaytime;
    /// <summary>The history is invented for development and is never written.</summary>
    public bool IsSample => _store is null;
    public bool CanClear => _loaded && !_disposed;

    /// <summary>The figures to show: what was recorded, or Steam's own where they are higher or later.</summary>
    public PlaytimeTotal? Total(string gameId) => SteamPlaytime.Combine(Recorded(gameId), Steam(gameId));
    /// <summary>Only what Game Shelf recorded itself.</summary>
    public PlaytimeTotal? Recorded(string gameId) => Sampled(gameId).Total(gameId);
    /// <summary>Steam's own figures for one of its games, unless they are turned off.</summary>
    public SteamPlaytime? Steam(string gameId) => !IsSample && _settings().UseSteamPlaytime && gameId.StartsWith("steam:", StringComparison.Ordinal)
        ? _steam?.GetValueOrDefault(gameId["steam:".Length..]) : null;
    public OpenPlaySession? Current(string gameId) => Sampled(gameId).Current(gameId);
    public IReadOnlyList<PlaySession> Sessions(string gameId) => Sampled(gameId).Sessions(gameId);

    /// <summary>The tracker, after inventing this game's sessions once when samples are shown.</summary>
    private PlaytimeTracker Sampled(string gameId)
    {
        if (!IsSample || _samplesCleared || _sampled.Contains(gameId) || _games() is not { } games) return _tracker;
        for (var index = 0; index < games.Count; index++)
        {
            if (games[index].Id != gameId) continue;
            _sampled.Add(gameId);
            foreach (var session in SamplePlaytime.Create(gameId, games[index].Title, index, _time.GetUtcNow())) _tracker.Add(session);
            break;
        }
        return _tracker;
    }

    /// <summary>Why this game's figures are not being updated, for display; null when they are.</summary>
    internal string? Problem(GameEntry game) => Warning
        ?? (!IsTracking ? "Playtime tracking is off. Turn it on under Settings → Library & sources."
            : !IsSample && !CanObserve(game) ? "This game cannot be tracked by itself. Choose its launch executable under Edit metadata to record it."
            : null);

    /// <summary>Epic games are recorded only when they have a launch executable.</summary>
    internal bool CanObserve(GameEntry game) => !PlaytimeTargets.Create([game], _settings().ExecutableOverrides).IsEmpty;

    internal async Task LoadAsync()
    {
        if (_store is null) _canSave = true;
        else
        {
            var result = await _store.LoadAsync();
            _tracker = new(result.History);
            _canSave = result.CanSave;
            Warning = result.Warning;
        }
        _savedAt = _awake();
        await RefreshSteamAsync();
        _loaded = true;
    }

    internal void Start(Dispatcher dispatcher)
    {
        if (_disposed || _timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = PollInterval };
        _timer.Tick += (_, _) => _ = PollAsync();
        _timer.Start();
    }

    /// <summary>One look at the running games. Overlapping calls share the one in progress.</summary>
    internal Task PollAsync() => _polling is { IsCompleted: false } running ? running : _polling = PollCoreAsync();

    /// <summary>Returns true when Steam's figures changed. An unreadable file keeps the last good ones.</summary>
    private async Task<bool> RefreshSteamAsync()
    {
        if (_readSteam is null || IsSample) return false;
        if (!_settings().UseSteamPlaytime) { _steamReadAt = null; return false; }
        if (_steamReadAt is { } at && _awake() - at < SteamInterval) return false;
        _steamReadAt = _awake();
        if (await _readSteam() is not { } figures || ReferenceEquals(figures, _steam)) return false;
        _steam = figures;
        return true;
    }

    private async Task PollCoreAsync()
    {
        if (_disposed || !_loaded) return;
        if (await RefreshSteamAsync() && !_disposed) Changed?.Invoke(this, EventArgs.Empty);
        if (_disposed || !_canSave) return;
        var changed = false;
        if (!_settings().TrackPlaytime)
        {
            _wasOff = true;
            changed = _tracker.Stop();
        }
        else
        {
            if (_wasOff) { _tracker.Resume(_time.GetUtcNow()); _wasOff = false; }
            if (_games() is not { } games) return;
            var settings = _settings();
            var targets = PlaytimeTargets.Create(games, settings.ExecutableOverrides);
            if (targets.IsEmpty && !_tracker.HasOpenSessions) return;
            var (now, awake) = (_time.GetUtcNow(), _awake());
            IReadOnlyList<GameSighting>? sightings = [];
            if (!targets.IsEmpty) sightings = await Task.Run(() => _probe.Capture(targets));
            // An unreadable process list says nothing about which games stopped.
            if (_disposed || sightings is null || !_settings().TrackPlaytime) return;
            var titles = games.Where(game => !game.IsDemo && game.Installation is not null)
                .GroupBy(game => game.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => settings.ApplyMetadata(group.First()).Title, StringComparer.Ordinal);
            changed = _tracker.Observe(now, awake, sightings, titles);
            _dirty |= _tracker.HasOpenSessions;
        }
        _dirty |= changed;
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
        if (_dirty && (changed || _awake() - _savedAt >= SaveInterval)) await SaveAsync(purge: false);
    }

    private async Task<bool> SaveAsync(bool purge)
    {
        _dirty = false;
        _savedAt = _awake();
        if (_store is null) return true;
        var warning = Warning;
        _saving++;
        try
        {
            await _store.SaveAsync(_tracker.ToHistory(), purge);
            Warning = null;
        }
        catch (Exception exception) when (PlaytimeStore.IsStorageError(exception))
        {
            _dirty = true;
            Warning = "Recent play time could not be saved. Game Shelf will try again.";
        }
        finally { _saving--; }
        if (warning != Warning && !_disposed) Changed?.Invoke(this, EventArgs.Empty);
        return !_dirty;
    }

    public Task<bool> DeleteAsync(PlaySession session) => RemoveAsync(() => _tracker.Delete(session));

    public Task<bool> ClearAsync(string gameId) => RemoveAsync(() => { _tracker.Clear(gameId, _time.GetUtcNow()); return true; });

    private async Task<bool> RemoveAsync(Func<bool> remove)
    {
        if (!_canSave || _disposed || !remove()) return false;
        Changed?.Invoke(this, EventArgs.Empty);
        return await SaveAsync(purge: true);
    }

    /// <summary>Empties the history and, when an unreadable file had stopped tracking, starts it again.</summary>
    public async Task<bool> ClearAllAsync()
    {
        if (!CanClear) return false;
        try { if (_store is not null) await _store.ResetAsync(); }
        catch (Exception exception) when (PlaytimeStore.IsStorageError(exception)) { return false; }
        _samplesCleared = true;
        _tracker.ClearAll(_time.GetUtcNow());
        _canSave = true;
        _dirty = false;
        Warning = null;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Saves the running sessions; the next start continues or closes them.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Stop();
        // A save already under way could be cut off by the exit, so wait for one behind it.
        if ((!_dirty && _saving == 0) || !_canSave || _store is not { } store) return;
        var history = _tracker.ToHistory();
        try { Task.Run(() => store.SaveAsync(history)).Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { /* The last periodic save remains. */ }
    }

    [DllImport("kernel32.dll")]
    private static extern bool QueryUnbiasedInterruptTime(out ulong time);

    /// <summary>Time since boot without sleep and hibernation.</summary>
    private static TimeSpan AwakeTime() => QueryUnbiasedInterruptTime(out var time) ? TimeSpan.FromTicks((long)time) : TimeSpan.Zero;
}
