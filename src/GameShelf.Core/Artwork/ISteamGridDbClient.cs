namespace GameShelf.Core.Artwork;

// Artwork data never changes a game's discovery identity or launch metadata.
public sealed record ArtworkGame(int Id, string Name);
public sealed record ArtworkCandidate(int Id, Uri ImageUrl, int Width, int Height, string Author);
public enum ArtworkFace { Cover, Spine }
public enum ArtworkFit { CenterCrop, Fit }

public interface ISteamGridDbClient
{
    Task<IReadOnlyList<ArtworkGame>> SearchAsync(string term, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ArtworkCandidate>> GetPortraitsAsync(int gameId, CancellationToken cancellationToken = default);
    Task<byte[]> DownloadAsync(Uri imageUrl, CancellationToken cancellationToken = default);
}
