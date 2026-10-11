using GameShelf.Core.Artwork;

namespace GameShelf.App.Artwork;

public interface IArtworkKeyStore
{
    string? Read();
    void Save(string key);
    void Remove();
}

/// <summary>One credential and transport lifetime shared by every editor and background job.</summary>
public sealed class ArtworkConnection : ISteamGridDbClient, IDisposable
{
    private readonly IArtworkKeyStore _keys;
    private readonly ISteamGridDbClient _client;
    private CancellationTokenSource _generation = new();
    private bool _disposed;
    public string Status { get; private set; } = "Not configured";
    public bool HasKey { get; private set; }
    public bool CanRequest { get; private set; }
    public bool IsTesting { get; private set; }
    public event EventHandler? Changed;

    public ArtworkConnection(IArtworkKeyStore keys, ISteamGridDbClient client)
    {
        _keys = keys; _client = client;
        try
        {
            HasKey = WindowsArtworkKeyStore.IsValidKey(keys.Read());
            CanRequest = HasKey;
            Status = HasKey ? "Saved · Windows Credential Manager" : "Not configured";
        }
        catch (ArtworkRequestException) { Status = "Windows could not read the saved connection"; }
    }

    public async Task SaveAsync(string key, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        _keys.Save(key); // Persist first; a network failure must never discard a saved credential.
        Invalidate();
        HasKey = true; CanRequest = false; Status = "Saved · checking connection…";
        Changed?.Invoke(this, EventArgs.Empty);
        await TestAsync(token);
    }

    public async Task TestAsync(CancellationToken token = default)
    {
        if (IsTesting) return;
        if (!HasKey) { Status = "Not configured"; Changed?.Invoke(this, EventArgs.Empty); return; }
        IsTesting = true; CanRequest = false;
        Status = "Saved · checking connection…"; Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            await RequestAsync(t => _client.SearchAsync("Portal", t), token, checking: true);
            CanRequest = true; Status = "Connected · shared by covers and spines";
        }
        catch (OperationCanceledException) { Status = HasKey ? "Saved · connection check cancelled" : "Not configured"; }
        catch (ArtworkRequestException e) { Status = "Saved · " + e.Message; }
        finally { IsTesting = false; Changed?.Invoke(this, EventArgs.Empty); }
    }

    public void Remove()
    {
        _keys.Remove(); Invalidate();
        HasKey = CanRequest = false; Status = "Not configured · cached artwork retained";
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Invalidate()
    {
        var previous = _generation; _generation = new(); previous.Cancel(); previous.Dispose();
    }

    private async Task<T> RequestAsync<T>(Func<CancellationToken, Task<T>> request, CancellationToken token, bool checking = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!checking && !CanRequest) throw new ArtworkRequestException("Check the shared connection in Settings → Artwork.", ArtworkFailure.Authentication);
        var generation = _generation;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, generation.Token);
        try
        {
            var result = await request(linked.Token);
            linked.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (ArtworkRequestException e) when (e.Failure == ArtworkFailure.Authentication)
        {
            if (ReferenceEquals(generation, _generation))
            {
                CanRequest = false; Status = "Saved · connection rejected; check Settings → Artwork";
                Invalidate(); Changed?.Invoke(this, EventArgs.Empty);
            }
            throw;
        }
    }
    public Task<IReadOnlyList<ArtworkGame>> SearchAsync(string title, CancellationToken token = default)
        => RequestAsync(t => _client.SearchAsync(title, t), token);
    public Task<ArtworkGame?> FindSteamGameAsync(int appId, CancellationToken token = default)
        => RequestAsync(t => _client.FindSteamGameAsync(appId, t), token);
    public Task<IReadOnlyList<ArtworkCandidate>> GetPortraitsAsync(int id, CancellationToken token = default)
        => RequestAsync(t => _client.GetPortraitsAsync(id, t), token);
    public Task<byte[]> DownloadAsync(Uri url, CancellationToken token = default)
        => RequestAsync(t => _client.DownloadAsync(url, t), token);
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _generation.Cancel(); _generation.Dispose();
    }
}
