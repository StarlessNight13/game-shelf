namespace GameShelf.Core.Artwork;

// Artwork data never changes a game's discovery identity or launch metadata.
public sealed record ArtworkGame(int Id, string Name);
public sealed record ArtworkCandidate(int Id, Uri ImageUrl, int Width, int Height, string Author, int Score = 0, Uri? ThumbnailUrl = null);
public enum ArtworkOrigin { Manual, Automatic, Derived }
/// <summary>Cover and Spine are the two Shelf faces; Dock optionally shows Hero, a wide image, instead of the cover and Logo instead of the title text.</summary>
public enum ArtworkFace { Cover, Spine, Hero, Logo }
public enum ArtworkFit { CenterCrop, Fit }

public interface ISteamGridDbClient
{
    Task<ArtworkGame?> FindSteamGameAsync(int appId, CancellationToken cancellationToken = default)
        => Task.FromResult<ArtworkGame?>(null);
    Task<IReadOnlyList<ArtworkGame>> SearchAsync(string term, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ArtworkCandidate>> GetPortraitsAsync(int gameId, CancellationToken cancellationToken = default);
    /// <summary>Wide hero banners, for Dock.</summary>
    Task<IReadOnlyList<ArtworkCandidate>> GetHeroesAsync(int gameId, CancellationToken cancellationToken = default);
    /// <summary>Transparent game logos of any shape, for Dock.</summary>
    Task<IReadOnlyList<ArtworkCandidate>> GetLogosAsync(int gameId, CancellationToken cancellationToken = default);
    Task<byte[]> DownloadAsync(Uri imageUrl, CancellationToken cancellationToken = default);
}
