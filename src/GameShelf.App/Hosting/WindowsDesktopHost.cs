using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using GameShelf.App.Presentation;
using GameShelf.App.Views;

namespace GameShelf.App.Hosting;

/// <summary>Owns only the disposable shelf child; the normal control window survives shell failure.</summary>
public sealed class WindowsDesktopHost : IDesktopHost
{
    private readonly Func<IDesktopContentView> _createContent;
    private readonly bool _bubble;
    private readonly Func<ExplorerDesktopSurface?> _findSurface;
    private readonly Func<ExplorerDesktopSurface, Task<Rect[]>> _readIcons;
    private readonly Dispatcher _dispatcher;
    private readonly HwndSource _notifications;
    private readonly DispatcherTimer _refresh;
    private readonly DesktopNative.WinEventCallback _shellEvent;
    private readonly uint _taskbarCreated;
    private nint _eventHook;
    private DesktopShelfWindow? _desktop;
    private FullscreenActivityMonitor? _activity;
    private ExplorerDesktopSurface? _surface;
    private string? _monitorDevice;
    private int _generation;
    private double _lastDpiScale = 1.0;
    private bool _requestedDesktop, _disposed, _rebuild, _refreshing, _pendingRefresh;
    private string _refreshReason = "Desktop changed";
    private Task<Rect[]>? _iconQuery;
    private ExplorerDesktopSurface? _iconQuerySurface;

    public WindowsDesktopHost(Func<ShelfView> createShelf) : this(createShelf, ExplorerDesktopSurface.Find) { }

    internal WindowsDesktopHost(Func<ShelfView> createShelf, Func<ExplorerDesktopSurface?> findSurface,
        Func<ExplorerDesktopSurface, Task<Rect[]>>? readIcons = null)
        : this(() => new ShelfDesktopContentView(createShelf()), false, findSurface, readIcons) { }

    public WindowsDesktopHost(Func<ActionBubbleView> createBubble) : this(createBubble, ExplorerDesktopSurface.Find) { }

    internal WindowsDesktopHost(Func<ActionBubbleView> createBubble, Func<ExplorerDesktopSurface?> findSurface,
        Func<ExplorerDesktopSurface, Task<Rect[]>>? readIcons = null)
        : this(() => new ActionBubbleDesktopContentView(createBubble()), true, findSurface, readIcons) { }

    internal WindowsDesktopHost(Func<IDesktopContentView> createContent, bool bubble, Func<ExplorerDesktopSurface?> findSurface,
        Func<ExplorerDesktopSurface, Task<Rect[]>>? readIcons = null)
    {
        _createContent = createContent;
        _bubble = bubble;
        _findSurface = findSurface;
        _readIcons = readIcons ?? (surface => Task.Run(surface.ReadIconBounds));
        _dispatcher = Dispatcher.CurrentDispatcher;
        _taskbarCreated = DesktopNative.RegisterWindowMessage("TaskbarCreated");
        // A hidden top-level window receives broadcasts; message-only windows do not.
        _notifications = new HwndSource(new HwndSourceParameters("Game Shelf shell notifications")
        {
            WindowStyle = unchecked((int)DesktopNative.WsPopup), Width = 0, Height = 0,
            PositionX = -32000, PositionY = -32000
        });
        _notifications.AddHook(NotificationMessage);
        _shellEvent = OnShellEvent;
        _refresh = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
        _refresh.Tick += RefreshDesktop;
        Monitors = DesktopNative.GetMonitors();
    }

    public DesktopHostMode Mode { get; private set; }
    public string Status { get; private set; } = "Preview mode";
    public bool IsSuspended { get; private set; }
    public bool IsAttaching => _requestedDesktop && Mode == DesktopHostMode.Preview;
    public IReadOnlyList<DesktopMonitor> Monitors { get; private set; }
    public event EventHandler? StateChanged;
    internal nint NotificationHandle => _notifications.Handle;
    public double HorizontalPosition { get; set; } = 0.5;
    public double BottomOffset { get; set; } = 12;
    public double BubbleHorizontalPosition { get; set; } = 1;
    public double BubbleVerticalPosition { get; set; } = 0;

    public async Task SetModeAsync(DesktopHostMode mode, string? monitorDevice = null)
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        var generation = ++_generation;
        _requestedDesktop = mode == DesktopHostMode.Desktop;
        _monitorDevice = monitorDevice ?? _monitorDevice;
        _refresh.Stop();
        _rebuild = false;
        _pendingRefresh = false;
        ReleaseDesktop();
        Mode = DesktopHostMode.Preview;
        if (!_requestedDesktop)
        {
            SetStatus("Preview mode");
            return;
        }
        SetStatus("Checking the Windows desktop…");
        try { await AttachAsync(generation); }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (generation == _generation && !_disposed) FallBack(exception.Message);
        }
    }

    private async Task AttachAsync(int generation)
    {
        Monitors = DesktopNative.GetMonitors();
        var monitor = Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice) ?? Monitors.FirstOrDefault();
        if (monitor is null) throw new InvalidOperationException("No usable monitor was found.");
        _monitorDevice = monitor.DeviceName;
        var surface = _findSurface() ?? throw new InvalidOperationException("Explorer's interactive desktop surface is unavailable.");
        var icons = await ReadIconsAsync(surface);
        if (!IsCurrent(generation)) return;
        if (!surface.IsAlive) throw new InvalidOperationException("Explorer changed while attaching the shelf.");

        DesktopShelfWindow? child = null;
        try
        {
            // SetParent can reset the entire process DPI context on a mismatch.
            // Create only the disposable child with the parent's existing context.
            var parentContext = DesktopNative.GetWindowDpiAwarenessContext(surface.IconView);
            var previousContext = DesktopNative.SetThreadDpiAwarenessContext(parentContext);
            if (previousContext == 0) throw new Win32Exception("Could not match the desktop DPI context.");
            try
            {
                child = new DesktopShelfWindow(_createContent());
                child.CreateHandle();
            }
            finally { DesktopNative.SetThreadDpiAwarenessContext(previousContext); }

            if (!DesktopNative.AreDpiAwarenessContextsEqual(parentContext, DesktopNative.GetWindowDpiAwarenessContext(child.Handle)))
                throw new InvalidOperationException("Desktop DPI contexts are incompatible; keeping Preview mode.");
            DesktopNative.SetStyle(child.Handle, (DesktopNative.GetStyle(child.Handle) & ~DesktopNative.WsPopup) | DesktopNative.WsChild);
            Marshal.SetLastPInvokeError(0);
            var oldParent = DesktopNative.SetParent(child.Handle, surface.IconView);
            var error = Marshal.GetLastPInvokeError();
            if ((oldParent == 0 && error != 0) || DesktopNative.GetParent(child.Handle) != surface.IconView)
                throw new Win32Exception(error, "Explorer could not host the shelf.");

            Position(child, surface, monitor);
            child.SetIconBounds(icons);
            child.SurfaceLost += Child_SurfaceLost;
            child.DesktopDpiChanged += Child_DpiChanged;
            child.RegionFailed += Child_RegionFailed;
            _desktop = child;
            _surface = surface;
            if (child.HostedContent.View is ActionBubbleView bubbleView)
            {
                var ownedChild = child;
                bubbleView.PreferredSizeChanged += (_, _) =>
                {
                    if (ReferenceEquals(_desktop, ownedChild) && surface.IsAlive)
                        Position(ownedChild, surface, monitor);
                };
            }
            else if (child.HostedContent.View is ShelfView shelfView)
            {
                // Catalog, item-size or board changes resize the shelf so hover stays scrollbar-free when it fits.
                var ownedChild = child;
                shelfView.PreferredSizeChanged += (_, _) =>
                {
                    if (!ReferenceEquals(_desktop, ownedChild) || !surface.IsAlive) return;
                    // A failed resize keeps the previous bounds; the scrollbar remains the overflow path.
                    try { Position(ownedChild, surface, monitor); }
                    catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
                };
            }

            HookShell(surface.ProcessId);
            _activity = new(monitor, ActivityChanged);
            if (!IsSuspended) child.Show();
            child.UpdateLayout();
            Position(child, surface, monitor); // Re-read DPI after moving to the target monitor.
            child.SetIconBounds(icons);
            Mode = DesktopHostMode.Desktop;
            SetStatus(IsSuspended ? "Desktop paused while a fullscreen app is visible" : $"Desktop mode on {monitor.DeviceName}");
            child = null; // Host now owns it.
        }
        finally { child?.Release(); }
    }

    private void Position(DesktopShelfWindow child, ExplorerDesktopSurface surface, DesktopMonitor monitor)
    {
        var dpi = DesktopNative.GetDpiForWindow(child.Handle);
        var scale = (dpi == 0 ? 96 : dpi) / 96.0;
        if (dpi != 0) _lastDpiScale = scale;
        if (!_bubble)
        {
            var width = (int)Math.Min(child.Shelf.PreferredWindowSize.Width * scale, monitor.WorkArea.Width);
            var height = (int)Math.Ceiling(child.Shelf.PreferredWindowSize.Height * scale);
            if (height + 12 * scale > monitor.WorkArea.Height) throw new InvalidOperationException("This monitor's work area is too short for the shelf.");
            // Placement refers to the shelf view; the child adds an 8-DIP drawing gutter (included in PreferredWindowSize).
            var bounds = ShelfPlacement.Calculate(monitor.WorkArea, width, height, scale, HorizontalPosition, Math.Max(0, BottomOffset - 8));
            var point = new DesktopNative.NativePoint
            {
                X = (int)Math.Round(bounds.Left), Y = (int)Math.Round(bounds.Top)
            };
            if (!DesktopNative.ScreenToClient(surface.IconView, ref point)) throw new Win32Exception("Could not map desktop coordinates.");
            if (!DesktopNative.SetWindowPos(child.Handle, 0, point.X, point.Y, width, height, DesktopNative.PositionFlags))
                throw new Win32Exception("Could not position the desktop shelf.");
            if (!DesktopNative.GetWindowRect(surface.IconView, out var parentBounds)
                || !DesktopNative.GetWindowRect(child.Handle, out var childBounds)
                || !parentBounds.ToRect().Contains(childBounds.ToRect()))
                throw new InvalidOperationException("Explorer's desktop surface does not cover this monitor.");
            return;
        }

        var preferred = child.Shelf.PreferredWindowSize;
        var bubbleWidth = (int)Math.Round(preferred.Width * scale);
        var bubbleHeight = (int)Math.Round(preferred.Height * scale);
        if (bubbleWidth > monitor.WorkArea.Width) bubbleWidth = (int)monitor.WorkArea.Width;
        if (bubbleHeight > monitor.WorkArea.Height) bubbleHeight = (int)monitor.WorkArea.Height;
        var anchor = child.Shelf.Anchor;
        var anchorX = anchor.X * scale;
        var anchorY = anchor.Y * scale;
        var targetX = monitor.WorkArea.Left + monitor.WorkArea.Width * Math.Clamp(BubbleHorizontalPosition, 0, 1);
        var targetY = monitor.WorkArea.Top + monitor.WorkArea.Height * Math.Clamp(BubbleVerticalPosition, 0, 1);
        var left = targetX - anchorX;
        var top = targetY - anchorY;
        left = Math.Clamp(left, monitor.WorkArea.Left, monitor.WorkArea.Right - bubbleWidth);
        top = Math.Clamp(top, monitor.WorkArea.Top, monitor.WorkArea.Bottom - bubbleHeight);
        var bubblePoint = new DesktopNative.NativePoint
        {
            X = (int)Math.Round(left), Y = (int)Math.Round(top)
        };
        if (!DesktopNative.ScreenToClient(surface.IconView, ref bubblePoint)) throw new Win32Exception("Could not map desktop coordinates.");
        if (!DesktopNative.SetWindowPos(child.Handle, 0, bubblePoint.X, bubblePoint.Y, bubbleWidth, bubbleHeight, DesktopNative.PositionFlags))
            throw new Win32Exception("Could not position the desktop bubble.");
        if (!DesktopNative.GetWindowRect(surface.IconView, out var bubbleParentBounds)
            || !DesktopNative.GetWindowRect(child.Handle, out var bubbleChildBounds)
            || !bubbleParentBounds.ToRect().Contains(bubbleChildBounds.ToRect()))
            throw new InvalidOperationException("Explorer's desktop surface does not cover this monitor.");
    }

    private async Task<Rect[]> ReadIconsAsync(ExplorerDesktopSurface surface)
    {
        // Reuse a pending query after timeout; never accumulate blocked UIA worker threads.
        if (_iconQuery is null || _iconQuery.IsCompleted)
        {
            _iconQuerySurface = surface;
            _iconQuery = _readIcons(surface);
        }
        else if (_iconQuerySurface != surface)
            throw new InvalidOperationException("The previous desktop icon provider is still unavailable.");
        try { return await _iconQuery.WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { throw new InvalidOperationException("Desktop icons could not be checked in time; keeping Preview mode."); }
    }

    private void HookShell(uint processId)
    {
        UnhookShell();
        _eventHook = DesktopNative.SetWinEventHook(DesktopNative.EventObjectCreate, DesktopNative.EventObjectLocationChange,
            0, _shellEvent, processId, 0, 0); // WINEVENT_OUTOFCONTEXT, scoped to Explorer.
        if (_eventHook == 0) throw new Win32Exception("Could not observe desktop changes safely.");
    }

    private void OnShellEvent(nint hook, uint eventId, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (_disposed || !_requestedDesktop || window == 0 || _surface is not { } surface) return;
        if (window != surface.Root && window != surface.IconView && window != surface.IconList) return;
        // Ignore selection/focus churn; topology, visibility and icon geometry affect hosting.
        if (eventId is not (0x8000 or 0x8001 or 0x8002 or 0x8003 or 0x800B)) return;
        _dispatcher.BeginInvoke(() => ScheduleRefresh("Explorer desktop changed", !surface.IsAlive));
    }

    private nint NotificationMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message is 0x007E or 0x001A or 0x0218) _activity?.CheckNow();
        if (_taskbarCreated != 0 && message == _taskbarCreated) ScheduleRefresh("Explorer restarted", true);
        if (message is 0x007E or 0x001A) ScheduleRefresh("Display or work area changed", true);
        if (message == 0x0218 && wParam.ToInt64() is 7 or 18) ScheduleRefresh("Windows resumed", true);
        return 0;
    }

    private void ActivityChanged(bool paused)
    {
        if (_disposed || _desktop is not { } child) return;
        IsSuspended = paused;
        if (paused)
        {
            _refresh.Stop();
            child.SetSuspended(true);
        }
        else if (_rebuild || _surface is not { IsAlive: true } || !DesktopNative.IsWindow(child.Handle))
        {
            ScheduleRefresh("Desktop returned after fullscreen", true);
        }
        else
        {
            child.SetSuspended(false);
            if (_pendingRefresh) ScheduleRefresh("Desktop returned after fullscreen", false);
        }
        if (Mode == DesktopHostMode.Desktop)
            SetStatus(paused ? "Desktop paused while a fullscreen app is visible" : $"Desktop mode on {_monitorDevice}");
    }

    private void Child_SurfaceLost(object? sender, EventArgs e) => ScheduleRefresh("Desktop shelf surface was lost", true);
    private void Child_DpiChanged(object? sender, EventArgs e) => ScheduleRefresh("Desktop DPI changed", true);
    private void Child_RegionFailed(object? sender, EventArgs e)
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed && ReferenceEquals(sender, _desktop)) { ++_generation; FallBack("The shelf input region could not be updated safely."); }
        });
    }

    private void ScheduleRefresh(string reason, bool rebuild)
    {
        if (_disposed) return;
        if (!_requestedDesktop)
        {
            Monitors = DesktopNative.GetMonitors();
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        _rebuild |= rebuild;
        _pendingRefresh = true;
        _refreshReason = reason;
        // One trailing update, with no timer running while the desktop is idle.
        if (!IsSuspended && !_refresh.IsEnabled) _refresh.Start();
    }

    private async void RefreshDesktop(object? sender, EventArgs e)
    {
        _refresh.Stop();
        if (_disposed || !_requestedDesktop || _refreshing || IsSuspended) return;
        _refreshing = true;
        _pendingRefresh = false;
        var generation = _generation;
        try
        {
            var rebuild = _rebuild || _desktop is null || _surface is not { IsAlive: true };
            _rebuild = false;
            if (!rebuild && _surface is { } surface && _desktop is { } child)
            {
                var icons = await ReadIconsAsync(surface);
                if (IsCurrent(generation) && ReferenceEquals(_desktop, child)) child.SetIconBounds(icons);
                return;
            }
            ReleaseDesktop();
            Mode = DesktopHostMode.Preview;
            SetStatus(_refreshReason + "; checking the desktop…");
            Exception? lastError = null;
            for (var attempt = 0; attempt < 3 && IsCurrent(generation); attempt++)
            {
                if (attempt > 0) await Task.Delay(TimeSpan.FromMilliseconds(attempt * 1000));
                if (!IsCurrent(generation)) return;
                try { await AttachAsync(generation); return; }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    if (!IsCurrent(generation)) return;
                    lastError = exception;
                    ReleaseDesktop();
                }
            }
            if (IsCurrent(generation)) FallBack(lastError?.Message ?? "The desktop could not be restored.");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (IsCurrent(generation)) FallBack(exception.Message);
        }
        finally
        {
            _refreshing = false;
            if ((_rebuild || _pendingRefresh) && _requestedDesktop && !_disposed && !IsSuspended) _refresh.Start();
        }
    }

    private bool IsCurrent(int generation) => generation == _generation && _requestedDesktop && !_disposed;

    private void FallBack(string reason)
    {
        _requestedDesktop = false;
        _refresh.Stop();
        ReleaseDesktop();
        Mode = DesktopHostMode.Preview;
        SetStatus("Preview fallback: " + reason);
    }

    private void SetStatus(string status) { Status = status; StateChanged?.Invoke(this, EventArgs.Empty); }

    private void ReleaseDesktop()
    {
        _activity?.Dispose();
        _activity = null;
        IsSuspended = false;
        UnhookShell();
        var child = _desktop;
        _desktop = null;
        _surface = null;
        if (child is null) return;
        child.Shelf.SetSuspended(false);
        child.SurfaceLost -= Child_SurfaceLost;
        child.DesktopDpiChanged -= Child_DpiChanged;
        child.RegionFailed -= Child_RegionFailed;
        child.Release();
    }

    private void UnhookShell()
    {
        if (_eventHook == 0) return;
        DesktopNative.UnhookWinEvent(_eventHook);
        _eventHook = 0;
    }

    public Rect GetActiveWorkArea()
    {
        var monitor = Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice) ?? Monitors.FirstOrDefault();
        return monitor?.WorkArea ?? Rect.Empty;
    }

    /// <summary>
    /// Return the bubble's actual clamped anchor, not the requested preference. Near an edge those differ,
    /// and starting a drag from the preference would leave a dead zone before the window begins to move.
    /// </summary>
    public (double Horizontal, double Vertical) GetCurrentBubbleAnchor()
    {
        if (_desktop is { } child && DesktopNative.IsWindow(child.Handle)
            && DesktopNative.GetWindowRect(child.Handle, out var bounds))
        {
            var workArea = GetActiveWorkArea();
            if (workArea.Width > 0 && workArea.Height > 0)
            {
                var anchor = child.Shelf.Anchor;
                var scale = ActiveDpiScale;
                return (Math.Clamp((bounds.Left + anchor.X * scale - workArea.Left) / workArea.Width, 0, 1),
                    Math.Clamp((bounds.Top + anchor.Y * scale - workArea.Top) / workArea.Height, 0, 1));
            }
        }
        return (BubbleHorizontalPosition, BubbleVerticalPosition);
    }

    /// <summary>Live child-window DPI scale, with the last known good value and a 1.0 fallback before first attach.</summary>
    internal double ActiveDpiScale
    {
        get
        {
            if (_desktop is { } child)
            {
                try
                {
                    if (DesktopNative.IsWindow(child.Handle))
                    {
                        var dpi = DesktopNative.GetDpiForWindow(child.Handle);
                        if (dpi > 0) { _lastDpiScale = dpi / 96.0; return _lastDpiScale; }
                    }
                }
                catch { }
            }
            return _lastDpiScale;
        }
    }

    public Rect ActiveWorkArea => GetActiveWorkArea();

    /// <summary>
    /// Live reposition used while dragging: moves the hosted bubble to a new normalized anchor.
    /// Transient failures keep the last good position; the attachment is escalated to the
    /// existing fallback only when it is genuinely lost.
    /// </summary>
    public void MoveBubbleAnchor(double horizontal, double vertical)
    {
        var previousH = BubbleHorizontalPosition;
        var previousV = BubbleVerticalPosition;
        BubbleHorizontalPosition = Math.Clamp(horizontal, 0, 1);
        BubbleVerticalPosition = Math.Clamp(vertical, 0, 1);
        if (_desktop is not { } child || _surface is not { IsAlive: true }) return;
        try
        {
            var monitor = Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice) ?? Monitors.FirstOrDefault();
            if (monitor is not null) Position(child, _surface, monitor);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Keep the last good saved position on transient failures.
            BubbleHorizontalPosition = previousH;
            BubbleVerticalPosition = previousV;
            if (_disposed || !_requestedDesktop) return;
            if (_surface is not { IsAlive: true } || !DesktopNative.IsWindow(child.Handle))
                FallBack(exception.Message);
        }
    }

    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        _requestedDesktop = false;
        ++_generation;
        _refresh.Stop();
        _refresh.Tick -= RefreshDesktop;
        ReleaseDesktop();
        _notifications.RemoveHook(NotificationMessage);
        _notifications.Dispose();
    }
}
