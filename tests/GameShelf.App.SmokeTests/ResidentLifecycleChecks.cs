using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using GameShelf.App.Controls;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    private static int RunDockBackgroundContracts()
    {
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += (_, _) =>
        {
            try
            {
                DockChecks.Run();
                DockLaunchAnimationChecks.Run();
                DockVisibilityAnimationChecks.Run();
                Console.WriteLine("PASS: focused background Dock view contracts. SKIP: visible input, focus, menu popup and desktop acceptance.");
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { app.Shutdown(result); }
        };
        app.Run();
        return result;
    }

    private static int RunBackgroundContracts()
    {
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                await CheckLibraryControllerAsync();
                CheckArtwork();
                await CheckArtworkRefreshControllerAsync();
                DockChecks.Run();
                DockLaunchAnimationChecks.Run();
                DockVisibilityAnimationChecks.Run();
                Console.WriteLine("PASS: background library/artwork/Dock contracts. SKIP: visible controller, focus, keyboard, popup and physical interaction checks.");
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { app.Shutdown(result); }
        };
        app.Run();
        return result;
    }

    // The production controller sees an App with isolated cache/credential paths,
    // while the test runner retains control of startup and shutdown.
    private sealed class IsolatedLifecycleApplication : App, IDisposable
    {
        private readonly string _data = Path.Combine(Path.GetTempPath(), "GameShelf-lifecycle-" + Guid.NewGuid().ToString("N"));
        internal IsolatedLifecycleApplication()
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Directory.CreateDirectory(_data);
            typeof(App).GetProperty(nameof(DataDirectory))!.SetValue(this, _data);
            typeof(App).GetProperty(nameof(ArtworkCacheDirectory))!.SetValue(this, Path.Combine(_data, "artwork"));
        }
        protected override void OnStartup(StartupEventArgs e) { }
        public void Dispose() => Directory.Delete(_data, true);
    }

    private sealed class FeedbackHost : IDesktopHost
    {
        public DesktopHostMode Mode { get; set; }
        public bool IsSuspended { get; set; }
        public bool IsAttaching { get; set; }
        public string Status => "Isolated lifecycle fixture";
        public IReadOnlyList<DesktopMonitor> Monitors => DesktopNative.GetMonitors();
        public event EventHandler? StateChanged { add { } remove { } }
        public Task SetModeAsync(DesktopHostMode mode, string? monitorDevice = null) { Mode = mode; return Task.CompletedTask; }
        public void Dispose() { }
    }

    private static async Task CheckResidentFeedbackAsync()
    {
        var controller = new MainWindow();
        var desktop = new ShelfView { IsHitTestVisible = false };
        var desktopWindow = new Window { Content = desktop, Width = 1040, Height = 544, ShowActivated = false };
        try
        {
            await controller.InitializeAsync();
            var preview = (ShelfView)controller.FindName("Shelf");
            var games = await new DemoGameLibrarySource().ScanAsync();
            desktop.SetGames(games); desktopWindow.Show();
            await Task.Delay(100);
            ((IDesktopHost)GetField(controller, "_host")!).Dispose();
            var host = new FeedbackHost();
            SetField(controller, "_host", host);
            SetField(controller, "_desktopShelf", new WeakReference<ShelfView>(desktop));
            Invoke("ShowLaunchFeedback", games[0].Id, CaseLaunchState.Requested);
            Require(FeedbackTimer(preview), "Visible preview did not retain normal terminal feedback.");

            // A mode switch cancels work left in the hidden preview; the shared
            // menu must continue to belong to the visible shelf.
            Invoke("MoveMenuTo", desktop);
            host.Mode = DesktopHostMode.Desktop;
            Changed();
            Require(preview.IsSuspended && !FeedbackTimer(preview) && !preview.IsPointerTracking,
                "Hidden preview retained its feedback or pointer timer.");
            Invoke("ShowLaunchFeedback", games[0].Id, CaseLaunchState.Launching);
            await Task.Delay(50);
            Require(Descendants<GameCase>(preview).All(face => !face.HasAnimatedProperties),
                "Hidden preview started expansion clocks during a desktop launch.");
            Require(Descendants<GameCase>(desktop).Any(face => face.LaunchState == CaseLaunchState.Launching),
                "The visible shelf lost its pending launch feedback.");

            host.IsSuspended = true; desktop.SetSuspended(true); Changed();
            Invoke("ShowLaunchFeedback", games[0].Id, CaseLaunchState.Requested);
            Require(!FeedbackTimer(preview) && !FeedbackTimer(desktop)
                && Descendants<GameCase>(preview).Concat(Descendants<GameCase>(desktop))
                    .All(face => face.LaunchState == CaseLaunchState.None && !face.HasAnimatedProperties),
                "A late result restarted hidden/suspended feedback work.");

            // Model ReleaseDesktop: unsuspend, unload, then return its menu to
            // preview. A surviving weak target must receive no later feedback.
            desktop.SetSuspended(false); desktopWindow.Content = null;
            await Task.Delay(50);
            host.IsSuspended = false; host.Mode = DesktopHostMode.Preview; Changed();
            Require(!preview.IsSuspended && preview.Menu is not null && desktop.Menu is null,
                "Returning from fullscreen did not restore the preview/menu.");
            Invoke("ShowLaunchFeedback", games[0].Id, CaseLaunchState.Requested);
            Require(FeedbackTimer(preview) && !FeedbackTimer(desktop),
                "An unloaded previous desktop shelf received terminal feedback.");
            // Suspending the preview must close the restored shelf board's open dropdown.
            var restoredMenu = preview.Menu!;
            restoredMenu.Open();
            await UntilAsync(() => restoredMenu.IsOpen);
            preview.SetSuspended(true);
            Require(!FeedbackTimer(preview) && !restoredMenu.IsOpen,
                "Preview suspension retained the restored board dropdown/feedback clocks.");
            Console.WriteLine("PASS: resident controller routes feedback only to live shelves; hidden/suspended timers, clocks and dropdowns stop.");
        }
        finally { controller.Close(); desktopWindow.Close(); }

        void Changed() => Invoke("Host_StateChanged", controller, EventArgs.Empty);
        void Invoke(string method, params object[] arguments)
            => typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(controller, arguments);
    }

    private static object? GetField(object owner, string name)
        => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner);
    private static void SetField(object owner, string name, object? value)
        => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(owner, value);
    private static bool FeedbackTimer(ShelfView shelf) =>
        ((Dictionary<string, DispatcherTimer>)GetField(shelf, "_feedbackTimers")!).Values.Any(timer => timer.IsEnabled);
}
