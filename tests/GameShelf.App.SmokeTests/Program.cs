using System.IO;
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
#endif
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GameShelf.App.Artwork;
using GameShelf.App.Controls;
using GameShelf.App.Discovery;
using GameShelf.App.Views;
using GameShelf.App.Presentation;
using GameShelf.App.Settings;
using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        CheckPerformanceBuild();
        var background = args.Contains("--background", StringComparer.Ordinal);
        var dockOnly = args.Contains("--dock-only", StringComparer.Ordinal);
        var launchAnimationsOnly = args.Contains("--launch-animations-only", StringComparer.Ordinal);
        var artworkOnly = args.Contains("--artwork-only", StringComparer.Ordinal);
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        if (!background)
        {
            if (args.Contains("--measure-artwork-refresh"))
                return MeasureArtworkRefresh(args);
            if (args.Contains("--measure-context-menu"))
                return MeasureContextMenu(args);
            if (args.Contains("--measure-pointer-path"))
                return MeasurePointerPath(args);
            if (args.Contains("--measure-shadow-effects"))
                return MeasureShadowEffects(args);
            if (args.Contains("--measure-animation-layout"))
                return MeasureAnimationLayout(args);
        }
#endif
        if (args.Contains("--shelf-refresh-only", StringComparer.Ordinal)) return RunShelfRefreshContracts();
        if (dockOnly) return RunDockBackgroundContracts();
        if (launchAnimationsOnly) return RunLaunchAnimationsBackgroundContracts();
        if (artworkOnly) return RunArtworkBackgroundContracts();
        {
            try { CheckBoardContracts(); CheckShelfCaseReuse(); }
            catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
        }
        if (RunShelfRefreshProcess() != 0) return 1;
        if (background) return RunBackgroundContracts();
        var result = 1;
        using var app = new IsolatedLifecycleApplication();
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        // These checks drive animation/focus explicitly. A runner's stationary pointer
        // must not open cases as layout moves underneath it; physical input is checked
        // separately by the actual desktop capture helpers.
        var shelf = new ShelfView { IsHitTestVisible = false, CanEditGames = true };
        var window = new Window
        {
            Title = "Game Shelf visual checks", Width = 1040, Height = 544,
            Background = new SolidColorBrush(Color.FromRgb(32, 37, 44)), Content = shelf
        };
        window.Loaded += async (_, _) =>
        {
            try
            {
                await CheckLibraryControllerAsync();
                await CheckResidentFeedbackAsync();
                if (args.Contains("--local-discovery"))
                {
                    using var helperCancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
                    try
                    {
                        await new WindowsStorePackageReader().ReadAsync(helperCancellation.Token);
                        throw new Exception("Native package helper ignored cancellation.");
                    }
                    catch (OperationCanceledException) when (helperCancellation.IsCancellationRequested) { }
                    var manualPath = Path.Combine(Path.GetTempPath(), "GameShelf-local-probe-" + Guid.NewGuid().ToString("N"), "manual.json");
                    var local = await WindowsLibrarySources.Create(new ManualGameLibrarySource(manualPath)).RefreshAsync();
                    Require(local.Providers.Single(p => p.SourceId == "xbox").Issues.All(i => i.Code != "provider-failed"),
                        "Actual current-user Store enumeration failed.");
                    Console.WriteLine("PASS: native local discovery: " + string.Join(", ", local.Providers.Select(p =>
                        $"{p.SourceId}={p.GameCount} ({p.Issues.Count(i => i.Severity != LibraryIssueSeverity.Information)} warnings)")));
                }
                CheckArtwork();
                await CheckArtworkRefreshControllerAsync();
                var games = await new DemoGameLibrarySource().ScanAsync();
                shelf.SetGames(games);
                await Task.Delay(100);
                var cases = Descendants<GameCase>(shelf).ToArray();
                Require(cases.Length == games.Count, "Shelf dropped demo entries.");
                await CheckArtworkUpdatesAsync(shelf, window, games);
                cases = Descendants<GameCase>(shelf).ToArray();
                await CheckShelfMenuAsync(shelf, window, cases);
                await CheckItemSizesAsync(shelf, window, cases);
                await CheckPreferredWidthAsync();
                await CheckLaunchFeedbackAsync(shelf, window, cases);
                await CheckPointerPathAsync(shelf, window, games);
                cases = Descendants<GameCase>(shelf).ToArray();
                window.UpdateLayout();

                var first = cases[0];
                var restWidth = first.ActualWidth;
                var restHeight = first.ActualHeight;
                first.SetExpanded(true);
                var beforeReverse = HoldPartialClock(first, GameCase.ExpansionProperty);
                first.SetExpanded(false);
                Require(Math.Abs(first.Expansion - beforeReverse) < 0.02, $"Reversal snapped from {beforeReverse:F4} to {first.Expansion:F4}.");
                await UntilAsync(() => Math.Abs(first.ActualWidth - restWidth) < 0.01 && Math.Abs(first.ActualHeight - restHeight) < 0.01);
                Require(Math.Abs(first.ActualWidth - restWidth) < 0.01 && Math.Abs(first.ActualHeight - restHeight) < 0.01,
                    "Reversal failed to restore packed-spine geometry.");

                // Repeated replacement must not accumulate clocks or leave a partially open face.
                for (var i = 0; i < 10; i++)
                {
                    first.SetExpanded(i % 2 == 0);
                    await Task.Delay(15);
                }
                await UntilAsync(() => first.Expansion == 0);
                Require(first.Expansion == 0, "Rapid reversal left a stale animation active.");

                window.Activate();
                Require(first.Focus(), "The case is not keyboard focusable.");
                await UntilAsync(() => first.Expansion == 1);
                window.UpdateLayout();
                Require(first.Expansion == 1, "Keyboard focus did not reveal the cover.");
                var followingX = cases[1].TransformToAncestor(shelf).Transform(new Point()).X;
                var expandedRight = first.TransformToAncestor(shelf).Transform(new Point(first.ActualWidth, 0)).X;
                Require(followingX >= expandedRight, "Expanded case overlaps the following spine.");
                Require(cases.Skip(1).All(c => c.Expansion == 0), "Focus expanded multiple cases.");
                Require(Panel.GetZIndex((UIElement)VisualTreeHelper.GetParent(first)) >
                    Panel.GetZIndex((UIElement)VisualTreeHelper.GetParent(cases[1])),
                    "Expanded face is not layered above adjacent item containers.");

                window.Width = 360;
                cases[^1].Focus();
                await Task.Delay(700);
                var viewport = Descendants<ScrollContentPresenter>(shelf).First();
                var visible = cases[^1].TransformToAncestor(viewport).TransformBounds(new Rect(cases[^1].RenderSize));
                Require(visible.Left >= -1 && visible.Right <= viewport.ActualWidth + 1,
                    "Keyboard focus failed to scroll the last expanded cover into view.");
                Require(visible.Top >= -1 && visible.Bottom <= viewport.ActualHeight + 1,
                    "Overflow viewport clips the expanded cover.");

                var invocations = new List<GameEntry>();
                shelf.CaseInvoked += (_, game) => invocations.Add(game);
                cases[^1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(invocations.Count == 1 && invocations[0].Id == games[^1].Id
                    && invocations[0].IsDemo && invocations[0].LaunchTarget is null,
                    "Direct activation did not invoke the selected inert demo exactly once.");
                Require(cases[^1].ContextMenu?.IsOpen != true, "Direct activation opened game actions.");
                invocations.Clear();
                OpenContextMenu(cases[^1]);
                var actions = cases[^1].ContextMenu!;
                Require(actions.IsOpen && shelf.IsWatchingOutsideClicks && invocations.Count == 0,
                    "Opening game actions must watch outside clicks without launching a game.");
                await Task.Delay(350);
                Require(cases[^1].Expansion == 1, "Moving focus into game actions collapsed the popup's cover.");
                var items = actions.Items.OfType<MenuItem>().ToArray();
                Require(items.Select(item => item.Header).Contains("Edit metadata…") && items.Select(item => item.Header).Contains("Remove from shelf"), "Expected game actions are missing.");
                Require(!items.Single(item => Equals(item.Header, "Move right")).IsEnabled, "Last case may not move beyond the shelf.");
                Require(!items.Single(item => Equals(item.Header, "Open folder")).IsEnabled && !items.Single(item => Equals(item.Header, "Play history…")).IsEnabled,
                    "A demo has no folder and, without sample data, no history.");
                GameActionRequest? requested = null;
                shelf.GameActionRequested += (_, request) => requested = request;
                items.Single(item => Equals(item.Header, "Edit metadata…")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Require(requested?.Game.Id == games[^1].Id && requested.Action == GameAction.EditMetadata && invocations.Count == 0, "Metadata action lost identity or invoked Play.");
                items.Single(item => Equals(item.Header, "Play")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Require(invocations.Count == 1 && invocations[0].Id == games[^1].Id, "Menu Play lost the selected game identity.");
                actions.IsOpen = false;
                await UntilAsync(() => !shelf.IsWatchingOutsideClicks);
                await CheckSuspensionAsync(shelf, cases);
                Console.WriteLine("PASS: direct play, context-menu actions, shelf menu, fullscreen UI suspension, WPF animation reversal, adjacency, overflow and offline artwork.");
                result = 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
            }
            finally
            {
                window.Close();
                app.Shutdown(result);
            }
        };
        app.Run(window);
        return result;
    }

#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
    private static int MeasureAnimationLayout(string[] args)
    {
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        var shelf = new ShelfView { IsHitTestVisible = false };
        var menu = new ShelfMenu { MenuContent = CreateBenchmarkMenuContent() };
        shelf.Menu = menu;
        var window = new Window
        {
            Title = "Game Shelf animation layout benchmark",
            Width = 1040,
            Height = 544,
            Background = new SolidColorBrush(Color.FromRgb(32, 37, 44)),
            Content = shelf
        };

        window.Loaded += async (_, _) =>
        {
            try
            {
                var report = await CollectAnimationLayoutMeasurementsAsync(shelf, menu, window);
                var outputPath = GetOption(args, "--output") ?? Path.Combine("artifacts", "performance", "phase2", "animation-layout.json");
                var fullPath = Path.GetFullPath(outputPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                await File.WriteAllTextAsync(fullPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"Animation layout measurements saved to {fullPath}");
                result = 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
            }
            finally
            {
                window.Close();
                app.Shutdown(result);
            }
        };

        app.Run(window);
        return result;
    }

    private static async Task<AnimationLayoutReport> CollectAnimationLayoutMeasurementsAsync(
        ShelfView shelf, ShelfMenu menu, Window window)
    {
        var results = new List<AnimationLayoutSample>();
        var process = Process.GetCurrentProcess();
        var counts = new[] { 8, 50, 200 };
        const int repetitions = 3;
        const int cyclesPerRepetition = 10;

        foreach (var count in counts)
        {
            Keyboard.ClearFocus();
            menu.Dismiss();
            shelf.SetGames(await CreateBenchmarkGamesAsync(count));
            await Task.Delay(300);
            window.UpdateLayout();

            var cases = Descendants<GameCase>(shelf).ToArray();
            Require(cases.Length == count, $"Expected {count} inert benchmark cases, got {cases.Length}.");
            var target = cases[count / 2];

            // Warm both animation directions before collecting three repeated runs.
            for (var warmup = 0; warmup < 2; warmup++)
            {
                target.SetExpanded(true);
                await UntilAsync(() => target.Expansion == 1);
                target.SetExpanded(false);
                await UntilAsync(() => target.Expansion == 0);
            }

            for (var repetition = 1; repetition <= repetitions; repetition++)
            {
                results.Add(await MeasureAnimationScenarioAsync(
                    process, count, repetition, cyclesPerRepetition, "case-width",
                    () => target.SetExpanded(true), () => target.SetExpanded(false), () => target.Expansion));
            }
        }

        var dpi = VisualTreeHelper.GetDpi(window);
        return new AnimationLayoutReport(
            DateTimeOffset.UtcNow,
            Environment.OSVersion.VersionString,
            RuntimeInformation.FrameworkDescription,
            Environment.ProcessorCount,
            Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "Unavailable",
            SystemParameters.PrimaryScreenWidth,
            SystemParameters.PrimaryScreenHeight,
            dpi.PixelsPerInchX,
            RenderCapability.Tier >> 16,
            "Interactive WPF preview window; ShelfView with the production GameCase/ShelfMenu controls. No Explorer host, synthetic entries are inert, and pointer polling is disabled.",
            cyclesPerRepetition,
            results);
    }

    private static async Task<AnimationLayoutSample> MeasureAnimationScenarioAsync(
        Process process, int catalogSize, int repetition, int cycles, string scenario,
        Action expand, Action collapse, Func<double> expansion)
    {
        AnimationLayoutDiagnostics.Begin();
        process.Refresh();
        var cpuBefore = process.TotalProcessorTime;
        var stopwatch = Stopwatch.StartNew();
        AnimationLayoutMeasurement layout;
        try
        {
            for (var cycle = 0; cycle < cycles; cycle++)
            {
                expand();
                await UntilAsync(() => expansion() == 1);
                collapse();
                await UntilAsync(() => expansion() == 0);
            }
        }
        finally
        {
            stopwatch.Stop();
            layout = AnimationLayoutDiagnostics.End();
        }

        process.Refresh();
        var cpuMilliseconds = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds;
        var wholeSystemCpuPercent = stopwatch.Elapsed.TotalMilliseconds <= 0
            ? 0
            : cpuMilliseconds / stopwatch.Elapsed.TotalMilliseconds * 100 / Environment.ProcessorCount;
        return new AnimationLayoutSample(
            catalogSize, repetition, cycles, scenario,
            stopwatch.Elapsed.TotalMilliseconds, cpuMilliseconds, wholeSystemCpuPercent, layout);
    }

    private static async Task<IReadOnlyList<GameEntry>> CreateBenchmarkGamesAsync(int count)
    {
        if (count == 8) return await new DemoGameLibrarySource().ScanAsync();

        return Enumerable.Range(1, count).Select(index => new GameEntry(
            $"perf-demo-{index:D3}",
            $"Synthetic Demo {index:D3}",
            "Performance fixture",
            index % 2 == 0 ? "#314659" : "#493A51",
            IsDemo: true)).ToArray();
    }

    private static FrameworkElement CreateBenchmarkMenuContent()
    {
        var content = new StackPanel { Margin = new Thickness(18, 12, 18, 12) };
        content.Children.Add(new TextBlock { Text = "GAME SHELF · DEMO", FontSize = 12, Margin = new Thickness(0, 0, 0, 10) });
        foreach (var label in new[] { "Refresh library", "Add game (.exe)…", "Settings", "Exit Game Shelf" })
            content.Children.Add(new Button { Content = label, Height = 32, Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Left });
        content.Children.Add(new TextBlock { Text = "PREVIEW MODE · NO LAUNCHING", FontSize = 10, TextWrapping = TextWrapping.Wrap });
        return content;
    }

    private static string? GetOption(string[] args, string option)
    {
        var index = Array.IndexOf(args, option);
        if (index < 0) return null;
        if (index + 1 >= args.Length) throw new ArgumentException($"Missing value after {option}.");
        return args[index + 1];
    }

    private sealed record AnimationLayoutReport(
        DateTimeOffset CapturedUtc,
        string WindowsVersion,
        string Runtime,
        int LogicalProcessorCount,
        string Processor,
        double PrimaryScreenWidthDip,
        double PrimaryScreenHeightDip,
        double Dpi,
        int WpfRenderTier,
        string ScenarioNotes,
        int CyclesPerRepetition,
        IReadOnlyList<AnimationLayoutSample> Samples);

    private sealed record AnimationLayoutSample(
        int CatalogSize,
        int Repetition,
        int Cycles,
        string Scenario,
        double WallMilliseconds,
        double ProcessCpuMilliseconds,
        double WholeSystemCpuPercent,
        AnimationLayoutMeasurement Layout);
#endif

    private static async Task CheckItemSizesAsync(ShelfView shelf, Window window, GameCase[] cases)
    {
        foreach (var scale in new[] { 0.5, 0.75, 1.0, 1.5 })
        {
            Keyboard.ClearFocus();
            foreach (var gameCase in cases) gameCase.ResetExpansion();
            shelf.ItemScale = scale;
            window.Width = 1040 * scale;
            window.Height = shelf.Height + 60;
            window.UpdateLayout();
            var bounds = cases[0].TransformToAncestor(shelf).TransformBounds(new Rect(cases[0].RenderSize));
            Require(Math.Abs(bounds.Width - 50 * scale) < 1 && Math.Abs(bounds.Height - 430 * scale) < 1,
                "Item sizing changed the packed spine proportions.");
            Require(shelf.GetInteractiveBounds().Any(rect => Math.Abs(rect.Width - bounds.Width) < 1),
                "Scaled cases lost their native interactive bounds.");
            var menu = shelf.Menu!;
            var board = menu.TransformToAncestor(shelf).TransformBounds(new Rect(menu.RenderSize));
            Require(Math.Abs(board.Height - menu.Appearance.Height * scale) < 1
                    && Math.Abs(board.Width - ShelfView.BoardWidth(cases.Length, menu.Appearance) * scale) < 1,
                "Item sizing did not scale the shelf board with the cases.");
            Require(Math.Abs(board.Top - bounds.Bottom) < 1, "Scaled cases no longer stand on the shelf board.");
            Require(shelf.GetInteractiveBounds().Any(rect => Math.Abs(rect.Width - board.Width) < 1),
                "Scaled shelf board lost its native interactive bounds.");
            var spine = cases[^1].TransformToAncestor(shelf).TransformBounds(new Rect(cases[^1].RenderSize));
            cases[^1].SetExpanded(true);
            HoldPartialClock(cases[^1], GameCase.ExpansionProperty);
            window.UpdateLayout();
            RequireFixedVerticalBounds(cases[^1], shelf, spine);
            cases[^1].SetExpanded(false);
            await UntilAsync(() => cases[^1].Expansion == 0);
            cases[^1].Focus();
            await UntilAsync(() => cases[^1].Expansion == 1);
            window.UpdateLayout();
            var viewport = Descendants<ScrollContentPresenter>(shelf).First();
            var cover = cases[^1].TransformToAncestor(viewport).TransformBounds(new Rect(cases[^1].RenderSize));
            Require(Math.Abs(cover.Width - 294 * scale) < 1 && Math.Abs(cover.Height - 430 * scale) < 1,
                "Item sizing changed expanded cover proportions.");
            RequireFixedVerticalBounds(cases[^1], shelf, spine);
            Require(cover.Left >= -1 && cover.Right <= viewport.ActualWidth + 1
                && cover.Top >= -1 && cover.Bottom <= viewport.ActualHeight + 1,
                "Sized shelf clipped the focused last cover or failed to scroll it into view.");
        }
        Keyboard.ClearFocus();
        foreach (var gameCase in cases) gameCase.ResetExpansion();
        shelf.ItemScale = 1;
        window.Width = 1040;
        window.Height = 544;
        window.UpdateLayout();
    }

    private static void RequireFixedVerticalBounds(FrameworkElement control, Visual ancestor, Rect spine)
    {
        var expanded = control.TransformToAncestor(ancestor).TransformBounds(new Rect(control.RenderSize));
        Require(Math.Abs(expanded.Top - spine.Top) < 0.1 && Math.Abs(expanded.Bottom - spine.Bottom) < 0.1,
            $"{control.GetType().Name} changed height or vertical position during expansion.");
    }

    private static async Task CheckLaunchFeedbackAsync(ShelfView shelf, Window window, GameCase[] cases)
    {
        var selected = cases[1];
        var id = ((GameCasePresentation)selected.DataContext).Game.Id;
        var resting = selected.TransformToAncestor(shelf).TransformBounds(new Rect(selected.RenderSize));
        shelf.ShowLaunchFeedback(id, CaseLaunchState.Launching);
        await UntilAsync(() => selected.Expansion == 1 && selected.LaunchState == CaseLaunchState.Launching);
        window.UpdateLayout();
        RequireFixedVerticalBounds(selected, shelf, resting);
        Require(cases.Where(item => item != selected).All(item => item.LaunchState == CaseLaunchState.None && item.Expansion == 0),
            "Launch feedback leaked to another game.");
        var panel = (Border)selected.Template.FindName("LaunchPanel", selected);
        var label = (TextBlock)selected.Template.FindName("LaunchText", selected);
        var spinner = (System.Windows.Shapes.Path)selected.Template.FindName("LaunchSpinner", selected);
        Require(panel.IsVisible && label.Text == "Launching…", "Pending launch is not clearly labeled on its case.");
        Require(System.Windows.Automation.AutomationProperties.GetItemStatus(selected) == "Launching…",
            "Assistive tools cannot read the selected case's launch status.");
        Require(((RotateTransform)spinner.RenderTransform).HasAnimatedProperties == SystemParameters.ClientAreaAnimation,
            "Launch animation does not respect Windows motion preferences.");
        // Pointer movement asks the shelf to change its active case; pending feedback pins its cover.
        Require(cases[0].Focus(), "Cannot move focus during launch feedback.");
        await Task.Delay(300);
        Require(selected.Expansion == 1, "Launch feedback lost its selected cover during focus movement.");
        shelf.ShowLaunchFeedback(id, CaseLaunchState.Requested);
        Require(label.Text == "Launch requested" && !((RotateTransform)spinner.RenderTransform).HasAnimatedProperties,
            "Accepted request retained its pending spinner or claimed the game was running.");
        shelf.ShowLaunchFeedback(id, CaseLaunchState.Launching);
        await Task.Delay(2500);
        Require(selected.LaunchState == CaseLaunchState.Launching, "An older feedback timer cleared a pending launch.");
        shelf.ShowLaunchFeedback(id, CaseLaunchState.Failed);
        Require(label.Text == "Launch failed", "A failed launch was shown as successful.");
        shelf.SetSuspended(true);
        Require(selected.LaunchState == CaseLaunchState.None && !panel.IsVisible
            && !((RotateTransform)spinner.RenderTransform).HasAnimatedProperties,
            "Suspension left launch feedback or its repeating animation active.");
        shelf.SetSuspended(false);
        shelf.IsHitTestVisible = false;
        Keyboard.ClearFocus();
        shelf.ShowLaunchFeedback(id, CaseLaunchState.Demo);
        Require(label.Text == "Demo only", "Inert demos were presented as a game launch.");
        await UntilAsync(() => selected.LaunchState == CaseLaunchState.None);
        Require(!panel.IsVisible, "Terminal launch feedback did not clear automatically.");
        foreach (var item in cases) item.ResetExpansion();
        window.UpdateLayout();
    }

    private static async Task CheckSuspensionAsync(ShelfView shelf, GameCase[] cases)
    {
        var menu = shelf.Menu!;
        cases[0].RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Require(shelf.IsPointerTracking, "Mouse interaction did not start pointer reconciliation.");
        OpenContextMenu(cases[0]);
        Require(cases[0].ContextMenu!.IsOpen && !shelf.IsPointerTracking, "Game popup should pin its cover without polling.");
        cases[0].SetExpanded(true);
        HoldPartialClock(cases[0], GameCase.ExpansionProperty);
        menu.Open();
        await UntilAsync(() => menu.IsOpen);
        shelf.SetSuspended(true);
        await UntilAsync(() => !shelf.IsWatchingOutsideClicks);
        Require(shelf.IsSuspended && !shelf.IsPointerTracking && !shelf.IsHitTestVisible
            && shelf.GetInteractiveBounds().Count == 0, "Suspended shelf retains input or its pointer timer.");
        Require(!cases[0].ContextMenu.IsOpen && !menu.IsOpen
            && cases.All(c => c.Expansion == 0 && !c.HasAnimatedProperties), "Suspension retained a popup or an animation clock.");
        menu.Open();
        var invocations = 0;
        shelf.CaseInvoked += CountInvocation;
        cases[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        OpenContextMenu(cases[0]);
        shelf.CaseInvoked -= CountInvocation;
        await Task.Delay(350);
        Require(!menu.IsOpen && cases.All(c => c.Expansion == 0) && !cases[0].ContextMenu.IsOpen
            && !shelf.IsPointerTracking && invocations == 0, "A suspended shelf reacted to stale input or animation completion.");
        shelf.SetSuspended(false);
        Require(!shelf.IsSuspended && !shelf.IsPointerTracking && shelf.IsHitTestVisible, "Resume started an idle pointer loop.");
        // Keep physical pointer activity out of the remaining deterministic fixture.
        shelf.IsHitTestVisible = false;
        menu.Open();
        await UntilAsync(() => menu.IsOpen);
        menu.Dismiss();
        Require(!menu.IsOpen, "Shelf board dropdown did not dismiss.");
        cases[0].RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Require(shelf.IsPointerTracking, "Resumed shelf cannot track input.");
        shelf.SetSuspended(true);
        Require(!shelf.IsPointerTracking, "Suspension left an active pointer timer running.");
        shelf.SetSuspended(false);
        shelf.IsHitTestVisible = false;

        void CountInvocation(object? sender, GameEntry game) => invocations++;
    }

    private static void OpenContextMenu(GameCase gameCase)
    {
        // Process WPF's standard context-menu key through the input pipeline.
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(gameCase), Environment.TickCount, Key.Apps)
        { RoutedEvent = Keyboard.KeyUpEvent, Source = gameCase });
    }

    private static void CheckBoardContracts()
    {
        CheckBoardAppearance();
        CheckBoardWidgetsAndFilteredShelf();
        CheckBoardPreview();
        Console.WriteLine("PASS: detached board material and image rendering, widget layout and counts, filtered shelf geometry, and inert settings preview.");
    }

    private static void CheckBoardAppearance()
    {
        var settings = new UserSettings { BoardColor = "#286438", BoardTextColor = "#FAE8CE" };
        var style = new BoardAppearance
        {
            Material = BoardMaterial.WarmWood, Opacity = 0.72, BorderColor = "#9C592C", BorderThickness = 3,
            Shadow = false, Highlight = false, LinkMenuColors = false, MenuBackground = "#263743", MenuTextColor = "#E4F0FA"
        };
        var appearance = ShelfBoardAppearance.From(settings with { BoardWidgets = settings.BoardWidgets with { Appearance = style } }, out var warning);
        Require(warning is null && appearance.Widgets.Appearance == style && appearance.Background.IsFrozen
            && appearance.Background.Opacity == 0.72, "Saved board appearance did not reach the material with its opacity.");
        var materialPixels = RenderBoard(appearance.Background);
        var classic = ShelfBoardAppearance.From(settings, out _);
        var classicPixels = RenderBoard(classic.Background);
        Require(materialPixels(16, 5) != materialPixels(16, 25) && classicPixels(16, 5) == classicPixels(16, 25),
            "The selected wood material did not change the board surface from its classic flat finish.");
        var menu = new ShelfMenu { Appearance = appearance };
        var board = (Border)menu.FindName("Board");
        Require(board.BorderThickness == new Thickness(3)
            && board.BorderBrush is SolidColorBrush outline && outline.Color == Color.FromRgb(0x9C, 0x59, 0x2C)
            && board.Effect is null && ((Border)menu.FindName("Lip")).Visibility == Visibility.Collapsed,
            "The board surface did not apply the saved outline, shadow and highlight settings.");
        var palette = appearance.MenuPalette;
        Require(palette.Background is SolidColorBrush menuBackground && menuBackground.Color == Color.FromRgb(0x26, 0x37, 0x43)
            && palette.Foreground is SolidColorBrush menuText && menuText.Color == Color.FromRgb(0xE4, 0xF0, 0xFA),
            "The unlinked menu palette did not use its saved colors.");

        var directory = Directory.CreateTempSubdirectory("GameShelf-board-tests-");
        try
        {
            var path = Path.Combine(directory.FullName, "board.png");
            // A wide strip, red on the first quarter and blue for the rest, makes alignment observable.
            var pixels = new byte[8 * 2 * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i + (i / 4 % 8 < 2 ? 2 : 0)] = 255;
                pixels[i + 3] = 255;
            }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(8, 2, 96, 96, PixelFormats.Bgra32, null, pixels, 32)));
            using (var stream = File.Create(path)) encoder.Save(stream);
            var fit = ResolveImage(ImageCropMode.Fit, ImagePosition.Bottom);
            var fill = ResolveImage(ImageCropMode.Fill, ImagePosition.Left);
            var stretch = ResolveImage(ImageCropMode.Stretch, ImagePosition.Center);
            Require(fit(16, 8) == classicPixels(16, 8) && fit(16, 28).B > 200,
                "Fit should keep the image aspect ratio and align the strip along the bottom.");
            Require(fill(10, 8).R > 200 && stretch(16, 8).B > 200,
                "Fill should crop toward the left edge, while Stretch should bring the full image across the board.");
            File.Delete(path);
            var fallback = ShelfBoardAppearance.From(settings with { BoardImagePath = path }, out var imageWarning);
            Require(!string.IsNullOrWhiteSpace(imageWarning) && RenderBoard(fallback.Background)(16, 8) == classicPixels(16, 8),
                "A missing board image did not fall back to the selected color with a warning.");

            Func<int, int, Color> ResolveImage(ImageCropMode crop, ImagePosition position)
            {
                var imageSettings = settings with
                {
                    BoardImagePath = path,
                    BoardWidgets = settings.BoardWidgets with
                    {
                        Appearance = new BoardAppearance { ImageCrop = crop, ImagePosition = position }
                    }
                };
                var resolved = ShelfBoardAppearance.From(imageSettings, out var loadWarning);
                Require(loadWarning is null, "The owned board image could not be loaded.");
                return RenderBoard(resolved.BackgroundFor(new Size(32, 32)));
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private static Func<int, int, Color> RenderBoard(Brush brush)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) context.DrawRectangle(brush, null, new Rect(0, 0, 32, 32));
        var bitmap = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[32 * 32 * 4];
        bitmap.CopyPixels(pixels, 32 * 4, 0);
        return (x, y) =>
        {
            var i = (y * 32 + x) * 4;
            return Color.FromArgb(pixels[i + 3], pixels[i + 2], pixels[i + 1], pixels[i]);
        };
    }

    private static void CheckBoardWidgetsAndFilteredShelf()
    {
        var freshBoard = new ShelfMenu();
        freshBoard.UpdateGameCounts(8, 8, false);
        ArrangeDetached(freshBoard, new Size(1040, 28));
        var freshWidgets = Descendants<ShelfBoardWidgets>(freshBoard).Single();
        Require(Descendants<Button>(freshWidgets).Any(button => AutomationProperties.GetName(button) == "8 games")
            && !Descendants<TextBlock>(freshWidgets).Any(text => text.Text == "GAME SHELF" && text.Visibility == Visibility.Visible),
            "Fresh boards must show only the enabled game count, without a disabled legacy label.");
        var settings = new UserSettings { BoardHeight = 54 };
        var widgets = settings.BoardWidgets with
        {
            Appearance = new BoardAppearance { FontSize = 19, FontWeight = BoardFontWeight.SemiBold },
            Widgets = settings.BoardWidgets.Widgets.Select(widget => widget.Kind switch
            {
                BoardWidgetKind.Search => new BoardWidget(widget.Kind, true, BoardWidgetZone.Left, 9),
                BoardWidgetKind.Favorites => new BoardWidget(widget.Kind, true, BoardWidgetZone.Left, 1),
                BoardWidgetKind.Menu => new BoardWidget(widget.Kind, true, BoardWidgetZone.Right, 2),
                _ => widget
            }).ToArray()
        };
        var menu = new ShelfMenu { Appearance = ShelfBoardAppearance.From(settings with { BoardWidgets = widgets }, out _) };
        var shelf = new ShelfView { Menu = menu };
        var emptyWidth = shelf.PreferredWidth;
        var games = Enumerable.Range(1, 30).Select(i => new GameEntry($"board-demo-{i}", $"Demo game {i}", "DEMO", "#38546E", IsDemo: true)).ToArray();
        shelf.SetGames(games);
        shelf.SetUnfilteredVisibleCount(games.Length);
        var fullWidth = shelf.PreferredWidth;
        var size = new Size(fullWidth, shelf.Height);
        menu.UpdateGameCounts(games.Length, games.Length, false);
        ArrangeDetached(shelf, size);
        var boardWidth = menu.ActualWidth;
        var widgetRow = Descendants<ShelfBoardWidgets>(menu).Single();
        Require(fullWidth > emptyWidth && boardWidth > emptyWidth, "The full catalog did not widen the shelf and its fit-width board.");
        Require(ShowsCount("30 games") && widgetRow.FontSize == 19 && widgetRow.FontWeight == FontWeights.SemiBold,
            "The board did not show the unfiltered count with its configured typography.");
        double X(string name) => Widget(name).TranslatePoint(new Point(), menu).X;
        Require(X("Favorites") < X("Search") && X("Search") < boardWidth / 3
            && X("30 games") > boardWidth / 3 && X("Menu") > boardWidth * 2 / 3,
            "Enabled widgets did not retain their saved order and zones.");
        Require(!Descendants<Button>(widgetRow).Any(button => AutomationProperties.GetName(button) is "Settings" or "Sources"),
            "A disabled widget was rendered on the board.");
        var commands = new List<BoardWidgetKind>();
        menu.WidgetCommand += (_, command) => commands.Add(command.Kind);
        Widget("Search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(commands.SequenceEqual([BoardWidgetKind.Search]) && !menu.IsOpen,
            "The search widget did not emit its command independently of the board dropdown.");

        shelf.SetGames(games.Take(2).ToArray());
        menu.UpdateGameCounts(games.Length, 2, true);
        ArrangeDetached(shelf, size);
        Require(ShowsCount("2 of 30 games") && shelf.PreferredWidth == fullWidth
            && Math.Abs(menu.ActualWidth - boardWidth) < 0.5, "Filtering changed the shelf or board width or lost the total count.");

        shelf.SetGames([]);
        shelf.SetNoResults(true);
        menu.UpdateGameCounts(games.Length, 0, true);
        ArrangeDetached(shelf, size);
        var clear = Descendants<Button>(shelf).Single(button => Equals(button.Content, "Clear filters"));
        var clearRequests = 0;
        shelf.ClearFiltersRequested += (_, _) => clearRequests++;
        Require(IsShownOn(shelf, clear) && ShowsCount("0 of 30 games")
            && shelf.PreferredWidth == fullWidth, "The zero-match shelf lost its clear action, count or stable width.");
        var narrowSize = new Size(400, shelf.Height);
        using var source = CreateHiddenBoardSource(shelf, narrowSize);
        ArrangeDetached(shelf, narrowSize);
        var clearBounds = clear.TransformToAncestor(shelf).TransformBounds(new Rect(clear.RenderSize));
        Require(clearBounds.Left >= 0 && clearBounds.Right <= narrowSize.Width
            && clearBounds.Top >= 0 && clearBounds.Bottom <= narrowSize.Height && clear.IsHitTestVisible,
            "The clear action left the visible narrow viewport or stopped accepting input.");
        var hit = shelf.InputHitTest(new Point(clearBounds.Left + clearBounds.Width / 2, clearBounds.Top + clearBounds.Height / 2));
        Require(hit is DependencyObject hitVisual && (ReferenceEquals(hitVisual, clear)
            || Descendants<DependencyObject>(clear).Contains(hitVisual)), "The clear action is not hit-testable in the narrow viewport.");
        Require(Math.Abs(menu.ActualWidth - boardWidth) < 0.5 && shelf.PreferredWidth == fullWidth,
            "A narrow viewport changed the fitted board geometry.");
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(clearRequests == 1, "Clear filters did not emit one request.");
        shelf.SetGames(games);
        shelf.SetNoResults(false);
        menu.UpdateGameCounts(games.Length, games.Length, false);
        ArrangeDetached(shelf, size);
        Require(!IsShownOn(shelf, clear) && ShowsCount("30 games"),
            "The empty state or filtered count survived clearing the filter.");

        Button Widget(string name) => Descendants<Button>(widgetRow).Single(button => AutomationProperties.GetName(button) == name);
        bool ShowsCount(string label)
        {
            var button = Widget(label);
            return IsShownOn(menu, button) && Descendants<TextBlock>(button).Any(text => text.Text == label);
        }
    }

    private static void CheckBoardPreview()
    {
        var preview = new BoardShelfPreview();
        preview.UpdatePreview(new UserSettings { BoardHeight = 52, ShelfItemScale = 0.75 });
        var size = new Size(800, 500);
        using var source = CreateHiddenBoardSource(preview, size);
        ArrangeDetached(preview, size);
        var shelf = Descendants<ShelfView>(preview).Single();
        Require(shelf.Menu is { Height: 52 } && shelf.ItemScale == 0.75 && !shelf.IsHitTestVisible,
            "The local preview did not use draft dimensions or leave the shelf inert.");
        var actions = 0;
        shelf.CaseInvoked += (_, _) => actions++;
        var cases = LayoutState(BoardShelfPreviewState.Idle);
        Require(cases.All(gameCase => gameCase.Expansion == 0), "Idle preview did not show packed spines.");
        var expanded = LayoutState(BoardShelfPreviewState.Expanded);
        Require(expanded.Count(gameCase => gameCase.Expansion == 1) == 1
            && expanded.Count(gameCase => gameCase.Expansion == 0) == cases.Length - 1,
            "Expanded preview did not reveal exactly one cover.");
        expanded.Single(gameCase => gameCase.Expansion == 1).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(actions == 0, "The settings preview emitted a game invocation.");
        LayoutState(BoardShelfPreviewState.Menu);
        var menuAction = Descendants<Button>(preview).Single(button => Equals(button.Content, "Refresh library"));
        Require(IsShownOn(preview, menuAction), "Menu preview did not show its inline menu.");
        Require(!menuAction.IsHitTestVisible, "The preview's inline menu must stay inert.");
        Require(Descendants<Popup>(preview).All(popup => !popup.IsOpen) && shelf.Menu?.IsOpen == false,
            "The inline menu preview must keep every popup closed.");
        LayoutState(BoardShelfPreviewState.Idle);
        Require(!IsShownOn(preview, menuAction), "Leaving Menu state retained the inline menu.");

        GameCase[] LayoutState(BoardShelfPreviewState state)
        {
            preview.State = state;
            ArrangeDetached(preview, size);
            var result = Descendants<GameCase>(preview).ToArray();
            Require(result.Length > 1 && result.All(gameCase => gameCase.DataContext is GameCasePresentation
                { Game: { IsDemo: true, LaunchTarget: null } }), "The preview did not contain only inert demo cases.");
            return result;
        }
    }

    private static HwndSource CreateHiddenBoardSource(FrameworkElement root, Size size)
    {
        // InputHitTest and the preview's Loaded callback require a presentation source.
        var source = new HwndSource(new HwndSourceParameters("Game Shelf smoke board fixture")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, without WS_VISIBLE.
            ExtendedWindowStyle = 0x08000000, // WS_EX_NOACTIVATE.
            Width = (int)Math.Ceiling(size.Width),
            Height = (int)Math.Ceiling(size.Height),
            PositionX = -32000, PositionY = -32000
        });
        source.RootVisual = root;
        return source;
    }

    private static void ArrangeDetached(FrameworkElement root, Size size)
    {
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        // Drain the deferred preview-state update after the case templates have been realized.
        root.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        root.UpdateLayout();
    }

    private static bool IsShownOn(FrameworkElement root, UIElement element)
    {
        for (DependencyObject? ancestor = element; ancestor is not null; ancestor = VisualTreeHelper.GetParent(ancestor))
        {
            if (ancestor is UIElement { Visibility: not Visibility.Visible }) return false;
            if (ReferenceEquals(ancestor, root)) return true;
        }
        return false;
    }

    private static async Task CheckShelfMenuAsync(ShelfView shelf, Window window, GameCase[] cases)
    {
        var action = new Button { Content = "Menu action" };
        var picker = new ComboBox { ItemsSource = new[] { "Demo", "Installed" }, SelectedIndex = 0 };
        var content = new StackPanel();
        content.Children.Add(action);
        content.Children.Add(picker);
        var menu = new ShelfMenu { MenuContent = content };
        var restHeight = shelf.Height;
        shelf.Menu = menu;
        window.UpdateLayout();
        await UntilAsync(() => menu.IsLoaded); // WPF defers opening a popup until its owner is loaded.
        var defaults = ShelfBoardAppearance.Default;
        Require(menu.ActualHeight == defaults.Height && Math.Abs(menu.ActualWidth - ShelfView.BoardWidth(cases.Length, defaults)) < 0.5,
            "Shelf board does not use its default size.");
        Require(Math.Abs(shelf.Height - restHeight - defaults.Height) < 0.5, "Shelf view did not make room for the board.");
        var board = menu.TransformToAncestor(shelf).TransformBounds(new Rect(menu.RenderSize));
        var spine = cases[0].TransformToAncestor(shelf).TransformBounds(new Rect(cases[0].RenderSize));
        Require(Math.Abs(board.Top - spine.Bottom) < 0.5 && board.Left < spine.Left && Descendants<GameCase>(shelf).Last()
                .TransformToAncestor(shelf).TransformBounds(new Rect(cases[^1].RenderSize)).Right < board.Right,
            "Cases do not stand on the shelf board.");
        Require(!menu.IsOpen && !action.IsVisible && !action.Focus(), "Closed dropdown actions can receive keyboard focus.");

        // Keyboard: Enter on the focused board opens the dropdown into its first action; Escape returns.
        window.Activate();
        Require(menu.Focus(), "Shelf board is not keyboard focusable.");
        menu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu), Environment.TickCount, Key.Enter)
            { RoutedEvent = Keyboard.KeyDownEvent });
        await UntilAsync(() => menu.IsOpen);
        await UntilAsync(() => action.IsKeyboardFocused);
        Require(cases.All(c => c.Expansion == 0) && Math.Abs(menu.ActualWidth - board.Width) < 0.5,
            "Opening the dropdown resized the board or opened a case.");
        picker.IsDropDownOpen = true;
        await Task.Delay(100);
        Require(menu.IsOpen, "A selector popup closed the shelf board dropdown.");
        picker.IsDropDownOpen = false;
        action.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(action), Environment.TickCount, Key.Escape)
            { RoutedEvent = Keyboard.KeyDownEvent });
        Require(!menu.IsOpen && menu.IsKeyboardFocused, "Escape did not close the dropdown back to the board.");

        // Appearance: size, text and colors apply live and resize the view.
        var custom = new ShelfBoardAppearance(60, 900, Brushes.SteelBlue, "My games", Brushes.White) { CornerRadius = new(0, 8, 16, 24) };
        menu.Appearance = custom;
        window.UpdateLayout();
        Require(((Border)menu.FindName("Board")).CornerRadius == new CornerRadius(0, 8, 16, 24)
                && ((Border)menu.FindName("HoverShade")).CornerRadius == new CornerRadius(0, 7, 15, 23),
            "Custom board corner radii were not applied to every layer.");
        Require(menu.ActualHeight == 60 && menu.ActualWidth == 900 && Math.Abs(shelf.Height - restHeight - 60) < 0.5,
            "Custom board size was not applied.");
        Require(Descendants<TextBlock>(menu).Any(text => text.Text == "My games"), "Custom board text was not applied.");
        menu.Appearance = defaults;
        window.UpdateLayout();
        Keyboard.ClearFocus();

        // The dropdown ignores Item size (popups inherit their target's scale) and follows its own text size.
        var face = (FrameworkElement)menu.FindName("DropdownFace");
        var dropdownContent = (FrameworkElement)menu.FindName("DropdownContent");
        var shadow = (Border)menu.FindName("DropdownShadow");
        Require(shadow.Effect is System.Windows.Media.Effects.DropShadowEffect,
            "Dropdown background lost its shadow.");
        for (DependencyObject? ancestor = dropdownContent; ancestor is not null; ancestor = VisualTreeHelper.GetParent(ancestor))
            Require(ancestor is not UIElement { Effect: not null }, "A dropdown content ancestor applies an effect to its text.");
        foreach (var (itemScale, fontSize) in new[] { (1.0, 14.0), (1.5, 14.0), (0.5, 14.0), (1.5, 21.0), (1.0, 10.0) })
        {
            shelf.ItemScale = itemScale;
            menu.Appearance = defaults with { DropdownFontSize = fontSize };
            window.UpdateLayout();
            menu.Open();
            await UntilAsync(() => menu.IsOpen && face.IsLoaded);
            face.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(face).DpiScaleX;
            var onScreen = (face.PointToScreen(new Point(face.ActualWidth, 0)) - face.PointToScreen(new Point())).Length / dpi;
            var expected = face.ActualWidth * fontSize / 14;
            Require(Math.Abs(onScreen - expected) < 1.5,
                $"Dropdown is {onScreen:F1} units wide at {itemScale:P0} item size and text size {fontSize}; expected {expected:F1}.");
            menu.Dismiss();
        }
        shelf.ItemScale = 1;
        menu.Appearance = defaults;
        window.UpdateLayout();
    }

    private static async Task CheckLibraryControllerAsync()
    {
        var manualPath = Path.Combine(Path.GetTempPath(), "GameShelf-controller-" + Guid.NewGuid().ToString("N"), "manual.json");
        var delayed = new ControllerSource();
        using var controller = new LibraryController(new GameLibraryCatalog([delayed]), new ManualGameLibrarySource(manualPath));
        await controller.RefreshAsync(false);
        var initial = controller.Snapshot;
        var running = controller.RefreshAsync(true);
        Require(controller.IsRefreshing, "Refresh blocked the dispatcher or never exposed its busy state.");
        await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Require(delayed.WorkerThread != Environment.CurrentManagedThreadId, "Provider scanning ran on the WPF dispatcher.");
        controller.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Require(ReferenceEquals(controller.Snapshot, initial) && !controller.IsRefreshing && !controller.UsesInstalledLibrary,
            "Cancellation discarded the previous library or changed library mode.");
        delayed.Release.TrySetResult();
        await controller.RefreshAsync(true);
        Require(controller.UsesInstalledLibrary && controller.Snapshot.Games.Count == 0, "Empty installed library inserted demo cases.");
        Require(new GameShelf.App.Presentation.GameCasePresentation(new("steam:1", "Fixture", "STEAM", "#384F63")).CoverLabel == "PLACEHOLDER ART",
            "Real library fallback artwork was labeled as a demo game.");

        var stale = new StaleControllerSource();
        using var overlapping = new LibraryController(new GameLibraryCatalog([stale]), new ManualGameLibrarySource(manualPath));
        var oldRefresh = overlapping.RefreshAsync(true);
        await stale.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await overlapping.RefreshAsync(false);
        stale.Release.TrySetResult();
        await oldRefresh.WaitAsync(TimeSpan.FromSeconds(5));
        Require(!overlapping.UsesInstalledLibrary && overlapping.Snapshot.Games.All(g => g.IsDemo), "Late cancelled provider results replaced a newer library selection.");
    }

    private sealed class ControllerSource : DiagnosticGameLibrarySource
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int WorkerThread { get; private set; }
        public override string SourceId => "controller-fixture";
        public override async Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
        {
            WorkerThread = Environment.CurrentManagedThreadId;
            Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return new([], []);
        }
    }

    private sealed class StaleControllerSource : DiagnosticGameLibrarySource
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override string SourceId => "stale-fixture";
        public override async Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Release.Task; // Simulates a source that returns after ignoring cancellation.
            return new([], []);
        }
    }

    private static void CheckArtwork()
    {
        var directory = Path.Combine(Path.GetTempPath(), "GameShelf-artwork-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            Require(PreviewArtwork.Load(directory, "demo-01", "cover") is null, "Missing art must fall back.");
            var path = Path.Combine(directory, "demo-01.cover.png");
            File.WriteAllText(path, "not an image");
            Require(PreviewArtwork.Load(directory, "demo-01", "cover") is null, "Corrupt art must fall back.");
            Require(PreviewArtwork.Load(directory, "../escape", "cover") is null, "Artwork IDs must not escape the sample folder.");
            Require(PreviewArtwork.Load(directory, "demo-01", "other") is null, "Unknown artwork faces must be rejected.");

            var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr32, null, new byte[16], 8);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
            var loaded = PreviewArtwork.Load(directory, "demo-01", "cover");
            Require(loaded is { IsFrozen: true }, "Local art did not fully load.");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            File.Delete(path);
            Require(loaded!.PixelWidth == 2 && loaded.PixelHeight == 2, "Small samples should not be enlarged during decode.");
            var pixels = new byte[loaded.PixelWidth * loaded.PixelHeight * 4];
            loaded.CopyPixels(pixels, loaded.PixelWidth * 4, 0);

            var wide = BitmapSource.Create(1200, 600, 96, 96, PixelFormats.Bgr32, null, new byte[1200 * 600 * 4], 1200 * 4);
            var wideEncoder = new PngBitmapEncoder();
            wideEncoder.Frames.Add(BitmapFrame.Create(wide));
            using (var stream = File.Create(path)) wideEncoder.Save(stream);
            var reduced = PreviewArtwork.Load(directory, "demo-01", "cover");
            Require(reduced is { PixelWidth: <= 588, PixelHeight: <= 884 }
                && Math.Abs((double)reduced.PixelWidth / reduced.PixelHeight - 2) < 0.01,
                "Decode bounds distorted the sample aspect ratio.");
            File.Delete(path);
            using (var stream = File.Create(path)) stream.SetLength(8 * 1024 * 1024 + 1);
            Require(PreviewArtwork.Load(directory, "demo-01", "cover") is null, "Oversized samples must fall back.");

        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) yield return typed;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static double HoldPartialClock(FrameworkElement control, DependencyProperty property)
    {
        Require(control.HasAnimatedProperties, "Opening did not install an animation clock.");
        // Busy/headless runners may resume a 70 ms delay after the 240 ms transition
        // has finished. Inject a held partial clock to verify replacement/continuity
        // deterministically; actual frame timing is checked by desktop captures.
        control.SetValue(property, 0.5);
        control.BeginAnimation(property, new DoubleAnimation(0.5, 0.5, TimeSpan.FromSeconds(5)));
        return (double)control.GetValue(property);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var elapsed = 0; elapsed < 3000; elapsed += 50)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        throw new InvalidOperationException("WPF did not settle within three seconds.");
    }
}
