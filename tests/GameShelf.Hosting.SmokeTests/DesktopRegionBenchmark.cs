#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameShelf.App.Controls;
using GameShelf.App.Hosting;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    private static int MeasureDesktopRegions(string[] args)
    {
        var outputIndex = Array.IndexOf(args, "--output");
        if (outputIndex < 0 || outputIndex + 1 == args.Length) throw new ArgumentException("Supply --output <JSON path>.");
        var output = Path.GetFullPath(args[outputIndex + 1]);
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        var unrelated = new Border { Width = 40, Height = 40, Background = Brushes.Gray };
        var controller = new Window { Style = null, Title = "Game Shelf region benchmark", Width = 160, Height = 120,
            Left = 20, Top = 20, Content = unrelated, ShowActivated = false };
        controller.Loaded += async (_, _) =>
        {
            var shelf = new ShelfView { IsHitTestVisible = false, Menu = new ShelfMenu { MenuContent = new Button { Content = "Inert fixture" } } };
            using var host = new WindowsDesktopHost(() => shelf);
            try
            {
                await host.SetModeAsync(DesktopHostMode.Desktop);
                Require(host.Mode == DesktopHostMode.Desktop && !host.IsSuspended, "Benchmark requires an interactive, unsuspended Explorer desktop.");
                var child = (DesktopShelfWindow)Window.GetWindow(shelf);
                var samples = new List<object>();
                using var process = Process.GetCurrentProcess();
                foreach (var count in new[] { 8, 50, 200 })
                {
                    var games = Enumerable.Range(1, count).Select(index => new GameEntry(
                        $"region-demo-{index:D3}", $"Synthetic Demo {index:D3}", "Performance fixture", "#314659", IsDemo: true)).ToArray();
                    shelf.SetGames(games);
                    await Task.Delay(350);
                    var target = Descendants<GameCase>(shelf).First();
                    target.SetExpanded(true); await Task.Delay(280);
                    target.SetExpanded(false); await Task.Delay(280);
                    shelf.Menu.SetHovered(true); await Task.Delay(280);
                    shelf.Menu.SetHovered(false); await Task.Delay(280);
                    for (var repetition = 1; repetition <= 3; repetition++)
                    {
                        await Sample("idle", () => Task.Delay(2000));
                        await Sample("unrelated-layout", async () =>
                        {
                            for (var index = 0; index < 60; index++) { unrelated.Width = 40 + index % 2; controller.UpdateLayout(); await Task.Delay(16); }
                        });
                        await Sample("case-hover", async () =>
                        {
                            for (var cycle = 0; cycle < 10; cycle++)
                            {
                                target.SetExpanded(true); await UntilAsync(() => target.Expansion == 1, 3000);
                                target.SetExpanded(false); await UntilAsync(() => target.Expansion == 0, 3000);
                            }
                        });
                        await Sample("menu-hover", async () =>
                        {
                            for (var cycle = 0; cycle < 10; cycle++)
                            {
                                shelf.Menu.SetHovered(true); await UntilAsync(() => shelf.Menu.Expansion == 1, 3000);
                                shelf.Menu.SetHovered(false); await UntilAsync(() => shelf.Menu.Expansion == 0, 3000);
                            }
                        });
                        await Sample("resize-scroll-move", async () =>
                        {
                            var viewport = (ScrollViewer)shelf.FindName("Viewport");
                            for (var cycle = 0; cycle < 10; cycle++)
                            {
                                child.Width = cycle % 2 == 0 ? 360 : 1040;
                                viewport.ScrollToHorizontalOffset(cycle % 2 == 0 ? 60 : 0);
                                DesktopNative.GetWindowRect(child.Handle, out var rect);
                                var point = new DesktopNative.NativePoint { X = rect.Left + (cycle % 2 == 0 ? 1 : -1), Y = rect.Top };
                                Require(DesktopNative.ScreenToClient(DesktopNative.GetParent(child.Handle), ref point), "Could not map benchmark child position.");
                                Require(DesktopNative.SetWindowPos(child.Handle, 0, point.X, point.Y, 0, 0, 0x0015), "Could not move benchmark child.");
                                child.UpdateLayout(); await Task.Delay(30);
                            }
                            child.Width = 1040; viewport.ScrollToHorizontalOffset(0); child.UpdateLayout();
                        });

                        async Task Sample(string scenario, Func<Task> workload)
                        {
                            Require(host.Mode == DesktopHostMode.Desktop && !host.IsSuspended, "Desktop changed before a benchmark sample.");
                            process.Refresh();
                            var cpu = process.TotalProcessorTime;
                            var allocation = GC.GetTotalAllocatedBytes();
                            var handlesBefore = process.HandleCount;
                            var gdiBefore = GetGuiResources(process.Handle, 0);
                            DesktopRegionDiagnostics.Begin();
                            var timer = Stopwatch.StartNew();
                            await workload();
                            timer.Stop();
                            var measurements = DesktopRegionDiagnostics.End();
                            Require(host.Mode == DesktopHostMode.Desktop && !host.IsSuspended, "Desktop changed during a benchmark sample.");
                            process.Refresh();
                            samples.Add(new { CatalogSize = count, Repetition = repetition, Scenario = scenario,
                                WallMilliseconds = timer.Elapsed.TotalMilliseconds,
                                WholeSystemCpuPercent = (process.TotalProcessorTime - cpu).TotalMilliseconds / timer.Elapsed.TotalMilliseconds * 100 / Environment.ProcessorCount,
                                AllocatedBytes = GC.GetTotalAllocatedBytes() - allocation, PrivateBytes = process.PrivateMemorySize64,
                                HandlesBefore = handlesBefore, HandlesAfter = process.HandleCount,
                                GdiBefore = gdiBefore, GdiAfter = GetGuiResources(process.Handle, 0), Measurements = measurements });
                            Console.WriteLine($"Measured {count} cases, repetition {repetition}: {scenario}");
                        }
                    }
                }
                var dpi = VisualTreeHelper.GetDpi(child);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new {
                    CapturedUtc = DateTimeOffset.UtcNow, Windows = Environment.OSVersion.VersionString,
                    Runtime = RuntimeInformation.FrameworkDescription, LogicalProcessors = Environment.ProcessorCount,
                    Processor = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
                    Dpi = dpi.PixelsPerInchX, RenderTier = RenderCapability.Tier >> 16,
                    Notes = "Production Explorer child; synthetic inert cases; programmatic 10 open/close cycles, pointer polling disabled. Three repetitions; 2-second idle probes are not the Phase 0 60-second baseline. Timings are nested and must not be added; no presentation/frame-rate measurement. Resize/scroll/move do not simulate physical monitor/DPI changes.",
                    Samples = samples }, new JsonSerializerOptions { WriteIndented = true }));
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { app.Shutdown(result); }
        };
        app.Run(controller);
        return result;
    }
}
#endif
