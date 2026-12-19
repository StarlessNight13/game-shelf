using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using GameShelf.App.Hosting;

namespace GameShelf.App.Launching;

/// <summary>Waits briefly for a top-level window to start covering a display after dispatch.</summary>
internal sealed class GameWindowWatcher : IDisposable
{
    private readonly IReadOnlyDictionary<nint, GameWindowFingerprint> _baseline;
    private readonly Action _visible;
    private readonly Action _timedOut;
    private readonly DispatcherTimer _poll;
    private readonly long _startedAt;
    private readonly TimeSpan _timeout;
    private bool _disposed;
    private bool _started;

    internal GameWindowWatcher(IReadOnlyDictionary<nint, GameWindowFingerprint> baseline, TimeSpan timeout, Action visible, Action timedOut)
    {
        _baseline = baseline;
        _timeout = timeout > TimeSpan.Zero ? timeout : TimeSpan.FromSeconds(60);
        _visible = visible;
        _timedOut = timedOut;
        _startedAt = Environment.TickCount64;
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
        if (Environment.TickCount64 - _startedAt >= _timeout.TotalMilliseconds)
        {
            Stop();
            _timedOut();
            return;
        }

        var monitors = DesktopNative.GetMonitors();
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

    private static bool TryGetFullscreenFingerprint(nint window, IReadOnlyList<DesktopMonitor> monitors,
        out GameWindowFingerprint fingerprint)
    {
        fingerprint = default;
        if (!DesktopNative.IsWindowVisible(window) || DesktopNative.IsIconic(window)) return false;
        DesktopNative.GetWindowThreadProcessId(window, out var process);
        if (DesktopNative.GetAncestor(window, 2) != window) return false;
        if (DesktopNative.GetCloaked(window, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        if (DesktopNative.GetFrameBounds(window, 9, out var frame, Marshal.SizeOf<DesktopNative.NativeRect>()) != 0
            && !DesktopNative.GetWindowRect(window, out frame)) return false;

        Rect bounds = frame.ToRect();
        var fullscreen = monitors.Any(monitor => FullscreenActivityMonitor.CoversMonitor(bounds, monitor.Bounds));
        if (!GameWindowDetection.IsCandidate(fullscreen,
                (DesktopNative.GetExStyle(window) & DesktopNative.WsExToolWindow) != 0,
                process == (uint)Environment.ProcessId, DesktopNative.ClassName(window))) return false;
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
