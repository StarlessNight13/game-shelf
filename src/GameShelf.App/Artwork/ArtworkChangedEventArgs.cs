namespace GameShelf.App.Artwork;

public sealed class ArtworkChangedEventArgs(string gameId) : EventArgs
{
    public string GameId { get; } = gameId;
}
