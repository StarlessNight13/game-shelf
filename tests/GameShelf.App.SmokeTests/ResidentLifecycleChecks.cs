using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GameShelf.App.Background;
using GameShelf.App.Controls;
using GameShelf.App.Discovery;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation;
using GameShelf.App.Settings;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    private static int RunDockBackgroundContracts()
    {
        var result = 1;
        using var app = new IsolatedLifecycleApplication();
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        app.Started = async () =>
        {
            try
            {
                DockChecks.CheckIdleAnimationContracts();
                DockChecks.CheckHoverAnimationContracts();
                Console.WriteLine("PASS: Dock idle animation and playback lifecycle contracts.");
                await CheckSettingsPreviewRuntimeAsync();
                DockChecks.Run();
                DockLaunchAnimationChecks.Run();
                DockVisibilityAnimationChecks.Run();
                Console.WriteLine("PASS: focused background Dock view and actual Settings Preview runtime contracts. SKIP: visible input, focus, menu popup and desktop acceptance.");
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { app.Shutdown(result); }
        };
        app.Run();
        return result;
    }

    private static int RunLaunchAnimationsBackgroundContracts()
    {
        var result = 1;
        using var app = new IsolatedLifecycleApplication();
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        app.Started = () =>
        {
            try
            {
                DockLaunchAnimationChecks.Run();
                Console.WriteLine("PASS: focused background Dock launch-animation contracts.");
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { app.Shutdown(result); }
        };
        app.Run();
        return result;
    }

    private static int RunArtworkBackgroundContracts()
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
                Console.WriteLine("PASS: focused background library/artwork refresh contracts. SKIP: board contracts, visible controller, focus, keyboard, popup and physical interaction checks.");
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
                await CheckSoundsAsync();
                await CheckArtworkRefreshControllerAsync();
                DockChecks.Run();
                DockLaunchAnimationChecks.Run();
                DockVisibilityAnimationChecks.Run();
                // Last: it slows rendering, and the launch checks above race one-second animations.
                await CheckGameDetailsAsync();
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
        internal Action? Started { get; set; }
        protected override void OnStartup(StartupEventArgs e) { Started?.Invoke(); }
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

    private static async Task CheckSettingsPreviewRuntimeAsync()
    {
        const double dockWidthPercent = 75;
        var root = Path.Combine(Path.GetTempPath(), "GameShelf-settings-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settingsPath = Path.Combine(root, "settings.json");
        var store = new JsonSettingsStore(settingsPath);
        var session = new SettingsSession(store, new IsolatedLogonStartup());
        await session.LoadAsync();
        await session.SaveAsync(new UserSettings
        {
            Layout = LayoutMode.Dock,
            DesktopMode = true,
            InstalledLibrary = false,
            DockWidthPercent = dockWidthPercent,
            DockHorizontalPosition = 0.5,
            DockAnchorMode = DockAnchorMode.EdgeConnected,
            DockIconSize = 40
        });
        typeof(App).GetProperty(nameof(App.Settings))!.SetValue(Application.Current, session);

        var controller = new MainWindow();
        var host = new FeedbackHost { Mode = DesktopHostMode.Desktop };
        var library = new LibraryController(new GameLibraryCatalog([]), new ManualGameLibrarySource(Path.Combine(root, "manual.json")));
        SettingsWindow? editor = null;
        DockView? previewDock = null;
        DockView? desktopDock = null;
        try
        {
            SetField(controller, "_host", host);
            SetField(controller, "_requestedHostMode", (DesktopHostMode?)DesktopHostMode.Desktop);
            await library.RefreshAsync(false);
            SetField(controller, "_library", library);
            Require(Equals(GetField(controller, "_layoutMode"), LayoutMode.Dock),
                "The background fixture must start in Dock mode so applying preferences keeps the fake host.");
            await ApplyMainWindowAsync(controller);

            previewDock = (DockView?)GetField(controller, "_previewDock")
                ?? throw new InvalidOperationException("Dock preview view was not created.");
            var preview = previewDock;
            preview.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            preview.SetLiquidReducedMotionForTesting(true);
            preview.SettleLiquidForTesting();

            var workArea = SystemParameters.WorkArea;
            desktopDock = new DockView
            {
                IsHitTestVisible = false,
                AvailableWidth = workArea.Width,
                DockWidthPercent = dockWidthPercent
            };
            desktopDock.SetGames(library.Snapshot.Games);
            desktopDock.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            desktopDock.SetLiquidReducedMotionForTesting(true);
            desktopDock.SettleLiquidForTesting();
            SetField(controller, "_desktopDock", new WeakReference<DockView>(desktopDock));

            var initialPreviewCenter = controller.Left + preview.CurrentRenderSnapshot!.Items[0].CenterX;
            var initialDesktopCenter = desktopDock.CurrentRenderSnapshot!.Items[0].CenterX;
            var initialLeft = controller.Left;
            Require(Math.Abs(controller.Width - workArea.Width * dockWidthPercent / 100) < 0.5
                && Math.Abs(initialLeft + controller.Width / 2 - (workArea.Left + workArea.Width / 2)) < 0.5,
                "The initial preview must center a 75%-wide Dock in the work area.");

            editor = new SettingsWindow(session, library.Snapshot.Games, [], () => ApplyMainWindowAsync(controller),
                previewStarted: false, styleDataDirectory: root);
            editor.ShowCategory(SettingsCategory.DockOptions);
            Require(editor.FindName("DockCoverModeCircles") is null
                && editor.FindName("DockCoverModeLiquidBleed") is null,
                "Removed Circles/Covers radio controls must not exist in Dock settings.");
            var floating = (RadioButton)editor.FindName("DockAnchorModeFloating")!;
            var position = (Slider)editor.FindName("DockHorizontalPositionSlider")!;
            var previewButton = (Button)editor.FindName("Apply")!;
            Require(((StackPanel)editor.FindName("DockHorizontalPositionOptions")!).Visibility == Visibility.Visible,
                "The 75%-wide Dock must expose the horizontal-position control.");

            floating.IsChecked = true;
            position.Value = 1.0;
            previewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => previewButton.IsEnabled
                && preview.AnchorMode == DockAnchorMode.Floating
                && Math.Abs(preview.HorizontalPosition - 1.0) < 1e-6
                && desktopDock.AnchorMode == DockAnchorMode.Floating
                && Math.Abs(desktopDock.HorizontalPosition - 1.0) < 1e-6);

            var appliedPreview = preview.CurrentRenderSnapshot!;
            var appliedDesktop = desktopDock.CurrentRenderSnapshot!;
            Require(appliedPreview.EdgeMix < 0.01
                && appliedPreview.Contour.BottomY < appliedPreview.Contour.StageHeight - 1,
                "Settings Preview did not apply the new Anchor shape to the live preview Dock.");
            Require(appliedDesktop.EdgeMix < 0.01
                && appliedDesktop.Contour.BottomY < appliedDesktop.Contour.StageHeight - 1,
                "Settings Preview did not apply the new Anchor shape to the attached desktop Dock view.");
            var rightPreviewCenter = controller.Left + appliedPreview.Items[0].CenterX;
            Require(rightPreviewCenter > initialPreviewCenter + 0.5
                && Math.Abs(controller.Left + controller.Width - workArea.Right) < 0.5,
                "Settings Preview did not shift the rendered Dock to the right of the work area.");

            var storedAfterPreview = await new JsonSettingsStore(settingsPath).LoadAsync();
            Require(storedAfterPreview.Settings.DockAnchorMode == DockAnchorMode.EdgeConnected
                && Math.Abs(storedAfterPreview.Settings.DockHorizontalPosition - 0.5) < 1e-6,
                "Settings Preview persisted the unsaved Dock draft.");

            // Normal motion path: a Preview change must retarget and start the Liquid frame loop.
            preview.SetLiquidReducedMotionForTesting(false);
            var edge = (RadioButton)editor.FindName("DockAnchorModeEdgeConnected")!;
            edge.IsChecked = true;
            position.Value = 0.0;
            previewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => previewButton.IsEnabled
                && preview.AnchorMode == DockAnchorMode.EdgeConnected
                && Math.Abs(preview.HorizontalPosition) < 1e-6);
            Require(preview.IsFrameSubscribed || preview.CurrentNumericSnapshot!.IsSettled,
                "Settings Preview changed Dock shape without retargeting the Liquid frame loop.");
            preview.SettleLiquidForTesting();
            var restoredPreview = preview.CurrentRenderSnapshot!;
            Require(restoredPreview.EdgeMix > 0.99
                && Math.Abs(restoredPreview.Contour.BottomY - restoredPreview.Contour.StageHeight) < 0.01
                && controller.Left + restoredPreview.Items[0].CenterX < rightPreviewCenter - 0.5
                && Math.Abs(controller.Left - workArea.Left) < 0.5,
                "Settings Preview did not settle the live Dock back to Edge-Connected at the left position.");

            // Cancel/rollback restores the pre-dialog runtime Dock state.
            session.RollbackPreview(keepPreview: true);
            preview.SetLiquidReducedMotionForTesting(true);
            desktopDock.SetLiquidReducedMotionForTesting(true);
            await ApplyMainWindowAsync(controller);
            Require(preview.AnchorMode == DockAnchorMode.EdgeConnected
                && Math.Abs(preview.HorizontalPosition - 0.5) < 1e-6
                && desktopDock.AnchorMode == DockAnchorMode.EdgeConnected
                && Math.Abs(desktopDock.HorizontalPosition - 0.5) < 1e-6,
                "Cancel rollback did not restore the live Dock Anchor/position.");
            Require(preview.CurrentRenderSnapshot!.EdgeMix > 0.99
                && Math.Abs(controller.Left - initialLeft) < 0.01
                && Math.Abs(controller.Left + preview.CurrentRenderSnapshot.Items[0].CenterX - initialPreviewCenter) < 0.01
                && Math.Abs(desktopDock.CurrentRenderSnapshot!.Items[0].CenterX - initialDesktopCenter) < 0.01,
                "Cancel rollback did not restore the live Dock rendered shape and position.");

            // Save persists the applied draft.
            var savedDraft = session.Current with
            {
                DockAnchorMode = DockAnchorMode.Floating,
                DockHorizontalPosition = 1.0
            };
            session.Preview(savedDraft);
            await ApplyMainWindowAsync(controller);
            await session.SavePreviewAsync(savedDraft, updateStartup: false);
            var persisted = await new JsonSettingsStore(settingsPath).LoadAsync();
            Require(persisted.Settings.DockAnchorMode == DockAnchorMode.Floating
                && Math.Abs(persisted.Settings.DockHorizontalPosition - 1.0) < 1e-6
                && preview.AnchorMode == DockAnchorMode.Floating,
                "Save did not persist or keep the applied Dock Anchor/position.");
            Console.WriteLine("PASS: actual Settings Preview -> MainWindow Apply updates live preview/desktop Dock shape and position without Save, Cancel rolls back and Save persists.");
        }
        finally
        {
            if (session.IsPreviewing) session.RollbackPreview();
            try { editor?.Close(); } catch { }
            try { previewDock?.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); } catch { }
            try { desktopDock?.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); } catch { }
            try { controller.Close(); } catch { }
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static async Task ApplyMainWindowAsync(MainWindow controller)
    {
        var task = (Task)typeof(MainWindow).GetMethod("ApplyPreferencesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(controller, null)!;
        await task;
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
