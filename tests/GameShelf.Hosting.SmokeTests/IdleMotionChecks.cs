using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using GameShelf.App.Hosting;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    private static void CheckIdleMotionDecisions()
    {
        var monitor = new Rect(-1920, 0, 1920, 1080);
        var dock = new Rect(-1500, 832, 1000, 200);
        var maximized = new Rect(-1928, -8, 1936, 1048);
        bool Matters(Rect window, Rect? target, bool occluded) =>
            FullscreenActivityMonitor.MovedWindowMatters(window, monitor, target, occluded);
        Require(Matters(monitor, null, false) && Matters(monitor, dock, true), "A fullscreen move was ignored.");
        Require(!Matters(maximized, null, false), "Untracked maximize moves must stay ignored.");
        Require(Matters(maximized, dock, false), "A window moving over the Dock was ignored.");
        Require(!Matters(maximized, dock, true), "Another window over an already hidden Dock needs no sweep.");
        Require(!Matters(new Rect(-1500, 832, 900, 200), dock, false), "A partial cover was treated as hiding the Dock.");

        using var state = new SessionDisplayState(); // Unregistered: messages are fed directly.
        var buffer = Marshal.AllocHGlobal(24);
        try
        {
            Require(!state.IsUnseen && state.Process(0x02B1, 7, 0) && state.IsUnseen, "Session lock was missed.");
            Require(!state.Process(0x02B1, 7, 0) && state.Process(0x02B1, 8, 0) && !state.IsUnseen, "Unlock was missed.");
            Require(state.Process(0x0218, 0x8013, Display(0)) && state.IsUnseen, "Display off was missed.");
            Require(state.Process(0x0218, 0x8013, Display(2)) && !state.IsUnseen, "A dimmed display is still visible.");
            Require(state.Process(0x0218, 0x8013, Display(0)) && state.Process(0x0218, 7, 0) && !state.IsUnseen,
                "User resume left the display marked off.");
            Require(state.Process(0x0218, 0x8013, Display(0)) && state.Process(0x02B1, 7, 0) && state.Process(0x02B1, 8, 0)
                && !state.IsUnseen, "Unlock left the display marked off.");
            Require(!state.Process(0x0218, 0x8013, Display(0, Guid.NewGuid())) && !state.IsUnseen
                && !state.Process(0x0218, 0x8013, 0), "An unrelated power setting was treated as the display state.");
        }
        finally { Marshal.FreeHGlobal(buffer); }
        Console.WriteLine("PASS: Dock occlusion event filter and session/display decisions.");

        nint Display(int value, Guid? setting = null)
        {
            Marshal.StructureToPtr(setting ?? SessionDisplayState.ConsoleDisplayState, buffer, false);
            Marshal.WriteInt32(buffer, 16, 4);
            Marshal.WriteInt32(buffer, 20, value);
            return buffer;
        }
    }

    private static Window OccluderFixture() => new()
    {
        Style = null, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false,
        ShowInTaskbar = false, Topmost = true, Width = 320, Height = 160, Background = Brushes.Black,
        Title = "Owned secondary occluder fixture"
    };

    private static void Cover(nint window, Rect area) =>
        Require(DesktopNative.SetWindowPos(window, 0, (int)area.Left, (int)area.Top, (int)area.Width, (int)area.Height,
            DesktopNative.PositionFlags), "Could not place the occluder fixture without activation.");

    private static async Task CheckBackgroundOcclusionAsync(DesktopMonitor monitor)
    {
        var changes = 0;
        using var observer = new FullscreenActivityMonitor(monitor, _ => { }, ignoredProcess: 0);
        observer.OcclusionChanged = () => changes++;
        // Reaches into any taskbar, which maximized windows leave uncovered.
        var target = new Rect(monitor.Bounds.Left + 200, monitor.Bounds.Bottom - 120, 320, 120);
        observer.TrackOcclusion(target);
        if (observer.IsOccluded)
        {
            Console.WriteLine("SKIP: another window already hides the occlusion test area.");
            return;
        }
        var fixture = OccluderFixture();
        var handle = new WindowInteropHelper(fixture).EnsureHandle();
        var cover = new Rect(target.Left - 20, target.Top - 20, target.Width + 40, target.Height + 20);
        try
        {
            Cover(handle, cover);
            fixture.Show(); Cover(handle, cover);
            await UntilAsync(() => observer.IsOccluded, 3000);
            Require(!observer.IsPaused && changes == 1, "Occlusion changed the fullscreen pause or reported twice.");
            fixture.Hide();
            await UntilAsync(() => !observer.IsOccluded, 3000);
            fixture.Show();
            await UntilAsync(() => observer.IsOccluded, 3000);
            Cover(handle, new Rect(cover.Left + 600, cover.Top, cover.Width, cover.Height));
            await UntilAsync(() => !observer.IsOccluded, 3000);
            Cover(handle, cover);
            await UntilAsync(() => observer.IsOccluded, 3000);

            var style = DesktopNative.GetExStyle(handle);
            DesktopNative.SetExStyle(handle, style | DesktopNative.WsExTransparent);
            observer.CheckNow();
            Require(!observer.IsOccluded, "A click-through window was treated as hiding the Dock.");
            DesktopNative.SetExStyle(handle, style);
            observer.CheckNow();
            Require(observer.IsOccluded, "The restored window no longer counts.");
            var region = DesktopNative.CreateRectRgn(0, 0, 10, 10);
            Require(DesktopNative.SetWindowRgn(handle, region, true) != 0, "Could not shape the occluder fixture.");
            observer.CheckNow();
            Require(!observer.IsOccluded, "A shaped window was treated as hiding the Dock.");
            DesktopNative.SetWindowRgn(handle, 0, true);
            observer.CheckNow();
            Require(observer.IsOccluded, "The unshaped window no longer counts.");

            observer.TrackOcclusion(target, handle);
            Require(!observer.IsOccluded, "A window at or below the desktop counted as hiding it.");
            observer.TrackOcclusion(target);
            Require(observer.IsOccluded, "Occlusion was not restored.");
            fixture.Close();
            await UntilAsync(() => !observer.IsOccluded, 3000);
            observer.TrackOcclusion(null);
            Require(!observer.IsOccluded, "Stopping tracking retained occlusion.");
            Console.WriteLine($"PASS: nonactivating occlusion show/hide/move/shape/destroy on {monitor.DeviceName}.");
        }
        finally { fixture.Close(); }
    }

    private static async Task CheckBackgroundIdleMotionHostAsync(DesktopMonitor monitor)
    {
        var games = await new DemoGameLibrarySource().ScanAsync();
        var idle = DockIdleAnimationKind.None;
        var built = 0;
        DockView? view = null;
        using var host = new WindowsDesktopHost(() =>
        {
            built++;
            view = new DockView { IsHitTestVisible = false, DockWidthPercent = 25, IdleAnimation = idle };
            view.SetGames(games);
            return view;
        }) { ActivityIgnoredProcess = 0 };
        await host.SetModeAsync(DesktopHostMode.Desktop, monitor.DeviceName);
        Require(host.Mode == DesktopHostMode.Desktop, host.Status);
        Require(Target() is null && !Paused(), "A Dock without idle animation was watched for occlusion.");
        var presence = typeof(WindowsDesktopHost).GetField("_presence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
        foreach (var registration in new[] { "_sessionWindow", "_power" })
            Require((nint)typeof(SessionDisplayState).GetField(registration, BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(presence)! != 0, $"Windows refused the {registration} notification registration.");

        view!.IdleAnimation = DockIdleAnimationKind.Liquid;
        view.CommitAnimationPreviewBaseline(); // How applied settings reach the live Dock.
        var child = (DesktopShelfWindow)Window.GetWindow(view)!;
        Require(DesktopNative.GetWindowRect(child.Handle, out var bounds) && Target() == bounds.ToRect(),
            "Enabling idle animation did not watch the Dock rectangle.");

        // Sent only to our own notification window: the session is not locked.
        SendMessage(host.NotificationHandle, 0x02B1, 7, 0);
        Require(Paused(), "A locked session left idle motion running.");
        if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
        {
            var message = view.PreviewIdleAnimation(new() { DockIdleAnimation = DockIdleAnimationKind.Liquid });
            Require(message.EndsWith("plays when the Dock is visible.", StringComparison.Ordinal),
                "A preview of paused idle motion misreported when it plays: " + message);
            view.CommitAnimationPreviewBaseline();
        }
        idle = DockIdleAnimationKind.Liquid;
        var previous = view;
        SendMessage(host.NotificationHandle, DesktopNative.RegisterWindowMessage("TaskbarCreated"), 0, 0);
        await UntilAsync(() => built == 2 && host.Mode == DesktopHostMode.Desktop && !ReferenceEquals(view, previous)
            && Paused(), 8000);
        SendMessage(host.NotificationHandle, 0x02B1, 8, 0);
        Require(Paused() == Activity().IsOccluded, "Unlock did not restore the window-based state.");

        if (Activity().IsOccluded)
            Console.WriteLine($"SKIP: another window already hides the Dock ({Occluder()}); end-to-end occlusion not exercised.");
        else
        {
            child = (DesktopShelfWindow)Window.GetWindow(view!)!;
            DesktopNative.GetWindowRect(child.Handle, out bounds);
            var fixture = OccluderFixture();
            var handle = new WindowInteropHelper(fixture).EnsureHandle();
            try
            {
                Cover(handle, bounds.ToRect());
                fixture.Show(); Cover(handle, bounds.ToRect());
                await UntilAsync(Paused, 3000);
                Require(DesktopNative.IsWindowVisible(child.Handle) && !host.IsSuspended, "Occlusion hid or suspended the Dock.");
                fixture.Hide();
                await UntilAsync(() => !Paused(), 3000);
            }
            finally { fixture.Close(); }
        }

        view!.IdleAnimation = DockIdleAnimationKind.None;
        view.CommitAnimationPreviewBaseline();
        Require(Target() is null && !Paused(), "Disabling idle animation kept watching the Dock.");
        await host.SetModeAsync(DesktopHostMode.Preview);
        host.Dispose();
        Console.WriteLine($"PASS: Dock idle motion follows lock, occlusion, settings and reattachment on {monitor.DeviceName}.");

        string Occluder()
        {
            var window = (nint)typeof(FullscreenActivityMonitor)
                .GetField("_occluder", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Activity())!;
            DesktopNative.GetWindowRect(window, out var area);
            return $"class {DesktopNative.ClassName(window)}, exstyle 0x{DesktopNative.GetExStyle(window):X}, bounds {area.ToRect()}, Dock {Target()}";
        }
        FullscreenActivityMonitor Activity() => (FullscreenActivityMonitor)typeof(WindowsDesktopHost)
            .GetField("_activity", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
        Rect? Target() => (Rect?)typeof(FullscreenActivityMonitor)
            .GetField("_occlusionTarget", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Activity());
        bool Paused() => view is not null && (bool)typeof(DockView)
            .GetField("_idleMotionPaused", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
    }
}
