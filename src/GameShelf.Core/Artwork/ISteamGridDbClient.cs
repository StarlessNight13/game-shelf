namespace GameShelf.Core.Artwork;

// Artwork data never changes a game's discovery identity or launch metadata.
public sealed record ArtworkGame(int Id, string Name);
public sealed record ArtworkCandidate(int Id, Uri ImageUrl, int Width, int Height, string Author, int Score = 0, Uri? ThumbnailUrl = null);
public enum ArtworkOrigin { Manual, Automatic, Derived }
public enum ArtworkFace { Cover, Spine }
public enum ArtworkFit { CenterCrop, Fit }

public interface ISteamGridDbClient
{
    Task<ArtworkGame?> FindSteamGameAsync(int appId, CancellationToken cancellationToken = default)
        => Task.FromResult<ArtworkGame?>(null);
    Task<IReadOnlyList<ArtworkGame>> SearchAsync(string term, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ArtworkCandidate>> GetPortraitsAsync(int gameId, CancellationToken cancellationToken = default);
    Task<byte[]> DownloadAsync(Uri imageUrl, CancellationToken cancellationToken = default);
}
