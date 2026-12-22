using System.Reflection;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using GameShelf.App.Hosting;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    private static async Task CheckStaleRecoveryAsync(string? monitorDevice = null)
    {
        var surface = ExplorerDesktopSurface.Find();
        Require(surface is not null, "Stale recovery check requires the interactive Explorer desktop.");
        var icons = await Task.Run(surface!.ReadIconBounds);
        var games = await new DemoGameLibrarySource().ScanAsync();
        var pending = new TaskCompletionSource<Rect[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        ShelfView? shelf = null;
        using var host = new WindowsDesktopHost(() =>
        {
            shelf = new ShelfView { IsHitTestVisible = false }; shelf.SetGames(games); return shelf;
        }, () => surface, _ => ++reads == 2 ? pending.Task : Task.FromResult(icons));
        await host.SetModeAsync(DesktopHostMode.Desktop, monitorDevice);
        Require(host.Mode == DesktopHostMode.Desktop, host.Status);

        // Hold recovery's icon query, then let a newer mode request finish before
        // the older failing continuation runs. No Explorer restart is performed.
        Field("_rebuild").SetValue(host, true);
        typeof(WindowsDesktopHost).GetMethod("RefreshDesktop", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(host, new object?[] { null, EventArgs.Empty });
        Require(reads == 2 && (bool)Field("_refreshing").GetValue(host)!, "Recovery did not await the controlled icon query.");
        pending.SetException(new InvalidOperationException("Owned stale icon-query failure"));
        await host.SetModeAsync(DesktopHostMode.Desktop, monitorDevice);
        Require(host.Mode == DesktopHostMode.Desktop, host.Status);
        var current = (DesktopShelfWindow)Window.GetWindow(shelf)!;
        await UntilAsync(() => !(bool)Field("_refreshing").GetValue(host)!, 3000);
        Require(DesktopNative.IsWindow(current.Handle) && ReferenceEquals(Window.GetWindow(shelf), current)
            && host.Mode == DesktopHostMode.Desktop && !host.IsAttaching,
            "An obsolete recovery failure destroyed the newer desktop attachment.");
        Console.WriteLine("PASS: delayed failing recovery preserves the newer Explorer shelf.");

        static FieldInfo Field(string name) => typeof(WindowsDesktopHost).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    }

    private static async Task CheckResidentResourcesAsync(string? monitorDevice = null, bool background = false, int cycles = 18,
        bool diagnostics = false)
    {
        var games = await new DemoGameLibrarySource().ScanAsync();
        var retired = new List<WeakReference<ShelfView>>();
        using var process = Process.GetCurrentProcess();
        using var host = new WindowsDesktopHost(() =>
        {
            var shelf = new ShelfView { IsHitTestVisible = false }; shelf.SetGames(games);
            retired.Add(new(shelf)); return shelf;
        });
        var notification = host.NotificationHandle;
        var snapshots = new List<(int Handles, uint Gdi, long Private)>();
        if (cycles < 9 || cycles > 90 || cycles % 3 != 0) throw new ArgumentException("Resource cycles must be a multiple of three between 9 and 90, providing at least two warmed checkpoints.");
        // Warm diagnostic serialization/module inspection before measured checkpoints.
        // Ordinary regression runs retain their original observation overhead.
        if (diagnostics) DescribeResourceCheckpoint(process, 0);
        for (var cycle = 1; cycle <= cycles; cycle++)
        {
            await host.SetModeAsync(DesktopHostMode.Desktop, monitorDevice);
            Require(host.Mode == DesktopHostMode.Desktop && !host.IsSuspended, host.Status);
            await Task.Delay(350);
            var activity = (FullscreenActivityMonitor)HostField("_activity")!;
            Require((background || !activity.HasPendingCheck) && ((List<nint>)typeof(FullscreenActivityMonitor)
                .GetField("_hooks", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(activity)!).Count == 5,
                "Fullscreen hooks/checks accumulated after attachment.");
            Require((nint)HostField("_eventHookLifecycle")! != 0 && (nint)HostField("_eventHookLocation")! != 0
                && (background || !((DispatcherTimer)HostField("_refresh")!).IsEnabled),
                "Desktop attachment lost its hook or left an idle refresh timer.");
            await host.SetModeAsync(DesktopHostMode.Preview);
            Require(HostField("_activity") is null && (nint)HostField("_eventHookLifecycle")! == 0
                && (nint)HostField("_eventHookLocation")! == 0
                && !((DispatcherTimer)HostField("_refresh")!).IsEnabled,
                "Preview switch retained desktop hooks or a refresh timer.");
            Require(!activity.HasPendingCheck && ((List<nint>)typeof(FullscreenActivityMonitor)
                .GetField("_hooks", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(activity)!).Count == 0
                && !((GCHandle)typeof(FullscreenActivityMonitor)
                    .GetField("_callbackRoot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(activity)!).IsAllocated,
                "Released fullscreen observer retained hooks, its callback root or a scheduled check.");
            await Task.Delay(150);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            if (cycle >= 6 && cycle % 3 == 0)
            {
                process.Refresh();
                snapshots.Add((process.HandleCount, GetGuiResources(process.Handle, 0), process.PrivateMemorySize64));
                Console.WriteLine($"Resident cycle {cycle}: handles={process.HandleCount}, GDI={snapshots[^1].Gdi}, privateBytes={process.PrivateMemorySize64}");
                if (diagnostics) DescribeResourceCheckpoint(process, cycle);
            }
        }
        Require(retired.All(reference => !reference.TryGetTarget(out _)), "A released desktop shelf remains rooted after repeated mode switches.");
        Require(snapshots[^1].Gdi <= snapshots[0].Gdi + 2 && snapshots[^1].Handles <= snapshots[0].Handles + 16,
            "Native resources grew after warmed mode-switch cycles.");
        host.Dispose(); host.Dispose();
        Require(!DesktopNative.IsWindow(notification), "Disposal retained the native notification window.");
        Console.WriteLine($"PASS: {cycles} desktop/preview cycles release shelves, hooks, timers and notification HWND; finite native resource checks remain bounded.");

        object? HostField(string name) => typeof(WindowsDesktopHost)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host);
    }
}
