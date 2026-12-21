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

    private void Hook(uint first, uint last)
    {
        var flags = _ignoredProcess == (uint)Environment.ProcessId ? 2u : 0u; // OUTOFCONTEXT | SKIPOWNPROCESS.
        var hook = DesktopNative.SetWinEventHook(first, last, 0, _callback, 0, 0, flags);
        if (hook == 0) throw new Win32Exception("Could not observe fullscreen window changes.");
        _hooks.Add(hook);
    }

    private void WindowChanged(nint hook, uint eventId, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (_disposed || window == 0) return;
        if (eventId >= 0x8000)
        {
            if (objectId != 0 || childId != 0 || eventId is not (0x8000 or 0x8001 or 0x8002 or 0x8003 or 0x800B or 0x8017 or 0x8018)) return;
            // Destroyed HWNDs cannot be inspected; one coalesced rescan removes them.
            if (eventId != 0x8001 && DesktopNative.GetAncestor(window, 2) != window) return;
            if (!IsPaused && eventId == 0x800B
                && DesktopNative.GetWindowRect(window, out var rect)
                && !CoversMonitor(rect.ToRect(), _monitor.Bounds)) return;
        }
        if (!_check.IsEnabled) _check.Start();
    }

    internal void CheckNow()
    {
        if (_disposed) return;
        var paused = false;
        DesktopNative.EnumWindows((window, _) =>
        {
            if (!DesktopNative.IsWindowVisible(window) || DesktopNative.IsIconic(window)
                || (DesktopNative.GetStyle(window) & DesktopNative.WsChild) != 0) return true;
            DesktopNative.GetWindowThreadProcessId(window, out var process);
            if (process == _ignoredProcess) return true;
            if (!DesktopNative.GetWindowRect(window, out var outer)
                || !CoversMonitor(outer.ToRect(), _monitor.Bounds)) return true;
            if (DesktopNative.IsShellWindowClass(window)) return true;
            if (DesktopNative.GetCloaked(window, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            var frame = DesktopNative.GetFrameBounds(window, 9, out var dwmFrame, Marshal.SizeOf<DesktopNative.NativeRect>()) == 0
                ? dwmFrame : outer;
            if (!CoversMonitor(frame.ToRect(), _monitor.Bounds)) return true;
            paused = true;
            return false;
        }, 0);
        // Notification state 3 specifically identifies exclusive Direct3D. Busy also
        // includes presentation settings, so it is not a fullscreen geometry test.
        if (!paused && DesktopNative.SHQueryUserNotificationState(out var state) == 0 && state == 3) paused = true;
        if (paused == IsPaused) return;
        IsPaused = paused;
        _changed(paused);
    }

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
