using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Artwork;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Artwork;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    private static CachedGameArtwork ArtworkFixture(byte color, ArtworkFit fit = ArtworkFit.CenterCrop)
    {
        var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { color, 100, 180, 255 }, 4);
        image.Freeze();
        var selection = new ArtworkSelection("fixture", fit, "Local image");
        return new(new(image, selection), new(image, selection with { Origin = ArtworkOrigin.Derived }));
    }

    private static async Task CheckArtworkRefreshControllerAsync()
    {
        var games = (await new DemoGameLibrarySource().ScanAsync()).Take(2).ToArray();
        var older = ArtworkFixture(20); var newer = ArtworkFixture(40);
        CheckIdleDockArtwork(games[0], older, newer);
        var loads = new List<string>();
        var applied = new List<KeyValuePair<string, CachedGameArtwork>>();
        var waiting = new TaskCompletionSource<CachedGameArtwork>();
        var waitForSecond = false;
        using var refresh = new ArtworkRefreshController((id, _) =>
        {
            loads.Add(id);
            return waitForSecond && id == games[1].Id ? waiting.Task : Task.FromResult(waitForSecond ? newer : older);
        }, changes => applied.AddRange(changes));
        refresh.SetGames(games);
        for (var i = 0; i < 20; i++) { refresh.Invalidate(games[0].Id); refresh.Invalidate(games[1].Id); }
        refresh.Invalidate("hidden-or-absent");
        await refresh.WhenIdle;
        Require(loads.Count == 2 && applied.Count == 2 && refresh.Artwork.Count == 2,
            "Burst refresh did not merge duplicate IDs or ignored visibility.");

        // A result already read must still be discarded if it changes while a later ID loads.
        loads.Clear(); applied.Clear();
        // Use a separate controlled read so completion order is deterministic.
        var firstRead = new TaskCompletionSource<CachedGameArtwork>();
        var secondRead = new TaskCompletionSource<CachedGameArtwork>();
        var attempts = 0;
        using var ordered = new ArtworkRefreshController((id, _) =>
        {
            if (id == games[0].Id) return ++attempts == 1 ? firstRead.Task : Task.FromResult(newer);
            return secondRead.Task;
        }, changes => applied.AddRange(changes));
        ordered.SetGames(games);
        await UntilAsync(() => attempts == 1);
        firstRead.SetResult(older);
        await Task.Delay(20);
        ordered.Invalidate(games[0].Id);
        secondRead.SetResult(older);
        await ordered.WhenIdle;
        Require(applied.Where(item => item.Key == games[0].Id).All(item => ReferenceEquals(item.Value, newer))
            && ReferenceEquals(ordered.Artwork[games[0].Id], newer) && attempts == 2,
            "An earlier batch result replaced a newer artwork selection.");

        // reloadExisting: false retains already-loaded IDs, loads newly added IDs and prunes removed ones.
        var allGames = (await new DemoGameLibrarySource().ScanAsync()).Take(3).ToArray();
        loads.Clear(); applied.Clear(); waitForSecond = false;
        using var incremental = new ArtworkRefreshController((id, _) =>
        {
            loads.Add(id);
            return Task.FromResult(id == allGames[2].Id ? newer : older);
        }, changes => applied.AddRange(changes));
        incremental.SetGames([allGames[0], allGames[1]]);
        await incremental.WhenIdle;
        Require(loads.Count == 2 && incremental.Artwork.Count == 2, "Initial incremental load failed.");
        loads.Clear(); applied.Clear();
        incremental.SetGames([allGames[1], allGames[2]], reloadExisting: false);
        await incremental.WhenIdle;
        Require(loads.SequenceEqual([allGames[2].Id])
            && incremental.Artwork.Count == 2
            && !incremental.Artwork.ContainsKey(allGames[0].Id)
            && ReferenceEquals(incremental.Artwork[allGames[1].Id], older)
            && ReferenceEquals(incremental.Artwork[allGames[2].Id], newer),
            "Incremental SetGames reloaded existing artwork or failed to add/prune IDs.");

        // Cancellation must work even when a loader completes after cancellation.
        applied.Clear(); loads.Clear(); waitForSecond = true;
        refresh.SetGames(games);
        await UntilAsync(() => loads.Contains(games[1].Id));
        refresh.SetGames([games[0]]);
        waiting.SetResult(older);
        await refresh.WhenIdle;
        Require(refresh.Artwork.Count == 1 && !refresh.Artwork.ContainsKey(games[1].Id)
            && applied.All(item => item.Key == games[0].Id), "A cancelled catalog load resurrected a removed game.");

        loads.Clear(); refresh.SetSuspended(true);
        refresh.Invalidate(games[0].Id);
        await refresh.WhenIdle;
        Require(loads.Count == 0, "Suspended artwork refresh performed a read.");
        refresh.SetSuspended(false); await refresh.WhenIdle;
        Require(loads.SequenceEqual(new[] { games[0].Id }), "Resume lost or duplicated a changed-ID refresh.");
        refresh.Dispose(); refresh.Invalidate(games[0].Id); refresh.SetGames(games);
        Require(refresh.Artwork.Count == 0, "Disposed artwork refresh retained images.");

        var delayed = new TaskCompletionSource<CachedGameArtwork>();
        var calls = 0; var updates = 0;
        using var paused = new ArtworkRefreshController((_, _) => ++calls == 1 ? delayed.Task : Task.FromResult(newer),
            _ => updates++);
        paused.SetGames([games[0]]); await UntilAsync(() => calls == 1);
        paused.SetSuspended(true); delayed.SetResult(older); await paused.WhenIdle;
        Require(updates == 0 && paused.Artwork.Count == 0, "An in-flight read published while suspended.");
        paused.SetSuspended(false); await paused.WhenIdle;
        Require(calls == 2 && updates == 1 && ReferenceEquals(paused.Artwork[games[0].Id], newer),
            "Suspension cancellation did not retry the latest visible artwork.");

        var completing = new TaskCompletionSource<CachedGameArtwork>();
        var started = false; var published = false;
        using var exiting = new ArtworkRefreshController((_, _) => { started = true; return completing.Task; },
            _ => published = true);
        exiting.SetGames([games[0]]); await UntilAsync(() => started);
        exiting.Dispose(); completing.SetResult(older); await exiting.WhenIdle;
        Require(!published && exiting.Artwork.Count == 0, "A late read published or retained artwork after disposal.");

        var samples = Path.Combine(Path.GetTempPath(), "GameShelf-artwork-samples-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(samples);
        try
        {
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(older.Cover!.Image));
            using (var stream = File.Create(Path.Combine(samples, games[0].Id + ".cover.png"))) encoder.Save(stream);
            var presentation = new GameCasePresentation(games[0], samples);
            var sample = presentation.Cover;
            Require(sample is { IsFrozen: true }, "Owned sample fallback failed to decode/freeze.");
            for (var cycle = 0; cycle < 12; cycle++)
            {
                presentation.UpdateArtwork(newer);
                Require(ReferenceEquals(presentation.Cover, newer.Cover!.Image), "Cached art failed to replace the sample.");
                presentation.UpdateArtwork(new(null, null));
                Require(ReferenceEquals(presentation.Cover, sample) && presentation.Spine is null
                    && presentation.ShowSpineTitle && !presentation.IsDerivedSpine && presentation.SpineBrush is null,
                    "Reset lost frozen sample reuse or retained derived-spine state.");
            }

            // SpineBrush rendering, crop viewboxes, fit mode, sample fallback and change notifications.
            var widePixels = new byte[600 * 900 * 4];
            var wideImage = BitmapSource.Create(600, 900, 96, 96, PixelFormats.Bgra32, null, widePixels, 600 * 4);
            wideImage.Freeze();
            var spinePresentation = new GameCasePresentation(games[0], samples);
            var baseSelection = new ArtworkSelection("fixture", ArtworkFit.CenterCrop, "Local image");
            CachedGameArtwork WithSpine(ArtworkFit fit, ArtworkCrop? crop) =>
                new(new(wideImage, baseSelection), new(wideImage, baseSelection with { Fit = fit, Origin = ArtworkOrigin.Derived, Crop = crop }));

            spinePresentation.UpdateArtwork(WithSpine(ArtworkFit.CenterCrop, null));
            var centerBrush = (ImageBrush)spinePresentation.SpineBrush!;
            var centerLayout = ArtworkCropRenderer.ComputeSpineLayout(wideImage, null);
            Require(centerBrush.IsFrozen && centerBrush.Stretch == Stretch.Fill
                && Math.Abs(centerBrush.Viewbox.X - centerLayout.ViewboxX) < 1e-4
                && Math.Abs(centerBrush.Viewbox.Width - centerLayout.ViewboxWidth) < 1e-4,
                "Default SpineBrush did not match center-crop layout.");

            var notifiedProps = new List<string?>();
            spinePresentation.PropertyChanged += (_, e) => notifiedProps.Add(e.PropertyName);
            spinePresentation.UpdateArtwork(WithSpine(ArtworkFit.CenterCrop, null));
            Require(notifiedProps.Count == 0, "Re-applying identical spine crop emitted redundant notifications.");

            var leftCrop = new ArtworkCrop(0.0, 0.5, 1.0);
            spinePresentation.UpdateArtwork(WithSpine(ArtworkFit.CenterCrop, leftCrop));
            var leftBrush = (ImageBrush)spinePresentation.SpineBrush!;
            Require(leftBrush.IsFrozen && Math.Abs(leftBrush.Viewbox.X) < 1e-4
                && notifiedProps.SequenceEqual([nameof(GameCasePresentation.SpineCrop), nameof(GameCasePresentation.SpineBrush)]),
                "Left-edge spine crop did not update SpineBrush/SpineCrop notifications cleanly.");

            var rightCrop = new ArtworkCrop(1.0, 0.5, 1.0);
            var rightLayout = ArtworkCropRenderer.ComputeSpineLayout(wideImage, rightCrop);
            spinePresentation.UpdateArtwork(WithSpine(ArtworkFit.CenterCrop, rightCrop));
            var rightBrush = (ImageBrush)spinePresentation.SpineBrush!;
            Require(Math.Abs(rightBrush.Viewbox.X - rightLayout.ViewboxX) < 1e-4, "Right-edge spine crop viewbox mismatch.");

            var zoomedCrop = new ArtworkCrop(0.5, 0.5, 2.0);
            var zoomedLayout = ArtworkCropRenderer.ComputeSpineLayout(wideImage, zoomedCrop);
            spinePresentation.UpdateArtwork(WithSpine(ArtworkFit.CenterCrop, zoomedCrop));
            var zoomedBrush = (ImageBrush)spinePresentation.SpineBrush!;
            Require(Math.Abs(zoomedBrush.Viewbox.Width - zoomedLayout.ViewboxWidth) < 1e-4
                && Math.Abs(zoomedBrush.Viewbox.Height - zoomedLayout.ViewboxHeight) < 1e-4,
                "Zoomed spine crop viewbox mismatch.");

            spinePresentation.UpdateArtwork(WithSpine(ArtworkFit.Fit, zoomedCrop));
            var fitBrush = (ImageBrush)spinePresentation.SpineBrush!;
            Require(fitBrush.IsFrozen && fitBrush.Stretch == Stretch.Uniform && spinePresentation.SpineCrop is null,
                "Fit spine mode did not use Uniform ImageBrush.");

            spinePresentation.UpdateArtwork(new(null, null));
            Require(spinePresentation.SpineBrush is null && spinePresentation.SpineCrop is null,
                "Resetting spine did not clear SpineBrush.");

            using (var sampleSpineStream = File.Create(Path.Combine(samples, games[0].Id + ".spine.png")))
            {
                var spineEncoder = new PngBitmapEncoder();
                spineEncoder.Frames.Add(BitmapFrame.Create(older.Cover!.Image));
                spineEncoder.Save(sampleSpineStream);
            }
            var sampleSpinePresentation = new GameCasePresentation(games[0], samples);
            Require(sampleSpinePresentation.SpineBrush is ImageBrush { IsFrozen: true, Stretch: Stretch.Fill },
                "Sample spine fallback did not produce a frozen Fill SpineBrush.");
        }
        finally { Directory.Delete(samples, true); }
    }

    private static void CheckIdleDockArtwork(GameEntry game, CachedGameArtwork initial, CachedGameArtwork updated)
    {
        var dock = new DockView { AvailableWidth = 900 };
        dock.SetGames([game], cachedArtwork: new Dictionary<string, CachedGameArtwork> { [game.Id] = initial });
        byte[] Render()
        {
            var size = dock.PreferredWindowSize;
            dock.Measure(size);
            dock.Arrange(new Rect(size));
            dock.UpdateLayout();
            var width = (int)Math.Ceiling(size.Width);
            var height = (int)Math.Ceiling(size.Height);
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(dock);
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }

        var initialPixels = Render();
        dock.UpdateArtwork(new Dictionary<string, CachedGameArtwork> { [game.Id] = updated });
        var updatedPixels = Render();
        var item = dock.CurrentRenderSnapshot!.Items.Single();
        Require(ReferenceEquals(item.Artwork, updated.Cover!.Image) && item.Effect.IsIdentity
            && !initialPixels.AsSpan().SequenceEqual(updatedPixels),
            "An idle Dock failed to show updated cached artwork.");
    }

    private static async Task CheckArtworkUpdatesAsync(ShelfView shelf, Window window, IReadOnlyList<GameEntry> games)
    {
        var source = (ItemsControl)shelf.FindName("Cases");
        var viewport = (ScrollViewer)shelf.FindName("Viewport");
        var artwork = ArtworkFixture(60, ArtworkFit.Fit);
        foreach (var scale in new[] { 0.5, 0.75, 1.0, 1.5 })
        {
            shelf.ItemScale = scale;
            window.Activate(); window.UpdateLayout();
            var identities = source.Items.Cast<GameCasePresentation>().ToArray();
            var containers = identities.Select(source.ItemContainerGenerator.ContainerFromItem).ToArray();
            var cases = Descendants<GameCase>(shelf).ToArray();
            var selected = cases.Single(item => ReferenceEquals(item.DataContext, identities[^1]));
            Require(selected.Focus(), "Artwork update focus fixture failed.");
            shelf.ShowLaunchFeedback(games[^1].Id, CaseLaunchState.Launching);
            await UntilAsync(() => selected.Expansion == 1);
            window.UpdateLayout();
            var itemsSource = source.ItemsSource;
            var focus = Keyboard.FocusedElement;
            var offset = viewport.HorizontalOffset;
            var bounds = shelf.GetInteractiveBounds().ToArray();
            var notified = new List<string?>();
            System.ComponentModel.PropertyChangedEventHandler notification = (_, e) => notified.Add(e.PropertyName);
            identities[^1].PropertyChanged += notification;
            try
            {
                shelf.UpdateArtwork(new Dictionary<string, CachedGameArtwork> { [games[^1].Id] = artwork });
                shelf.UpdateArtwork(new Dictionary<string, CachedGameArtwork> { [games[^1].Id] = artwork, ["removed"] = artwork });
                window.UpdateLayout();
                Require(ReferenceEquals(source.ItemsSource, itemsSource)
                    && source.Items.Cast<GameCasePresentation>().SequenceEqual(identities)
                    && containers.SequenceEqual(identities.Select(source.ItemContainerGenerator.ContainerFromItem)),
                    "Artwork-only refresh replaced presentation or visual identities.");
                Require(ReferenceEquals(Keyboard.FocusedElement, focus) && viewport.HorizontalOffset == offset
                    && selected.Expansion == 1 && selected.LaunchState == CaseLaunchState.Launching
                    && shelf.GetInteractiveBounds().SequenceEqual(bounds),
                    $"Artwork refresh disrupted focus, scroll, launch feedback or input geometry at {scale}.");
                Require(ReferenceEquals(identities[^1].Cover, artwork.Cover!.Image)
                    && identities[^1].CoverStretch == Stretch.Uniform && identities[^1].IsDerivedSpine
                    && identities.Take(identities.Length - 1).All(item => item.Cover is null)
                    && !notified.Contains(nameof(GameCasePresentation.LaunchState))
                    && notified.Count == notified.Distinct().Count(), "Artwork binding notifications affected unrelated state.");
            }
            finally { identities[^1].PropertyChanged -= notification; }
            shelf.UpdateArtwork(new Dictionary<string, CachedGameArtwork> { [games[^1].Id] = new(null, null, true) });
            Require(identities[^1].Cover is null && identities[^1].Spine is null && identities[^1].ShowSpineTitle,
                "Corrupt/reset artwork did not restore fallback bindings.");
            shelf.ShowLaunchFeedback(games[^1].Id, CaseLaunchState.None);
        }
        shelf.ItemScale = 1;
        var moving = Descendants<GameCase>(shelf).Single(item => ((GameCasePresentation)item.DataContext).Game.Id == games[0].Id);
        moving.Focus(); moving.SetExpanded(true);
        var partial = HoldPartialClock(moving, GameCase.ExpansionProperty);
        shelf.UpdateArtwork(new Dictionary<string, CachedGameArtwork> { [games[0].Id] = artwork });
        Require(moving.HasAnimatedProperties && moving.Expansion == partial,
            "Artwork refresh replaced or snapped an in-flight hover clock.");
        moving.SetExpanded(false); await UntilAsync(() => moving.Expansion == 0);
        typeof(ShelfView).GetMethod("OpenActions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(shelf, [moving, games[0]]);
        await UntilAsync(() => shelf.IsWatchingOutsideClicks);
        shelf.UpdateArtwork(new Dictionary<string, CachedGameArtwork> { [games[0].Id] = new(null, null) });
        Require(moving.ContextMenu.IsOpen && shelf.IsWatchingOutsideClicks && !shelf.IsPointerTracking,
            "Artwork update disrupted popup ownership or started pointer polling.");
        moving.ContextMenu.IsOpen = false; await UntilAsync(() => !shelf.IsWatchingOutsideClicks);
        shelf.SetGames(games.Reverse().ToArray()); window.UpdateLayout();
        shelf.UpdateArtwork(new Dictionary<string, CachedGameArtwork> { [games[0].Id] = artwork });
        Require(source.Items.Cast<GameCasePresentation>().Single(item => item.Game.Id == games[0].Id).Cover == artwork.Cover!.Image,
            "Reordering left an outdated artwork ID mapping.");
        shelf.SetGames(games.Skip(1).ToArray()); window.UpdateLayout();
        shelf.UpdateArtwork(new Dictionary<string, CachedGameArtwork> { [games[0].Id] = artwork });
        Require(source.Items.Cast<GameCasePresentation>().All(item => item.Cover is null), "Removed artwork updated another game.");

        var overflow = Enumerable.Range(1, 50).Select(i => games[0] with { Id = "artwork-overflow-" + i }).ToArray();
        shelf.SetGames(overflow); window.Width = 360; window.UpdateLayout();
        var last = Descendants<GameCase>(shelf).Single(item => ((GameCasePresentation)item.DataContext).Game.Id == overflow[^1].Id);
        last.Focus(); await UntilAsync(() => last.Expansion == 1);
        window.UpdateLayout();
        var scroll = viewport.HorizontalOffset;
        Require(scroll > 0, "Large artwork fixture did not scroll to its last cover.");
        shelf.UpdateArtwork(new Dictionary<string, CachedGameArtwork> { [overflow[^1].Id] = artwork });
        window.UpdateLayout();
        Require(viewport.HorizontalOffset == scroll && last.IsKeyboardFocused && last.Expansion == 1,
            "Large-library artwork update lost the scrolled focused cover.");
        window.Width = 1040;
        shelf.SetGames(games); await Task.Delay(50); window.UpdateLayout();
    }
}
