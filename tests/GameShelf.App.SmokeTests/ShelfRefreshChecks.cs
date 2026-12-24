using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GameShelf.App.Controls;
using GameShelf.App.Discovery;
using GameShelf.App.Hosting;
using GameShelf.App.Launching;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Settings;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    private static readonly GameEntry[] RefreshGames =
    [
        new("refresh-a", "Alpha", "Fixture", "#384F63"),
        new("refresh-b", "Bravo", "Fixture", "#634F38"),
        new("refresh-c", "Charlie", "Fixture", "#4F6338")
    ];

    /// <summary>Needs no Application: the shared case template and ShelfView's unchanged-list path.</summary>
    private static void CheckShelfCaseReuse()
    {
        var first = new GameCase();
        var second = new GameCase();
        Require(first.Template is not null && ReferenceEquals(first.Template, second.Template),
            "Cases must share one parsed template.");
        first.ApplyTemplate();
        second.ApplyTemplate();
        foreach (var name in new[] { "ShadowBacking", "Shell", "CoverFace", "SpineFace", "SpineArtwork", "SpineTitle",
                     "SpineDemo", "LaunchRing", "LaunchPanel", "LaunchSpinner", "LaunchSweep", "LaunchTrack",
                     "LaunchIcon", "LaunchText", "FocusRing" })
            Require(first.Template!.FindName(name, first) is FrameworkElement part
                && !ReferenceEquals(part, second.Template!.FindName(name, second)), $"Template part {name} is missing or shared.");
        foreach (var name in new[] { "LaunchSpinner", "LaunchSweep" })
            Require(!ReferenceEquals(((UIElement)first.Template!.FindName(name, first)).RenderTransform,
                ((UIElement)second.Template!.FindName(name, second)).RenderTransform), $"Cases share the {name} transform.");
        Require(((FrameworkElement)first.Template!.FindName("ShadowBacking", first)).Effect == GameCase.SharedDropShadow,
            "The shared template lost the case shadow.");

        var shelf = new ShelfView { IsHitTestVisible = false };
        var size = new Size(1040, shelf.Height);
        shelf.ShowGames(RefreshGames, null, null);
        ArrangeDetached(shelf, size);
        var source = shelf.Cases.ItemsSource;
        var cases = Descendants<GameCase>(shelf).ToArray();
        string TitleFontOf(string part) => ((TextBlock)cases[0].Template.FindName(part, cases[0])).FontFamily.Source;
        var statusFont = TitleFontOf("LaunchText");
        Require(TitleFontOf("SpineTitle") == "Segoe UI", "Shelf titles must keep Segoe UI by default.");
        double TitleSizeOf(string part) => ((TextBlock)cases[0].Template.FindName(part, cases[0])).FontSize;
        Require(TitleSizeOf("SpineTitle") == 19 && TitleSizeOf("CoverTitle") == 30, "Shelf titles must keep their sizes by default.");
        shelf.SetTitleFont("Courier New", 150);
        Require(TitleSizeOf("SpineTitle") == 28.5 && TitleSizeOf("CoverTitle") == 45, "The title size must reach live Shelf titles.");
        Require(TitleFontOf("SpineTitle").StartsWith("Courier New", StringComparison.Ordinal)
            && TitleFontOf("LaunchText") == statusFont, "The title font must reach live Shelf titles and nothing else.");
        shelf.SetTitleFont(null, 100);
        Require(TitleSizeOf("SpineTitle") == 19 && TitleFontOf("SpineTitle") == "Segoe UI", "Clearing the title font must restore Segoe UI at its own size.");
        shelf.ShowLaunchFeedback(RefreshGames[1].Id, CaseLaunchState.Launching);

        var artwork = ArtworkFixture(70);
        shelf.ShowGames(RefreshGames.Select(game => game with { }).ToArray(), null,
            new Dictionary<string, Artwork.CachedGameArtwork> { [RefreshGames[0].Id] = artwork });
        ArrangeDetached(shelf, size);
        Require(ReferenceEquals(source, shelf.Cases.ItemsSource) && cases.SequenceEqual(Descendants<GameCase>(shelf)),
            "An equal game list must keep the existing cases.");
        Require(cases[1].LaunchState == CaseLaunchState.Launching && shelf.HasLaunchFeedback,
            "An equal game list dropped launch feedback.");
        Require(ReferenceEquals(((GameCasePresentation)cases[0].DataContext).Cover, artwork.Cover!.Image),
            "New artwork did not reach a kept case.");
        shelf.ShowGames(RefreshGames, null, null);
        Require(((GameCasePresentation)cases[0].DataContext).Cover is null, "Removed artwork stayed on a kept case.");

        var ended = 0;
        shelf.LaunchFeedbackEnded += (_, _) => ended++;
        shelf.ShowLaunchFeedback(RefreshGames[1].Id, CaseLaunchState.None);
        Require(ended == 1 && !shelf.HasLaunchFeedback, "The end of launch feedback was not reported once.");

        void RequireReset(string reason, IReadOnlyList<GameEntry> games, string? directory = null, bool force = false)
        {
            var previous = shelf.Cases.ItemsSource;
            shelf.ShowGames(games, directory, null, force);
            Require(!ReferenceEquals(previous, shelf.Cases.ItemsSource), reason);
        }
        RequireReset("A forced apply was skipped.", RefreshGames, force: true);
        RequireReset("A reorder was skipped.", RefreshGames.Reverse().ToArray());
        RequireReset("A title change was skipped.", [RefreshGames[2] with { Title = "Delta" }, RefreshGames[1], RefreshGames[0]]);
        RequireReset("A shorter list was skipped.", [RefreshGames[0]]);
        RequireReset("A new artwork directory was skipped.", [RefreshGames[0]], Path.GetTempPath());
        Console.WriteLine("PASS: cases share one template; unchanged Shelf lists keep cases and receive artwork.");
    }

    private static int RunShelfRefreshProcess()
    {
        // The controller checks need an isolated App, and a process can only ever create one Application.
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Environment.ProcessPath!, "--shelf-refresh-only") { UseShellExecute = false })!;
        if (child.WaitForExit(60_000)) return child.ExitCode;
        child.Kill();
        Console.Error.WriteLine("Shelf refresh checks timed out.");
        return 1;
    }

    private static int RunShelfRefreshContracts()
    {
        var result = 1;
        using var app = new IsolatedLifecycleApplication();
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        app.Started = async () =>
        {
            try
            {
                await CheckShelfDeferredUsageSortAsync();
                await CheckDockDeferredUsageSortAsync();
                await CheckLaunchSoundsAsync();
                await CheckDetailsRoutingAsync();
                await CheckFirstLoadMergeAsync();
                await CheckSettingsLateGamesAsync();
                await CheckAdditiveArtworkRefreshAsync();
                Console.WriteLine("PASS: unchanged Shelf filters skip rebuilds; usage re-sort waits for launch feedback, attempts, Aurora and action menus.");
                Console.WriteLine("PASS: the first load shows finished sources, then merges slow ones without disturbing launches or menus.");
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { app.Shutdown(result); }
        };
        app.Run();
        return result;
    }

    private static async Task CheckShelfDeferredUsageSortAsync()
    {
        using var fixture = await RefreshFixture.CreateAsync(LayoutMode.Shelf);
        var controller = fixture.Controller;
        var shelf = (ShelfView)controller.FindName("Shelf");
        object Source() => shelf.Cases.ItemsSource;

        var shelfTarget = DecodeTarget(controller);
        Require(shelfTarget.SpineWidth > 0, "The Shelf decode target was not set from the layout.");
        var source = Source();
        controller.SetShelfFilter("a"); // Matches every title, so the shown list is unchanged.
        controller.ClearShelfFilters();
        Require(ReferenceEquals(source, Source()), "A filter change with the same result rebuilt the Shelf.");
        controller.SetShelfFilter("Alpha");
        Require(!ReferenceEquals(source, Source()) && shelf.Cases.Items.Count == 1, "A narrowing filter was not applied.");
        source = Source();
        controller.SetShelfFilter(" alpha ");
        Require(ReferenceEquals(source, Source()), "Repeating a search rebuilt the Shelf.");
        controller.ClearShelfFilters();
        Require(!ReferenceEquals(source, Source()) && shelf.Cases.Items.Count == 3, "Clearing filters was not applied.");
        source = Source();
        SetField(controller, "_previewShelfStale", true);
        controller.ClearShelfFilters();
        Require(!ReferenceEquals(source, Source()), "A stale preview Shelf was not reapplied.");

        // A Shelf detached for Dock releases its cases and is rebuilt on return.
        SetField(controller, "_layoutMode", LayoutMode.Dock);
        InvokePrivate(controller, "EnsurePreviewContent");
        InvokePrivate(controller, "UpdateArtworkDecodeTarget");
        Require(Source() is null && (bool)GetField(controller, "_previewShelfStale")!,
            "The detached Shelf kept its cases and their images.");
        // Three games make Dock covers wide enough that a full decode is a valid answer too.
        var dockTarget = DecodeTarget(controller);
        Require(dockTarget != shelfTarget && (dockTarget.SpineWidth == 0 || dockTarget == GameShelf.App.Artwork.ArtworkDecodeTarget.Full),
            $"The Dock decode target was not recomputed: {shelfTarget} then {dockTarget}.");
        SetField(controller, "_layoutMode", LayoutMode.Shelf);
        InvokePrivate(controller, "EnsurePreviewContent");
        controller.ClearShelfFilters();
        Require(shelf.Cases.Items.Count == 3, "The returning Shelf was not rebuilt.");

        // Order change: deferred while feedback is up and while another attempt is in flight, then applied once.
        source = Source();
        var games = fixture.Games;
        await fixture.LaunchAsync("refresh-c");
        await DrainAsync();
        Require(ReferenceEquals(games, fixture.Games) && ReferenceEquals(source, Source()) && shelf.HasLaunchFeedback,
            "The launch rebuilt the Shelf under its own feedback.");
        var release = fixture.Launcher.Hold();
        var second = fixture.LaunchAsync("refresh-b");
        await UntilAsync(() => fixture.Launcher.Waiting);
        ExpireFeedback(shelf); // Ends Charlie's feedback; Bravo's attempt is still pending.
        await Task.Delay(100);
        Require(ReferenceEquals(source, Source()), "The Shelf was rebuilt while a launch was in flight.");
        release.SetResult();
        await second;
        ExpireFeedback(shelf);
        await UntilAsync(() => !ReferenceEquals(source, Source()));
        Require(fixture.Ids == "refresh-b,refresh-c,refresh-a", $"The deferred usage sort was lost: {fixture.Ids}.");

        // Unchanged order: nothing is rebuilt.
        source = Source();
        games = fixture.Games;
        await fixture.LaunchAsync("refresh-b");
        ExpireFeedback(shelf);
        await UntilAsync(() => !shelf.HasLaunchFeedback);
        await DrainAsync();
        Require(ReferenceEquals(games, fixture.Games) && ReferenceEquals(source, Source())
            && !(bool)GetField(controller, "_usageReprojectionPending")!, "An unchanged order rebuilt the Shelf.");

        // An action menu open for another game also holds the re-sort back until it closes.
        shelf.ActionsOpenForTesting = true;
        await fixture.LaunchAsync("refresh-a");
        ExpireFeedback(shelf);
        await UntilAsync(() => !shelf.HasLaunchFeedback);
        await DrainAsync();
        Require(ReferenceEquals(source, Source()), "The Shelf was rebuilt under an open action menu.");
        shelf.ActionsOpenForTesting = false;
        InvokePrivate(shelf, "OnActionsClosed");
        await UntilAsync(() => !ReferenceEquals(source, Source()));
        Require(fixture.Ids == "refresh-b,refresh-a,refresh-c", $"The sort held for a menu was lost: {fixture.Ids}.");
    }

    private static async Task CheckDockDeferredUsageSortAsync()
    {
        using var fixture = await RefreshFixture.CreateAsync(LayoutMode.Dock);
        var controller = fixture.Controller;
        var dock = (DockView)GetField(controller, "_previewDock")!;
        var shelf = (ShelfView)controller.FindName("Shelf");
        dock.AuroraPresenter = null; // No overlay windows on the real desktop.
        dock.ApplyLaunchReducedMotion(false);
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraDissolve };
        ArrangeDetached(dock, dock.PreferredWindowSize);
        var watchers = (System.Collections.IDictionary)GetField(controller, "_auroraWatchers")!;

        void EndAurora(string id)
        {
            // The watcher's timeout path; it needs no real game window.
            InvokePrivate(controller, "CancelAuroraWatcher", id);
            InvokePrivate(controller, "CancelAuroraInViews", id);
        }

        var games = fixture.Games;
        await fixture.LaunchAsync("refresh-c");
        ExpireFeedback(shelf);
        ExpireFeedback(dock);
        await Task.Delay(100);
        Require(dock.IsAuroraLaunchActive("refresh-c") && watchers.Contains("refresh-c"),
            "The launch cancelled its own Aurora session or window watcher.");
        Require(ReferenceEquals(games, fixture.Games), "The Dock was rebuilt during Aurora.");
        EndAurora("refresh-c");
        await UntilAsync(() => fixture.Ids == "refresh-c,refresh-a,refresh-b");

        // A second launch of the leader keeps the order, so the session ends with nothing rebuilt.
        games = fixture.Games;
        await fixture.LaunchAsync("refresh-c");
        Require(dock.IsAuroraLaunchActive("refresh-c") && watchers.Contains("refresh-c"), "An unchanged order disturbed Aurora.");
        EndAurora("refresh-c");
        ExpireFeedback(shelf);
        await UntilAsync(() => !(bool)GetField(controller, "_usageReprojectionPending")!);
        Require(ReferenceEquals(games, fixture.Games), "An unchanged order rebuilt the Dock.");

        // Another refresh or settings apply supersedes a waiting sort.
        await fixture.LaunchAsync("refresh-b");
        await fixture.LaunchAsync("refresh-b");
        await DrainAsync();
        Require(ReferenceEquals(games, fixture.Games), "The sort did not wait for Aurora.");
        InvokePrivate(controller, "ReprojectGames");
        Require(fixture.Ids == "refresh-b,refresh-c,refresh-a"
            && !(bool)GetField(controller, "_usageReprojectionPending")!, "An explicit reprojection did not supersede the wait.");

        // An open Dock action menu holds the re-sort back until it closes.
        dock.ActionsOpenForTesting = true;
        games = fixture.Games;
        await fixture.LaunchAsync("refresh-c");
        EndAurora("refresh-c");
        ExpireFeedback(shelf);
        ExpireFeedback(dock);
        await UntilAsync(() => !shelf.HasLaunchFeedback && dock.FeedbackTimerCount == 0);
        await DrainAsync();
        Require(ReferenceEquals(games, fixture.Games), "The Dock was rebuilt under an open action menu.");
        dock.ActionsOpenForTesting = false;
        InvokePrivate(dock, "OnActionsClosed");
        await UntilAsync(() => fixture.Ids == "refresh-c,refresh-b,refresh-a");

        // Closing with a sort still waiting must neither throw nor apply it.
        await fixture.LaunchAsync("refresh-a");
        await fixture.LaunchAsync("refresh-a");
        await fixture.LaunchAsync("refresh-a");
        games = fixture.Games;
        controller.Close();
        await Task.Delay(100);
        Require(ReferenceEquals(games, fixture.Games), "A closed window applied a deferred sort.");
    }

    private static async Task CheckFirstLoadMergeAsync()
    {
        var late = new GameEntry("refresh-d", "Delta", "Fixture", "#38634F");
        var grace = TimeSpan.FromMilliseconds(20);

        // Equal final result: nothing on screen is touched.
        var slow = new GatedSource();
        using (var fixture = await RefreshFixture.CreateAsync(LayoutMode.Shelf, slow))
        {
            var shelf = (ShelfView)fixture.Controller.FindName("Shelf");
            var load = await fixture.Library.LoadFirstAsync(true, grace);
            Require(!load.IsCompleted && fixture.Library is { IsShowingPartial: true, IsRefreshing: true }
                && fixture.Ids == "refresh-a,refresh-b,refresh-c" && shelf.Cases.Items.Count == 3,
                "The finished sources were not shown while a slow one was still running: " + fixture.Ids);
            Require(!shelf.CanEditGames, "Editing was offered before the library finished loading.");
            Require(!ReferenceEquals(GetField(fixture.Controller, "_artworkSnapshot"), fixture.Library.Snapshot),
                "Downloads were queued for a partial library.");
            var games = fixture.Games;
            var source = shelf.Cases.ItemsSource;
            slow.Release();
            await load;
            await DrainAsync();
            Require(!fixture.Library.IsShowingPartial && !fixture.Library.IsRefreshing
                && fixture.Library.Snapshot.Providers.Count == 2, "The first load did not finish.");
            Require(ReferenceEquals(games, fixture.Games) && ReferenceEquals(source, shelf.Cases.ItemsSource) && shelf.CanEditGames,
                "An equal final result rebuilt the Shelf.");
            Require(ReferenceEquals(GetField(fixture.Controller, "_artworkSnapshot"), fixture.Library.Snapshot),
                "Downloads never received the loaded library.");

            // A later refresh keeps the shown library until it is complete, and refuses launches meanwhile.
            slow.Reset();
            var snapshot = fixture.Library.Snapshot;
            var refresh = fixture.Library.RefreshAsync(true);
            await Task.Delay(LibraryController.PartialGrace + TimeSpan.FromMilliseconds(200));
            Require(ReferenceEquals(snapshot, fixture.Library.Snapshot) && !fixture.Library.IsShowingPartial,
                "A manual refresh published a partial library.");
            await fixture.LaunchAsync("refresh-a");
            Require(!shelf.HasLaunchFeedback, "A launch was accepted during a manual refresh.");
            slow.Release(late);
            await refresh;
            Require(fixture.Ids == "refresh-a,refresh-b,refresh-c,refresh-d", "The refresh result was not applied: " + fixture.Ids);
        }

        // Added games while a shown game is being launched: the launch works and the merge waits for it.
        slow = new GatedSource();
        using (var fixture = await RefreshFixture.CreateAsync(LayoutMode.Shelf, slow))
        {
            var shelf = (ShelfView)fixture.Controller.FindName("Shelf");
            var load = await fixture.Library.LoadFirstAsync(true, grace);
            var source = shelf.Cases.ItemsSource;
            await fixture.LaunchAsync("refresh-a");
            Require(shelf.HasLaunchFeedback, "A shown game could not be launched while a slow source was still running.");
            slow.Release(late);
            await load;
            await DrainAsync();
            Require(ReferenceEquals(source, shelf.Cases.ItemsSource) && shelf.HasLaunchFeedback,
                "The final merge rebuilt the Shelf under launch feedback.");
            ExpireFeedback(shelf);
            await UntilAsync(() => fixture.Games.Count == 4);
            Require(shelf.Cases.Items.Count == 4, "The waiting merge did not reach the Shelf.");
        }

        // Added games while an action menu is open wait for it to close.
        slow = new GatedSource();
        using (var fixture = await RefreshFixture.CreateAsync(LayoutMode.Shelf, slow))
        {
            var shelf = (ShelfView)fixture.Controller.FindName("Shelf");
            var load = await fixture.Library.LoadFirstAsync(true, grace);
            shelf.ActionsOpenForTesting = true;
            slow.Release(late);
            await load;
            await DrainAsync();
            Require(fixture.Games.Count == 3, "The final merge rebuilt the Shelf under an open action menu.");
            shelf.ActionsOpenForTesting = false;
            InvokePrivate(shelf, "OnActionsClosed");
            await UntilAsync(() => fixture.Games.Count == 4);
        }

        // Idle views take the added games at once; cancelling keeps what is shown.
        foreach (var cancel in new[] { false, true })
        {
            slow = new GatedSource();
            using var fixture = await RefreshFixture.CreateAsync(LayoutMode.Shelf, slow);
            var load = await fixture.Library.LoadFirstAsync(true, grace);
            if (cancel) fixture.Library.Cancel();
            else slow.Release(late);
            await load;
            Require(!fixture.Library.IsShowingPartial && !fixture.Library.IsRefreshing
                && fixture.Games.Count == (cancel ? 3 : 4), cancel ? "Cancelling dropped the shown library." : "The late games were not added.");
        }
    }

    /// <summary>Settings open while a slow source finishes must neither save a partial order nor become dirty.</summary>
    private static async Task CheckSettingsLateGamesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "GameShelf-late-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // "Amber" sorts between the fixed games, so appending it would be visible.
            var late = new GameEntry("refresh-d", "Amber", "Fixture", "#38634F");
            foreach (var saved in new string[][] { [], ["refresh-c", "refresh-a"] })
            {
                var session = new SettingsSession(new JsonSettingsStore(Path.Combine(root, saved.Length + ".json")),
                    new Background.IsolatedLogonStartup());
                await session.LoadAsync();
                await session.SaveAsync(new UserSettings { InstalledLibrary = true, AutomaticArtwork = false, GameOrder = saved },
                    updateStartup: false);
                var slow = new GatedSource();
                using var library = new LibraryController(new GameLibraryCatalog([new FixedSource(), slow]),
                    new ManualGameLibrarySource(Path.Combine(root, "manual.json")));
                var load = await library.LoadFirstAsync(true, TimeSpan.FromMilliseconds(20));
                var dialog = new SettingsWindow(session, library.Snapshot.Games, [], () => Task.CompletedTask, library: library);
                var view = (LibrarySettingsView)dialog.FindName("LibraryView");
                var save = (Button)dialog.FindName("Save");
                string Order() => string.Join(",", view.Rows.Select(row => row.Id));
                await DrainAsync();
                Require(!save.IsEnabled && view.ApplyTo(session.Current).GameOrder.SequenceEqual(saved),
                    "A partial library reached the saved order.");

                slow.Release(late);
                await load;
                await DrainAsync();
                var expected = saved.Length == 0 ? "refresh-a,refresh-d,refresh-b,refresh-c" : "refresh-c,refresh-a,refresh-d,refresh-b";
                Require(Order() == expected, $"Late games are not where the Shelf shows them: {Order()}.");
                Require(!save.IsEnabled, "A library that finished loading marked the draft as changed.");
                Require(string.Join(",", view.ApplyTo(session.Current).GameOrder) == expected, "The draft lost the loaded order.");
                var closed = new TaskCompletionSource();
                dialog.Closed += (_, _) => closed.TrySetResult();
                dialog.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    private static async Task CheckAdditiveArtworkRefreshAsync()
    {
        var loads = new List<(string Id, CancellationToken Token)>();
        var gate = new TaskCompletionSource();
        var artwork = ArtworkFixture(70);
        using var refresh = new Artwork.ArtworkRefreshController(async (id, token) =>
        {
            loads.Add((id, token));
            await gate.Task.WaitAsync(token);
            return artwork;
        }, _ => { });
        refresh.SetGames(RefreshGames[..2]);
        await UntilAsync(() => loads.Count == 2);
        refresh.SetGames(RefreshGames, reloadExisting: false);
        Require(loads.All(load => !load.Token.IsCancellationRequested), "Added games cancelled the covers being read.");
        gate.SetResult();
        await refresh.WhenIdle;
        Require(string.Join(",", loads.Select(load => load.Id)) == "refresh-a,refresh-b,refresh-c"
            && refresh.Artwork.Count == 3, "Added games restarted or lost artwork loads.");
    }

    private static Artwork.ArtworkDecodeTarget DecodeTarget(MainWindow controller) =>
        ((Artwork.ArtworkRefreshController)GetField(controller, "_artworkRefresh")!).DecodeTarget;

    private static async Task DrainAsync() =>
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);

    private static void ExpireFeedback(FrameworkElement view)
    {
        foreach (var timer in ((Dictionary<string, DispatcherTimer>)GetField(view, "_feedbackTimers")!).Values)
            timer.Interval = TimeSpan.FromMilliseconds(1);
    }

    private static object? InvokePrivate(object owner, string name, params object[] arguments) => owner.GetType()
        .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, arguments.Select(value => value.GetType()).ToArray())!
        .Invoke(owner, arguments);

    private sealed class RefreshFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "GameShelf-refresh-" + Guid.NewGuid().ToString("N"));
        internal MainWindow Controller { get; private set; } = null!;
        internal HeldLauncher Launcher { get; } = new();
        internal IReadOnlyList<GameEntry> Games => (IReadOnlyList<GameEntry>)GetField(Controller, "_games")!;
        internal string Ids => string.Join(",", Games.Select(game => game.Id));

        internal LibraryController Library { get; private set; } = null!;

        /// <param name="slow">Given, the library is left unloaded and reports to the window like at startup.</param>
        internal static async Task<RefreshFixture> CreateAsync(LayoutMode layout, IGameLibrarySource? slow = null)
        {
            var fixture = new RefreshFixture();
            Directory.CreateDirectory(fixture._root);
            var session = new SettingsSession(new JsonSettingsStore(Path.Combine(fixture._root, "settings.json")),
                new Background.IsolatedLogonStartup());
            await session.LoadAsync();
            await session.SaveAsync(new UserSettings
            {
                Layout = layout,
                InstalledLibrary = true,
                AutomaticArtwork = false,
                UsageSortDirection = UsageSortDirection.LeftToRight
            }, updateStartup: false);
            typeof(App).GetProperty(nameof(App.Settings))!.SetValue(Application.Current, session);

            var controller = fixture.Controller = new MainWindow();
            var library = fixture.Library = new LibraryController(
                new GameLibraryCatalog(slow is null ? [new FixedSource()] : [new FixedSource(), slow]),
                new ManualGameLibrarySource(Path.Combine(fixture._root, "manual.json")));
            if (slow is null) await library.RefreshAsync(true);
            SetField(controller, "_host", new FeedbackHost());
            SetField(controller, "_library", library);
            SetField(controller, "_launcher", fixture.Launcher);
            if (slow is not null)
            {
                library.Changed += typeof(MainWindow).GetMethod("Library_StateChanged", BindingFlags.Instance | BindingFlags.NonPublic,
                    [typeof(object), typeof(EventArgs)])!.CreateDelegate<EventHandler>(controller);
                return fixture;
            }
            InvokePrivate(controller, "ReprojectGames");
            Require(fixture.Ids == "refresh-a,refresh-b,refresh-c", "Unexpected fixture order: " + fixture.Ids);
            return fixture;
        }

        internal Task LaunchAsync(string id) =>
            (Task)InvokePrivate(Controller, "LaunchGameAsync", Games.Single(game => game.Id == id))!;

        public void Dispose()
        {
            Controller.Close();
            try { Directory.Delete(_root, true); } catch (IOException) { }
        }
    }

    private sealed class FixedSource : IGameLibrarySource
    {
        public string SourceId => "refresh-fixture";
        public Task<IReadOnlyList<GameEntry>> ScanAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameEntry>>(RefreshGames);
    }

    /// <summary>A slow source that answers only when released.</summary>
    private sealed class GatedSource : IGameLibrarySource
    {
        private TaskCompletionSource<IReadOnlyList<GameEntry>> _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string SourceId => "slow-fixture";
        internal void Release(params GameEntry[] games) => _gate.SetResult(games);
        internal void Reset() => _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<GameEntry>> ScanAsync(CancellationToken cancellationToken = default) =>
            _gate.Task.WaitAsync(cancellationToken);
    }

    /// <summary>Accepts without starting anything; can hold one attempt in flight.</summary>
    private sealed class HeldLauncher : IGameLauncher
    {
        private TaskCompletionSource? _hold;
        internal bool Waiting { get; private set; }
        internal TaskCompletionSource Hold() => _hold = new();

        public async Task<LaunchResult> LaunchAsync(GameEntry game, CancellationToken cancellationToken = default)
        {
            if (_hold is { } hold)
            {
                _hold = null;
                Waiting = true;
                await hold.Task;
                Waiting = false;
            }
            return new(LaunchOutcome.Accepted, "Fixture accepted");
        }
    }
}
