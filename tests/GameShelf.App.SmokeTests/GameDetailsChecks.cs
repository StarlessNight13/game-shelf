using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Controls;
using GameShelf.App.Details;
using GameShelf.App.Hosting;
using GameShelf.App.Playtime;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Playtime;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

/// <summary>Nothing here opens a window: views stay in hidden sources and the spotlight's start is replaced.</summary>
internal static partial class Program
{
    private static async Task CheckGameDetailsAsync()
    {
        CheckSpotlightLayout();
        CheckSpotlightLight();
        await CheckSpotlightFollowsAsync();
        await CheckDetailsPanelAsync();
        CheckShelfDetailsGesture();
        CheckDockDetailsGesture();
        CheckInstallFolder();
        Console.WriteLine("PASS: details placement, light, panel states and Ctrl/Shift gestures in Shelf and Dock (no windows shown).");
    }

    private static void CheckSpotlightLayout()
    {
        var panel = new Size(360, 330);
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
            foreach (var origin in new[] { new Point(0, 0), new Point(-2560, 200) })
            {
                var monitor = new Rect(origin, new Size(2560, 1440));
                var work = new Rect(origin, new Size(2560, 1392));
                foreach (var position in new[] { 0.0, 0.5, 1.0 })
                    foreach (var size in new[] { new Size(294, 430), new Size(110, 120) })
                    {
                        var (width, height) = (size.Width * scale, size.Height * scale);
                        var cover = new Rect(monitor.Left + (monitor.Width - width) * position, work.Bottom - height, width, height);
                        var layout = SpotlightLayout.Calculate(cover, monitor, work, scale, panel);
                        var context = $"at {scale} x, position {position}, cover {size}";
                        Require(work.Contains(layout.Panel), "The panel left the work area " + context);
                        Require(monitor.Contains(layout.Window) && layout.Window.Contains(cover), "The light leaves its monitor or misses the game " + context);
                        Require(Math.Abs(layout.Window.Left + layout.Cover.Left * scale - cover.Left) < 0.01
                            && Math.Abs(layout.Window.Top + layout.Cover.Top * scale - cover.Top) < 0.01, "The light is not on the game " + context);
                        var fits = cover.Top - work.Top >= (panel.Height + 60) * scale;
                        Require(!fits || layout.Panel.Bottom < cover.Top, "The panel covers the game although there is room " + context);
                        Require(layout.BeamHalfWidth > layout.Cover.Width / 2, "The beam must widen upward " + context);
                    }
            }
        var small = SpotlightLayout.Calculate(new Rect(500, 300, 441, 645), new Rect(0, 0, 1280, 720), new Rect(0, 0, 1280, 680), 1.5, new Size(360, 900));
        Require(small.Panel.Top >= 0 && small.Panel.Bottom <= 680, "A panel taller than the screen must be limited to it.");
    }

    private static void CheckSpotlightLight()
    {
        Require(SpotlightLight.FromCover(null) == SpotlightLight.Fallback && SpotlightLight.FromCover(Colors.Black) == SpotlightLight.Fallback,
            "Games without a usable color must get the warm light.");
        var blue = SpotlightLight.FromCover(Color.FromRgb(10, 20, 80));
        Require(blue.B == 255 && blue.R is > 100 and < 160 && blue.G > blue.R, $"A dark blue cover must give bright blue light, not {blue}.");
        Require(SpotlightLight.FromCover(Color.FromRgb(90, 90, 90)) is { B: > 235 } slate && slate.B > slate.R + 40, "A gray cover must give slate, not white fog.");

        // A mostly near-black brown cover with orange, less teal and cream lettering glows teal, muted where it covers a wide area.
        var cover = new byte[100 * 4];
        for (var i = 0; i < 100; i++) new byte[][] { [12, 17, 24, 255], [70, 75, 35, 255], [200, 220, 232, 255], [70, 110, 200, 255] }[i < 65 ? 0 : i < 80 ? 1 : i < 85 ? 2 : 3].CopyTo(cover, i * 4);
        var teal = SpotlightLight.FromCover(SpotlightLight.Sample(BitmapSource.Create(10, 10, 96, 96, PixelFormats.Bgra32, null, cover, 40)));
        var muted = SpotlightLight.Muted(teal);
        Require(teal.G > teal.R + 60 && teal.B > teal.R + 60 && muted.G < 190 && muted.G > muted.R + 40, $"The light must take the cover's color, not its darkest shade: {teal}, {muted}.");
        Require(SpotlightLight.Sample(null) is null, "Missing artwork has no color.");

        var layout = SpotlightLayout.Calculate(new Rect(800, 610, 294, 430), new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), 1, new Size(360, 330));
        var center = layout.Cover.Left + layout.Cover.Width / 2;
        var beam = Alpha(SpotlightLight.Beam(layout, blue), layout);
        Require(beam(center, layout.Cover.Top - 20) > 45 && beam(center, layout.Cover.Top - 20) > beam(center, layout.BeamTop + 60)
            && beam(center, layout.Cover.Top + 60) == 0, "The beam must start at the game and fade upward.");
        Require(beam(layout.Cover.Left + 20, layout.Cover.Top - 10) > 30 && beam(layout.Cover.Right - 20, layout.Cover.Top - 10) > 30,
            "The beam must leave the whole top edge, not one point.");
        var glow = Alpha(SpotlightLight.Glow(layout, blue), layout);
        foreach (var point in new[] { new Point(layout.Cover.Left - 6, layout.Cover.Top + 215), new Point(layout.Cover.Right + 6, layout.Cover.Top + 215) })
            Require(glow(point.X, point.Y) > 80, "The game must glow along its sides.");
        Require(glow(center, layout.Cover.Top - 12) < 60, "The light above the game must stay a thin line, not a haze.");
        Require(glow(center, layout.Cover.Top + 215) is > 10 and < 80, "The game's face must be lit but stay readable.");
        var shade = Alpha(SpotlightLight.Shade(layout), layout);
        Require(shade(center, layout.Cover.Top - 120) > 85 && shade(layout.Cover.Left - 20, layout.Cover.Top + 200) > 75
            && shade(center, layout.Cover.Top + 200) == 0 && shade(2, layout.Size.Height / 2) < 12 && shade(layout.Size.Width - 2, layout.Size.Height / 2) < 12,
            "Only the area around the beam and the game may be darkened.");

        // The details have no card: the dark behind them must be strong enough to read on and end without an edge.
        var text = layout.Details;
        Require(shade(text.Left + 40, text.Top + 60) > 70 && Enumerable.Range(0, 200).Select(i => shade(text.Left + 40 - i, text.Top + 60)).ToArray() is var side
            && side.Zip(side.Skip(1)).All(pair => Math.Abs(pair.First - pair.Second) < 10), "The dark behind the details is too weak or has an edge.");

        // A Dock cover: higher in the middle than at its sides.
        var curved = layout.Along(Geometry.Parse("M 0,60 L 147,0 L 294,60 L 294,430 L 0,430 Z"));
        Require(Math.Abs(curved.TopAt(center) - layout.Cover.Top) < 3 && Math.Abs(curved.TopAt(layout.Cover.Left) - layout.Cover.Top - 60) < 3
            && Math.Abs(curved.TopAt(layout.Cover.Left + 73.5) - layout.Cover.Top - 30) < 3, "The light must follow a curved upper edge.");
        Require(Alpha(SpotlightLight.Beam(curved, blue), curved)(layout.Cover.Left + 12, layout.Cover.Top + 30) > 30,
            "The beam must reach down to the lower sides of a curved cover.");

        var foot = layout.Cover.Top + 60;
        var widths = Enumerable.Range(0, 11).Select(i => SpotlightLight.HalfWidth(curved, foot + (layout.BeamTop - foot) * i / 10)).ToArray();
        Require(Math.Abs(widths[0] - layout.Cover.Width / 2) < 1 && widths.Zip(widths.Skip(1)).All(pair => Math.Abs(pair.Second - pair.First - (widths[10] - widths[0]) / 10) < 0.5),
            "The beam's sides must be straight down to the corners of a curved cover.");

        // Drawn off the UI thread, and only again when something about the light changed.
        var pictures = Task.Run(() => SpotlightPictures.Draw(layout, blue)).GetAwaiter().GetResult();
        Require(new[] { pictures.Shade, pictures.Glow, pictures.Beam, pictures.EvenRays, pictures.OddRays }.All(picture => picture.IsFrozen),
            "The light's pictures must be usable on the UI thread.");
        const string arch = "M 0,60 L 147,0 L 294,60 L 294,430 L 0,430 Z";
        Require(curved.HasSameLight(layout.Along(Geometry.Parse(arch))) && !curved.HasSameLight(layout)
            && !layout.HasSameLight(SpotlightLayout.Calculate(new Rect(830, 610, 294, 430), new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), 1, new Size(360, 330)))
            && !layout.HasSameLight(SpotlightLayout.Calculate(new Rect(800, 610, 294, 430), new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), 1, new Size(360, 380))),
            "The light must be kept while nothing changed, and redrawn for another edge, place or panel size.");

        // A cover that is still growing: the lines follow at once, the opening and the dust go on.
        var growing = new SpotlightBeam(layout, blue, null, pictures);
        growing.Start(motion: true);
        var grown = layout.At(new Rect(794, 600, 306, 440), Geometry.Parse("M 0,60 L 153,0 L 306,60 L 306,440 L 0,440 Z"));
        Require(Math.Abs(grown.Drift(curved) - 10) < 1 && layout.At(new Rect(800, 610, 294, 430), null).Drift(layout) < 0.01
            && Math.Abs(grown.Cover.Width - 306) < 0.01 && Math.Abs(grown.TopAt(grown.Cover.Left) - grown.Cover.Top - 60) < 1,
            "The light must measure where the game is now.");
        growing.Trace(grown, null);
        Require(growing.Traced == grown && growing.Drawn == layout, "Following a moving game must not wait for new pictures.");
        growing.Show(grown, null, pictures);
        Require(growing.Drawn == grown && growing.IsMoving, "New pictures must not stop the dust.");
        growing.Stop();

        var still = new SpotlightBeam(layout, blue, null, pictures);
        still.Start(motion: false);
        Require(!still.IsMoving && still.Children.Cast<UIElement>().All(item => item.Opacity == 1), "Reduced motion must show the finished light without movement.");
        var moving = new SpotlightBeam(layout, blue, null, pictures);
        moving.Start(motion: true);
        Require(moving.IsMoving, "The dust must drift while the light is on.");
        moving.Stop();
        Require(!moving.IsMoving, "Closing must stop the dust.");

        static Func<double, double, int> Alpha(BitmapSource bitmap, SpotlightLayout layout)
        {
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            return (x, y) => pixels[((int)(y / layout.Size.Height * bitmap.PixelHeight) * bitmap.PixelWidth
                + (int)(x / layout.Size.Width * bitmap.PixelWidth)) * 4 + 3];
        }
    }

    /// <summary>The cover may keep growing after the light came on; the light must end up exactly on it.</summary>
    private static async Task CheckSpotlightFollowsAsync()
    {
        var screen = new Rect(0, 0, 1920, 1080);
        var source = new MovingGame { Game = new(new Rect(800, 610, 294, 430), null, null) };
        var spotlight = new GameSpotlight(source, "game", () => [new DesktopMonitor("", screen, screen, true)], motion: false, highContrast: false);
        SetField(spotlight, "_light", new SpotlightWindow("Test light", clickThrough: true)); // Never shown.
        SetField(spotlight, "_bounds", source.Game.Bounds);
        SetField(spotlight, "_lit", true);
        InvokePrivate(spotlight, "ShowLight", InvokePrivate(spotlight, "Arrange")!);
        await DrawnAsync();
        var beam = (SpotlightBeam)GetField(spotlight, "_beam")!;

        // Less than the distance that moves the details, and with another upper edge.
        source.Game = new(new Rect(792, 600, 310, 440), Geometry.Parse("M 0,40 L 155,0 L 310,40 L 310,440 L 0,440 Z"), null);
        InvokePrivate(spotlight, "Track");
        Require(beam.Traced.Drift(beam.Drawn.At(source.Game.Bounds, source.Game.Outline)) < 0.01, "The lines must stay on a moving game.");
        Require(!(bool)GetField(spotlight, "_drawing")!, "The soft light must wait until the game rests.");
        InvokePrivate(spotlight, "Track");
        await DrawnAsync();
        Require(ReferenceEquals(beam, GetField(spotlight, "_beam")) && beam.Drawn.Drift(beam.Drawn.At(source.Game.Bounds, source.Game.Outline)) < 0.01,
            "The light kept an old shape after the game came to rest.");
        InvokePrivate(spotlight, "Track");
        Require(!(bool)GetField(spotlight, "_drawing")!, "A resting game must not be drawn again.");
        spotlight.Close(animate: false);

        async Task DrawnAsync()
        {
            for (var i = 0; i < 500 && (bool)GetField(spotlight, "_drawing")!; i++) await Task.Delay(10);
            Require(!(bool)GetField(spotlight, "_drawing")!, "The light was not drawn in time.");
        }
    }

    private sealed class MovingGame : IGameDetailsSource
    {
        internal required LitGame Game { get; set; }
        public LitGame? GetLitGame(string gameId) => Game;
        public void HoldGame(string? gameId) { }
    }

    private sealed class NothingRunning : IPlaytimeProbe
    {
        public IReadOnlyList<GameSighting>? Capture(PlaytimeTargets targets) => [];
    }

    private static async Task CheckDetailsPanelAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "GameShelf-details-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTimeOffset(2026, 12, 24, 20, 0, 0, TimeSpan.Zero);
            var game = new GameEntry("steam:1", "Played", "STEAM", "#384F63", Installation: new("steam", "1", @"C:\Games\Played", InstallationState.Installed));
            var epic = new GameEntry("epic:2", "Unknown", "EPIC", "#384F63", Installation: new("epic", "2", @"C:\Games\Epic", InstallationState.Installed));
            var demo = new GameEntry("demo-1", "Demo", "DEMO", "#384F63", IsDemo: true);
            var store = new PlaytimeStore(Path.Combine(folder, "playtime.json"));
            await store.LoadAsync();
            var end = now.AddDays(-1);
            await store.SaveAsync(new()
            {
                Sessions = [new("steam:1", "Played", end.AddHours(-2), end, 7200, PlaySessionEnd.Exited)],
                Totals = new() { ["steam:1"] = new(7200, 1, end) }
            });
            var settings = new UserSettings { Metadata = new() { ["steam:1"] = new("Played", "Finish the last chapter.") } };
            settings = settings with { BoardWidgets = settings.BoardWidgets with { FavoriteIds = ["steam:1"] } };
            using var playtime = new PlaytimeService(store, new NothingRunning(), () => null, () => settings);
            await playtime.LoadAsync();
            GameDetails Of(GameEntry entry) => GameDetails.Create(entry, settings, playtime, now, TimeZoneInfo.Utc);

            var details = Of(game);
            Require(details is { Summary: "STEAM · Installed · ★ Favorite", LastPlayed: "Yesterday", Message: null, Notes: "Finish the last chapter.", IsWaiting: false }
                && details.Stats is { TotalSeconds: 7200, Sessions: 1, IsPlaying: false }, "The details of a played game are wrong: " + details);
            Require(Of(epic) is { Stats: null, IsWaiting: false } unknown && unknown.Message!.Contains("launch executable"), "An untrackable game must say how to track it.");
            Require(Of(demo) is { Stats: null, IsWaiting: false } shown && shown.Summary == "DEMO · Demo" && shown.Message!.Contains("Demo"), "A demo must not show playtime.");
            settings = settings with { TrackPlaytime = false };
            Require(Of(game) is { Stats: not null } off && off.Message!.Contains("tracking is off"), "Turned-off tracking must be stated next to the old figures.");
            Require(GameDetails.Create(game, settings, null, now, TimeZoneInfo.Utc) is { Stats: null, IsWaiting: false }, "Details must work before the history has loaded.");

            var panel = new GameDetailsPanel(SpotlightLight.Fallback, highContrast: false);
            var requests = new List<string>();
            panel.CloseRequested += (_, _) => requests.Add("close");
            panel.Show(details);
            var full = panel.MeasureContent().Height;
            Require(panel.Total.Text == "2 h" && panel.Chart.Children.Count == PlaytimeStats.Days && panel.Figures.Visibility == Visibility.Visible
                && full is > 250 and < 460, $"The panel does not show its figures ({full} high).");
            panel.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(string.Join(",", requests) == "close", "The close button does not ask to close.");
            panel.Show(Of(demo));
            Require(panel.Figures.Visibility == Visibility.Collapsed && panel.MeasureContent().Height < full,
                "A demo must collapse the figures.");
            // Notes: short ones stand alone, long ones open on request and can be scrolled by keyboard.
            panel.Show(details);
            panel.MeasureContent();
            Require(panel.NotesToggle.Visibility == Visibility.Collapsed, "Short notes must not offer more.");
            panel.Show(details with { Notes = string.Join("\n", Enumerable.Range(1, 60).Select(i => "Line " + i)) });
            var cut = panel.MeasureContent().Height;
            var resized = 0;
            panel.SizeRequested += (_, _) => resized++;
            Require(panel.NotesToggle.Visibility == Visibility.Visible && panel.Notes.DesiredSize.Height <= 56, "Long notes must start short, with a way to open them.");
            panel.NotesToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var open = panel.MeasureContent().Height;
            Require(resized == 1 && open > cut + 500 && Equals(panel.NotesToggle.Content, "Show less"), $"Opening the notes must show all of them: {cut}, {open}.");
            panel.Height = 400;
            panel.Measure(new Size(panel.Width, 400));
            panel.Arrange(new Rect(0, 0, panel.Width, 400));
            panel.UpdateLayout();
            Require(panel.Scroll(Key.End) && !panel.Scroll(Key.A), "Only scrolling keys may scroll the details.");
            panel.UpdateLayout();
            Require(panel.Scroller.VerticalOffset > 0, "The keyboard cannot reach the end of long details.");
            panel.NotesToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(Math.Abs(panel.MeasureContent().Height - cut) < 1, "Closing the notes must restore the panel.");

            // Known only from Steam: its figures, and no claims about sessions.
            settings = settings with { TrackPlaytime = true, UseSteamPlaytime = true };
            IReadOnlyDictionary<string, SteamPlaytime>? figures = new Dictionary<string, SteamPlaytime> { ["1"] = new(360000, now, 0), ["7"] = new(7200, now.AddDays(-1), 3600) };
            var (awake, changes) = (TimeSpan.Zero, 0);
            using var withSteam = new PlaytimeService(store, new NothingRunning(), () => null, () => settings, awake: () => awake, steam: () => Task.FromResult<IReadOnlyDictionary<string, SteamPlaytime>?>(figures));
            await withSteam.LoadAsync();
            withSteam.Changed += (_, _) => changes++;
            var onlySteam = game with { Id = "steam:7", Installation = game.Installation! with { PlatformId = "7" } };
            panel.Show(GameDetails.Create(onlySteam, settings, withSteam, now, TimeZoneInfo.Utc));
            Require(panel is { Total.Text: "2 h", TotalCaption.Text: "Total on Steam", LastPlayed.Text: "Yesterday", SessionsCaption.Text: "Last 2 weeks", Sessions.Text: "1 h" }
                && panel.RecordedFigures.Visibility == Visibility.Collapsed && panel.Message.Text.StartsWith("Sessions and the daily chart")
                && panel.Message.Opacity == 0.5 && panel.MessageFrame.BorderThickness.Left == 1, "A game known only from Steam is shown wrong.");
            panel.Show(GameDetails.Create(game, settings, withSteam, now, TimeZoneInfo.Utc));
            Require(panel is { Total.Text: "100 h", Average.Text: "2 h", Sessions.Text: "1", SessionsCaption.Text: "Sessions" } && panel.RecordedFigures.Visibility == Visibility.Visible,
                "Steam's total must not change the recorded figures.");
            figures = null;
            awake += TimeSpan.FromMinutes(2);
            await withSteam.PollAsync();
            Require(changes == 0 && withSteam.Total("steam:7") is { ActiveSeconds: 7200 }, "An unreadable moment must keep Steam's last figures.");
            figures = new Dictionary<string, SteamPlaytime> { ["7"] = new(9000, now, 3600) };
            await withSteam.PollAsync();
            Require(changes == 0, "Steam's file must not be read on every look.");
            awake += TimeSpan.FromMinutes(2);
            await withSteam.PollAsync();
            Require(changes == 1 && withSteam.Total("steam:7") is { ActiveSeconds: 9000 } && withSteam.Recorded("steam:7") is null, "New Steam figures did not arrive.");
            settings = settings with { UseSteamPlaytime = false };
            Require(withSteam.Total("steam:7") is null && withSteam.Total("steam:1") is { ActiveSeconds: 7200 }, "The switch must leave only recorded figures.");
            panel.Show(Of(demo));

            Require(panel.Message.Opacity > 0.8 && panel.MessageFrame.BorderThickness.Left == 0, "Only the waiting message may be quiet.");

            var padded = new byte[20 * 10 * 4];
            for (var y = 3; y < 7; y++) for (var x = 5; x < 15; x++) padded[(y * 20 + x) * 4 + 3] = 255;
            var logo = GameDetailsPanel.WithoutPadding(BitmapSource.Create(20, 10, 96, 96, PixelFormats.Bgra32, null, padded, 80));
            Require(logo is { PixelWidth: 10, PixelHeight: 4 }, "A logo's clear border must not push it out of line.");
            panel.ShowLogo(logo);
            panel.MeasureContent();
            panel.Arrange(new Rect(panel.DesiredSize));
            double Top(UIElement item) => item.TranslatePoint(default, panel).Y;
            Require(Math.Abs(Top(panel.CloseButton) - Top(panel.Logo)) < 0.5, $"The close button must start level with the logo: {Top(panel.CloseButton)}, {Top(panel.Logo)}.");
            panel.ShowLogo(null);

            var art = BitmapSource.Create(2, 3, 96, 96, PixelFormats.Bgr32, null, new byte[24], 8);
            var narrow = panel.MeasureContent().Width;
            panel.ShowArtwork(art);
            Require(panel.Artwork.Visibility == Visibility.Visible && panel.MeasureContent().Width > narrow + 150, "The game's picture must stand beside the texts.");
            panel.ShowArtwork(null);
            Require(panel.Artwork.Visibility == Visibility.Collapsed && panel.MeasureContent().Width == narrow, "Games without artwork must not leave a gap.");
            var plain = new GameDetailsPanel(SpotlightLight.Fallback, highContrast: true);
            plain.ShowArtwork(art);
            Require(plain.Artwork.Visibility == Visibility.Collapsed && plain.Texts.Effect is null, "High Contrast must stay plain.");

            // Development samples: every library position has its own pattern, demos included, and nothing reaches the disk.
            var library = Enumerable.Range(0, SamplePlaytime.Patterns).Select(i => new GameEntry("demo-" + i, "Sample " + i, "DEMO", "#384F63", IsDemo: true)).ToArray();
            settings = settings with { TrackPlaytime = true };
            var files = Directory.GetFiles(folder).Length;
            using var samples = new PlaytimeService(null, new NothingRunning(), () => library, () => settings);
            await samples.LoadAsync();
            var shows = library.Select(entry => GameDetails.Create(entry, settings, samples, DateTimeOffset.Now, TimeZoneInfo.Local)).ToArray();
            Require(shows.Count(item => item.Stats is null) == 1 && shows.All(item => item.Summary.Contains("Sample data"))
                && shows.Where(item => item.Stats is not null).Select(item => item.Stats!.TotalSeconds).Distinct().Count() == SamplePlaytime.Patterns - 1,
                "Samples must cover played and unplayed games and be marked.");
            foreach (var entry in library)
            {
                var sessions = samples.Sessions(entry.Id);
                Require(sessions.All(item => item.EndedUtc <= DateTimeOffset.UtcNow) && sessions.Zip(sessions.Skip(1)).All(pair => pair.First.StartedUtc >= pair.Second.EndedUtc)
                    && (samples.Total(entry.Id)?.Sessions ?? 0) == sessions.Count, "Sample sessions must not overlap, lie in the future or be added twice.");
            }
            Require(await samples.DeleteAsync(samples.Sessions("demo-0")[0]) && await samples.ClearAllAsync() && samples.Total("demo-0") is null,
                "Deleting and clearing must work on samples.");
            samples.Dispose();
            Require(Directory.GetFiles(folder).Length == files, "Samples must never be saved.");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    /// <summary>Checks the path and the request only; Explorer is never started.</summary>
    private static void CheckInstallFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "GameShelf-folder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder, "game.exe");
            File.WriteAllText(file, "");
            GameEntry At(string path, InstallationState state = InstallationState.Installed) =>
                new("steam:1", "Game", "STEAM", "#384F63", Installation: new("steam", "1", path, state));
            Require(InstallFolder.Find(At(folder)) == folder + Path.DirectorySeparatorChar, "An existing folder must be found.");
            foreach (var path in new[] { file, folder + "-missing", "game", @"\\server\share", "//server/share", @"\\?\" + folder, folder + ":stream", "https://example.com", "" })
                Require(InstallFolder.Find(At(path)) is null, "Not a local folder, but accepted: " + path);
            var missing = At(folder, InstallationState.Missing);
            var demo = At(folder) with { IsDemo = true };
            Require(!InstallFolder.IsOffered(missing) && InstallFolder.Find(missing) is null && !InstallFolder.IsOffered(demo) && InstallFolder.Find(demo) is null
                && !InstallFolder.IsOffered(At(folder) with { Installation = null }) && InstallFolder.IsOffered(At(folder, InstallationState.Incomplete)),
                "Demos and missing installs have no folder to open.");
            Require(InstallFolder.CreateStartInfo(folder) is { UseShellExecute: true, Verb: "explore", Arguments: "" } start && start.FileName == folder,
                "A folder may only be opened with the shell's folder verb.");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void CheckShelfDetailsGesture()
    {
        var shelf = new ShelfView();
        using var source = CreateHiddenBoardSource(shelf, new Size(1040, shelf.Height));
        shelf.ShowGames(RefreshGames, null, null);
        ArrangeDetached(shelf, new Size(1040, shelf.Height));
        var cases = Descendants<GameCase>(shelf).ToArray();
        var log = new List<string>();
        shelf.CaseInvoked += (_, game) => log.Add("launch " + game.Id);
        shelf.GameActionRequested += (_, request) => log.Add(request.Action + " " + request.Game.Id);
        string Click(bool? press, bool held)
        {
            log.Clear();
            shelf.DetailsKeyHeld = () => held;
            SetField(shelf, "_pressForDetails", press);
            cases[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return string.Join(",", log);
        }
        var id = RefreshGames[1].Id;
        Require(Click(false, false) == "launch " + id, "A plain click must launch.");
        Require(Click(true, false) == "Details " + id, "The key held at the press must open details without launching.");
        Require(Click(false, true) == "launch " + id, "A key pressed after the button went down must not change the click.");
        Require(Click(null, true) == "Details " + id && Click(null, false) == "launch " + id, "Enter must follow the key held with it.");

        var details = (IGameDetailsSource)shelf;
        var highlights = 0;
        shelf.GameHighlighted += (_, _) => highlights++;
        details.HoldGame(id);
        Require(ReferenceEquals(GetField(shelf, "_activeCase"), cases[1]), "Open details must keep the cover expanded.");
        InvokePrivate(shelf, "UpdatePointer", cases[2].TranslatePoint(new Point(cases[2].ActualWidth / 2, cases[2].ActualHeight / 2), shelf), true);
        Require(ReferenceEquals(GetField(shelf, "_activeCase"), cases[1]) && highlights == 0, "Hover took the light away from its game.");
        details.HoldGame(null);
        Require(!ReferenceEquals(GetField(shelf, "_activeCase"), cases[1]), "Closing details left the cover expanded.");
        details.HoldGame(id);
        shelf.ShowGames(RefreshGames, null, null, force: true);
        Require(GetField(shelf, "_heldId") is null && details.GetLitGame("missing") is null, "A rebuilt Shelf kept an old hold.");
    }

    private static void CheckDockDetailsGesture()
    {
        var dock = new DockView();
        var size = new Size(dock.LiquidMetrics.StageWidth, dock.LiquidMetrics.StageHeight);
        using var source = CreateHiddenBoardSource(dock, size);
        dock.SetGames(RefreshGames);
        size = new Size(dock.LiquidMetrics.StageWidth, dock.LiquidMetrics.StageHeight);
        ArrangeDetached(dock, size);
        dock.SettleLiquidForTesting();
        var log = new List<string>();
        dock.GameLaunchRequested += (_, game) => log.Add("launch " + game.Id);
        dock.GameActionRequested += (_, request) => log.Add(request.Action + " " + request.Game.Id);
        SetField(dock, "_focusId", RefreshGames[1].Id);
        SetField(dock, "_keyboardMode", true);
        foreach (var held in new[] { false, true })
        {
            dock.DetailsKeyHeld = () => held;
            InvokePrivate(dock, "DockView_PreviewKeyDown", dock, new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        }
        Require(string.Join(",", log) == $"launch {RefreshGames[1].Id},Details {RefreshGames[1].Id}", "Dock Enter must launch, and open details with the key held: " + string.Join(",", log));

        var details = (IGameDetailsSource)dock;
        var id = RefreshGames[2].Id;
        details.HoldGame(id);
        dock.SettleLiquidForTesting();
        ArrangeDetached(dock, size);
        var point = Enumerable.Range(0, (int)size.Width).Select(x => new Point(x, size.Height - 40))
            .First(item => (int)InvokePrivate(dock, "LiquidHitTest", item)! == 0);
        InvokePrivate(dock, "MovePointer", point);
        Require((string?)GetField(dock, "_hoverId") == id, "Hover took the light away from its Dock game.");
        if (InvokePrivate(dock, "GetLiquidCover", id) is not ValueTuple<Rect, Geometry> cover) throw new Exception("The Dock does not know where its cover is.");
        Require(new Rect(size).Contains(cover.Item1) && cover.Item1.Width > 30 && cover.Item1.Height > 30
            && cover.Item2.Bounds.IntersectsWith(cover.Item1), $"The Dock cover's bounds are wrong: {cover.Item1}, outline {cover.Item2.Bounds}.");
        details.HoldGame(null);
        InvokePrivate(dock, "MovePointer", point);
        Require((string?)GetField(dock, "_hoverId") == RefreshGames[0].Id, "Closing details did not restore hover.");

        // A click also focuses its game. Neither that nor keyboard focus lost to the details may keep the cover up.
        InvokePrivate(dock, "DockView_MouseLeave", dock, new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
        dock.SettleLiquidForTesting();
        ArrangeDetached(dock, size);
        var rest = CoverHeight();
        foreach (var keyboard in new[] { false, true })
        {
            SetField(dock, "_focusId", id);
            SetField(dock, "_keyboardMode", keyboard);
            details.HoldGame(id);
            dock.SettleLiquidForTesting();
            Require(CoverHeight() > rest + 10, "Open details must keep the Dock cover enlarged.");
            details.HoldGame(null);
            dock.SettleLiquidForTesting();
            Require(GetField(dock, "_focusId") is null && GetField(dock, "_hoverId") is null && Math.Abs(CoverHeight() - rest) < 1,
                $"Closing details left the Dock cover enlarged (keyboard: {keyboard}).");
        }
        double CoverHeight() => ((ValueTuple<Rect, Geometry>)InvokePrivate(dock, "GetLiquidCover", id)!).Item2.Bounds.Height;

        // The Dock must come to rest under the light, and continue afterwards.
        if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
        InvokePrivate(dock, "DockView_MouseLeave", dock, new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
        bool Plays() => (bool)typeof(DockView).GetProperty("ShouldAnimateIdle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dock)!;
        foreach (var kind in Enum.GetValues<DockIdleAnimationKind>().Where(kind => kind != DockIdleAnimationKind.None))
        {
            dock.IdleAnimation = kind;
            dock.SettleLiquidForTesting();
            DockChecks.CaptureDockPixels(dock); // The sheen starts and stops with a drawing.
            Require(Plays() && (kind != DockIdleAnimationKind.SurfaceSheen || dock.LiquidRenderer.IsIdleSheenAnimating), $"{kind} did not start, so this check proves nothing.");
            for (var i = 0; i < 4; i++) InvokePrivate(dock, "AdvanceIdleState", 0.1);
            details.HoldGame(id);
            dock.SettleLiquidForTesting();
            for (var i = 0; i < 5; i++) InvokePrivate(dock, "AdvanceIdleState", 0.1);
            Require(!Plays() && (double)GetField(dock, "_idleBlend")! == 0 && !dock.LiquidRenderer.IsIdleSheenAnimating,
                $"{kind} kept moving while details were open.");
            details.HoldGame(null);
            dock.SettleLiquidForTesting();
            DockChecks.CaptureDockPixels(dock);
            Require(Plays() && (kind == DockIdleAnimationKind.SurfaceSheen ? dock.LiquidRenderer.IsIdleSheenAnimating : dock.IsFrameLoopActive),
                $"{kind} did not continue after details closed.");
        }
        // Left running, its clocks would also advance the launch animations of later checks.
        dock.IdleAnimation = DockIdleAnimationKind.None;
        InvokePrivate(dock, "DockView_Unloaded", dock, new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        Require(!dock.IsFrameLoopActive && !dock.LiquidRenderer.IsIdleSheenAnimating, "The Dock of this check is still animating.");
    }

    /// <summary>The window's own rules: one spotlight, toggling, and closing for a launch.</summary>
    private static async Task CheckDetailsRoutingAsync()
    {
        using var fixture = await RefreshFixture.CreateAsync(LayoutMode.Shelf);
        var controller = fixture.Controller;
        var shelf = (ShelfView)controller.FindName("Shelf");
        var started = new List<GameSpotlight>();
        controller.StartSpotlight = started.Add;
        GameSpotlight? Current() => (GameSpotlight?)GetField(controller, "_spotlight");
        void Request(string id) => InvokePrivate(controller, "Shelf_GameActionRequested", shelf, new GameActionRequest(RefreshGames.Single(game => game.Id == id), GameAction.Details));

        Request("refresh-a");
        Require(started.Count == 1 && Current() is { GameId: "refresh-a" }, "Details did not open.");
        Require(!fixture.Launcher.Waiting && !shelf.HasLaunchFeedback, "Opening details launched the game.");
        Request("refresh-b");
        Require(started.Count == 2 && Current() is { GameId: "refresh-b" }, "Another game must replace the open details.");
        Request("refresh-b");
        Require(started.Count == 2 && Current() is null, "Repeating the gesture must close the details.");
        Request("refresh-b");
        var hold = fixture.Launcher.Hold();
        var launch = fixture.LaunchAsync("refresh-b");
        await UntilAsync(() => fixture.Launcher.Waiting);
        Require(Current() is null, "A launch must close the details.");
        Request("refresh-a");
        Require(Current() is null, "Details opened during a launch.");
        hold.SetResult();
        await launch;
        await UntilAsync(() => !fixture.Launcher.Waiting && !(bool)controller.GetType()
            .GetProperty("_launching", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(controller)!);
        Request("refresh-a");
        Require(Current() is not null, "Details did not open after the launch.");
        InvokePrivate(controller, "ReprojectGames");
        Require(Current() is null, "Rebuilding the layout must close the details.");
        Console.WriteLine("PASS: details open once, switch, toggle, close on rebuild and on launch.");
    }
}
