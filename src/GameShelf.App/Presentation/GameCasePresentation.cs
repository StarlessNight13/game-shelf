using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.ComponentModel;
using GameShelf.App.Artwork;
using GameShelf.Core.Catalog;
using GameShelf.Core.Artwork;

namespace GameShelf.App.Presentation;

public sealed class GameCasePresentation : INotifyPropertyChanged
{
    private static readonly ConcurrentDictionary<string, Brush> TintCache = new(StringComparer.OrdinalIgnoreCase);
    private CaseLaunchState _launchState;
    private readonly Lazy<BitmapSource?> _sampleCover, _sampleSpine;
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
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        Interlocked.Increment(ref ArtworkRefreshDiagnostics.Presentations);
#endif
        Game = game;
        Tint = TintCache.GetOrAdd(game.CoverTint, static hex =>
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        });
        _sampleCover = new(() => PreviewArtwork.Load(artworkDirectory, game.Id, "cover"));
        _sampleSpine = new(() => PreviewArtwork.Load(artworkDirectory, game.Id, "spine"));
        UpdateArtwork(cachedArtwork);
    }

    internal void UpdateArtwork(CachedGameArtwork? cachedArtwork)
    {
        var previousCover = Cover;
        var previousSpine = Spine;
        var previousDockArtwork = DockArtwork;
        var previousTitle = ShowSpineTitle;
        var previousDerived = IsDerivedSpine;
        var previousCoverStretch = CoverStretch;
        var previousSpineStretch = SpineStretch;
        var previousSpineCrop = SpineCrop;
        var previousSpineBrush = SpineBrush;
        Cover = cachedArtwork?.Cover?.Image ?? _sampleCover.Value;
        Hero = cachedArtwork?.Hero?.Image;
        Logo = cachedArtwork?.Logo?.Image;
        Spine = cachedArtwork?.Spine?.Image ?? _sampleSpine.Value;
        ShowSpineTitle = Spine is null || cachedArtwork?.Spine?.Selection.Origin == ArtworkOrigin.Derived;
        IsDerivedSpine = cachedArtwork?.Spine?.Selection.Origin == ArtworkOrigin.Derived;
        CoverStretch = cachedArtwork?.Cover?.Selection.Fit == ArtworkFit.Fit ? Stretch.Uniform : Stretch.UniformToFill;
        var nextSpineFit = cachedArtwork?.Spine?.Selection.Fit ?? ArtworkFit.CenterCrop;
        SpineStretch = nextSpineFit == ArtworkFit.Fit ? Stretch.Uniform : Stretch.UniformToFill;
        SpineCrop = cachedArtwork?.Spine is not null && nextSpineFit == ArtworkFit.CenterCrop
            ? cachedArtwork.Spine.Selection.Crop?.NormalizeOrNull()
            : null;
        if (Spine is null)
            SpineBrush = null;
        else if (!ReferenceEquals(previousSpine, Spine) || previousSpineStretch != SpineStretch || !Equals(previousSpineCrop, SpineCrop) || SpineBrush is null)
            SpineBrush = ArtworkCropRenderer.CreateSpineBrush(Spine, nextSpineFit, SpineCrop, freeze: true);
        if (!ReferenceEquals(previousCover, Cover)) PropertyChanged?.Invoke(this, new(nameof(Cover)));
        if (!ReferenceEquals(previousDockArtwork, DockArtwork)) PropertyChanged?.Invoke(this, new(nameof(DockArtwork)));
        if (!ReferenceEquals(previousSpine, Spine)) PropertyChanged?.Invoke(this, new(nameof(Spine)));
        if (previousTitle != ShowSpineTitle) PropertyChanged?.Invoke(this, new(nameof(ShowSpineTitle)));
        if (previousDerived != IsDerivedSpine) PropertyChanged?.Invoke(this, new(nameof(IsDerivedSpine)));
        if (previousCoverStretch != CoverStretch) PropertyChanged?.Invoke(this, new(nameof(CoverStretch)));
        if (previousSpineStretch != SpineStretch) PropertyChanged?.Invoke(this, new(nameof(SpineStretch)));
        if (!Equals(previousSpineCrop, SpineCrop)) PropertyChanged?.Invoke(this, new(nameof(SpineCrop)));
        if (!ReferenceEquals(previousSpineBrush, SpineBrush)) PropertyChanged?.Invoke(this, new(nameof(SpineBrush)));
    }

    public GameEntry Game { get; }
    public string Title => Game.Title;
    public string Platform => Game.Platform;
    public string InvocationHelp => "Left-click, Enter or Space checks the local installation and launches. With Ctrl or Shift, shows the game's details instead. Right-click opens game actions."
        + (Game.IsDemo ? " Demo cases never launch games." : " " + Game.Installation?.State);
    public string CoverLabel => Game.IsDemo ? "DEMO ART" : "PLACEHOLDER ART";
    public string SpineLabel => Game.IsDemo ? "DEMO" : "NO ART";
    public Brush Tint { get; }
    public BitmapSource? Cover { get; private set; }
    /// <summary>The wide image chosen for Dock, if any. Shelf never shows it.</summary>
    public BitmapSource? Hero { get; private set; }
    /// <summary>Transparent image Dock shows instead of the title text, if any. Shelf never shows it.</summary>
    public BitmapSource? Logo { get; private set; }
    /// <summary>What Dock shows: the hero, or the cover when none is saved.</summary>
    public BitmapSource? DockArtwork => Hero ?? Cover;
    public BitmapSource? Spine { get; private set; }
    public bool ShowSpineTitle { get; private set; }
    public bool IsDerivedSpine { get; private set; }
    public Stretch CoverStretch { get; private set; }
    public Stretch SpineStretch { get; private set; }
    public ArtworkCrop? SpineCrop { get; private set; }
    public Brush? SpineBrush { get; private set; }
}
