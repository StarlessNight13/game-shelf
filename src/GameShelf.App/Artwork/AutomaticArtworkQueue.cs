using System.Globalization;
using System.IO;
using GameShelf.Core.Artwork;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Artwork;

public sealed record ArtworkJobResult(string GameId, string Title, string State, string Detail)
{
    public string Label => $"{Title} · {State}";
}

/// <summary>Owned by the UI dispatcher. Two workers, no timers or periodic library scans.</summary>
public sealed class AutomaticArtworkQueue(ArtworkCache cache, ArtworkConnection connection) : IDisposable
{
    private readonly Dictionary<string, GameEntry> _games = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ArtworkJobResult> _results = new(StringComparer.Ordinal);
    private readonly Queue<string> _pending = new();
    private readonly HashSet<string> _scheduled = new(StringComparer.Ordinal);
    private CancellationTokenSource? _batch;
    private Task? _pump;
    private bool _enabled, _suspended = true, _previewPaused, _disposed, _cancelled;
    public event EventHandler? Changed;
    public event EventHandler<ArtworkChangedEventArgs>? ArtworkChanged;
    public IReadOnlyList<ArtworkJobResult> Results => _results.Values.OrderBy(result => result.Title, StringComparer.OrdinalIgnoreCase).ToArray();
    public bool IsRunning => _pump is { IsCompleted: false };
    public bool HasQueued => _pending.Count > 0;
    public string Status => _games.Count == 0 ? "No real games in this library. Choose installed games in Library & sources." : FormatStatus();

    private string FormatStatus()
    {
        int queued = 0, fetching = 0, completed = 0, cached = 0, needsReview = 0, failed = 0, cancelled = 0;
        foreach (var result in _results.Values)
        {
            switch (result.State)
            {
                case "Queued": queued++; break;
                case "Fetching": fetching++; break;
                case "Completed": completed++; break;
                case "Cached": cached++; break;
                case "Needs review": needsReview++; break;
                case "Failed": failed++; break;
                case "Cancelled": cancelled++; break;
            }
        }
        return $"{(_suspended ? "Paused while the desktop widget is suspended · " : "")}" +
            $"{(_previewPaused ? "Paused while settings are previewed · " : "")}" +
            $"{queued} queued · {fetching} fetching · {completed} completed · {cached} cached · {needsReview} needs review · {failed} failed · {cancelled} cancelled";
    }

    public void SetLibrary(IReadOnlyList<GameEntry> games)
    {
        if (_disposed) return;
        _games.Clear();
        foreach (var game in games.Where(game => !game.IsDemo)) _games[game.Id] = game;
        foreach (var id in _results.Keys.Where(id => !_games.ContainsKey(id)).ToArray()) _results.Remove(id);
        if (!_cancelled) foreach (var game in _games.Values) Enqueue(game);
        Start(); Changed?.Invoke(this, EventArgs.Empty);
    }
    public void SetEnabled(bool enabled)
    {
        if (_disposed) return;
        if (_enabled == enabled) return;
        _enabled = enabled;
        if (!enabled) _batch?.Cancel();
        else
        {
            _cancelled = false;
            foreach (var game in _games.Values) Enqueue(game);
            Start();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
    public void SetSuspended(bool suspended)
    {
        if (_suspended == suspended) return;
        _suspended = suspended;
        if (suspended) _batch?.Cancel(); else Start();
        Changed?.Invoke(this, EventArgs.Empty);
    }
    public void SetPreviewPaused(bool paused)
    {
        if (_disposed || _previewPaused == paused) return;
        _previewPaused = paused;
        if (paused) _batch?.Cancel(); else Start();
        Changed?.Invoke(this, EventArgs.Empty);
    }
    public void Retry()
    {
        _cancelled = false;
        foreach (var game in _games.Values) Enqueue(game);
        Start(); Changed?.Invoke(this, EventArgs.Empty);
    }
    public void Cancel()
    {
        _cancelled = true; _batch?.Cancel();
        while (_pending.TryDequeue(out var id)) { _scheduled.Remove(id); Set(id, "Cancelled", "Retry to fetch missing artwork.", notify: false); }
        Changed?.Invoke(this, EventArgs.Empty);
    }
    private void Enqueue(GameEntry game)
    {
        if (!_scheduled.Add(game.Id)) return;
        _pending.Enqueue(game.Id);
        _results[game.Id] = new(game.Id, game.Title, "Queued", "Waiting to check missing faces.");
    }
    private void Set(string id, string state, string detail, bool notify = true)
    {
        if (_games.TryGetValue(id, out var game)) _results[id] = new(id, game.Title, state, detail);
        if (notify) Changed?.Invoke(this, EventArgs.Empty);
    }
    private void Start()
    {
        if (_disposed || !_enabled || _suspended || _previewPaused || _cancelled || IsRunning || _pending.Count == 0) return;
        _pump = PumpAsync();
    }
    private async Task PumpAsync()
    {
        // Yield before assigning the pump so even an entirely cached batch cannot complete inline.
        await Task.Yield();
        if (_disposed || !_enabled || _suspended || _previewPaused || _cancelled)
        { _pump = null; Changed?.Invoke(this, EventArgs.Empty); return; }
        using var batch = new CancellationTokenSource(); _batch = batch;
        try { await Task.WhenAll(WorkerAsync(batch.Token), WorkerAsync(batch.Token)); }
        finally
        {
            _batch = null; _pump = null; Changed?.Invoke(this, EventArgs.Empty);
            if (!_disposed && _enabled && !_suspended && !_previewPaused && !_cancelled && _pending.Count > 0) Start();
        }
    }
    private async Task WorkerAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _pending.TryDequeue(out var id))
        {
            if (!_games.TryGetValue(id, out var game)) { _scheduled.Remove(id); continue; }
            Set(id, "Fetching", "Checking cached artwork…");
            try
            {
                var inspection = await cache.InspectAsync(id, token);
                if (inspection.HasError) { Set(id, "Needs review", "Unreadable cache preserved. Open artwork to repair it."); continue; }
                if (inspection.HasCover)
                {
                    if ((!inspection.HasSpine || (inspection.SpineIsDerived && !inspection.SpineMatchesCover))
                        && await cache.DeriveSpineAsync(id, token))
                        ArtworkChanged?.Invoke(this, new(id));
                    Set(id, "Cached", "Saved cover and spine retained; no download needed."); continue;
                }
                ArtworkGame? match = null;
                if (game.Installation is { SourceId: "steam" } installation
                    && int.TryParse(installation.PlatformId, NumberStyles.None, CultureInfo.InvariantCulture, out var appId) && appId > 0)
                    match = await connection.FindSteamGameAsync(appId, token);
                match ??= ArtworkMatcher.Match(game.Title, await connection.SearchAsync(game.Title, token));
                if (match is null) { Set(id, "Needs review", "No confident game match. Choose the matching game in Artwork."); continue; }
                var candidates = ArtworkMatcher.Rank(await connection.GetPortraitsAsync(match.Id, token)).ToArray();
                if (candidates.Length == 0) { Set(id, "Needs review", "No supported portrait cover. Choose a local image."); continue; }
                ArtworkCandidate? candidate = null;
                byte[]? bytes = null;
                foreach (var choice in candidates.Take(3))
                {
                    try
                    {
                        var downloaded = await connection.DownloadAsync(choice.ImageUrl, token);
                        var image = await Task.Run(() => ArtworkImage.Decode(downloaded), token);
                        if (image.PixelWidth >= image.PixelHeight) continue;
                        bytes = downloaded; candidate = choice; break;
                    }
                    catch (Exception e) when (e is InvalidDataException or NotSupportedException) { }
                }
                if (candidate is null || bytes is null) { Set(id, "Needs review", "The top portrait images were invalid. Choose another cover."); continue; }
                token.ThrowIfCancellationRequested();
                if (!_games.ContainsKey(id)) continue;
                var changed = await cache.SaveAutomaticAsync(id, bytes, candidate, match.Id, token);
                if (changed) ArtworkChanged?.Invoke(this, new(id));
                else if (await cache.DeriveSpineAsync(id, token)) ArtworkChanged?.Invoke(this, new(id));
                Set(id, changed ? "Completed" : "Cached", changed ? $"Matched {match.Name} · grid #{candidate.Id} · by {candidate.Author}" : "A newer manual choice was retained.");
            }
            catch (OperationCanceledException)
            {
                _scheduled.Remove(id);
                if (!_disposed && !_cancelled && _games.TryGetValue(id, out var current)) Enqueue(current);
                else Set(id, "Cancelled", "Completed artwork retained.");
                return;
            }
            catch (ArtworkRequestException e)
            {
                Set(id, "Failed", e.Message);
                if (e.Failure is ArtworkFailure.Authentication or ArtworkFailure.RateLimit)
                {
                    _cancelled = true; _batch?.Cancel();
                    while (_pending.TryDequeue(out var waiting))
                    { _scheduled.Remove(waiting); Set(waiting, "Failed", e.Failure == ArtworkFailure.RateLimit ? "Rate limited; retry after the provider cooldown." : "Connection needs attention in Settings.", notify: false); }
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { Set(id, "Failed", "Artwork could not be read or saved. Existing selections retained."); }
            finally { if (_results.GetValueOrDefault(id)?.State != "Queued") _scheduled.Remove(id); }
        }
    }
    public void Dispose()
    {
        _disposed = true; _cancelled = true; _batch?.Cancel(); _pending.Clear();
    }
}
