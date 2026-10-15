using System.Windows;
using System.Windows.Interop;
using GameShelf.App.Hosting;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    private static void PlaceBackgroundWindow(Window window, DesktopMonitor monitor)
    {
        var handle = new WindowInteropHelper(window).Handle;
        Require(DesktopNative.SetWindowPos(handle, 0, (int)monitor.WorkArea.Left + 30,
            (int)monitor.WorkArea.Top + 30, 0, 0, 0x0015), "Could not place the test window without activation.");
        Require(DesktopNative.GetWindowRect(handle, out var bounds) && monitor.WorkArea.Contains(bounds.ToRect()),
            "The test window is outside the selected display.");
    }

    private static async Task CheckBackgroundActivityAsync(DesktopMonitor monitor)
    {
        var shelf = await CreateShelfAsync();
        var child = new DesktopShelfWindow(shelf);
        child.SourceInitialized += (_, _) => PlaceBackgroundWindow(child, monitor);
        child.CreateHandle();
        var fixture = new Window { Style = null, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowActivated = false, ShowInTaskbar = false, Width = 320, Height = 240, Topmost = true,
            Title = "Owned secondary fullscreen fixture" };
        fixture.SourceInitialized += (_, _) => PlaceBackgroundWindow(fixture, monitor);
        using var observer = new FullscreenActivityMonitor(monitor, child.SetSuspended, ignoredProcess: 0);
        try
        {
            Require(!observer.IsPaused, "The selected display already has a fullscreen application.");
            child.Show(); child.UpdateLayout(); fixture.Show();
            var handle = new WindowInteropHelper(fixture).Handle;
            Require(DesktopNative.SetWindowPos(handle, 0, (int)monitor.Bounds.Left, (int)monitor.Bounds.Top,
                (int)monitor.Bounds.Width, (int)monitor.Bounds.Height, DesktopNative.PositionFlags), "Could not size the secondary fullscreen probe.");
            await UntilAsync(() => observer.IsPaused && !DesktopNative.IsWindowVisible(child.Handle), 3000);
            CheckForeground();
            fixture.Hide();
            await UntilAsync(() => !observer.IsPaused && DesktopNative.IsWindowVisible(child.Handle), 3000);
            CheckForeground();
            Require(!shelf.IsPointerTracking, "Background resume started pointer polling.");
            Console.WriteLine($"PASS: nonactivating fullscreen geometry/hide/resume on {monitor.DeviceName}, behind the user's foreground window.");
        }
        finally { observer.Dispose(); fixture.Close(); child.Release(); }

        static void CheckForeground()
        {
            DesktopNative.GetWindowThreadProcessId(DesktopNative.GetForegroundWindow(), out var process);
            Require(process != (uint)Environment.ProcessId, "A background test activated its own window.");
        }
    }
}
