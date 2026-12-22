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
    private nint _desktopRoot;
    private nint _occluder;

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
        if (_disposed || _occlusionTarget == target && _desktopRoot == desktopRoot) return;
        _occlusionTarget = target;
        _desktopRoot = desktopRoot;
        if (target is null) { SetOccluder(0); return; }
        var (paused, occluder) = Sweep();
        // Pause transitions stay on the coalesced check; placement must not re-enter them.
        if (paused != IsPaused && !_check.IsEnabled) _check.Start();
        SetOccluder(occluder);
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
        // While occluded, only the occluding window can end that, including by disappearing.
        var onOccluder = window == _occluder;
        if (_disposed || window == 0 || !CanChangeState(eventId, IsPaused || onOccluder)) return;
        if (eventId >= 0x8000)
        {
            if (objectId != 0 || childId != 0 || eventId is not (0x8000 or 0x8001 or 0x8002 or 0x8003 or 0x800B or 0x8017 or 0x8018)) return;
            // Destroyed HWNDs cannot be inspected; one coalesced rescan removes them.
            if (!onOccluder && eventId != 0x8001 && DesktopNative.GetAncestor(window, 2) != window) return;
            if (!onOccluder && !IsPaused && eventId == 0x800B
                && DesktopNative.GetWindowRect(window, out var rect)
                && !MovedWindowMatters(rect.ToRect(), _monitor.Bounds, _occlusionTarget, IsOccluded)) return;
        }
        if (!_check.IsEnabled) _check.Start();
    }

    // Destroy, hide, minimize-start and cloak only remove coverage, so they cannot start a pause.
    // Exclusive Direct3D is still picked up by the foreground transition.
    internal static bool CanChangeState(uint eventId, bool paused) =>
        paused || eventId is not (0x0016 or 0x8001 or 0x8003 or 0x8017);

    internal static bool MovedWindowMatters(Rect window, Rect monitor, Rect? occlusionTarget, bool occluded) =>
        CoversMonitor(window, monitor) || !occluded && occlusionTarget is { } target && CoversMonitor(window, target);

    internal void CheckNow()
    {
        if (_disposed) return;
        var (paused, occluder) = Sweep();
        SetOccluder(occluder);
        if (paused == IsPaused) return;
        IsPaused = paused;
        _changed(paused);
    }

    private void SetOccluder(nint window)
    {
        var changed = window != 0 != IsOccluded;
        _occluder = window;
        if (changed) OcclusionChanged?.Invoke();
    }

    private (bool Paused, nint Occluder) Sweep()
    {
        var paused = false;
        nint occluder = 0;
        var target = _occlusionTarget;
        DesktopNative.EnumWindows((window, _) =>
        {
            // Z-order enumeration: nothing below the desktop can hide what is drawn on it.
            if (window == _desktopRoot) target = null;
            if (!DesktopNative.IsWindowVisible(window) || DesktopNative.IsIconic(window)
                || (DesktopNative.GetStyle(window) & DesktopNative.WsChild) != 0) return true;
            DesktopNative.GetWindowThreadProcessId(window, out var process);
            if (process == _ignoredProcess) return true;
            if (!DesktopNative.GetWindowRect(window, out var outer)) return true;
            var coversMonitor = CoversMonitor(outer.ToRect(), _monitor.Bounds);
            var mayOcclude = occluder == 0 && target is { } area && CoversMonitor(outer.ToRect(), area);
            if (!coversMonitor && !mayOcclude) return true;
            if (DesktopNative.IsShellWindowClass(window)) return true;
            var cloakKnown = DesktopNative.GetCloaked(window, 14, out var cloaked, sizeof(int)) == 0;
            if (cloakKnown && cloaked != 0) return true;
            var framed = DesktopNative.GetFrameBounds(window, 9, out var dwmFrame, Marshal.SizeOf<DesktopNative.NativeRect>()) == 0;
            var frame = framed ? dwmFrame : outer;
            // Occlusion needs positive answers: any doubt leaves motion running.
            if (mayOcclude && cloakKnown && framed && CoversMonitor(frame.ToRect(), target!.Value) && IsSolid(window))
                occluder = window;
            if (!coversMonitor || !CoversMonitor(frame.ToRect(), _monitor.Bounds)) return true;
            paused = true;
            return false;
        }, 0);
        // Notification state 3 specifically identifies exclusive Direct3D. Busy also
        // includes presentation settings, so it is not a fullscreen geometry test.
        if (!paused && DesktopNative.SHQueryUserNotificationState(out var state) == 0 && state == 3) paused = true;
        return (paused, occluder);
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
        foreach (var hook in _hooks) DesktopNative.UnhookWinEvent(hook);
        _hooks.Clear();
        if (_callbackRoot.IsAllocated) _callbackRoot.Free();
    }
}
