using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Artwork;
using GameShelf.App.Presentation.LiquidDock;
using GameShelf.Core.Artwork;
using GameShelf.Core.Catalog;

/// <summary>Display-sized decoding, size-aware refresh and reuse of verified blobs.</summary>
internal static partial class Program
{
    private static void CheckDecodeSizing()
    {
        Check(ArtworkDecodeSizing.Shelf(1, 1) == new ArtworkDecodeTarget(292, 428, 48, 428), "Shelf 100% target is wrong.");
        Check(ArtworkDecodeSizing.Shelf(1, 1.5) == new ArtworkDecodeTarget(438, 642, 72, 642), "Shelf 150% target is wrong.");
        Check(ArtworkDecodeSizing.Shelf(1, 2) == new ArtworkDecodeTarget(584, 856, 96, 856), "Shelf 200% target is wrong.");
        Check(ArtworkDecodeSizing.Shelf(1, 2.5) == ArtworkDecodeTarget.Full && ArtworkDecodeSizing.Shelf(1.5, 2) == ArtworkDecodeTarget.Full
            && ArtworkDecodeSizing.Shelf(double.NaN, 1) == ArtworkDecodeTarget.Full, "Large or unusable Shelf input must decode fully.");
        Check(ArtworkDecodeSizing.Shelf(.97, 1) == ArtworkDecodeSizing.Shelf(1, 1)
            && ArtworkDecodeSizing.Shelf(1.02, 1) == ArtworkDecodeSizing.Shelf(1.25, 1), "Shelf sizes are not quantized upward.");
        foreach (var dpi in new[] { 1, 1.25, 1.5, 1.75, 2, 2.5, 3 })
            for (var percent = 50; percent <= 150; percent++)
            {
                var scale = percent / 100.0 * dpi;
                var target = ArtworkDecodeSizing.Shelf(percent / 100.0, dpi);
                Check(target.CoverWidth >= Math.Min(660, 292 * scale - .001) && target.CoverHeight >= Math.Min(930, 428 * scale - .001)
                    && target.SpineWidth >= Math.Min(660, 48 * scale - .001), "Shelf target is below the drawn size.");
            }

        Check(ArtworkDecodeSizing.Dock(280, 100, 1920, 200, 1) == new ArtworkDecodeTarget(256, 256), "Dock 100% target is wrong.");
        Check(ArtworkDecodeSizing.Dock(280, 100, 1920, 200, 1.5) == new ArtworkDecodeTarget(384, 384), "Dock 150% target is wrong.");
        Check(ArtworkDecodeSizing.Dock(280, 100, 1920, 200, 2) == new ArtworkDecodeTarget(448, 448), "Dock 200% target is wrong.");
        Check(ArtworkDecodeSizing.Dock(448, 100, 1920, 200, 1) == new ArtworkDecodeTarget(384, 384), "Largest Dock icon target is wrong.");
        Check(ArtworkDecodeSizing.Dock(280, 100, 1920, 3, 1) == ArtworkDecodeTarget.Full, "A few games draw very wide covers.");
        Check(ArtworkDecodeSizing.Dock(280, 100, 0, 200, 1) == ArtworkDecodeTarget.Full, "Unknown work area must decode fully.");

        // The calculator against the real accordion: no frame of a hover sweep may draw beyond the target.
        foreach (var (count, width, height) in new[] { (1, 1280d, 224d), (5, 1280, 280), (20, 1920, 280), (40, 1920, 448), (60, 3840, 280), (200, 1920, 224) })
            foreach (var anchor in new[] { LiquidDockAnchor.EdgeConnected, LiquidDockAnchor.Floating })
            {
                var target = ArtworkDecodeSizing.Dock(height, 100, width, count, 1);
                if (target == ArtworkDecodeTarget.Full) continue;
                var icon = height / 7;
                var metrics = new LiquidDockMetrics
                {
                    IconSize = icon, StageWidth = width, StageHeight = 7 * icon,
                    BleedColumnWidth = Math.Max(30 * icon / 40, (width - 12 * icon / 40) / count)
                };
                var simulation = new LiquidDockSimulation(count, metrics, anchor);
                var largest = 0.0;
                foreach (var position in new[] { .02, .5, .98, .02 })
                {
                    simulation.UpdatePointer(width * position, metrics.StageHeight - 30 * metrics.Scale);
                    for (var frame = 0; frame < 90; frame++)
                    {
                        simulation.Step(TimeSpan.FromMilliseconds(16));
                        foreach (var item in simulation.Snapshot().Items)
                            if (item.ImageBounds.Right > 0 && item.ImageBounds.Left < width) largest = Math.Max(largest, item.ImageBounds.Width);
                    }
                }
                Check(largest * 1.18 <= target.CoverWidth,
                    $"Dock target {target.CoverWidth} is below the drawn {largest * 1.18:0} for {count} games on {width}×{height}.");
            }
    }

    private static async Task CheckSizedCacheAsync(string root)
    {
        static (int, int) Size(CachedArtworkFace face) => (face.Image.PixelWidth, face.Image.PixelHeight);
        static (int, int) Fill(byte[] bytes, int width, int height)
        { var image = ArtworkImage.DecodeToFill(bytes, width, height); return (image.PixelWidth, image.PixelHeight); }

        var bytes = CreateImage(600, 900, 3);
        Check(Fill(bytes, 292, 428) == (292, 438), "A decode must fill its box and keep aspect.");
        Check(Fill(bytes, 660, 930) == (600, 900) && Fill(CreateImage(100, 150, 3), 292, 428) == (100, 150), "A decode upscaled.");
        Check(Fill(CreateImage(1200, 1800, 3), 660, 930) == (620, 930), "The full box no longer caps the decode.");
        Check(Fill(CreateImage(920, 430, 3), 292, 428) == (660, 309) || Fill(CreateImage(920, 430, 3), 292, 428) == (660, 308),
            "A wide image must stay at the full decode when filling needs more.");

        var cache = new ArtworkCache(root);
        await cache.SaveAsync("shared", ArtworkFace.Cover, bytes, ArtworkFit.CenterCrop);
        var shelf = ArtworkDecodeSizing.Shelf(1, 1);
        var small = await cache.LoadAsync("shared", shelf);
        var full = await cache.LoadAsync("shared");
        var again = await cache.LoadAsync("shared", shelf);
        Check(Size(small.Cover!) == (292, 438) && Size(full.Cover!) == (600, 900), "Decode sizes were mixed in the cache.");
        Check(ReferenceEquals(small.Cover!.Image, again.Cover!.Image) && ReferenceEquals(small.Cover.Image, small.Spine!.Image),
            "Equal sizes of one blob were not shared.");

        await cache.SetPresentationAsync("shared", ArtworkFace.Spine, ArtworkFit.CenterCrop, new ArtworkCrop(.5, .5, 2));
        var zoomed = await cache.LoadAsync("shared", shelf);
        Check(Size(zoomed.Cover!) is (570 or 571, 856) && ReferenceEquals(zoomed.Cover!.Image, zoomed.Spine!.Image),
            "A zoomed derived spine did not enlarge the shared decode.");
        var dock = new ArtworkDecodeTarget(256, 256);
        Check(Size((await cache.LoadAsync("shared", dock)).Cover!) == (256, 384), "Dock decode followed the unused spine zoom.");

        await cache.SaveAsync("separate", ArtworkFace.Cover, bytes, ArtworkFit.CenterCrop);
        await cache.SaveAsync("separate", ArtworkFace.Spine, CreateImage(100, 860, 4), ArtworkFit.CenterCrop);
        var separate = await cache.LoadAsync("separate", shelf);
        Check(Size(separate.Cover!) == (292, 438) && Size(separate.Spine!) is (49 or 50, 428), "A separate spine was not sized for the spine.");
        await cache.SetPresentationAsync("separate", ArtworkFace.Spine, ArtworkFit.CenterCrop, new ArtworkCrop(.5, .5, 2));
        Check((await cache.LoadAsync("separate", shelf)).Spine!.Image.PixelHeight == 856, "Spine zoom was ignored.");
    }

    private static async Task CheckBlobVerificationAsync(string root)
    {
        var cache = new ArtworkCache(root);
        var bytes = CreateImage(60, 90, 5);
        await cache.SaveAsync("verified", ArtworkFace.Cover, bytes, ArtworkFit.CenterCrop);
        var blob = Directory.GetFiles(root, "*.image", SearchOption.AllDirectories).Single();
        FileStream Lock() => new(blob, FileMode.Open, FileAccess.Read, FileShare.None);
        async Task<bool> OkAsync(ArtworkCache source) => await source.InspectAsync("verified") is { HasCover: true, HasError: false };

        using (Lock()) Check(!await OkAsync(cache), "The exclusive lock does not block hashing.");
        Check((await cache.LoadAsync("verified")).Cover is not null, "Fixture did not load.");
        using (Lock()) Check(await OkAsync(new ArtworkCache(root)), "A verified blob was read again.");

        File.SetLastWriteTimeUtc(blob, File.GetLastWriteTimeUtc(blob).AddSeconds(2));
        using (Lock()) Check(!await OkAsync(cache), "A new write time did not invalidate verification.");
        Check(await OkAsync(cache), "Unchanged content failed verification.");

        var tampered = (byte[])bytes.Clone(); tampered[^1] ^= 1;
        var written = File.GetLastWriteTimeUtc(blob);
        File.WriteAllBytes(blob, tampered); File.SetLastWriteTimeUtc(blob, written.AddSeconds(2));
        Check(!await OkAsync(cache), "Same-length tampering was missed.");
        File.WriteAllBytes(blob, bytes);
        Check(await OkAsync(cache), "A restored blob stayed rejected.");
        written = File.GetLastWriteTimeUtc(blob);
        File.WriteAllBytes(blob, [.. bytes, 0]); File.SetLastWriteTimeUtc(blob, written);
        Check(!await OkAsync(cache), "A length change was missed.");
        File.Delete(blob);
        Check(!await OkAsync(cache), "A missing blob was reported as cached.");
    }

    private static async Task CheckSizedRefreshAsync()
    {
        static CachedGameArtwork Artwork(int width) => new(new(BitmapSource.Create(width, 1, 96, 96, PixelFormats.Bgra32, null,
            new byte[width * 4], width * 4), new("unused", ArtworkFit.CenterCrop, "Local image")), null);
        var games = Enumerable.Range(0, 20).Select(i => new GameEntry("sized-" + i, "Sized " + i, "Manual", "#000000")).ToArray();
        var loads = new List<(string Id, ArtworkDecodeTarget Target)>();
        TaskCompletionSource? gate = null;
        using var refresh = ArtworkRefreshController.Sized(async (id, target, token) =>
        {
            loads.Add((id, target));
            if (gate is { } held) await held.Task.WaitAsync(token);
            return id == "sized-0" ? new CachedGameArtwork(null, null) : Artwork(target.CoverWidth);
        }, _ => { }, TimeSpan.FromMilliseconds(250));
        bool All(int width) => games.Skip(1).All(game => refresh.Artwork.GetValueOrDefault(game.Id)?.Cover?.Image.PixelWidth == width);
        ArtworkDecodeTarget small = new(100, 100), large = new(300, 300);

        refresh.SetDecodeTarget(small); // Before any artwork: applies at once even though it is smaller.
        refresh.SetGames(games);
        await refresh.WhenIdle;
        Check(loads.Count == 20 && loads.All(load => load.Target == small) && All(100), "The first load ignored the target.");
        loads.Clear();
        refresh.SetDecodeTarget(small);
        await refresh.WhenIdle;
        Check(loads.Count == 0, "An unchanged target reloaded.");

        gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        refresh.SetDecodeTarget(large);
        await WaitUntilAsync(() => loads.Count > 0, "Growth did not reload.");
        Check(All(100), "Published images were dropped before their replacements arrived.");
        refresh.SetGames(games, reloadExisting: false); // A catalog update in the middle must not lose the resize.
        gate.SetResult();
        await WaitUntilAsync(() => All(300), "Growth did not reach every image.");
        await refresh.WhenIdle;
        Check(loads.All(load => load.Target == large && load.Id != "sized-0"), "Games without artwork were reloaded.");
        loads.Clear();

        refresh.SetDecodeTarget(small);
        refresh.SetDecodeTarget(large);
        await Task.Delay(500);
        Check(loads.Count == 0 && All(300), "A brief shrink thrashed.");
        refresh.SetDecodeTarget(small);
        Check(loads.Count == 0, "Shrinking did not wait.");
        await WaitUntilAsync(() => All(100), "Shrinking never released the larger images.");
        await refresh.WhenIdle;
        Check(loads.Count == 19, "Shrinking reloaded more than once.");
    }
}
