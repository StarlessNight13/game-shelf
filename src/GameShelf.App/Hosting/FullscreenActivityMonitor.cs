using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace GameShelf.App.Hosting;

/// <summary>Coalesced native window events; no recurring fullscreen polling.</summary>
internal sealed class FullscreenActivityMonitor : IDisposable
{
    private readonly DesktopMonitor _monitor;
    private readonly Action<bool> _changed;
    private readonly uint _ignoredProcess;
    private readonly DesktopNative.WinEventCallback _callback;
    private readonly List<nint> _hooks = [];
    private readonly DispatcherTimer _check;
    private GCHandle _callbackRoot;
    private bool _disposed;
    private Rect? _occlusionTarget;
    private nint _occlusionRoot;
    private nint _occluder;
    private Rect? _overlapTarget;
    private nint _overlapRoot;
    private nint _overlapper;
    private bool _reportedOverlap;

    internal FullscreenActivityMonitor(DesktopMonitor monitor, Action<bool> changed, uint? ignoredProcess = null)
    {
        _monitor = monitor; _changed = changed;
        _ignoredProcess = ignoredProcess ?? (uint)Environment.ProcessId;
        _callback = WindowChanged;
        _callbackRoot = GCHandle.Alloc(_callback);
        _check = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _check.Tick += (_, _) => { _check.Stop(); CheckNow(); };
        try
        {
            Hook(0x0003, 0x0003); // Foreground transitions, including exclusive-mode Alt+Tab.
            Hook(0x0016, 0x0017); // Minimize start/end.
            Hook(0x8000, 0x8003); // Top-level create/destroy/show/hide.
            Hook(0x800B, 0x800B); // Top-level geometry changes.
            Hook(0x8017, 0x8018); // Cloak/uncloak, including virtual desktops.
            CheckNow();
        }
        catch { Dispose(); throw; }
    }

    internal bool IsPaused { get; private set; }
    internal bool HasPendingCheck => _check.IsEnabled;
    internal bool IsOccluded => _occluder != 0;
    internal System.Action? OcclusionChanged { get; set; }

    /// <summary>
    /// Also reports whether one ordinary window hides <paramref name="target"/> (physical screen pixels);
    /// null stops tracking. Uses the existing hooks and sweep.
    /// </summary>
    internal void TrackOcclusion(Rect? target, nint desktopRoot = 0)
    {
        if (_disposed || _occlusionTarget == target && _occlusionRoot == desktopRoot) return;
        _occlusionTarget = target;
        _occlusionRoot = desktopRoot;
        if (target is null) { SetOccluder(0); return; }
        var (paused, occluder, _) = Sweep();
        // Pause transitions stay on the coalesced check; placement must not re-enter them.
        if (paused != IsPaused && !_check.IsEnabled) _check.Start();
        SetOccluder(occluder);
    }

    internal bool IsOverlapped => _overlapper != 0;
    internal System.Action? OverlapChanged { get; set; }

    /// <summary>
    /// Also reports whether any other program's window reaches into <paramref name="target"/> (physical
    /// screen pixels) above <paramref name="desktopRoot"/>; null stops tracking. Independent of
    /// <see cref="TrackOcclusion"/>. A changed result is reported before this returns.
    /// </summary>
    internal void TrackOverlap(Rect? target, nint desktopRoot = 0)
    {
        if (_disposed || _overlapTarget == target && _overlapRoot == desktopRoot) return;
        _overlapTarget = target;
        _overlapRoot = desktopRoot;
        if (target is null) _overlapper = 0;
        else
        {
            var (paused, _, overlapper) = Sweep();
            if (paused != IsPaused && !_check.IsEnabled) _check.Start();
            _overlapper = overlapper;
        }
        ReportOverlap();
    }

    private void ReportOverlap()
    {
        if (_disposed || _reportedOverlap == IsOverlapped) return;
        _reportedOverlap = IsOverlapped;
        OverlapChanged?.Invoke();
    }

    private void Hook(uint first, uint last)
    {
        var flags = _ignoredProcess == (uint)Environment.ProcessId ? 2u : 0u; // OUTOFCONTEXT | SKIPOWNPROCESS.
        var hook = DesktopNative.SetWinEventHook(first, last, 0, _callback, 0, 0, flags);
        if (hook == 0) throw new Win32Exception("Could not observe fullscreen window changes.");
        _hooks.Add(hook);
    }

    private void WindowChanged(nint hook, uint eventId, nint window, int objectId, int childId, uint thread, uint time)
    {
        // While occluded or overlapped, only that window can end it, including by disappearing.
        var tracked = window == _occluder || window == _overlapper;
        if (_disposed || window == 0 || !CanChangeState(eventId, IsPaused || tracked)) return;
        if (eventId >= 0x8000)
        {
            if (objectId != 0 || childId != 0 || eventId is not (0x8000 or 0x8001 or 0x8002 or 0x8003 or 0x800B or 0x8017 or 0x8018)) return;
            // Destroyed HWNDs cannot be inspected; one coalesced rescan removes them.
            if (!tracked && eventId != 0x8001 && DesktopNative.GetAncestor(window, 2) != window) return;
            if (!tracked && !IsPaused && eventId == 0x800B
                && DesktopNative.GetWindowRect(window, out var rect)
                && !MovedWindowMatters(rect.ToRect(), _monitor.Bounds, _occlusionTarget, IsOccluded)
                && !(MovedWindowMayOverlap(rect.ToRect(), _overlapTarget, IsOverlapped)
                    && !IsOverlayStyle(DesktopNative.GetExStyle(window)))) return;
        }
        if (!_check.IsEnabled) _check.Start();
    }

    // Destroy, hide, minimize-start and cloak only remove coverage, so they cannot start a pause.
    // Exclusive Direct3D is still picked up by the foreground transition.
    internal static bool CanChangeState(uint eventId, bool paused) =>
        paused || eventId is not (0x0016 or 0x8001 or 0x8003 or 0x8017);

    internal static bool MovedWindowMatters(Rect window, Rect monitor, Rect? occlusionTarget, bool occluded) =>
        CoversMonitor(window, monitor) || !occluded && occlusionTarget is { } target && CoversMonitor(window, target);

    internal static bool MovedWindowMayOverlap(Rect window, Rect? overlapTarget, bool overlapped) =>
        !overlapped && overlapTarget is { } target && Overlaps(window, target);

    /// <summary>Physical pixels both dimensions must share, so touching and snapped neighbours stay clear.</summary>
    internal const double MinimumOverlap = 8;

    internal static bool Overlaps(Rect window, Rect target)
    {
        if (window.IsEmpty || target.IsEmpty || target.Width <= 0 || target.Height <= 0) return false;
        var shared = Rect.Intersect(window, target);
        // A target under twice the threshold needs only half of itself covered.
        return !shared.IsEmpty
            && shared.Width >= Math.Min(MinimumOverlap, Math.Max(1, target.Width / 2))
            && shared.Height >= Math.Min(MinimumOverlap, Math.Max(1, target.Height / 2));
    }

    /// <summary>Click-through windows, and layered tool or non-activating windows, are overlays.</summary>
    internal static bool IsOverlayStyle(long exStyle) =>
        (exStyle & DesktopNative.WsExTransparent) != 0
        || (exStyle & DesktopNative.WsExLayered) != 0
            && (exStyle & (DesktopNative.WsExToolWindow | DesktopNative.WsExNoActivate)) != 0;

    /// <summary>
    /// Shell flyouts, menus, tooltips and helper popups near the taskbar come and go on their own and
    /// must not hide the Dock. Real UWP apps are framed by ApplicationFrameWindow, so they still count.
    /// </summary>
    internal static bool IsTransientWindow(long exStyle, string className) =>
        (exStyle & DesktopNative.WsExAppWindow) == 0
            && (exStyle & (DesktopNative.WsExToolWindow | DesktopNative.WsExNoActivate)) != 0
        || className is "#32768" or "tooltips_class32" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow";

    internal static bool IsFullyTransparent(bool attributesKnown, byte alpha, uint flags) =>
        attributesKnown && (flags & DesktopNative.LwaAlpha) != 0 && alpha == 0;

    /// <summary>The visible frame limited to the window region's box, which is relative to the outer rect.</summary>
    internal static Rect ShapedBounds(Rect frame, Rect outer, Rect regionBox)
    {
        if (regionBox.IsEmpty || regionBox.Width <= 0 || regionBox.Height <= 0) return Rect.Empty;
        regionBox.Offset(outer.Left, outer.Top);
        return Rect.Intersect(frame, regionBox);
    }

    private static bool CountsAsOverlapping(nint window, Rect outer, Rect frame, Rect target)
    {
        var style = DesktopNative.GetExStyle(window);
        if (IsOverlayStyle(style) || IsTransientWindow(style, DesktopNative.ClassName(window))) return false;
        if ((style & DesktopNative.WsExLayered) != 0)
        {
            var known = DesktopNative.GetLayeredWindowAttributes(window, out _, out var alpha, out var flags);
            if (IsFullyTransparent(known, alpha, flags)) return false;
        }
        var region = DesktopNative.GetWindowRgnBox(window, out var box);
        if (region != 0) frame = ShapedBounds(frame, outer, box.ToRect()); // 0 means no region.
        return Overlaps(frame, target);
    }

    internal void CheckNow()
    {
        if (_disposed) return;
        var (paused, occluder, overlapper) = Sweep();
        _overlapper = overlapper; // Current for every handler below; reported after the pause.
        SetOccluder(occluder);
        if (paused != IsPaused)
        {
            IsPaused = paused;
            _changed(paused);
        }
        ReportOverlap();
    }

    private void SetOccluder(nint window)
    {
        var changed = window != 0 != IsOccluded;
        _occluder = window;
        if (changed) OcclusionChanged?.Invoke();
    }

    private (bool Paused, nint Occluder, nint Overlapper) Sweep()
    {
        var paused = false;
        nint occluder = 0, overlapper = 0;
        var target = _occlusionTarget;
        var overlapTarget = _overlapTarget;
        DesktopNative.EnumWindows((window, _) =>
        {
            // Z-order enumeration: nothing below the desktop can hide what is drawn on it.
            if (window == _occlusionRoot) target = null;
            if (window == _overlapRoot) overlapTarget = null;
            if (!DesktopNative.IsWindowVisible(window) || DesktopNative.IsIconic(window)
                || (DesktopNative.GetStyle(window) & DesktopNative.WsChild) != 0) return true;
            DesktopNative.GetWindowThreadProcessId(window, out var process);
            if (process == _ignoredProcess) return true;
            if (!DesktopNative.GetWindowRect(window, out var outer)) return true;
            var coversMonitor = CoversMonitor(outer.ToRect(), _monitor.Bounds);
            var mayOcclude = occluder == 0 && target is { } area && CoversMonitor(outer.ToRect(), area);
            var mayOverlap = overlapper == 0 && overlapTarget is { } zone && Overlaps(outer.ToRect(), zone);
            if (!coversMonitor && !mayOcclude && !mayOverlap) return true;
            if (DesktopNative.IsShellWindowClass(window)) return true;
            var cloakKnown = DesktopNative.GetCloaked(window, 14, out var cloaked, sizeof(int)) == 0;
            if (cloakKnown && cloaked != 0) return true;
            var framed = DesktopNative.GetFrameBounds(window, 9, out var dwmFrame, Marshal.SizeOf<DesktopNative.NativeRect>()) == 0;
            var frame = framed ? dwmFrame : outer;
            // Occlusion needs positive answers: any doubt leaves motion running.
            if (mayOcclude && cloakKnown && framed && CoversMonitor(frame.ToRect(), target!.Value) && IsSolid(window))
                occluder = window;
            if (mayOverlap && CountsAsOverlapping(window, outer.ToRect(), frame.ToRect(), overlapTarget!.Value))
                overlapper = window;
            if (!coversMonitor || !CoversMonitor(frame.ToRect(), _monitor.Bounds)) return true;
            // Taskbar replacements and similar tools draw on a see-through window the size of the monitor.
            if (IsOverlayStyle(DesktopNative.GetExStyle(window))) return true;
            paused = true;
            // Enumeration stops here, so a fullscreen window over the target counts even if it is transient or shaped.
            if (overlapper == 0 && overlapTarget is { } hidden && Overlaps(frame.ToRect(), hidden)) overlapper = window;
            return false;
        }, 0);
        // Notification state 3 specifically identifies exclusive Direct3D. Busy also
        // includes presentation settings, so it is not a fullscreen geometry test.
        if (!paused && DesktopNative.SHQueryUserNotificationState(out var state) == 0 && state == 3) paused = true;
        return (paused, occluder, overlapper);
    }

    // Layered, click-through and shaped windows may show what is behind them.
    private static bool IsSolid(nint window) =>
        (DesktopNative.GetExStyle(window) & (DesktopNative.WsExLayered | DesktopNative.WsExTransparent)) == 0
        && DesktopNative.GetWindowRgnBox(window, out _) == 0;

    internal static bool CoversMonitor(Rect window, Rect monitor)
    {
        if (window.IsEmpty || window.Width <= 0 || window.Height <= 0) return false;
        // Allow one physical pixel of rounding, not the missing taskbar of a maximized window.
        window.Inflate(1, 1);
        return window.Contains(monitor);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _check.Stop();
        _overlapTarget = null;
        _overlapper = 0;
        foreach (var hook in _hooks) DesktopNative.UnhookWinEvent(hook);
        _hooks.Clear();
        if (_callbackRoot.IsAllocated) _callbackRoot.Free();
    }
}
