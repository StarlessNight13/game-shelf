#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Artwork;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Artwork;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint flags);

    private static int MeasureArtworkRefresh(string[] args)
    {
        var result = 1;
        var outputIndex = Array.IndexOf(args, "--output");
        var output = outputIndex < 0 ? "artifacts/performance/phase5/artwork.json" : args[outputIndex + 1];
        var root = Path.Combine(Path.GetTempPath(), "GameShelf-artwork-profile-" + Guid.NewGuid().ToString("N"));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var first = new ShelfView { IsHitTestVisible = false };
        var second = new ShelfView { IsHitTestVisible = false };
        var window = new Window { Title = "Game Shelf artwork profile", Width = 1040, Height = 544, Content = first };
        var other = new Window { Title = "Game Shelf artwork profile mirror", Width = 1040, Height = 544, Content = second };
        window.Loaded += async (_, _) =>
        {
            try
            {
                other.Show();
                var reports = new List<object>();
                foreach (var count in new[] { 8, 50, 200 })
                {
                    var games = await CreateBenchmarkGamesAsync(count);
                    var cache = new ArtworkCache(Path.Combine(root, count.ToString()));
                    var pixels = new byte[300 * 450 * 4];
                    for (var i = 0; i < pixels.Length; i += 4)
                    { pixels[i] = (byte)(i / 1200 % 255); pixels[i + 1] = 100; pixels[i + 2] = 180; pixels[i + 3] = 255; }
                    var bitmap = BitmapSource.Create(300, 450, 96, 96, PixelFormats.Bgra32, null, pixels, 1200);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var bytes = new MemoryStream(); encoder.Save(bytes);
                    foreach (var game in games) await cache.SaveAsync(game.Id, ArtworkFace.Cover, bytes.ToArray(), ArtworkFit.CenterCrop);
                    first.SetGames(games); second.SetGames(games);
                    using var refresh = new ArtworkRefreshController(cache.LoadAsync, changes =>
                    {
                        first.UpdateArtwork(changes); second.UpdateArtwork(changes);
                    });
                    refresh.SetGames(games); await refresh.WhenIdle;
                    async Task Refresh()
                    {
                        refresh.Invalidate(games[0].Id);
                        await refresh.WhenIdle;
                        window.UpdateLayout(); other.UpdateLayout();
                        await Task.Delay(1); // Include dispatcher binding/layout work, not presentation timing.
                    }
                    await Refresh(); await Refresh();
                    for (var repetition = 0; repetition < 3; repetition++)
                    {
                        var cases = (ItemsControl)first.FindName("Cases");
                        var original = cases.Items[0];
                        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                        using var process = Process.GetCurrentProcess(); process.Refresh();
                        var privateBefore = process.PrivateMemorySize64;
                        var cpuBefore = process.TotalProcessorTime;
                        var allocatedBefore = GC.GetTotalAllocatedBytes(true);
                        ArtworkRefreshDiagnostics.Reset();
                        var elapsed = Stopwatch.StartNew();
                        for (var edit = 0; edit < 10; edit++) await Refresh();
                        elapsed.Stop();
                        var counters = ArtworkRefreshDiagnostics.Snapshot();
                        var allocated = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
                        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                        process.Refresh();
                        reports.Add(new
                        {
                            count, repetition, edits = 10, elapsedMilliseconds = elapsed.Elapsed.TotalMilliseconds,
                            allocatedBytes = allocated, privateBefore, privateAfter = process.PrivateMemorySize64,
                            workingSet = process.WorkingSet64, handles = process.HandleCount,
                            cpuMilliseconds = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds,
                            retainedFirstIdentity = ReferenceEquals(original, cases.Items[0]), counters
                        });
                    }
                    var fullCycles = new List<object>();
                    for (var cycle = 1; cycle <= 30; cycle++)
                    {
                        first.SetGames(games, cachedArtwork: refresh.Artwork);
                        second.SetGames(games, cachedArtwork: refresh.Artwork);
                        refresh.SetGames(games); await refresh.WhenIdle;
                        window.UpdateLayout(); other.UpdateLayout();
                        await Task.Delay(150); // Let rendering release the replaced image resources.
                        if (cycle is not (1 or 6 or 12 or 18 or 24 or 30)) continue;
                        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                        await Task.Delay(150);
                        using var process = Process.GetCurrentProcess(); process.Refresh();
                        fullCycles.Add(new { cycle, privateBytes = process.PrivateMemorySize64,
                            handles = process.HandleCount, gdiObjects = GetGuiResources(process.Handle, 0) });
                    }
                    reports.Add(new { count, fullCycles });
                    first.SetGames([]); second.SetGames([]);
                    window.UpdateLayout(); other.UpdateLayout();
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
                await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new
                {
                    os = Environment.OSVersion.VersionString, runtime = Environment.Version.ToString(),
                    logicalProcessors = Environment.ProcessorCount, renderTier = RenderCapability.Tier >> 16,
                    dpi = VisualTreeHelper.GetDpi(window).PixelsPerInchX,
                    workload = "Three warmed repetitions of ten single-ID refresh notifications; two WPF preview shelves; 300x450 owned PNG and derived spine; no network",
                    reports
                }, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine("PASS: artwork refresh profile saved."); result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally
            {
                other.Close(); window.Close(); app.Shutdown();
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        };
        app.Run(window);
        return result;
    }
}
#endif
