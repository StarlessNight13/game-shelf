using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Artwork;
using GameShelf.Core.Catalog;
using GameShelf.Core.Artwork;

namespace GameShelf.App.Presentation;

public sealed class GameCasePresentation
{
    public GameCasePresentation(GameEntry game, string? artworkDirectory = null, CachedGameArtwork? cachedArtwork = null)
    {
        Game = game;
        Tint = new SolidColorBrush((Color)ColorConverter.ConvertFromString(game.CoverTint));
        Tint.Freeze();
        Cover = cachedArtwork?.Cover?.Image ?? PreviewArtwork.Load(artworkDirectory, game.Id, "cover");
        Spine = cachedArtwork?.Spine?.Image ?? PreviewArtwork.Load(artworkDirectory, game.Id, "spine");
        CoverStretch = cachedArtwork?.Cover?.Selection.Fit == ArtworkFit.Fit ? Stretch.Uniform : Stretch.UniformToFill;
        SpineStretch = cachedArtwork?.Spine?.Selection.Fit == ArtworkFit.Fit ? Stretch.Uniform : Stretch.UniformToFill;
    }

    public GameEntry Game { get; }
    public string Title => Game.Title;
    public string Platform => Game.Platform;
    public string InvocationHelp => Game.IsDemo
        ? "Enter or Space shows the visual demo message. Demo cases never launch games."
        : "Enter or Space requests a launch after checking the local installation. " + Game.Installation?.State;
    public string CoverLabel => Game.IsDemo ? "DEMO ART" : "PLACEHOLDER ART";
    public string SpineLabel => Game.IsDemo ? "DEMO" : "NO ART";
    public Brush Tint { get; }
    public BitmapSource? Cover { get; }
    public BitmapSource? Spine { get; }
    public Stretch CoverStretch { get; }
    public Stretch SpineStretch { get; }
}
