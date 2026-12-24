using System.Buffers;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using GameShelf.Core.Artwork;

namespace GameShelf.App.Artwork;

public enum ArtworkFailure { Other, Authentication, RateLimit, NotFound }
public sealed class ArtworkRequestException(string message, ArtworkFailure failure = ArtworkFailure.Other, DateTimeOffset? retryAfter = null) : Exception(message)
{
    public ArtworkFailure Failure { get; } = failure;
    public DateTimeOffset? RetryAfter { get; } = retryAfter;
}

/// <summary>Explicit requests only. Production transport disables redirects and ambient credentials.</summary>
public sealed class SteamGridDbClient(HttpClient http, Func<string?> readKey) : ISteamGridDbClient
{
    private DateTimeOffset _retryAfter;
    private readonly SemaphoreSlim _network = new(2, 2);
    public static HttpClient CreateHttpClient() => new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
        AutomaticDecompression = DecompressionMethods.None
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public static bool IsImageUrl(Uri? url) => url is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true }
        && string.IsNullOrEmpty(url.UserInfo) && string.IsNullOrEmpty(url.Fragment)
        && url.Host.Equals("cdn2.steamgriddb.com", StringComparison.OrdinalIgnoreCase)
        && url.AbsolutePath.StartsWith("/", StringComparison.Ordinal);

    public async Task<ArtworkGame?> FindSteamGameAsync(int appId, CancellationToken cancellationToken = default)
    {
        if (appId <= 0) throw new ArtworkRequestException("Invalid Steam identity.");
        try
        {
            using var document = await GetJsonAsync($"games/steam/{appId}", cancellationToken);
            var item = Data(document);
            return new(PositiveId(item, "id"), Text(item, "name", 200));
        }
        catch (ArtworkRequestException e) when (e.Failure == ArtworkFailure.NotFound) { return null; }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        { throw new ArtworkRequestException("SteamGridDB returned unsupported identity data."); }
    }

    public async Task<IReadOnlyList<ArtworkGame>> SearchAsync(string term, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(term) || term.Length > 200 || term.Any(char.IsControl))
            throw new ArtworkRequestException("Enter a game title of 1–200 characters.");
        using var document = await GetJsonAsync("search/autocomplete/" + Uri.EscapeDataString(term.Trim()), cancellationToken);
        try
        {
            return Data(document).EnumerateArray().Take(50).Select(item => new ArtworkGame(
                PositiveId(item, "id"), Text(item, "name", 200))).DistinctBy(game => game.Id).ToArray();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        { throw new ArtworkRequestException("SteamGridDB returned unsupported game data."); }
    }

    private const string StaticFilter = "types=static&nsfw=false&humor=false&epilepsy=false";
    private const string StaticImageFilter = "mimes=image/png,image/jpeg&" + StaticFilter;

    public Task<IReadOnlyList<ArtworkCandidate>> GetPortraitsAsync(int gameId, CancellationToken cancellationToken = default)
        => GetCandidatesAsync("grids", gameId, $"dimensions=600x900,342x482,660x930&{StaticImageFilter}&limit=50", landscape: false, cancellationToken);

    public Task<IReadOnlyList<ArtworkCandidate>> GetHeroesAsync(int gameId, CancellationToken cancellationToken = default)
        => GetCandidatesAsync("heroes", gameId, StaticImageFilter, landscape: true, cancellationToken);

    // The logo endpoint accepts only PNG and WebP, and WebP is not decoded here.
    public Task<IReadOnlyList<ArtworkCandidate>> GetLogosAsync(int gameId, CancellationToken cancellationToken = default)
        => GetCandidatesAsync("logos", gameId, "mimes=image/png&" + StaticFilter, landscape: null, cancellationToken);

    /// <param name="landscape">Required orientation, or null to accept any shape.</param>
    private async Task<IReadOnlyList<ArtworkCandidate>> GetCandidatesAsync(string kind, int gameId, string query, bool? landscape,
        CancellationToken cancellationToken)
    {
        if (gameId <= 0) throw new ArtworkRequestException("Select a valid game match.");
        using var document = await GetJsonAsync($"{kind}/game/{gameId}?{query}", cancellationToken);
        try
        {
            var candidates = new List<ArtworkCandidate>();
            foreach (var item in Data(document).EnumerateArray().Take(50))
            {
                if (new[] { "nsfw", "humor", "epilepsy" }.Any(flag => item.TryGetProperty(flag, out var value) && value.ValueKind == JsonValueKind.True)) continue;
                if (item.TryGetProperty("tags", out var tags) && tags.EnumerateArray().Any(tag => tag.GetString() is "nsfw" or "humor" or "epilepsy")) continue;
                if (item.TryGetProperty("mime", out var mime) && mime.GetString() is not ("image/png" or "image/jpeg")) continue;
                if (item.TryGetProperty("type", out var type) && type.GetString() != "static") continue;
                var width = PositiveId(item, "width");
                var height = PositiveId(item, "height");
                if (landscape is { } wide && (wide ? width <= height : width >= height) || width > 4096 || height > 4096) continue;
                if (!Uri.TryCreate(Text(item, "url", 2048), UriKind.Absolute, out var url) || !IsImageUrl(url)) continue;
                var author = item.TryGetProperty("author", out var authorData) ? Text(authorData, "name", 200) : "Unknown";
                var score = item.TryGetProperty("score", out var rating) && rating.TryGetInt32(out var parsed) ? parsed : 0;
                // The thumbnail is optional: an unusable one falls back to the full image instead of dropping the cover.
                var thumbnail = item.TryGetProperty("thumb", out var thumb) && thumb.ValueKind == JsonValueKind.String
                    && thumb.GetString() is { Length: <= 2048 } address && Uri.TryCreate(address, UriKind.Absolute, out var small) && IsImageUrl(small) ? small : null;
                candidates.Add(new(PositiveId(item, "id"), url, width, height, author, score, thumbnail));
            }
            return candidates.DistinctBy(candidate => candidate.Id).ToArray();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        { throw new ArtworkRequestException("SteamGridDB returned unsupported artwork data."); }
    }

    public Task<byte[]> DownloadAsync(Uri imageUrl, CancellationToken cancellationToken = default)
    {
        if (!IsImageUrl(imageUrl)) throw new ArtworkRequestException("Artwork must use the supported SteamGridDB image host.");
        return RequestAsync(imageUrl, false, ArtworkImage.MaximumBytes, cancellationToken);
    }

    private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken cancellationToken)
    {
        var bytes = await RequestAsync(new Uri("https://www.steamgriddb.com/api/v2/" + path), true, 1024 * 1024, cancellationToken);
        try { return JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 24 }); }
        catch (JsonException) { throw new ArtworkRequestException("SteamGridDB returned invalid data."); }
    }

    private async Task<byte[]> RequestAsync(Uri url, bool authenticated, int maximumBytes, CancellationToken cancellationToken)
    {
        await _network.WaitAsync(cancellationToken);
        try { return await SendAsync(url, authenticated, maximumBytes, cancellationToken); }
        finally { _network.Release(); }
    }

    private async Task<byte[]> SendAsync(Uri url, bool authenticated, int maximumBytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_retryAfter > DateTimeOffset.UtcNow) throw new ArtworkRequestException("SteamGridDB is rate limiting requests. Try again later.", ArtworkFailure.RateLimit, _retryAfter);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (authenticated)
        {
            var key = readKey();
            if (!WindowsArtworkKeyStore.IsValidKey(key)) throw new ArtworkRequestException("Configure SteamGridDB in Settings → Artwork.", ArtworkFailure.Authentication);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
        request.Headers.UserAgent.ParseAdd("GameShelf/0.4");
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var delay = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromSeconds(60);
                _retryAfter = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(Math.Clamp(delay.TotalSeconds, 1, 3600));
                throw new ArtworkRequestException("SteamGridDB is rate limiting requests. Try again later.", ArtworkFailure.RateLimit, _retryAfter);
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new ArtworkRequestException("SteamGridDB rejected the request. Check the connection in Settings → Artwork.", ArtworkFailure.Authentication);
            if (response.StatusCode == HttpStatusCode.NotFound) throw new ArtworkRequestException("No matching SteamGridDB resource was found.", ArtworkFailure.NotFound);
            if (!response.IsSuccessStatusCode) throw new ArtworkRequestException("SteamGridDB is unavailable. Cached artwork is unchanged.");
            var mime = response.Content.Headers.ContentType?.MediaType;
            if (authenticated ? mime != "application/json" : mime is not ("image/png" or "image/jpeg"))
                throw new ArtworkRequestException("SteamGridDB returned an unsupported content type.");
            if (response.Content.Headers.ContentLength > maximumBytes) throw new ArtworkRequestException("SteamGridDB response exceeded the size limit.");
            using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            var contentLength = response.Content.Headers.ContentLength is >= 0 and <= int.MaxValue
                ? (int?)response.Content.Headers.ContentLength : null;
            return await ReadBoundedAsync(stream, maximumBytes, deadline.Token, contentLength);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new ArtworkRequestException("SteamGridDB request timed out. Cached artwork is unchanged."); }
        catch (HttpRequestException) { throw new ArtworkRequestException("Could not reach SteamGridDB. Cached artwork is unchanged."); }
        catch (IOException) { throw new ArtworkRequestException("Artwork transfer failed. Cached artwork is unchanged."); }
    }

    internal static async Task<byte[]> ReadBoundedAsync(Stream stream, int maximumBytes, CancellationToken cancellationToken, int? contentLength = null)
    {
        var initialCapacity = contentLength is > 0 && contentLength.Value <= maximumBytes ? contentLength.Value : 0;
        using var output = initialCapacity > 0 ? new MemoryStream(initialCapacity) : new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, 16 * 1024), cancellationToken)) != 0)
            {
                if (output.Length + read > maximumBytes) throw new ArtworkRequestException("Artwork response exceeded the size limit.");
                output.Write(buffer, 0, read);
            }
            return output.Length == output.Capacity && output.TryGetBuffer(out var segment) && segment.Offset == 0 && segment.Count == output.Length
                ? segment.Array!
                : output.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static JsonElement Data(JsonDocument document)
    {
        if (document.RootElement.GetProperty("success").ValueKind != JsonValueKind.True) throw new JsonException();
        return document.RootElement.GetProperty("data");
    }
    private static int PositiveId(JsonElement item, string property)
    {
        var value = item.GetProperty(property).GetInt32();
        return value > 0 ? value : throw new JsonException();
    }
    private static string Text(JsonElement item, string property, int maximumLength)
    {
        var value = item.GetProperty(property).GetString();
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength || value.Any(char.IsControl)) throw new JsonException();
        return value;
    }
}
