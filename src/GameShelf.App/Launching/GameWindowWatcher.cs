using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using GameShelf.App.Hosting;

namespace GameShelf.App.Launching;

/// <summary>Waits briefly for a top-level window to start covering a display after dispatch.</summary>
internal sealed class GameWindowWatcher : IDisposable
{
    private static readonly uint CurrentProcessId = (uint)Environment.ProcessId;
    private readonly IReadOnlyDictionary<nint, GameWindowFingerprint> _baseline;
    private readonly Action _visible;
    private readonly Action _timedOut;
    private readonly DispatcherTimer _poll;
    private readonly long _startedAt;
    private readonly TimeSpan _timeout;
    private IReadOnlyList<DesktopMonitor> _monitors;
    private long _monitorsRefreshedAt;
    private bool _disposed;
    private bool _started;

    internal GameWindowWatcher(IReadOnlyDictionary<nint, GameWindowFingerprint> baseline, TimeSpan timeout, Action visible, Action timedOut)
    {
        _baseline = baseline;
        _timeout = timeout > TimeSpan.Zero ? timeout : TimeSpan.FromSeconds(60);
        _visible = visible;
        _timedOut = timedOut;
        _startedAt = Environment.TickCount64;
        _monitors = DesktopNative.GetMonitors();
        _monitorsRefreshedAt = _startedAt;
        _poll = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _poll.Tick += (_, _) => CheckNow();
    }

    internal bool IsRunning => _started && !_disposed && _poll.IsEnabled;
    internal void Start()
    {
        if (_disposed || _started) return;
        _started = true;
        CheckNow();
        if (!_disposed && _started) _poll.Start();
    }

    internal void CheckNow()
    {
        if (_disposed || !_started) return;
        var now = Environment.TickCount64;
        if (now - _startedAt >= _timeout.TotalMilliseconds)
        {
            Stop();
            _timedOut();
            return;
        }

        if (_monitors.Count == 0 || now - _monitorsRefreshedAt >= 2000)
        {
            _monitors = DesktopNative.GetMonitors();
            _monitorsRefreshedAt = now;
        }
        var monitors = _monitors;
        var found = false;
        DesktopNative.EnumWindows((window, _) =>
        {
            if (!TryGetFullscreenFingerprint(window, monitors, out var fingerprint)) return true;
            GameWindowFingerprint? baseline = _baseline.TryGetValue(window, out var entry) ? entry : null;
            if (!GameWindowDetection.IsNewFromBaseline(baseline, fingerprint)) return true;
            found = true;
            return false;
        }, 0);
        if (!found) return;
        Stop();
        _visible();
    }

    private void Stop()
    {
        _started = false;
        _poll.Stop();
    }

    /// <summary>
    /// Records windows already fullscreen (handle to process/rounded bounds) so a window can
    /// go fullscreen after dispatch using the same handle, while a reused handle owned by a
    /// new process or at new bounds is still treated as a new game window.
    /// </summary>
    internal static IReadOnlyDictionary<nint, GameWindowFingerprint> CaptureWindowBaseline()
    {
        var monitors = DesktopNative.GetMonitors();
        var baseline = new Dictionary<nint, GameWindowFingerprint>();
        DesktopNative.EnumWindows((window, _) =>
        {
            if (TryGetFullscreenFingerprint(window, monitors, out var fingerprint)) baseline[window] = fingerprint;
            return true;
        }, 0);
        return baseline;
    }

    private static bool CoversAnyMonitor(Rect bounds, IReadOnlyList<DesktopMonitor> monitors)
    {
        for (var i = 0; i < monitors.Count; i++)
            if (FullscreenActivityMonitor.CoversMonitor(bounds, monitors[i].Bounds))
                return true;
        return false;
    }

    private static bool TryGetFullscreenFingerprint(nint window, IReadOnlyList<DesktopMonitor> monitors,
        out GameWindowFingerprint fingerprint)
    {
        fingerprint = default;
        if (!DesktopNative.IsWindowVisible(window) || DesktopNative.IsIconic(window)) return false;
        if (DesktopNative.GetAncestor(window, 2) != window) return false;
        DesktopNative.GetWindowThreadProcessId(window, out var process);
        if (process == CurrentProcessId) return false;
        if (!DesktopNative.GetWindowRect(window, out var outer)
            || !CoversAnyMonitor(outer.ToRect(), monitors)) return false;
        if (DesktopNative.GetCloaked(window, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        var frame = DesktopNative.GetFrameBounds(window, 9, out var dwmFrame, Marshal.SizeOf<DesktopNative.NativeRect>()) == 0
            ? dwmFrame : outer;
        if (!CoversAnyMonitor(frame.ToRect(), monitors)) return false;
        if (!GameWindowDetection.IsCandidate(true,
                (DesktopNative.GetExStyle(window) & DesktopNative.WsExToolWindow) != 0,
                false, DesktopNative.ClassName(window))) return false;
        fingerprint = new GameWindowFingerprint(process, frame.Left, frame.Top,
            Math.Max(0, frame.Right - frame.Left), Math.Max(0, frame.Bottom - frame.Top));
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _started = false;
        _poll.Stop();
    }
}
