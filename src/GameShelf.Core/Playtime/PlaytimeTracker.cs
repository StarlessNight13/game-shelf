namespace GameShelf.Core.Playtime;

/// <summary>A game observed running. The start is null when the source only reports "running" (Steam).</summary>
public readonly record struct GameSighting(string GameId, DateTimeOffset? StartedUtc);

/// <summary>
/// Turns repeated sightings into sessions. Not thread-safe: the owner calls it from one thread.
/// "Awake" time is a clock that stops while the PC sleeps and restarts at boot.
/// </summary>
public sealed class PlaytimeTracker
{
    /// <summary>A game may disappear this long (launcher hand-over, self-restart) without ending its session.</summary>
    public static readonly TimeSpan AbsenceGrace = TimeSpan.FromSeconds(60);
    /// <summary>Shorter sessions are failed starts or launchers and are not recorded.</summary>
    public static readonly TimeSpan MinimumSession = TimeSpan.FromSeconds(60);
    /// <summary>Without a process start time, how long tracking may have been off for a session to continue.</summary>
    public static readonly TimeSpan ResumeWindow = TimeSpan.FromMinutes(10);

    private readonly List<PlaySession> _sessions;
    private readonly Dictionary<string, PlaytimeTotal> _totals;
    private readonly Dictionary<string, OpenPlaySession> _open;
    /// <summary>Loaded from disk and not yet compared with what is running now.</summary>
    private readonly HashSet<string> _restored;
    /// <summary>Time before this was cleared, or was played while tracking was off, and must not be counted back in.</summary>
    private readonly Dictionary<string, DateTimeOffset> _notBefore = new(StringComparer.Ordinal);
    private DateTimeOffset _allNotBefore = DateTimeOffset.MinValue;

    public PlaytimeTracker(PlaytimeHistory? history = null)
    {
        history ??= new();
        _sessions = [.. history.Sessions];
        _totals = new(history.Totals, StringComparer.Ordinal);
        _open = history.Open.ToDictionary(item => item.GameId, StringComparer.Ordinal);
        _restored = [.. _open.Keys];
    }

    public bool HasOpenSessions => _open.Count > 0;

    public PlaytimeHistory ToHistory() => new()
    {
        Sessions = [.. _sessions], Open = [.. _open.Values], Totals = new(_totals, StringComparer.Ordinal)
    };

    /// <summary>Totals including the running session, or null when the game has none.</summary>
    public PlaytimeTotal? Total(string gameId)
    {
        var total = _totals.GetValueOrDefault(gameId);
        if (!_open.TryGetValue(gameId, out var open)) return total;
        return new((total?.ActiveSeconds ?? 0) + open.ActiveSeconds, (total?.Sessions ?? 0) + 1, open.LastSeenUtc);
    }

    public OpenPlaySession? Current(string gameId) => _open.GetValueOrDefault(gameId);

    /// <summary>Recorded sessions of a game, newest first.</summary>
    public IReadOnlyList<PlaySession> Sessions(string gameId) =>
        [.. _sessions.Where(item => item.GameId == gameId).OrderByDescending(item => item.StartedUtc)];

    /// <summary>
    /// Records one successful look at the running games. A failed look must not be passed on: it says
    /// nothing about whether a game stopped. Returns true when a session started or ended.
    /// </summary>
    /// <param name="titles">Display titles of every game that can be observed at all.</param>
    public bool Observe(DateTimeOffset now, TimeSpan awake, IEnumerable<GameSighting> sightings,
        IReadOnlyDictionary<string, string> titles)
    {
        var changed = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sighting in sightings)
        {
            if (!titles.TryGetValue(sighting.GameId, out var title) || !seen.Add(sighting.GameId)) continue;
            if (_open.TryGetValue(sighting.GameId, out var open))
            {
                if (!_restored.Remove(sighting.GameId) || IsSameRun(open, sighting, now, awake))
                {
                    _open[sighting.GameId] = Advance(open, now, awake) with { Title = Clip(title) };
                    continue;
                }
                Close(open, PlaySessionEnd.Interrupted);
            }
            else if (_open.Count >= PlaytimeHistory.MaximumGames) continue;
            _open[sighting.GameId] = Start(sighting, title, now, awake);
            changed = true;
        }
        foreach (var open in _open.Values.Where(item => !seen.Contains(item.GameId)).ToArray())
        {
            var restored = _restored.Remove(open.GameId);
            if (!restored && awake.TotalSeconds - open.AwakeSeconds < AbsenceGrace.TotalSeconds) continue;
            // Unseen because it ended while nobody was looking, or because its game left the library.
            Close(open, restored || !titles.ContainsKey(open.GameId) ? PlaySessionEnd.Interrupted : PlaySessionEnd.Exited);
            changed = true;
        }
        return changed;
    }

    /// <summary>Ends every session at its last sighting because tracking was turned off.</summary>
    public bool Stop()
    {
        if (_open.Count == 0) return false;
        foreach (var open in _open.Values.ToArray()) Close(open, PlaySessionEnd.Interrupted);
        _restored.Clear();
        return true;
    }

    /// <summary>Tracking was turned back on: games already running count from now.</summary>
    public void Resume(DateTimeOffset now) => _allNotBefore = now;

    public bool Delete(PlaySession session)
    {
        if (!_sessions.Remove(session)) return false;
        if (!_totals.TryGetValue(session.GameId, out var total)) return true;
        var last = _sessions.Where(item => item.GameId == session.GameId).Select(item => (DateTimeOffset?)item.EndedUtc).Max();
        if (total.Sessions <= 1) _totals.Remove(session.GameId);
        else _totals[session.GameId] = new(Math.Max(0, total.ActiveSeconds - session.ActiveSeconds), total.Sessions - 1, last ?? total.LastPlayedUtc);
        return true;
    }

    /// <summary>Forgets one game, including the part of a running session played so far.</summary>
    public void Clear(string gameId, DateTimeOffset now)
    {
        _sessions.RemoveAll(item => item.GameId == gameId);
        _totals.Remove(gameId);
        _open.Remove(gameId);
        _restored.Remove(gameId);
        _notBefore[gameId] = now;
    }

    public void ClearAll(DateTimeOffset now)
    {
        _sessions.Clear();
        _totals.Clear();
        _open.Clear();
        _restored.Clear();
        _notBefore.Clear();
        _allNotBefore = now;
    }

    private OpenPlaySession Start(GameSighting sighting, string title, DateTimeOffset now, TimeSpan awake)
    {
        var start = sighting.StartedUtc ?? now;
        // Never count time that was cleared, untracked or already recorded.
        foreach (var limit in new[] { _allNotBefore, _notBefore.GetValueOrDefault(sighting.GameId, DateTimeOffset.MinValue),
                     _totals.GetValueOrDefault(sighting.GameId)?.LastPlayedUtc ?? DateTimeOffset.MinValue })
            if (start < limit) start = limit;
        if (start > now) start = now;
        var active = Math.Min((now - start).TotalSeconds, awake.TotalSeconds);
        return new(sighting.GameId, Clip(title), start, now, Math.Max(0, active), awake.TotalSeconds);
    }

    private static bool IsSameRun(OpenPlaySession open, GameSighting sighting, DateTimeOffset now, TimeSpan awake)
    {
        // A process that already existed at the last sighting is the one that was seen then.
        if (sighting.StartedUtc is { } started) return started <= open.LastSeenUtc;
        return awake.TotalSeconds >= open.AwakeSeconds && now >= open.LastSeenUtc && now - open.LastSeenUtc <= ResumeWindow;
    }

    private static OpenPlaySession Advance(OpenPlaySession open, DateTimeOffset now, TimeSpan awake) => open with
    {
        LastSeenUtc = now > open.LastSeenUtc ? now : open.LastSeenUtc, // The user can set the clock back.
        ActiveSeconds = open.ActiveSeconds + Math.Max(0, awake.TotalSeconds - open.AwakeSeconds),
        AwakeSeconds = awake.TotalSeconds
    };

    private void Close(OpenPlaySession open, PlaySessionEnd end)
    {
        _open.Remove(open.GameId);
        if (open.ActiveSeconds < MinimumSession.TotalSeconds) return;
        Add(new(open.GameId, open.Title, open.StartedUtc, open.LastSeenUtc, open.ActiveSeconds, end));
    }

    /// <summary>Records a finished session. Add a game's sessions oldest first.</summary>
    public void Add(PlaySession session)
    {
        var known = _totals.TryGetValue(session.GameId, out var total);
        if (!known && _totals.Count >= PlaytimeHistory.MaximumGames) return;
        _totals[session.GameId] = new((total?.ActiveSeconds ?? 0) + session.ActiveSeconds, (total?.Sessions ?? 0) + 1, session.EndedUtc);
        _sessions.Add(session);
        if (_sessions.Count > PlaytimeHistory.MaximumSessions)
            _sessions.RemoveRange(0, _sessions.Count - PlaytimeHistory.MaximumSessions);
    }

    private static string Clip(string title) => title.Length <= 300 ? title : title[..300];
}
