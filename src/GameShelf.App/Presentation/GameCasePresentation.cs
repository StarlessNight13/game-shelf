using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Artwork;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Presentation;

public sealed class GameCasePresentation
{
    public GameCasePresentation(GameEntry game, string? artworkDirectory = null)
    {
        Game = game;
        Tint = new SolidColorBrush((Color)ColorConverter.ConvertFromString(game.CoverTint));
        Tint.Freeze();
        Cover = PreviewArtwork.Load(artworkDirectory, game.Id, "cover");
        Spine = PreviewArtwork.Load(artworkDirectory, game.Id, "spine");
    }

    public GameEntry Game { get; }
    public string Title => Game.Title;
    public string Platform => Game.Platform;
    public string CoverLabel => Game.IsDemo ? "DEMO ART" : "PLACEHOLDER ART";
    public string SpineLabel => Game.IsDemo ? "DEMO" : "NO ART";
    public Brush Tint { get; }
    public BitmapSource? Cover { get; }
    public BitmapSource? Spine { get; }
}
