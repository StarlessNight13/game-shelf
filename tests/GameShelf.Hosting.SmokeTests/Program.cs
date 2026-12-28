using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using GameShelf.App.Controls;
using GameShelf.App.Hosting;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowRgn(nint window, nint region);
    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowRgnBox(nint window, out DesktopNative.NativeRect bounds);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern uint GetObjectType(nint value);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern int GetRgnBox(nint region, out DesktopNative.NativeRect bounds);
    [DllImport("gdi32.dll")] private static extern bool PtInRegion(nint region, int x, int y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(DesktopNative.NativePoint point);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint flags);

    [STAThread]
    private static int Main(string[] args)
    {
        var background = args.Contains("--background", StringComparer.Ordinal);
        if (background && args.Contains("--measure-desktop-regions", StringComparer.Ordinal))
            throw new ArgumentException("The interactive region benchmark cannot run in background mode.");
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        if (args.Contains("--measure-desktop-regions", StringComparer.Ordinal))
            return MeasureDesktopRegions(args);
#endif
        var result = 1;
        var monitorArgument = Array.IndexOf(args, "--monitor");
        var monitorIndex = monitorArgument >= 0 ? int.Parse(args[monitorArgument + 1]) : 0;
        var monitors = DesktopNative.GetMonitors();
        if (monitorIndex < 0 || monitorIndex >= monitors.Count) throw new ArgumentException("Selected test monitor is unavailable.");
        var monitor = monitors[monitorIndex];
        if (background && monitor.IsPrimary) throw new ArgumentException("Select a secondary display for background checks.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        // Focused run for the Dock overlap primitive: its decisions and owned-window fixture only.
        var overlapOnly = args.Contains("--overlap-only", StringComparer.Ordinal);
        if (overlapOnly && !background) throw new ArgumentException("The focused overlap check runs only in background mode.");
        if (!overlapOnly) CheckDockContentAdapter();
        CheckHostingDecisions();
        CheckIdleMotionDecisions();
        CheckOverlapDecisions();
        CheckFullscreenOverlays();
        var controller = new Window { Title = "Game Shelf hosting checks", Width = 300, Height = 120,
            ShowActivated = !background, ShowInTaskbar = !background };
        controller.SourceInitialized += (_, _) => PlaceBackgroundWindow(controller, monitor);
        controller.Loaded += async (_, _) =>
        {
            try
            {
                if (overlapOnly)
                {
                    await CheckBackgroundOverlapAsync(monitor);
                    await CheckBackgroundAutoHideAsync(monitor);
                    result = 0;
                    return;
                }
                if (background)
                {
                    if (!args.Contains("--check-resident-resources", StringComparer.Ordinal))
                    {
                        await CheckBackgroundActivityAsync(monitor);
                        await CheckBackgroundEventFilterAsync(monitor);
                        await CheckBackgroundSettingChangesAsync(monitor);
                        await CheckBackgroundOcclusionAsync(monitor);
                        await CheckBackgroundOverlapAsync(monitor);
                        await CheckBackgroundAutoHideAsync(monitor);
                        await CheckBackgroundIdleMotionHostAsync(monitor);
                        await CheckStaleRecoveryAsync(monitor.DeviceName);
                    }
                    var cyclesArgument = Array.IndexOf(args, "--resource-cycles");
                    await CheckResidentResourcesAsync(monitor.DeviceName, background: true,
                        cycles: cyclesArgument >= 0 ? int.Parse(args[cyclesArgument + 1]) : 18,
                        diagnostics: args.Contains("--resource-diagnostics", StringComparer.Ordinal));
                    Console.WriteLine(args.Contains("--check-resident-resources", StringComparer.Ordinal)
                        ? $"PASS: background resident resources on {monitor.DeviceName}. SKIP: fullscreen/recovery, dragging, focus, input and cross-monitor acceptance."
                        : $"PASS: background fullscreen/recovery/resources on {monitor.DeviceName}. SKIP: dragging, focus, input and cross-monitor acceptance.");
                    result = 0;
                    return;
                }
                if (args.Contains("--check-region-invalidation", StringComparer.Ordinal))
                {
                    var repetitionsArgument = Array.IndexOf(args, "--repetitions");
                    var repetitions = repetitionsArgument >= 0 ? int.Parse(args[repetitionsArgument + 1]) : 1;
                    if (repetitions is < 1 or > 20) throw new ArgumentException("Region repetitions must be between one and twenty.");
                    var burstArgument = Array.IndexOf(args, "--query-burst");
                    var queryBurst = burstArgument >= 0 ? int.Parse(args[burstArgument + 1]) : 0;
                    if (queryBurst is < 0 or > 500) throw new ArgumentException("Query burst must be between zero and five hundred.");
                    for (var repetition = 1; repetition <= repetitions; repetition++)
                    {
                        await CheckRegionInvalidationAsync(queryBurst);
                        Console.WriteLine($"PASS: region invalidation repetition {repetition}/{repetitions}.");
                    }
                    result = 0;
                    return;
                }
                if (args.Contains("--check-region-query", StringComparer.Ordinal))
                {
                    var queriesArgument = Array.IndexOf(args, "--query-count");
                    var queries = queriesArgument >= 0 ? int.Parse(args[queriesArgument + 1]) : 0;
                    if (queries is < 0 or > 1_000_000) throw new ArgumentException("Query count must be between zero and one million.");
                    await CheckRegionQueryAsync(queries);
                    result = 0;
                    return;
                }
                if (args.Contains("--check-stale-recovery", StringComparer.Ordinal))
                {
                    await CheckStaleRecoveryAsync();
                    result = 0;
                    return;
                }
                await CheckRegionsAsync();
                await CheckRegionInvalidationAsync();
                await CheckDraggingAsync();
                await CheckActivityAsync();
                await CheckFallbackAsync();
                if (args.Contains("--desktop", StringComparer.Ordinal))
                {
                    await CheckStaleRecoveryAsync();
                    await CheckExplorerAsync(controller);
                    await CheckResidentResourcesAsync();
                }
                Console.WriteLine("PASS: native regions, icon exclusions, bounded dragging, fullscreen events/suspension, fallback and disposal."
                    + (args.Contains("--desktop", StringComparer.Ordinal) ? " Real Explorer hosting/recovery also passed." : " Real Explorer checks require --desktop."));
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { controller.Close(); app.Shutdown(result); }
        };
        app.Run(controller);
        return result;
    }

    private static void CheckDockContentAdapter()
    {
        var view = new DockView();
        view.SetGames([new GameEntry("host-fixture", "Host fixture", "DEMO", "#384F63", IsDemo: true)]);
        using var adapter = new DockDesktopContentView(view);
        Require(adapter.UsesTransformMotion, "Dock transform motion was not exposed to the desktop host.");
        var viewInvalidations = 0;
        var forwardedInvalidations = 0;
        view.InteractiveBoundsInvalidated += (_, _) => viewInvalidations++;
        adapter.InteractiveBoundsInvalidated += (_, _) => forwardedInvalidations++;
        adapter.AvailableWidth = 520;
        Require(adapter.PreferredWindowSize.Width <= 520.01, "Dock did not reserve its layout within the host-published work-area width.");
        Require(viewInvalidations > 0 && forwardedInvalidations == viewInvalidations,
            "Dock adapter did not forward interactive-bound invalidation.");
        adapter.Dispose();
        var before = viewInvalidations;
        view.AvailableWidth = 640;
        Require(viewInvalidations > before && forwardedInvalidations == before,
            "Retired Dock adapter kept its view invalidation subscription.");
        Console.WriteLine("PASS: Dock host adapter width, motion and subscription lifecycle.");
    }

    private static async Task CheckActivityAsync()
    {
        var monitor = DesktopNative.GetMonitors().First();
        Require(FullscreenActivityMonitor.CoversMonitor(monitor.Bounds, monitor.Bounds), "Exact fullscreen bounds were missed.");
        Require(!FullscreenActivityMonitor.CoversMonitor(new Rect(monitor.Bounds.Left, monitor.Bounds.Top,
            monitor.Bounds.Width - 5, monitor.Bounds.Height), monitor.Bounds), "A partial window was treated as fullscreen.");
        Require(!FullscreenActivityMonitor.CoversMonitor(Rect.Empty, monitor.Bounds), "An empty frame was treated as fullscreen.");
        if (monitor.WorkArea != monitor.Bounds)
            Require(!FullscreenActivityMonitor.CoversMonitor(monitor.WorkArea, monitor.Bounds), "Maximized work area was treated as fullscreen.");
        Require(FullscreenActivityMonitor.CoversMonitor(new Rect(-1920, -200, 1920, 1080), new Rect(-1920, -200, 1920, 1080)),
            "Negative monitor origins failed.");
        var fixture = new Window { Style = null, Title = "Owned fullscreen activity fixture", WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false,
            Left = monitor.WorkArea.Left + 40, Top = monitor.WorkArea.Top + 40, Width = 320, Height = 240 };
        var transitions = new List<bool>();
        using var observer = new FullscreenActivityMonitor(monitor, transitions.Add, ignoredProcess: 0);
        var handle = new WindowInteropHelper(fixture).EnsureHandle();
        try
        {
            fixture.Show(); await Task.Delay(250);
            Require(!observer.IsPaused && !observer.HasPendingCheck, "A normal window paused the shelf or left a polling timer.");
            DesktopNative.SetWindowPos(handle, 0, (int)monitor.Bounds.Left, (int)monitor.Bounds.Top,
                (int)monitor.Bounds.Width, (int)monitor.Bounds.Height, DesktopNative.PositionFlags);
            await UntilAsync(() => observer.IsPaused, 3000);
            await Task.Delay(250);
            Require(!observer.HasPendingCheck && transitions.SequenceEqual(new[] { true }), "Fullscreen generated duplicate transitions or idle checks.");
            fixture.WindowState = WindowState.Minimized;
            await UntilAsync(() => !observer.IsPaused, 3000);
            fixture.WindowState = WindowState.Normal;
            await UntilAsync(() => observer.IsPaused, 3000);
            fixture.Hide();
            await UntilAsync(() => !observer.IsPaused, 3000);
            fixture.Show();
            await UntilAsync(() => observer.IsPaused, 3000);
            fixture.Close();
            await UntilAsync(() => !observer.IsPaused, 3000);
            observer.Dispose(); observer.Dispose();
            Require(!observer.HasPendingCheck && transitions.SequenceEqual(new[] { true, false, true, false, true, false }),
                "Minimize/restore/hide/destroy did not suspend and resume exactly once.");
        }
        finally { fixture.Close(); }

        var shelf = await CreateShelfAsync();
        var child = new DesktopShelfWindow(shelf) { Left = monitor.WorkArea.Left + 40, Top = monitor.WorkArea.Top + 40 };
        child.CreateHandle();
        try
        {
            child.Show(); child.UpdateLayout();
            var face = Descendants<GameCase>(shelf).First();
            face.SetExpanded(true);
            await Task.Delay(100);
            DesktopNative.GetWindowRect(child.Handle, out var before);
            var foreground = DesktopNative.GetForegroundWindow();
            child.SetSuspended(true);
            Require(!DesktopNative.IsWindowVisible(child.Handle) && !shelf.IsPointerTracking && !face.HasAnimatedProperties,
                "Suspension did not hide the native child and stop rendering/input work.");
            Require(!InRegion(child, new Point(30, 60)), "Suspended child retained a native input region.");
            child.SetSuspended(false);
            DesktopNative.GetWindowRect(child.Handle, out var after);
            Require(DesktopNative.IsWindowVisible(child.Handle) && before.ToRect() == after.ToRect()
                && DesktopNative.GetForegroundWindow() == foreground, "Resume changed placement or foreground activation.");
        }
        finally { child.Release(); }
    }

    private static async Task<ShelfView> CreateShelfAsync()
    {
        var shelf = new ShelfView { IsHitTestVisible = false }; // Native-region checks drive expansion explicitly.
        shelf.SetGames(await new DemoGameLibrarySource().ScanAsync());
        return shelf;
    }

    private static async Task CheckDraggingAsync()
    {
        foreach (var scale in new[] { 1.0, 1.25, 1.5 })
        {
            var work = new Rect(-1920, -200, 1920, 1040);
            var size = new Size(1040 * scale, 486 * scale);
            foreach (var point in new[] { new Point(-9000, -9000), new Point(9000, 9000), new Point(-9000, 9000), new Point(9000, -9000) })
                Require(work.Contains(ShelfPlacement.Clamp(work, new Rect(point, size))), "A scaled shelf escapes a negative-origin monitor edge.");
            Require(ShelfPlacement.Clamp(work, new Rect(-9000, -9000, 4000, 2000)) == work,
                "Oversized shelf must be bounded to the available work area.");
        }
        var limit = DesktopNative.GetMonitors().First().WorkArea;
        var parent = new Window { Style = null, Left = limit.Left + 30, Top = limit.Top + 30, Width = 400, Height = 300, ShowInTaskbar = false };
        parent.Show();
        try
        {
            foreach (var childMode in new[] { false, true })
            {
                var grip = new TextBlock { Text = "Owned drag fixture", Background = Brushes.Black };
                var window = new Window { Style = null, Content = grip, WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize, Width = 360, Height = 200, Left = limit.Left + 70, Top = limit.Top + 70, ShowInTaskbar = false };
                using var drag = new ShelfDragController(grip, () => limit);
                var handle = new WindowInteropHelper(window).EnsureHandle();
                if (childMode)
                {
                    DesktopNative.SetStyle(handle, (DesktopNative.GetStyle(handle) & ~DesktopNative.WsPopup) | DesktopNative.WsChild);
                    DesktopNative.SetParent(handle, new WindowInteropHelper(parent).Handle);
                }
                try
                {
                    window.Show(); window.UpdateLayout(); await Task.Delay(100);
                    DesktopNative.GetWindowRect(handle, out var before);
                    Require(!drag.BeginDrag(new(0, 0)), "Locked shelf accepted a drag.");
                    drag.Move(new(9000, 9000));
                    Require(DesktopNative.GetWindowRect(handle, out var locked) && locked.ToRect() == before.ToRect(), "Locked shelf moved.");
                    drag.IsEnabled = true;
                    Require(drag.BeginDrag(new(0, 0)), "Explicitly enabled shelf cannot capture a drag.");
                    drag.Move(new(-9000, -9000));
                    Require(DesktopNative.GetWindowRect(handle, out var topLeft) && topLeft.Left == limit.Left && topLeft.Top == limit.Top,
                        "Drag did not stop at the left/top work-area edges.");
                    drag.Move(new(9000, 9000));
                    Require(DesktopNative.GetWindowRect(handle, out var bottomRight) && bottomRight.Right == limit.Right && bottomRight.Bottom == limit.Bottom,
                        "Drag did not stop at the right/bottom work-area edges.");
                    drag.Move(new(8992, 8989));
                    Require(DesktopNative.GetWindowRect(handle, out var reversed) && reversed.Left == bottomRight.Left - 8 && reversed.Top == bottomRight.Top - 11,
                        "Reversing from an edge has a dead zone.");
                    drag.IsEnabled = false;
                    Require(!grip.IsMouseCaptured, "Locking the shelf retained mouse capture.");
                    drag.Move(new(-9000, -9000));
                    Require(DesktopNative.GetWindowRect(handle, out var stopped) && stopped.ToRect() == reversed.ToRect(), "A finished drag still moves the shelf.");
                    drag.IsEnabled = true;
                    Require(drag.BeginDrag(new(0, 0)), "Shelf cannot begin a second drag.");
                    Mouse.Capture(null);
                    drag.Move(new(-9000, -9000));
                    Require(DesktopNative.GetWindowRect(handle, out var uncaptured) && uncaptured.ToRect() == stopped.ToRect(),
                        "Losing mouse capture left a drag active.");
                }
                finally { window.Close(); }
            }
        }
        finally { parent.Close(); }
    }

    private static async Task CheckRegionsAsync()
    {
        var shelf = await CreateShelfAsync();
        var child = new DesktopShelfWindow(shelf) { Left = 400, Top = 30 };
        try
        {
            child.CreateHandle();
            child.Show();
            child.UpdateLayout();
            await Task.Delay(100);
            var faces = shelf.GetInteractiveBounds();
            Require(faces.Count == 8, "Native region did not include all idle case faces.");
            var first = faces[0];
            Require(InRegion(child, Center(first)), "A visible case is not in the native region.");
            Require(!InRegion(child, new Point(1, 1)), "Transparent padding intercepts input.");
            Require(!InRegion(child, new Point(first.Left - 20, first.Top + first.Height / 2)), "Empty space beside the shelf intercepts input.");
            Require(InRegion(child, new Point(first.Left - 3, first.Top + first.Height / 2)), "The native region clips the existing focus ring/shadow.");

            DesktopNative.GetWindowRect(child.Handle, out var rect);
            var scale = VisualTreeHelper.GetDpi(child).DpiScaleX;
            var icon = new Rect(rect.Left + (first.Left + 10) * scale, rect.Top + (first.Top + 20) * scale, 20 * scale, 20 * scale);
            child.SetIconBounds([icon]);
            Require(!InRegion(child, new Point(first.Left + 15, first.Top + 25)), "Desktop icon priority was not carved out of the region.");
            Require(InRegion(child, new Point(first.Left + 35, first.Top + 25)), "Icon exclusion hid unrelated case input.");
            Require(DesktopNative.SetWindowPos(child.Handle, 0, rect.Left + 100, rect.Top, 0, 0, 0x0015), "Could not move the owned region fixture.");
            await Task.Delay(100);
            Require(InRegion(child, new Point(first.Left + 15, first.Top + 25)), "Moving the shelf retained an icon exclusion at its old screen location.");
            Require(DesktopNative.SetWindowPos(child.Handle, 0, rect.Left, rect.Top, 0, 0, 0x0015), "Could not restore the owned region fixture.");
            await Task.Delay(100);
            Require(!InRegion(child, new Point(first.Left + 15, first.Top + 25)), "Moving back failed to restore desktop icon priority.");
            child.SetIconBounds([]);

            var gameCase = Descendants<GameCase>(shelf).First();
            gameCase.SetExpanded(true);
            await Task.Delay(350);
            Require(InRegion(child, Center(shelf.GetInteractiveBounds()[0])), "Expanded cover escaped its native region.");
            child.Width = 360;
            child.UpdateLayout();
            await Task.Delay(100);
            Require(shelf.GetInteractiveBounds().All(r => r.Left >= -1 && r.Right <= shelf.ActualWidth + 1),
                "Overflow region extends outside the viewport.");
            Require(shelf.GetInteractiveBounds().Any(r => r.Height < 100), "Overflow scrollbar is not interactive.");
            child.Width = 1040;
            gameCase.SetExpanded(false);
            var menu = new ShelfMenu { MenuContent = new Button { Content = "Menu action" } };
            shelf.Menu = menu;
            child.Height = shelf.Height + 8; // The host grows the window for the board; this fixture has no host.
            child.UpdateLayout();
            await Task.Delay(350);
            // The shelf board is the widest interactive face, below the cases.
            var menuFace = shelf.GetInteractiveBounds()[0];
            Require(Math.Abs(menuFace.Height - menu.Appearance.Height) < 1 && InRegion(child, Center(menuFace))
                    && InRegion(child, new Point(menuFace.Right - 4, menuFace.Top + 4)),
                "The shelf board is missing from the native region.");
            child.SetIconBounds([new Rect(rect.Left + (menuFace.Left + 10) * scale,
                rect.Top + (menuFace.Top + 4) * scale, 20 * scale, 20 * scale)]);
            Require(!InRegion(child, new Point(menuFace.Left + 15, menuFace.Top + 9)), "Shelf board overrides desktop icon priority.");
        }
        finally { child.Release(); }
        Require(!DesktopNative.IsWindow(child.Handle), "Release left an orphan shelf HWND.");
    }

    private static async Task CheckFallbackAsync()
    {
        var shelf = await CreateShelfAsync();
        var host = new WindowsDesktopHost(() => shelf, () => null);
        try
        {
            await host.SetModeAsync(DesktopHostMode.Desktop);
            Require(host.Mode == DesktopHostMode.Preview && host.Status.StartsWith("Preview fallback:", StringComparison.Ordinal),
                "An unavailable shell did not return a usable Preview fallback.");
            await host.SetModeAsync(DesktopHostMode.Preview);
            Require(host.Status.StartsWith("Preview mode", StringComparison.Ordinal), "Preview switch did not clear the failure status.");
        }
        finally { host.Dispose(); host.Dispose(); }
    }

    private static async Task CheckExplorerAsync(Window controller)
    {
        ShelfView? shelf = null;
        var games = await new DemoGameLibrarySource().ScanAsync();
        var shellAvailable = true;
        var detectionCount = 0;
        var host = new WindowsDesktopHost(() =>
        {
            shelf = new ShelfView(); shelf.SetGames(games); return shelf;
        }, () => { detectionCount++; return shellAvailable ? ExplorerDesktopSurface.Find() : null; });
        nint lastHandle = 0;
        try
        {
            await host.SetModeAsync(DesktopHostMode.Desktop);
            Require(host.Mode == DesktopHostMode.Desktop, host.Status);
            var child = (DesktopShelfWindow)Window.GetWindow(shelf)!;
            lastHandle = child.Handle;
            var surface = ExplorerDesktopSurface.Find()!;
            Require(DesktopNative.GetParent(lastHandle) == surface.IconView, "Shelf is not actually parented to the Explorer icon view.");
            Require((DesktopNative.GetStyle(lastHandle) & DesktopNative.WsChild) != 0, "Hosted shelf retained its popup style.");
            await Task.Delay(400);
            DesktopNative.GetWindowRect(lastHandle, out var rect);
            var monitor = host.Monitors[0];
            Require(monitor.WorkArea.Contains(rect.ToRect()), "Shelf lies outside the monitor work area.");
            Require(Math.Abs(rect.Left + (rect.Right - rect.Left) / 2.0 - (monitor.WorkArea.Left + monitor.WorkArea.Width / 2)) <= 2,
                "Shelf is not centered in physical monitor coordinates.");
            var blank = new DesktopNative.NativePoint { X = rect.Left + 1, Y = rect.Top + 1 };
            Require(WindowFromPoint(blank) != lastHandle, "Transparent space still captures Explorer input.");
            foreach (var icon in surface.ReadIconBounds())
            {
                var point = Center(icon);
                if (rect.ToRect().Contains(point)) Require(WindowFromPoint(new() { X = (int)point.X, Y = (int)point.Y }) != lastHandle,
                    "The shelf intercepts an actual desktop icon.");
            }

            // Destroy only this process's own child, simulating shell loss without restarting Explorer.
            Require(DestroyWindow(lastHandle), "Could not destroy the test shelf HWND.");
            await UntilAsync(() => host.Mode == DesktopHostMode.Desktop && shelf is not null
                && Window.GetWindow(shelf) is DesktopShelfWindow next && next.Handle != lastHandle, 6000);
            Require(DesktopNative.IsWindow(new WindowInteropHelper(controller).Handle), "Surface loss destroyed the independent control window.");
            var nextChild = (DesktopShelfWindow)Window.GetWindow(shelf)!;
            Require(DesktopNative.GetParent(nextChild.Handle) == surface.IconView, "Recovery did not reattach a new native child.");

            // Exercise the event paths without changing the user's display/power configuration.
            var previousHandle = nextChild.Handle;
            Require(PostMessage(host.NotificationHandle, 0x007E, 0, 0), "Display change notification failed.");
            SendMessage(host.NotificationHandle, 0x001A, 0, 0); // Pointer-bearing system messages cannot be posted.
            Require(PostMessage(host.NotificationHandle, 0x0218, 18, 0), "Resume notification failed.");
            Require(PostMessage(host.NotificationHandle, DesktopNative.RegisterWindowMessage("TaskbarCreated"), 0, 0), "Shell restart notification failed.");
            await UntilAsync(() => host.Mode == DesktopHostMode.Desktop && shelf is not null
                && Window.GetWindow(shelf) is DesktopShelfWindow refreshed && refreshed.Handle != previousHandle, 6000);
            nextChild = (DesktopShelfWindow)Window.GetWindow(shelf)!;

            // Race cancellation against an in-flight icon query; Preview must win.
            var attaching = host.SetModeAsync(DesktopHostMode.Desktop);
            await host.SetModeAsync(DesktopHostMode.Preview);
            await attaching;
            Require(host.Mode == DesktopHostMode.Preview && !DesktopNative.IsWindow(nextChild.Handle), "A stale attach resurrected Desktop mode.");
            foreach (var target in host.Monitors)
            {
                await host.SetModeAsync(DesktopHostMode.Desktop, target.DeviceName);
                Require(host.Mode == DesktopHostMode.Desktop, host.Status);
                var moved = (DesktopShelfWindow)Window.GetWindow(shelf)!;
                DesktopNative.GetWindowRect(moved.Handle, out var movedRect);
                Require(target.WorkArea.Contains(movedRect.ToRect()), $"Placement failed on {target.DeviceName}.");
                lastHandle = moved.Handle;
            }
            var beforeFailure = detectionCount;
            shellAvailable = false;
            Require(DestroyWindow(lastHandle), "Could not trigger the unavailable-shell recovery check.");
            await UntilAsync(() => host.Mode == DesktopHostMode.Preview && host.Status.StartsWith("Preview fallback:", StringComparison.Ordinal), 7000);
            Require(detectionCount - beforeFailure == 3, "Shell recovery did not stop after three attempts.");
            await Task.Delay(500);
            Require(detectionCount - beforeFailure == 3, "Fallback left an idle retry loop running.");
            shellAvailable = true;
            await host.SetModeAsync(DesktopHostMode.Desktop);
            Require(host.Mode == DesktopHostMode.Desktop, "An explicit retry could not leave Preview fallback.");
            lastHandle = ((DesktopShelfWindow)Window.GetWindow(shelf)!).Handle;
        }
        finally { host.Dispose(); }
        Require(!DesktopNative.IsWindow(lastHandle), "Host disposal left an Explorer child alive.");
        Require(ExplorerDesktopSurface.Find() is { IsAlive: true }, "Disposal damaged the Explorer surface.");
    }

    private static bool InRegion(DesktopShelfWindow child, Point point)
    {
        var region = DesktopNative.CreateRectRgn(0, 0, 0, 0);
        Require(region != 0, "Could not allocate the native region inspection destination.");
        try
        {
            var kind = GetWindowRgn(child.Handle, region);
            var error = Marshal.GetLastPInvokeError();
            if (kind <= 0)
            {
                var failureQpc = System.Diagnostics.Stopwatch.GetTimestamp();
                var destinationType = GetObjectType(region);
                var destinationBoxKind = GetRgnBox(region, out var destinationBox);
                var destinationBoxError = Marshal.GetLastPInvokeError();
                var boxKind = GetWindowRgnBox(child.Handle, out var box);
                var boxError = Marshal.GetLastPInvokeError();
                var retryKind = GetWindowRgn(child.Handle, region);
                var retryError = Marshal.GetLastPInvokeError();
                var freshRegion = DesktopNative.CreateRectRgn(0, 0, 0, 0);
                var freshKind = -1;
                int? freshError = null;
                try
                {
                    if (freshRegion != 0)
                    {
                        freshKind = GetWindowRgn(child.Handle, freshRegion);
                        freshError = Marshal.GetLastPInvokeError();
                    }
                }
                finally { if (freshRegion != 0) DesktopNative.DeleteObject(freshRegion); }
                throw new InvalidOperationException($"Could not read the native shelf region: kind={kind}, error={error}, "
                    + $"failureQpc={failureQpc}, "
                    + $"HWND alive={DesktopNative.IsWindow(child.Handle)}, loaded={child.IsLoaded}, "
                    + $"visible={child.IsVisible}, suspended={child.Shelf.IsSuspended}, "
                    + $"nativeVisible={DesktopNative.IsWindowVisible(child.Handle)}, iconic={DesktopNative.IsIconic(child.Handle)}, "
                    + $"sourceMatches={ReferenceEquals(HwndSource.FromHwnd(child.Handle)?.RootVisual, child)}, "
                    + $"chrome={System.Windows.Shell.WindowChrome.GetWindowChrome(child) is not null}, point={point}, "
                    + $"destination=0x{region:X}, destinationType={destinationType}, "
                    + $"destinationBoxKind={destinationBoxKind}, destinationBoxError={destinationBoxError}, destinationBox={destinationBox.ToRect()}, "
                    + $"boxKind={boxKind}, boxError={boxError}, box={box.ToRect()}, "
                    + $"retryKind={retryKind}, retryError={retryError}, freshAllocated={freshRegion != 0}, "
                    + $"freshKind={freshKind}, freshError={freshError?.ToString() ?? "not queried"}. Original failure retained.");
            }
            var scale = VisualTreeHelper.GetDpi(child);
            return PtInRegion(region, (int)(point.X * scale.DpiScaleX), (int)(point.Y * scale.DpiScaleY));
        }
        finally { DesktopNative.DeleteObject(region); }
    }

    private static Point Center(Rect rect) => new(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
    private static async Task UntilAsync(Func<bool> predicate, int timeout)
    {
        for (var elapsed = 0; elapsed < timeout; elapsed += 100)
        {
            if (predicate()) return;
            await Task.Delay(100);
        }
        throw new InvalidOperationException("Desktop recovery timed out.");
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T value) yield return value;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
