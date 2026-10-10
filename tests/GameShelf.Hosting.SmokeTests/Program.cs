using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using GameShelf.App.Controls;
using GameShelf.App.Hosting;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.Hosting.SmokeTests;

internal static class Program
{
    [DllImport("user32.dll")] private static extern int GetWindowRgn(nint window, nint region);
    [DllImport("gdi32.dll")] private static extern bool PtInRegion(nint region, int x, int y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(DesktopNative.NativePoint point);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    [STAThread]
    private static int Main(string[] args)
    {
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        var controller = new Window { Title = "Game Shelf hosting checks", Width = 300, Height = 120, Left = 20, Top = 20 };
        controller.Loaded += async (_, _) =>
        {
            try
            {
                await CheckRegionsAsync();
                await CheckFallbackAsync();
                if (args.Contains("--desktop", StringComparer.Ordinal)) await CheckExplorerAsync(controller);
                Console.WriteLine("PASS: native case/scrollbar regions, icon exclusions, fallback and disposal."
                    + (args.Contains("--desktop", StringComparer.Ordinal) ? " Real Explorer hosting/recovery also passed." : " Real Explorer checks require --desktop."));
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { controller.Close(); app.Shutdown(result); }
        };
        app.Run(controller);
        return result;
    }

    private static async Task<ShelfView> CreateShelfAsync()
    {
        var shelf = new ShelfView { IsHitTestVisible = false }; // Native-region checks drive expansion explicitly.
        shelf.SetGames(await new DemoGameLibrarySource().ScanAsync());
        return shelf;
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
            child.UpdateLayout();
            await Task.Delay(350);
            var menuFace = shelf.GetInteractiveBounds()[0];
            Require(menuFace.Width == 50 && InRegion(child, Center(menuFace)), "Idle menu spine is missing from the native region.");
            menu.SetHovered(true);
            await Task.Delay(350);
            menuFace = shelf.GetInteractiveBounds()[0];
            Require(menuFace.Width == 294 && InRegion(child, new Point(menuFace.Right - 4, menuFace.Top + 20)),
                "Expanded menu controls escaped the native region.");
            child.SetIconBounds([new Rect(rect.Left + (menuFace.Left + 10) * scale,
                rect.Top + (menuFace.Top + 20) * scale, 20 * scale, 20 * scale)]);
            Require(!InRegion(child, new Point(menuFace.Left + 15, menuFace.Top + 25)), "Menu overrides desktop icon priority.");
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
        try
        {
            Require(GetWindowRgn(child.Handle, region) > 0, "No native shelf region exists.");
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
