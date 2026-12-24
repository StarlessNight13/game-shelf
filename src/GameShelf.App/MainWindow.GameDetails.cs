using System.Windows;
using System.Windows.Threading;
using GameShelf.App.Artwork;
using GameShelf.App.Details;
using GameShelf.App.Hosting;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.App;

public partial class MainWindow
{
    private GameSpotlight? _spotlight;
    /// <summary>Set when a click elsewhere closed the panel; that same click may be asking for the same game.</summary>
    private (string GameId, long At)? _spotlightDismissed;
    /// <summary>Background checks replace this, because they must not open windows.</summary>
    internal Action<GameSpotlight> StartSpotlight { get; set; } = spotlight => spotlight.Begin();

    private void ShowGameDetails(IGameDetailsSource source, GameEntry original)
    {
        // A second Ctrl/Shift+click on the lit game turns it off again.
        var repeated = _spotlight?.GameId == original.Id
            || _spotlightDismissed is { } dismissed && dismissed.GameId == original.Id && Environment.TickCount64 - dismissed.At < 600;
        CloseGameDetails();
        _spotlightDismissed = null;
        if (repeated) return;
        CloseShelfFilterPanel();

        var spotlight = new GameSpotlight(source, original.Id,
            () => _host?.Monitors is { Count: > 0 } monitors ? monitors : DesktopNative.GetMonitors(),
            SystemParameters.ClientAreaAnimation, SystemParameters.HighContrast);
        var game = Preferences.ApplyMetadata(original);
        void Refresh() => spotlight.Panel.Show(GameDetails.Create(game, Preferences, _playtime, DateTimeOffset.Now, TimeZoneInfo.Local));
        void Changed(object? sender, EventArgs e) { Refresh(); spotlight.Rearrange(); }
        // A running session grows without raising an event.
        var minute = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(30) };
        minute.Tick += (_, _) => Refresh();
        var playtime = _playtime;
        if (playtime is not null) playtime.Changed += Changed;
        spotlight.Closed += (_, _) =>
        {
            minute.Stop();
            if (playtime is not null) playtime.Changed -= Changed;
            if (!ReferenceEquals(_spotlight, spotlight)) return;
            _spotlight = null;
            if (spotlight.ClosedByDeactivation) _spotlightDismissed = (spotlight.GameId, Environment.TickCount64);
            QueueUsageReprojection();
        };
        Refresh();
        var artwork = _cachedArtwork.GetValueOrDefault(original.Id);
        spotlight.Panel.ShowArtwork(artwork?.Cover?.Image ?? source.GetLitGame(original.Id)?.Artwork);
        spotlight.Panel.ShowLogo(artwork?.Logo?.Image);
        _spotlight = spotlight;
        minute.Start();
        StartSpotlight(spotlight);
        if (ReferenceEquals(_spotlight, spotlight) && !spotlight.Panel.HasLogo) _ = LoadLogoAsync(spotlight);
    }

    /// <summary>Shelf never loads logos, so the panel reads the saved one itself.</summary>
    private async Task LoadLogoAsync(GameSpotlight spotlight)
    {
        CachedGameArtwork artwork;
        try { artwork = await _artworkCache.LoadAsync(spotlight.GameId, new ArtworkDecodeTarget(1, 1), _launchLifetime.Token); }
        catch (OperationCanceledException) { return; }
        if (!ReferenceEquals(_spotlight, spotlight) || artwork.Logo?.Image is not { } logo) return;
        spotlight.Panel.ShowLogo(logo);
        spotlight.Rearrange();
    }

    private void CloseGameDetails(bool animate = true) => _spotlight?.Close(animate);
}
