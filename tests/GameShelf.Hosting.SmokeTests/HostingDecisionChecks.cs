using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using GameShelf.App.Hosting;
using GameShelf.App.Views;
using Action = GameShelf.App.Hosting.WindowsDesktopHost.SettingChangeAction;
using MonitorState = GameShelf.App.Hosting.WindowsDesktopHost.MonitorState;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    private static void CheckHostingDecisions()
    {
        var primary = new DesktopMonitor("A", new(0, 0, 2560, 1440), new(0, 0, 2560, 1392), true);
        var second = new DesktopMonitor("B", new(-1920, 0, 1920, 1080), new(-1920, 0, 1920, 1032), false);
        MonitorState[] built = [new(primary, 1), new(second, 1)];
        Action Classify(MonitorState[] current, long parameter = 0, bool lost = false) =>
            WindowsDesktopHost.ClassifySettingChange(built, current, lost, parameter);

        // Equal but separately allocated snapshots, as a real broadcast produces.
        MonitorState[] same = [new(primary with { }, 1), new(second with { }, 1)];
        foreach (var parameter in new long[] { 0, 0x0057 /* SPI_SETCLIENTAREAANIMATION */, 0x1043 /* high contrast */, 0x001F })
            Require(Classify(same, parameter) == Action.None, $"Unrelated setting 0x{parameter:X} touched the desktop.");
        foreach (var parameter in new long[] { 0x000D, 0x0014, 0x0018, 0x0022, 0x002A, 0x002E, 0x002F, 0x0058 })
            Require(Classify(same, parameter) == Action.RefreshIcons, $"Icon-affecting setting 0x{parameter:X} was dropped.");
        MonitorState[][] changed =
        [
            [built[0]],
            [built[0], new(second with { WorkArea = new(-1920, 0, 1920, 1080) }, 1)],
            [built[0], new(second with { Bounds = new(2560, 0, 1920, 1080) }, 1)],
            [built[0], new(second, 1.25)], // Scale change with an auto-hidden taskbar.
            [new(primary with { IsPrimary = false }, 1), new(second with { IsPrimary = true }, 1)],
            []
        ];
        foreach (var current in changed)
            Require(Classify(current) == Action.Rebuild, "A changed monitor topology did not rebuild.");
        Require(Classify(same, lost: true) == Action.Rebuild, "A lost surface did not rebuild.");
        Require(WindowsDesktopHost.ClassifySettingChange(null, same, false, 0) == Action.Rebuild,
            "An unknown attachment topology did not rebuild.");

        // Space under the Dock: none by default, scaled by DPI, and never pushes the Dock off the work area.
        var work = second.WorkArea;
        Require(ShelfPlacement.DockBottom(work, 280, 0, 1.5) == 1032 && ShelfPlacement.DockBottom(work, 280, 56, 1) == 976
            && ShelfPlacement.DockBottom(work, 280, 56, 1.5) == 948 && ShelfPlacement.DockBottom(work, 900, 200, 1) == 900
            && ShelfPlacement.DockBottom(work, 2000, 200, 1) == 1032, "The space under the Dock was placed wrongly.");

        foreach (var eventId in new uint[] { 0x0003, 0x0016, 0x0017, 0x8000, 0x8001, 0x8002, 0x8003, 0x800B, 0x8017, 0x8018 })
        {
            Require(FullscreenActivityMonitor.CanChangeState(eventId, paused: true), $"Paused event 0x{eventId:X} was ignored.");
            Require(FullscreenActivityMonitor.CanChangeState(eventId, paused: false)
                == eventId is not (0x0016 or 0x8001 or 0x8003 or 0x8017), $"Unpaused event 0x{eventId:X} was misclassified.");
        }
        Console.WriteLine("PASS: setting-change topology decisions and fullscreen event filter.");
    }

    private static async Task CheckBackgroundEventFilterAsync(DesktopMonitor monitor)
    {
        using var observer = new FullscreenActivityMonitor(monitor, _ => { }, ignoredProcess: 0);
        Require(!observer.IsPaused, "The selected display already has a fullscreen application.");
        var fixture = new Window { Title = "Owned event filter fixture", ShowActivated = false, ShowInTaskbar = false };
        var handle = new WindowInteropHelper(fixture).EnsureHandle();
        var changed = typeof(FullscreenActivityMonitor).GetMethod("WindowChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
        try
        {
            await UntilAsync(() => !observer.HasPendingCheck, 3000);
            // Invoked synchronously: no other window event can be dispatched between call and assertion.
            foreach (var eventId in new uint[] { 0x0016, 0x8001, 0x8003, 0x8017 })
            {
                changed.Invoke(observer, [(nint)0, eventId, handle, 0, 0, 0u, 0u]);
                Require(!observer.HasPendingCheck, $"Removal event 0x{eventId:X} scheduled a sweep while not paused.");
            }
            changed.Invoke(observer, [(nint)0, 0x8002u, handle, 0, 0, 0u, 0u]);
            Require(observer.HasPendingCheck, "A show event did not schedule a sweep.");
            Console.WriteLine("PASS: unpaused removal events schedule no window sweep.");
        }
        finally { fixture.Close(); }
    }

    private static async Task CheckBackgroundSettingChangesAsync(DesktopMonitor monitor)
    {
        var games = await new GameShelf.Core.Catalog.DemoGameLibrarySource().ScanAsync();
        var built = 0;
        var reads = 0;
        var failRead = 0;
        using var host = new WindowsDesktopHost(() =>
        {
            built++;
            var shelf = new ShelfView { IsHitTestVisible = false }; shelf.SetGames(games); return shelf;
        }, ExplorerDesktopSurface.Find, surface => ++reads == failRead
            ? Task.FromException<Rect[]>(new InvalidOperationException("Owned transient icon-query failure"))
            : Task.Run(surface.ReadIconBounds));
        await host.SetModeAsync(DesktopHostMode.Desktop, monitor.DeviceName);
        Require(host.Mode == DesktopHostMode.Desktop, host.Status);
        await Task.Delay(600);
        var baseline = built;

        // Sent only to our own notification window: nothing is broadcast and no setting changes.
        // Real Explorer events may also refresh icons, so these assertions are about rebuilds.
        Send(0);
        Require(!Flag("_rebuild"), "An unrelated setting change requested a rebuild.");
        await Task.Delay(600);
        Require(built == baseline, "An unrelated setting change rebuilt the desktop.");

        var before = reads;
        Send(0x002E);
        await UntilAsync(() => reads > before && !Flag("_refreshing"), 5000);
        Require(built == baseline, "An icon setting change rebuilt the desktop.");

        failRead = reads + 1;
        Send(0x002E);
        await UntilAsync(() => built > baseline && host.Mode == DesktopHostMode.Desktop && !Flag("_refreshing"), 8000);
        baseline = built;

        MakeTopologyStale();
        Send(0);
        await UntilAsync(() => built == baseline + 1 && host.Mode == DesktopHostMode.Desktop && !Flag("_refreshing"), 8000);
        baseline = built;

        host.SetManualPause(true);
        MakeTopologyStale();
        Send(0);
        await Task.Delay(600);
        Require(built == baseline && Flag("_rebuild"), "A change while suspended was applied early or lost.");
        host.SetManualPause(false);
        await UntilAsync(() => built == baseline + 1 && host.Mode == DesktopHostMode.Desktop && !Flag("_refreshing"), 8000);
        Console.WriteLine($"PASS: setting changes rebuild only on topology change, including while suspended, on {monitor.DeviceName}.");

        void Send(nint parameter) => SendMessage(host.NotificationHandle, 0x001A, parameter, 0);
        bool Flag(string name) => (bool)Field(name).GetValue(host)!;
        void MakeTopologyStale()
        {
            var topology = (MonitorState[])Field("_builtTopology").GetValue(host)!;
            Field("_builtTopology").SetValue(host, topology.Select(state => state with { Scale = -1 }).ToArray());
        }
        static FieldInfo Field(string name) => typeof(WindowsDesktopHost).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    }
}
