using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint colorKey, byte alpha, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
    private static extern nint CreatePlainWindow(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll", EntryPoint = "ShowWindow")] private static extern bool ShowPlainWindow(nint window, int command);

    private static void CheckOverlapDecisions()
    {
        var target = new Rect(-1500, 832, 1000, 200);
        bool Over(double x, double y, double width, double height) =>
            FullscreenActivityMonitor.Overlaps(new Rect(x, y, width, height), target);
        Require(Over(-1500, 824, 300, 16) && Over(-1900, 700, 408, 400), "An 8 px overlap was missed.");
        Require(!Over(-1500, 732, 300, 100) && !Over(-1500, 732, 300, 107) && !Over(-1900, 832, 407, 200),
            "A touching or barely overlapping neighbour counted.");
        Require(!FullscreenActivityMonitor.Overlaps(Rect.Empty, target) && !FullscreenActivityMonitor.Overlaps(target, Rect.Empty),
            "An empty rectangle overlapped.");
        Require(FullscreenActivityMonitor.Overlaps(new Rect(0, 0, 3, 3), new Rect(0, 0, 6, 6))
            && !FullscreenActivityMonitor.Overlaps(new Rect(0, 0, 2, 6), new Rect(0, 0, 6, 6)),
            "A tiny target did not reduce the threshold to half its size.");

        Require(!FullscreenActivityMonitor.IsOverlayStyle(0)
            && !FullscreenActivityMonitor.IsOverlayStyle(DesktopNative.WsExLayered)
            && !FullscreenActivityMonitor.IsOverlayStyle(DesktopNative.WsExToolWindow | DesktopNative.WsExNoActivate),
            "An ordinary window was treated as an overlay.");
        Require(FullscreenActivityMonitor.IsOverlayStyle(DesktopNative.WsExTransparent)
            && FullscreenActivityMonitor.IsOverlayStyle(DesktopNative.WsExLayered | DesktopNative.WsExToolWindow)
            && FullscreenActivityMonitor.IsOverlayStyle(DesktopNative.WsExLayered | DesktopNative.WsExNoActivate),
            "An overlay window counted.");
        Require(FullscreenActivityMonitor.IsFullyTransparent(true, 0, DesktopNative.LwaAlpha)
            && !FullscreenActivityMonitor.IsFullyTransparent(true, 1, DesktopNative.LwaAlpha)
            && !FullscreenActivityMonitor.IsFullyTransparent(true, 0, 1)
            && !FullscreenActivityMonitor.IsFullyTransparent(false, 0, DesktopNative.LwaAlpha),
            "Layered alpha was misread.");
        var frame = new Rect(108, 100, 384, 292);
        var outer = new Rect(100, 100, 400, 300);
        Require(FullscreenActivityMonitor.ShapedBounds(frame, outer, new Rect(0, 0, 50, 40)) == new Rect(108, 100, 42, 40)
            && FullscreenActivityMonitor.ShapedBounds(frame, outer, new Rect(0, 0, 0, 0)).IsEmpty
            && FullscreenActivityMonitor.ShapedBounds(frame, outer, new Rect(0, 0, 4, 4)).IsEmpty,
            "A window region was not applied relative to the outer rectangle.");

        var over = new Rect(-1400, 700, 300, 200);
        Require(FullscreenActivityMonitor.MovedWindowMayOverlap(over, target, false)
            && !FullscreenActivityMonitor.MovedWindowMayOverlap(over, target, true)
            && !FullscreenActivityMonitor.MovedWindowMayOverlap(over, null, false)
            && !FullscreenActivityMonitor.MovedWindowMayOverlap(new Rect(-1400, 0, 300, 200), target, false),
            "The overlap move filter would miss an arrival or rescan needlessly.");
        bool Transient(long style, string name = "Notepad") => FullscreenActivityMonitor.IsTransientWindow(style, name);
        Require(!Transient(0) && !Transient(DesktopNative.WsExLayered) && !Transient(0, "CabinetWClass")
            && !Transient(0, "ApplicationFrameWindow")
            && !Transient(DesktopNative.WsExToolWindow | DesktopNative.WsExAppWindow)
            && !Transient(DesktopNative.WsExNoActivate | DesktopNative.WsExAppWindow),
            "An ordinary application window was treated as transient.");
        Require(Transient(DesktopNative.WsExToolWindow) && Transient(DesktopNative.WsExNoActivate)
            && Transient(0, "#32768") && Transient(0, "tooltips_class32") && Transient(0, "Windows.UI.Core.CoreWindow")
            && Transient(DesktopNative.WsExAppWindow, "XamlExplorerHostIslandWindow"),
            "A transient shell or popup window counted.");

        double? Delay(bool hidden, bool overlapped, bool menu = false) =>
            WindowsDesktopHost.PendingAutoHideDelay(hidden, overlapped, menu)?.TotalMilliseconds;
        Require(Delay(false, true) == 150 && Delay(true, false) == 400 && Delay(true, false, menu: true) == 400,
            "Auto-hide used the wrong delay.");
        Require(Delay(false, false) is null && Delay(true, true) is null && Delay(false, true, menu: true) is null,
            "Auto-hide scheduled a change that is not wanted.");
        Console.WriteLine("PASS: Dock overlap thresholds, window styles, transient windows, delays, regions and move filter.");
    }

    /// <summary>Monitor-sized overlays (a taskbar replacement's bar, for example) must not count as a fullscreen program.</summary>
    private static void CheckFullscreenOverlays()
    {
        // A made-up monitor far outside every display: nothing appears on screen and the user's windows cannot interfere.
        var bounds = new Rect(-20000, -20000, 640, 360);
        var monitor = new DesktopMonitor("Offscreen fixture", bounds, bounds, false);
        const long tool = DesktopNative.WsExToolWindow, inactive = DesktopNative.WsExNoActivate,
            layered = DesktopNative.WsExLayered, through = DesktopNative.WsExTransparent;
        var program = CreatePlainWindow(0, "STATIC", "Owned offscreen program fixture", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
        var overlay = CreatePlainWindow(0x8, "STATIC", "Owned offscreen overlay fixture", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
        using var observer = new FullscreenActivityMonitor(monitor, _ => { }, ignoredProcess: 0);
        try
        {
            Require(program != 0 && overlay != 0, "Could not create the fullscreen overlay fixtures.");
            Require(!observer.IsPaused, "Something already covers the offscreen fixture area.");
            Cover(overlay, bounds);
            ShowPlainWindow(overlay, 4); // SW_SHOWNOACTIVATE
            var style = DesktopNative.GetExStyle(overlay);
            bool Pauses(long added)
            {
                DesktopNative.SetExStyle(overlay, style | added);
                if ((added & layered) != 0)
                    Require(SetLayeredWindowAttributes(overlay, 0, 255, DesktopNative.LwaAlpha), "Could not set fixture alpha.");
                observer.CheckNow();
                var paused = observer.IsPaused;
                DesktopNative.SetExStyle(overlay, style);
                return paused;
            }
            Require(Pauses(0) && Pauses(layered), "An ordinary fullscreen window no longer pauses.");
            Require(!Pauses(layered | through | tool | inactive), "A click-through bar the size of the monitor paused the desktop.");
            Require(!Pauses(layered | tool) && !Pauses(layered | inactive), "A monitor-sized layered overlay paused the desktop.");

            // A fullscreen program under the overlay is still found.
            Cover(program, bounds);
            ShowPlainWindow(program, 4);
            Require(Pauses(layered | through | tool | inactive), "An overlay hid the fullscreen program below it.");
        }
        finally
        {
            if (overlay != 0) DestroyWindow(overlay);
            if (program != 0) DestroyWindow(program);
        }
        Console.WriteLine("PASS: monitor-sized overlays do not pause; fullscreen windows with or without one above still do.");
    }

    private static async Task CheckBackgroundOverlapAsync(DesktopMonitor monitor)
    {
        var changes = 0;
        var observer = new FullscreenActivityMonitor(monitor, _ => { }, ignoredProcess: 0);
        observer.OverlapChanged = () => changes++;
        var target = new Rect(monitor.Bounds.Left + 200, monitor.Bounds.Bottom - 120, 320, 120);
        // A hidden topmost window stands in for the desktop root, so the user's ordinary windows,
        // which all sit below it, cannot satisfy or block these checks.
        var floorWindow = OccluderFixture();
        var floor = new WindowInteropHelper(floorWindow).EnsureHandle();
        Require(DesktopNative.SetWindowPos(floor, -1, 0, 0, 0, 0, 0x0013), "Could not place the floor fixture.");
        observer.TrackOverlap(target, floor);
        if (observer.IsOverlapped)
        {
            observer.Dispose();
            floorWindow.Close();
            Console.WriteLine("SKIP: a topmost window already overlaps the overlap test area.");
            return;
        }
        var fixture = OccluderFixture();
        var second = OccluderFixture();
        var handle = new WindowInteropHelper(fixture).EnsureHandle();
        var other = new WindowInteropHelper(second).EnsureHandle();
        // Reaches 60 px into the target's top edge, leaving most of it uncovered.
        var partial = new Rect(target.Left + 40, target.Top - 100, 200, 160);
        var clear = new Rect(partial.Left, target.Top - 164, partial.Width, partial.Height);
        try
        {
            observer.TrackOcclusion(target, floor);
            Cover(handle, partial);
            fixture.Show(); Cover(handle, partial);
            await UntilAsync(() => observer.IsOverlapped, 3000);
            Require(changes == 1 && !observer.IsOccluded && !observer.IsPaused,
                "A partial overlap reported twice, occluded or paused.");
            Cover(handle, clear);
            await UntilAsync(() => !observer.IsOverlapped, 3000);
            Cover(handle, partial);
            await UntilAsync(() => observer.IsOverlapped, 3000);
            fixture.Hide();
            await UntilAsync(() => !observer.IsOverlapped, 3000);
            fixture.Show();
            await UntilAsync(() => observer.IsOverlapped, 3000);
            Require(changes == 5, $"Show/hide/move reported {changes} overlap changes instead of 5.");

            // WPF strips WS_EX_LAYERED from its own windows, so a plain topmost popup carries the style cases.
            fixture.Hide();
            var plain = CreatePlainWindow(0x8, "STATIC", "Owned secondary overlay fixture", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
            Require(plain != 0, "Could not create the overlay fixture.");
            try
            {
                Cover(plain, partial);
                ShowPlainWindow(plain, 4); // SW_SHOWNOACTIVATE
                var style = DesktopNative.GetExStyle(plain);
                bool Counts(long added, byte? alpha = null)
                {
                    DesktopNative.SetExStyle(plain, style | added);
                    if (alpha is { } value)
                        Require(SetLayeredWindowAttributes(plain, 0, value, DesktopNative.LwaAlpha), "Could not set fixture alpha.");
                    observer.CheckNow();
                    var result = observer.IsOverlapped;
                    DesktopNative.SetExStyle(plain, style);
                    return result;
                }
                Require(Counts(0), "A plain window was ignored.");
                Require(!Counts(DesktopNative.WsExTransparent), "A click-through window overlapped.");
                Require(Counts(DesktopNative.WsExLayered, 255), "An ordinary layered window was ignored.");
                Require(!Counts(DesktopNative.WsExLayered, 0), "A fully transparent window overlapped.");
                Require(!Counts(DesktopNative.WsExLayered | DesktopNative.WsExToolWindow, 255)
                    && !Counts(DesktopNative.WsExLayered | DesktopNative.WsExNoActivate, 255), "A layered overlay overlapped.");
            }
            finally { DestroyWindow(plain); }
            fixture.Show(); Cover(handle, partial);

            DesktopNative.SetWindowRgn(handle, DesktopNative.CreateRectRgn(0, 0, 200, 60), true);
            observer.CheckNow();
            Require(!observer.IsOverlapped, "A region outside the target overlapped.");
            DesktopNative.SetWindowRgn(handle, DesktopNative.CreateRectRgn(0, 80, 200, 160), true);
            observer.CheckNow();
            Require(observer.IsOverlapped, "A region reaching the target was ignored.");
            DesktopNative.SetWindowRgn(handle, 0, true);

            // Edge contact and a sliver stay clear; 8 px counts.
            var bottom = target.Top - partial.Height;
            foreach (var (depth, counts) in new[] { (0, false), (4, false), (8, true) })
            {
                Cover(handle, new Rect(partial.Left, bottom + depth, partial.Width, partial.Height));
                observer.CheckNow();
                Require(observer.IsOverlapped == counts, $"A {depth} px intrusion was judged wrongly.");
            }
            Cover(handle, partial);

            // Each tracker keeps its own target and desktop root.
            observer.TrackOverlap(target, handle);
            observer.TrackOcclusion(null);
            observer.CheckNow();
            Require(!observer.IsOverlapped, "A window at or below the desktop overlapped, or occlusion replaced that root.");
            observer.TrackOverlap(target, floor);
            observer.TrackOcclusion(target, handle);
            observer.CheckNow();
            Require(observer.IsOverlapped, "The occlusion desktop root replaced the overlap one.");

            Cover(other, partial);
            second.Show(); Cover(other, partial);
            await UntilAsync(() => !observer.HasPendingCheck, 3000);
            var tracked = (nint)typeof(FullscreenActivityMonitor)
                .GetField("_overlapper", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(observer)!;
            Require(tracked == handle || tracked == other, "The overlapping window was not remembered.");
            typeof(FullscreenActivityMonitor)
                .GetMethod("WindowChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(observer, new object[] { (nint)0, 0x800Bu, tracked == handle ? other : handle, 0, 0, 0u, 0u });
            Require(!observer.HasPendingCheck, "An unrelated move rescanned while already overlapped.");
            var before = changes;
            var (leaving, staying) = tracked == handle ? (handle, other) : (other, handle);
            Cover(leaving, clear);
            await UntilAsync(() => (nint)typeof(FullscreenActivityMonitor)
                .GetField("_overlapper", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(observer)! == staying, 3000);
            Require(observer.IsOverlapped && changes == before, "Handing overlap to another window reported a change.");

            fixture.Close();
            second.Close();
            await UntilAsync(() => !observer.IsOverlapped, 3000);
            observer.TrackOverlap(null);
            Require(!observer.IsOverlapped, "Stopping tracking retained overlap.");
            before = changes;
            observer.Dispose();
            observer.TrackOverlap(target, floor);
            observer.CheckNow();
            Require(changes == before && !observer.IsOverlapped, "A disposed monitor still reported overlap.");
            Console.WriteLine($"PASS: nonactivating partial-overlap show/hide/move/style/shape/destroy on {monitor.DeviceName}.");
        }
        finally { observer.Dispose(); fixture.Close(); second.Close(); floorWindow.Close(); }
    }

    private static async Task CheckBackgroundAutoHideAsync(DesktopMonitor monitor)
    {
        var games = await new DemoGameLibrarySource().ScanAsync();
        var work = monitor.WorkArea;
        var over = new Rect(work.Left, work.Bottom - 300, work.Width, 300);
        var away = new Rect(work.Left, work.Top, 320, 160);
        // As above: a hidden topmost floor keeps the user's ordinary windows out of these checks.
        var floorWindow = OccluderFixture();
        var floor = new WindowInteropHelper(floorWindow).EnsureHandle();
        Require(DesktopNative.SetWindowPos(floor, -1, 0, 0, 0, 0, 0x0013), "Could not place the floor fixture.");
        var fixture = OccluderFixture();
        var handle = new WindowInteropHelper(fixture).EnsureHandle();
        var built = 0;
        DockView? view = null;
        using var host = new WindowsDesktopHost(() =>
        {
            built++;
            view = new DockView { IsHitTestVisible = false, DockWidthPercent = 25 };
            view.SetGames(games);
            return view;
        }) { ActivityIgnoredProcess = 0, OverlapRootForTesting = floor };
        try
        {
            Cover(handle, over); fixture.Show(); Cover(handle, over);
            await host.SetModeAsync(DesktopHostMode.Desktop, monitor.DeviceName);
            Require(host.Mode == DesktopHostMode.Desktop, host.Status);
            if (host.IsSuspended)
            {
                Console.WriteLine("SKIP: a fullscreen application already pauses the selected display.");
                return;
            }
            await Task.Delay(600);
            Require(!host.SmartAutoHide && !host.IsAutoHidden && Shown() && Target() is null,
                "Smart Auto-Hide acted or tracked while off.");

            var status = host.Status;
            host.SmartAutoHide = true;
            await UntilAsync(() => !Shown(), 8000);
            Require(host.IsAutoHidden && !host.IsSuspended && !view!.IsSuspended && host.Status == status,
                "Auto-hide suspended the host or changed its status.");

            Cover(handle, away);
            await Task.Delay(200);
            Require(!Shown(), "The Dock returned before the clear delay.");
            await UntilAsync(Settled, 8000);
            if (Activity().IsOverlapped)
            {
                Console.WriteLine("SKIP: another topmost window overlaps the Dock; the remaining auto-hide checks were not run.");
                return;
            }
            Require(!host.IsAutoHidden, "A returned Dock still reported auto-hidden.");

            Cover(handle, over); Activity().CheckNow();
            Require(Timer().IsEnabled, "An overlap did not start the hide delay.");
            Cover(handle, away); Activity().CheckNow();
            Require(!Timer().IsEnabled, "Clearing did not cancel the pending hide.");
            await Task.Delay(500);
            Require(Settled() && !host.IsAutoHidden, "A brief overlap hid the Dock.");

            // Manual pause over an auto-hidden Dock: leaving it while still overlapped must not flash.
            Cover(handle, over);
            await UntilAsync(() => !Shown(), 8000);
            var shows = 0;
            var child = Child();
            child.IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) shows++; };
            host.SetManualPause(true);
            Require(host.IsSuspended, "Manual pause did not suspend.");
            host.SetManualPause(false);
            Require(!host.IsSuspended && host.IsAutoHidden && !Shown(), "Unpausing under a window showed the Dock.");
            await Task.Delay(600);
            Require(!Shown() && shows == 0, "Unpausing under a window flashed the Dock.");
            // Overlap ending during a pause must not show it.
            host.SetManualPause(true);
            Cover(handle, away);
            await Task.Delay(800);
            Require(!host.IsAutoHidden && host.IsSuspended && !Shown() && shows == 0, "Clearing while paused showed the Dock.");
            host.SetManualPause(false);
            if (SystemParameters.ClientAreaAnimation)
                Require(view!.VisibilityAnimationState == DockVisibilityAnimationState.AnimatingAppear,
                    "Unpausing a cleared Dock snapped it visible without the Appearance animation.");
            else Console.WriteLine("SKIP: Windows animations are off; the Appearance after a pause was not observed.");
            await UntilAsync(Settled, 8000);
            // Overlap arriving during a pause.
            host.SetManualPause(true);
            await UntilAsync(() => !Shown(), 8000);
            Cover(handle, over);
            await Task.Delay(500);
            shows = 0;
            host.SetManualPause(false);
            await Task.Delay(600);
            Require(host.IsAutoHidden && !Shown() && shows == 0, "An overlap arriving while paused did not keep the Dock hidden.");
            Cover(handle, away);
            await UntilAsync(Settled, 8000);

            // Fullscreen pause, then back to a window that still overlaps.
            Cover(handle, monitor.Bounds);
            await UntilAsync(() => host.IsSuspended && !Shown(), 8000);
            await Task.Delay(500);
            shows = 0;
            Cover(handle, over);
            await UntilAsync(() => !host.IsSuspended, 3000);
            await Task.Delay(600);
            Require(host.IsAutoHidden && !Shown() && shows == 0, "Leaving fullscreen under a window showed the Dock.");
            Cover(handle, away);
            await UntilAsync(Settled, 8000);

            view!.ActionsOpenForTesting = true;
            Cover(handle, over);
            await Task.Delay(700);
            Require(!host.IsAutoHidden && Shown(), "An open game menu did not hold the hide.");
            view.ActionsOpenForTesting = false;
            typeof(DockView).GetMethod("OnActionsClosed", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, null);
            await UntilAsync(() => !Shown(), 8000);

            host.SmartAutoHide = false;
            Require(Shown() && !host.IsAutoHidden && Target() is null, "Turning the setting off did not restore the Dock.");
            await UntilAsync(Settled, 8000);

            // A rebuild under an open window attaches hidden.
            host.SmartAutoHide = true;
            await UntilAsync(() => !Shown(), 8000);
            var previous = view;
            SendMessage(host.NotificationHandle, DesktopNative.RegisterWindowMessage("TaskbarCreated"), 0, 0);
            await UntilAsync(() => built == 2 && host.Mode == DesktopHostMode.Desktop && !ReferenceEquals(view, previous), 8000);
            child = Child();
            shows = 0;
            child.IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) shows++; };
            await Task.Delay(1500); // Past a recovery watchdog tick.
            Require(host.IsAutoHidden && !host.IsSuspended && !Shown() && !view!.IsLoaded && view.IsVisibilityFullyHidden
                && host.Mode == DesktopHostMode.Desktop, "Attaching under a window did not start hidden.");
            var wide = Target();
            Require(view!.RestingDockBounds is not null && wide is not null, "A never-shown Dock had no resting bounds.");
            view.SetGames([]);
            Require(Target() is null, "An emptied library kept the hidden Dock's tracked bounds.");
            view.SetGames(games);
            Require(Target() == wide && !Timer().IsEnabled, "A restored library was not tracked again.");
            host.SetManualPause(true);
            host.SetManualPause(false);
            await Task.Delay(300);
            Require(!Shown() && shows == 0, "A never-shown Dock painted a frame under a window.");
            Cover(handle, away);
            await UntilAsync(() => view.IsLoaded && Settled(), 8000);
            Require(!host.IsAutoHidden && host.Mode == DesktopHostMode.Desktop, "The first appearance did not complete.");

            DesktopNative.GetWindowThreadProcessId(DesktopNative.GetForegroundWindow(), out var foreground);
            Require(foreground != (uint)Environment.ProcessId, "Auto-hide checks took foreground focus.");

            Cover(handle, over); Activity().CheckNow();
            var timer = Timer();
            host.Dispose();
            Require(!timer.IsEnabled && !host.IsAutoHidden, "Disposal left auto-hide state behind.");
            Console.WriteLine($"PASS: Smart Auto-Hide delays, pause combinations, menu hold, hidden attach and setting changes on {monitor.DeviceName}.");
        }
        finally { fixture.Close(); floorWindow.Close(); }

        DesktopShelfWindow Child() => (DesktopShelfWindow)Window.GetWindow(view!)!;
        bool Shown() => DesktopNative.IsWindowVisible(Child().Handle);
        bool Settled() => Shown() && view!.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
            && AcceptsInput();
        // Not click-through, and the native region is not empty (2 = simple, 3 = complex).
        bool AcceptsInput() => (DesktopNative.GetExStyle(Child().Handle) & DesktopNative.WsExTransparent) == 0
            && DesktopNative.GetWindowRgnBox(Child().Handle, out _) is 2 or 3;
        object Field(object owner, string name) =>
            owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
        FullscreenActivityMonitor Activity() => (FullscreenActivityMonitor)Field(host, "_activity");
        DispatcherTimer Timer() => (DispatcherTimer)Field(host, "_autoHide");
        Rect? Target() => (Rect?)typeof(FullscreenActivityMonitor)
            .GetField("_overlapTarget", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Activity());
    }
}
