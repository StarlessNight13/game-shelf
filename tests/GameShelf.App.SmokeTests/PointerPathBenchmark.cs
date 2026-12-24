#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
    [StructLayout(LayoutKind.Sequential)] private struct CursorPoint { public int X, Y; }

    private static int MeasurePointerPath(string[] args) => RunPointerProbe(args, "pointer-path", async (shelf, window) =>
    {
        var samples = new List<object>();
        var seam = BindShelfMethod<Func<Point, GameCase?>>(shelf, "FindCaseNearSeam");
        var update = BindShelfMethod<Action<Point, bool>>(shelf, "UpdatePointer");
        Require(GetCursorPos(out var original), "Could not preserve the original pointer position.");
        try
        {
            foreach (var count in new[] { 8, 50, 200 })
            {
                shelf.SetGames(await CreateBenchmarkGamesAsync(count));
                await Task.Delay(350);
                window.UpdateLayout();
                var faces = shelf.GetInteractiveBounds().Skip(1).ToArray();
                Require(faces.Length > 0, "No visible benchmark cases.");
                var points = faces.Select(face => new Point(face.X + face.Width / 2, face.Y + face.Height / 2)).ToArray();
                var empty = new Point(20, 2); // Above all faces, inside the viewport.
                for (var warmup = 0; warmup < 100; warmup++) { seam(empty); seam(points[warmup % points.Length]); }
                for (var repetition = 1; repetition <= 3; repetition++)
                {
                    samples.Add(await Sample("seam-empty", count, repetition, () =>
                    {
                        for (var i = 0; i < 1000; i++) seam(empty);
                        return Task.CompletedTask;
                    }));
                    samples.Add(await Sample("seam-visible", count, repetition, () =>
                    {
                        for (var i = 0; i < 1000; i++) seam(points[i % points.Length]);
                        return Task.CompletedTask;
                    }));
                    samples.Add(await Sample("pointer-empty", count, repetition, () =>
                    {
                        for (var i = 0; i < 1000; i++) update(new Point(20 + i % 2, 2), true);
                        return Task.CompletedTask;
                    }));
                    samples.Add(await Sample("physical-sweep", count, repetition, async () =>
                    {
                        for (var sweep = 0; sweep < 4; sweep++)
                        {
                            for (var i = 0; i <= 24; i++)
                            {
                                var x = 20 + (sweep % 2 == 0 ? i : 24 - i) * (shelf.ActualWidth - 40) / 24;
                                var screen = shelf.PointToScreen(new Point(x, shelf.ActualHeight - 120));
                                Require(SetCursorPos((int)screen.X, (int)screen.Y), "Could not move the fixture pointer.");
                                await Task.Delay(20);
                            }
                        }
                    }));
                    SetCursorPos(original.X, original.Y);
                    shelf.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                    await Task.Delay(300);
                }
            }
        }
        finally { SetCursorPos(original.X, original.Y); }
        return new { Notes = "Three repetitions, warmed production ShelfView; 1000 synchronous lookup/input calls per microbenchmark. Physical sweep is four 25-point traversals at 20 ms. Timings overlap and are not presented frames. Inert fixtures; no game launches.", Samples = samples };
    });

    private static int MeasureShadowEffects(string[] args) => RunPointerProbe(args, "shadow-effects", async (shelf, window) =>
    {
        var samples = new List<object>();
        var configurations = new List<object>();
        foreach (var count in new[] { 8, 200 })
        {
            shelf.SetGames(await CreateBenchmarkGamesAsync(count));
            await Task.Delay(350);
            window.UpdateLayout();
            var cases = Descendants<GameCase>(shelf).ToArray();
            var target = cases[0];
            var shells = Descendants<Border>(shelf).Where(border => border.Effect is DropShadowEffect).ToArray();
            Require(shells.Length == count + 1, "Shadow probe must include every case and the shelf menu.");
            var originals = shells.Select(shell => shell.Effect).ToArray();
            configurations.Add(new { CatalogSize = count, FrozenEffects = originals.Count(effect => effect.IsFrozen), EffectCount = originals.Length });
            shelf.IsHitTestVisible = false;
            var variants = new[] { "current", "frozen-shared", "reduced-radius", "border-only" };
            if (args.Contains("--reverse-variants")) Array.Reverse(variants);
            foreach (var variant in variants)
            {
                var effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = variant == "reduced-radius" ? 6 : 10, ShadowDepth = 3, Opacity = 0.32 };
                effect.Freeze();
                for (var i = 0; i < shells.Length; i++)
                    shells[i].Effect = variant == "current" ? originals[i] : variant == "border-only" ? null : effect;
                target.SetExpanded(true);
                await UntilAsync(() => target.Expansion == 1);
                target.SetExpanded(false);
                await UntilAsync(() => target.Expansion == 0);
                for (var repetition = 1; repetition <= 3; repetition++)
                    samples.Add(await Sample(variant, count, repetition, async () =>
                    {
                        for (var cycle = 0; cycle < 5; cycle++)
                        {
                            target.SetExpanded(true);
                            await UntilAsync(() => target.Expansion == 1);
                            target.SetExpanded(false);
                            await UntilAsync(() => target.Expansion == 0);
                        }
                    }));
            }
            for (var i = 0; i < shells.Length; i++) shells[i].Effect = originals[i];
        }
        return new { Notes = "Five open/close cycles per repetition, three repetitions; 8/200 inert cases. Border-only removes only the exterior effect and retains the existing hairline border; appearance differs. Frozen-shared retains exact parameters. No BitmapCache. Process CPU does not measure GPU time or presented frames.", Configurations = configurations, Samples = samples };
    });

    private static int MeasureContextMenu(string[] args) => RunPointerProbe(args, "context-menu", async (shelf, window) =>
    {
        shelf.IsHitTestVisible = false;
        shelf.CanEditGames = true;
        var open = BindShelfMethod<Action<GameCase, GameEntry>>(shelf, "OpenActions");
        var invoked = 0;
        shelf.CaseInvoked += (_, _) => invoked++;
        var samples = new List<object>();
        foreach (var count in new[] { 8, 50, 200 })
        {
            Keyboard.ClearFocus();
            shelf.SetGames(await CreateBenchmarkGamesAsync(count));
            await Task.Delay(350);
            window.UpdateLayout();
            var target = Descendants<GameCase>(shelf).First();
            await Navigate(); // Warm creation and popup focus before recording.
            for (var repetition = 1; repetition <= 3; repetition++)
                samples.Add(await Sample("context-menu", count, repetition, async () =>
                {
                    for (var cycle = 0; cycle < 10; cycle++) await Navigate();
                }));

            async Task Navigate()
            {
                Require(target.Focus(), "Could not focus the context-menu fixture.");
                // Call the production handler directly: repeatedly injecting only
                // KeyUp does not reproduce the native context-menu key lifecycle.
                open(target, ((GameCasePresentation)target.DataContext).Game);
                var menu = target.ContextMenu!;
                try
                {
                    await Task.Delay(30);
                    Require(menu.IsOpen && !shelf.IsPointerTracking, "Popup did not retain ownership without polling.");
                    var items = menu.Items.OfType<MenuItem>().Where(item => item.IsEnabled).ToArray();
                    Require(items.Length >= 2 && items[0].Focus() && items[1].Focus(), "Context-menu keyboard navigation failed.");
                }
                finally { menu.IsOpen = false; }
                await UntilAsync(() => !shelf.IsWatchingOutsideClicks);
                Require(invoked == 0, "Context-menu navigation invoked a game.");
            }
        }
        return new { Notes = "Current behavior only; context-menu path was not optimized. Ten direct production OpenActions/focus-navigation/close cycles per repetition, three repetitions at 8/50/200 inert entries. This does not measure native key delivery. Wall duration includes an explicit 30 ms wait per cycle and asynchronous popup-close/hook cleanup; OpenActions counters isolate construction/opening, not full navigation latency. No Play invocation.", Samples = samples };
    });

    private static int RunPointerProbe(string[] args, string name, Func<ShelfView, Window, Task<object>> collect)
    {
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        var shelf = new ShelfView { Menu = new ShelfMenu { MenuContent = CreateBenchmarkMenuContent() } };
        var layered = args.Contains("--layered");
        var window = new Window
        {
            Title = "Game Shelf pointer/effect benchmark", Width = 1040, Height = 544, Content = shelf,
            WindowStyle = layered ? WindowStyle.None : WindowStyle.SingleBorderWindow,
            AllowsTransparency = layered, Background = layered ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(32, 37, 44))
        };
        window.Loaded += async (_, _) =>
        {
            try
            {
                var data = await collect(shelf, window);
                var output = Path.GetFullPath(GetOption(args, "--output") ?? Path.Combine("artifacts", "performance", "phase4", name + ".json"));
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                var report = new
                {
                    CapturedUtc = DateTimeOffset.UtcNow, WindowsVersion = Environment.OSVersion.VersionString,
                    Runtime = RuntimeInformation.FrameworkDescription, LogicalProcessors = Environment.ProcessorCount,
                    Dpi = VisualTreeHelper.GetDpi(window).PixelsPerInchX, RenderTier = RenderCapability.Tier >> 16,
                    Layered = layered, ReversedVariants = args.Contains("--reverse-variants"),
                    Host = "Interactive WPF preview; no Explorer attachment", Data = data
                };
                await File.WriteAllTextAsync(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"Measurements saved to {output}");
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { window.Close(); app.Shutdown(result); }
        };
        app.Run(window);
        return result;
    }

    private static async Task<object> Sample(string scenario, int count, int repetition, Func<Task> action)
    {
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetTotalAllocatedBytes();
        PointerPathDiagnostics.Begin();
        var stopwatch = Stopwatch.StartNew();
        PointerPathDiagnostics.Snapshot pointer;
        try { await action(); }
        finally { stopwatch.Stop(); pointer = PointerPathDiagnostics.End(); }
        process.Refresh();
        var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        return new
        {
            Scenario = scenario, CatalogSize = count, Repetition = repetition, WallMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            ProcessCpuMilliseconds = cpuMs, WholeSystemCpuPercent = cpuMs / stopwatch.Elapsed.TotalMilliseconds * 100 / Environment.ProcessorCount,
            AllocatedBytes = GC.GetTotalAllocatedBytes() - allocated, PrivateBytes = process.PrivateMemorySize64,
            WorkingSetBytes = process.WorkingSet64, Handles = process.HandleCount, Pointer = pointer
        };
    }

    private static T BindShelfMethod<T>(ShelfView shelf, string name) where T : Delegate =>
        typeof(ShelfView).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<T>(shelf);
}
#endif
