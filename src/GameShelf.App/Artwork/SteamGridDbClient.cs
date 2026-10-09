using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using GameShelf.Core.Artwork;

namespace GameShelf.App.Artwork;

public sealed class ArtworkRequestException(string message) : Exception(message);

/// <summary>Explicit requests only. Production transport disables redirects and ambient credentials.</summary>
public sealed class SteamGridDbClient(HttpClient http, Func<string?> readKey) : ISteamGridDbClient
{
    private DateTimeOffset _retryAfter;
    public static HttpClient CreateHttpClient() => new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
        AutomaticDecompression = DecompressionMethods.None
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public static bool IsImageUrl(Uri? url) => url is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true }
        && string.IsNullOrEmpty(url.UserInfo) && string.IsNullOrEmpty(url.Fragment)
        && url.Host.Equals("cdn2.steamgriddb.com", StringComparison.OrdinalIgnoreCase)
        && url.AbsolutePath.StartsWith("/", StringComparison.Ordinal);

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

    public async Task<IReadOnlyList<ArtworkCandidate>> GetPortraitsAsync(int gameId, CancellationToken cancellationToken = default)
    {
        if (gameId <= 0) throw new ArtworkRequestException("Select a valid game match.");
        using var document = await GetJsonAsync($"grids/game/{gameId}?dimensions=600x900,342x482,660x930&mimes=image/png,image/jpeg&types=static&nsfw=false&humor=false&epilepsy=false&limit=50", cancellationToken);
        try
        {
            var candidates = new List<ArtworkCandidate>();
            foreach (var item in Data(document).EnumerateArray().Take(50))
            {
                var width = PositiveId(item, "width");
                var height = PositiveId(item, "height");
                if (width >= height || width > 4096 || height > 4096) continue;
                if (!Uri.TryCreate(Text(item, "url", 2048), UriKind.Absolute, out var url) || !IsImageUrl(url)) continue;
                var author = item.TryGetProperty("author", out var authorData) ? Text(authorData, "name", 200) : "Unknown";
                candidates.Add(new(PositiveId(item, "id"), url, width, height, author));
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
        cancellationToken.ThrowIfCancellationRequested();
        if (_retryAfter > DateTimeOffset.UtcNow) throw new ArtworkRequestException("SteamGridDB is rate limiting requests. Try again later.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (authenticated)
        {
            var key = readKey();
            if (!WindowsArtworkKeyStore.IsValidKey(key)) throw new ArtworkRequestException("Save your SteamGridDB API key before searching.");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
        request.Headers.UserAgent.ParseAdd("GameShelf/0.4");
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var delay = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromSeconds(60);
                _retryAfter = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(Math.Clamp(delay.TotalSeconds, 1, 3600));
                throw new ArtworkRequestException("SteamGridDB is rate limiting requests. Try again later.");
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new ArtworkRequestException("SteamGridDB rejected the request. Check your API key and account access.");
            if (response.StatusCode == HttpStatusCode.NotFound) throw new ArtworkRequestException("No matching SteamGridDB resource was found.");
            if (!response.IsSuccessStatusCode) throw new ArtworkRequestException("SteamGridDB is unavailable. Cached artwork is unchanged.");
            var mime = response.Content.Headers.ContentType?.MediaType;
            if (authenticated ? mime != "application/json" : mime is not ("image/png" or "image/jpeg"))
                throw new ArtworkRequestException("SteamGridDB returned an unsupported content type.");
            if (response.Content.Headers.ContentLength > maximumBytes) throw new ArtworkRequestException("SteamGridDB response exceeded the size limit.");
            using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            return await ReadBoundedAsync(stream, maximumBytes, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new ArtworkRequestException("SteamGridDB request timed out. Cached artwork is unchanged."); }
        catch (HttpRequestException) { throw new ArtworkRequestException("Could not reach SteamGridDB. Cached artwork is unchanged."); }
        catch (IOException) { throw new ArtworkRequestException("Artwork transfer failed. Cached artwork is unchanged."); }
    }

    internal static async Task<byte[]> ReadBoundedAsync(Stream stream, int maximumBytes, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) != 0)
        {
            if (output.Length + read > maximumBytes) throw new ArtworkRequestException("Artwork response exceeded the size limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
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
