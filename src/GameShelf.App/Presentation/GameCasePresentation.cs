using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.ComponentModel;
using GameShelf.App.Artwork;
using GameShelf.Core.Catalog;
using GameShelf.Core.Artwork;

namespace GameShelf.App.Presentation;

public sealed class GameCasePresentation : INotifyPropertyChanged
{
    private CaseLaunchState _launchState;
    public event PropertyChangedEventHandler? PropertyChanged;
    public CaseLaunchState LaunchState
    {
        get => _launchState;
        internal set
        {
            if (_launchState == value) return;
            _launchState = value;
            PropertyChanged?.Invoke(this, new(nameof(LaunchState)));
        }
    }

    public GameCasePresentation(GameEntry game, string? artworkDirectory = null, CachedGameArtwork? cachedArtwork = null)
    {
        Game = game;
        Tint = new SolidColorBrush((Color)ColorConverter.ConvertFromString(game.CoverTint));
        Tint.Freeze();
        Cover = cachedArtwork?.Cover?.Image ?? PreviewArtwork.Load(artworkDirectory, game.Id, "cover");
        Spine = cachedArtwork?.Spine?.Image ?? PreviewArtwork.Load(artworkDirectory, game.Id, "spine");
        ShowSpineTitle = Spine is null || cachedArtwork?.Spine?.Selection.Origin == ArtworkOrigin.Derived;
        IsDerivedSpine = cachedArtwork?.Spine?.Selection.Origin == ArtworkOrigin.Derived;
        CoverStretch = cachedArtwork?.Cover?.Selection.Fit == ArtworkFit.Fit ? Stretch.Uniform : Stretch.UniformToFill;
        SpineStretch = cachedArtwork?.Spine?.Selection.Fit == ArtworkFit.Fit ? Stretch.Uniform : Stretch.UniformToFill;
    }

    public GameEntry Game { get; }
    public string Title => Game.Title;
    public string Platform => Game.Platform;
    public string InvocationHelp => "Left-click, Enter or Space checks the local installation and launches. Right-click opens game actions."
        + (Game.IsDemo ? " Demo cases never launch games." : " " + Game.Installation?.State);
    public string CoverLabel => Game.IsDemo ? "DEMO ART" : "PLACEHOLDER ART";
    public string SpineLabel => Game.IsDemo ? "DEMO" : "NO ART";
    public Brush Tint { get; }
    public BitmapSource? Cover { get; }
    public BitmapSource? Spine { get; }
    public bool ShowSpineTitle { get; }
    public bool IsDerivedSpine { get; }
    public Stretch CoverStretch { get; }
    public Stretch SpineStretch { get; }
}
