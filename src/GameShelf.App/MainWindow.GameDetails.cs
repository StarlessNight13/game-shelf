using System.Windows;
using System.Windows.Threading;
using GameShelf.App.Artwork;
using GameShelf.App.Audio;
using GameShelf.App.Controls;
using GameShelf.App.Details;
using GameShelf.App.Hosting;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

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
        var opened = false;
        spotlight.Closed += (_, _) =>
        {
            if (opened && !_closing) _sounds.Play(SoundCue.DetailsClose);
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
        if (!ReferenceEquals(_spotlight, spotlight)) return; // The game was no longer on screen.
        opened = true;
        _sounds.Play(SoundCue.DetailsOpen);
        if (!spotlight.Panel.HasLogo) _ = LoadLogoAsync(spotlight);
    }

    /// <summary>Shelf never loads logos, so the panel reads the saved one itself.</summary>
    private async Task LoadLogoAsync(GameSpotlight spotlight)
    {
        System.Windows.Media.Imaging.BitmapSource? logo;
        try { logo = await _artworkCache.LoadLogoAsync(spotlight.GameId, _launchLifetime.Token); }
        catch (OperationCanceledException) { return; }
        if (!ReferenceEquals(_spotlight, spotlight) || logo is null) return;
        spotlight.Panel.ShowLogo(logo);
        spotlight.Rearrange();
    }

    private async Task OpenInstallFolderAsync(GameEntry game)
    {
        var opened = false;
        try
        {
            // A sleeping drive can take seconds to answer.
            var folder = await Task.Run(() => InstallFolder.Find(game));
            if (_closing) return;
            if (folder is not null) { InstallFolder.Open(folder); opened = true; }
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        if (!opened) FluentDialog.Show(IsVisible ? this : null, "The game's folder could not be opened. It may have been moved or removed; refresh the library to check.", "Could not open folder");
    }

    private void CloseGameDetails(bool animate = true) => _spotlight?.Close(animate);
}
