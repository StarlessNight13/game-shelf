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
    private enum HostLayout { Shelf, Dock }

    /// <summary>A monitor and its effective DPI: everything an attached surface's placement is built from.</summary>
    internal readonly record struct MonitorState(DesktopMonitor Monitor, double? Scale);
    internal enum SettingChangeAction { None, RefreshIcons, Rebuild }

    private readonly Func<IDesktopContentView> _createContent;
    private readonly HostLayout _layout;
    private readonly Func<ExplorerDesktopSurface?> _findSurface;
    private readonly Func<ExplorerDesktopSurface, Task<Rect[]>> _readIcons;
    private readonly Dispatcher _dispatcher;
    private readonly HwndSource _notifications;
    private readonly DispatcherTimer _refresh;
    private readonly DesktopNative.WinEventCallback _shellEvent;
    private readonly uint _taskbarCreated;
    private nint _eventHookLifecycle;
    private nint _eventHookLocation;
    private DesktopShelfWindow? _desktop;
    private FullscreenActivityMonitor? _activity;
    private readonly SessionDisplayState? _presence;
    private ExplorerDesktopSurface? _surface;
    private string? _monitorDevice;
    private string? _preferredMonitorDevice;
    private MonitorState[]? _builtTopology;
    private int _generation;
    private int _childGeneration;
    private double _lastDpiScale = 1.0;
    private bool _requestedDesktop, _disposed, _rebuild, _refreshing, _pendingRefresh;
    private string _refreshReason = "Desktop changed";
    private Task<Rect[]>? _iconQuery;
    private ExplorerDesktopSurface? _iconQuerySurface;
    private bool _positioning;
    private ShelfView? _sizedShelf;
    private DockView? _sizedDock;
    private EventHandler? _preferredSizeChanged;
    // Smart Auto-Hide: a visibility input of its own, never part of IsSuspended.
    private static readonly TimeSpan AutoHideAfter = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan AutoShowAfter = TimeSpan.FromMilliseconds(400);
    private readonly DispatcherTimer _autoHide;
    private bool _smartAutoHide, _autoHidden;

    public WindowsDesktopHost(Func<ShelfView> createShelf) : this(createShelf, ExplorerDesktopSurface.Find) { }

    internal WindowsDesktopHost(Func<ShelfView> createShelf, Func<ExplorerDesktopSurface?> findSurface,
        Func<ExplorerDesktopSurface, Task<Rect[]>>? readIcons = null)
        : this(() => new ShelfDesktopContentView(createShelf()), HostLayout.Shelf, findSurface, readIcons) { }

    public WindowsDesktopHost(Func<DockView> createDock) : this(createDock, ExplorerDesktopSurface.Find) { }

    internal WindowsDesktopHost(Func<DockView> createDock, Func<ExplorerDesktopSurface?> findSurface,
        Func<ExplorerDesktopSurface, Task<Rect[]>>? readIcons = null)
        : this(() => new DockDesktopContentView(createDock()), HostLayout.Dock, findSurface, readIcons) { }

    private WindowsDesktopHost(Func<IDesktopContentView> createContent, HostLayout layout, Func<ExplorerDesktopSurface?> findSurface,
        Func<ExplorerDesktopSurface, Task<Rect[]>>? readIcons = null)
    {
        _createContent = createContent;
        _layout = layout;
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
        if (layout == HostLayout.Dock)
        {
            _presence = new();
            _presence.Register(_notifications.Handle);
        }
        _shellEvent = OnShellEvent;
        _refresh = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
        _refresh.Tick += RefreshDesktop;
        _autoHide = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        _autoHide.Tick += AutoHideElapsed;
        Monitors = DesktopNative.GetMonitors();
    }

    public DesktopHostMode Mode { get; private set; }
    public string Status { get; private set; } = "Preview mode";
    public bool IsSuspended { get; private set; }
    public bool IsAttaching => _requestedDesktop && Mode == DesktopHostMode.Preview;
    public IReadOnlyList<DesktopMonitor> Monitors { get; private set; }
    public event EventHandler? StateChanged;
    internal nint NotificationHandle => _notifications.Handle;
    /// <summary>Test seam: lets owned fixtures count as other applications' windows.</summary>
    internal uint? ActivityIgnoredProcess { get; set; }
    public double HorizontalPosition { get; set; } = 0.5;
    public double BottomOffset { get; set; } = 12;
    public double DockHorizontalPosition { get; set; } = 0.5;
    /// <summary>Free space in DIPs under the Dock, for bars that do not reserve room on the desktop.</summary>
    public double DockBottomSpace { get; set; }
    /// <summary>Test seam: a hidden fixture that stands in for the desktop root in overlap checks.</summary>
    internal nint? OverlapRootForTesting { get; set; }

    /// <summary>Hides the desktop Dock while another program's window overlaps it. Applies live; Shelf ignores it.</summary>
    public bool SmartAutoHide
    {
        get => _smartAutoHide;
        set
        {
            _dispatcher.VerifyAccess();
            value &= _layout == HostLayout.Dock;
            if (_disposed || _smartAutoHide == value) return;
            _smartAutoHide = value;
            TrackAutoHide();
            EvaluateAutoHide();
        }
    }

    /// <summary>True while Smart Auto-Hide is keeping the Dock out of sight.</summary>
    public bool IsAutoHidden => _autoHidden;
    /// <summary>Raised when Smart Auto-Hide hides the Dock or brings it back; not for pauses or attachment.</summary>
    internal event EventHandler? AutoHiddenChanged;

    public async Task SetModeAsync(DesktopHostMode mode, string? monitorDevice = null)
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        var generation = ++_generation;
        _requestedDesktop = mode == DesktopHostMode.Desktop;
        _preferredMonitorDevice = monitorDevice;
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
        // Recorded before the first await, so a change during attachment still differs from it.
        _builtTopology = ReadTopology(Monitors);
        var monitor = Monitors.FirstOrDefault(m => m.DeviceName == _preferredMonitorDevice)
            ?? Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors.FirstOrDefault();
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
            ++_childGeneration;

            if (child.HostedContent.View is ShelfView shelfView)
            {
                // Catalog, item-size or board changes resize the shelf so hover stays scrollbar-free when it fits.
                _sizedShelf = shelfView;
                _preferredSizeChanged = (_, _) =>
                {
                    if (!ReferenceEquals(_desktop, child) || !surface.IsAlive) return;
                    // A failed resize keeps the previous bounds; the scrollbar remains the overflow path.
                    try { Position(child, surface, monitor); }
                    catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
                };
                shelfView.PreferredSizeChanged += _preferredSizeChanged;
            }
            else if (child.HostedContent.View is DockView dockView)
            {
                _sizedDock = dockView;
                _preferredSizeChanged = (_, _) =>
                {
                    if (!ReferenceEquals(_desktop, child) || !surface.IsAlive || _positioning) return;
                    try { Position(child, surface, monitor); }
                    catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
                };
                dockView.PreferredSizeChanged += _preferredSizeChanged;
                dockView.RestingDockBoundsChanged += Dock_RestingBoundsChanged;
                dockView.ActionsClosed += Dock_ActionsClosed;
                // The adapter drops its subscribers when the child is released.
                ((DockDesktopContentView)child.HostedContent).IdleAnimationChanged += (_, _) => ApplyIdleMotion();
            }

            HookShell(surface.ProcessId);
            _activity = new(monitor, ActivityChanged, ActivityIgnoredProcess);
            _activity.OcclusionChanged = ApplyIdleMotion;
            _activity.OverlapChanged = EvaluateAutoHide;
            TrackAutoHide();
            // Attaching under an open window starts hidden at once: nothing has been painted yet.
            if (_activity.IsOverlapped) { _autoHide.Stop(); _autoHidden = true; }
            if (!IsSuspended && !(_autoHidden && child.TryHideForAutoHide()))
            {
                _autoHidden = false;
                // Dock: place the hidden initial frame before the first visible frame; Shelf: no-op.
                child.BeginInitialAppearanceIfSupported();
                // Style/setup failure leaves the renderer's settled visible frame for the immediate
                // Show path; a Dock is never left suspended-hidden by initial appearance setup.
                if (!child.HostedContent.IsSuspended) child.Show();
            }
            child.UpdateLayout();
            Position(child, surface, monitor); // Re-read DPI after moving to the target monitor.
            child.SetIconBounds(icons);
            Mode = DesktopHostMode.Desktop;
            SetStatus(IsSuspended ? "Desktop paused (manual or fullscreen)" : $"Desktop mode on {monitor.DeviceName}");
            child = null; // Host now owns it.
        }
        finally { child?.Release(); }
    }

    internal void Reposition()
    {
        if (_desktop is not { } child || _surface is not { IsAlive: true } surface) return;
        var monitor = Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice);
        if (monitor is null) return;
        try { Position(child, surface, monitor); }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        { FallBack(exception.Message); }
    }

    private void Position(DesktopShelfWindow child, ExplorerDesktopSurface surface, DesktopMonitor monitor)
    {
        if (_positioning) return;
        _positioning = true;
        try { PositionCore(child, surface, monitor); }
        finally { _positioning = false; }
        if (!ReferenceEquals(child, _desktop)) return;
        ApplyIdleMotion(); // The dock rectangle may have changed.
        TrackAutoHide();
    }

    // Watches where the resting Dock is painted, in physical pixels; it stays watched while hidden.
    private void TrackAutoHide()
    {
        if (_disposed || _activity is null || _desktop is not { } child) return;
        Rect? target = null;
        if (_smartAutoHide && _sizedDock?.RestingDockBounds is { } resting
            && DesktopNative.GetWindowRect(child.Handle, out var window))
        {
            var dpi = DesktopNative.GetDpiForWindow(child.Handle);
            var scale = (dpi == 0 ? 96 : dpi) / 96.0;
            target = new Rect(window.Left + resting.X * scale, window.Top + resting.Y * scale,
                resting.Width * scale, resting.Height * scale);
        }
        _activity.TrackOverlap(target, target is null ? 0 : OverlapRootForTesting ?? _surface?.Root ?? 0);
    }

    private void Dock_RestingBoundsChanged(object? sender, EventArgs e) => TrackAutoHide();
    private void Dock_ActionsClosed(object? sender, EventArgs e) => EvaluateAutoHide();

    /// <summary>The wait before auto-hide flips, or null when nothing should change. An open game menu holds a hide.</summary>
    internal static TimeSpan? PendingAutoHideDelay(bool hidden, bool overlapped, bool menuOpen) =>
        hidden == overlapped || overlapped && menuOpen ? null : overlapped ? AutoHideAfter : AutoShowAfter;

    // Only starts and cancels the one-shot delay, so it is safe from inside placement and monitor callbacks.
    private void EvaluateAutoHide()
    {
        if (_disposed || _desktop is null) { _autoHide.Stop(); return; }
        if (!_smartAutoHide) { SetAutoHidden(false); return; }
        var delay = PendingAutoHideDelay(_autoHidden, _activity?.IsOverlapped == true, _sizedDock?.IsActionsOpen == true);
        if (delay is null) { _autoHide.Stop(); return; }
        if (_autoHide.IsEnabled) return; // Already counting toward the opposite of the current state.
        _autoHide.Interval = delay.Value;
        _autoHide.Start();
    }

    private void AutoHideElapsed(object? sender, EventArgs e)
    {
        _autoHide.Stop();
        var overlapped = _activity?.IsOverlapped == true;
        if (_smartAutoHide && PendingAutoHideDelay(_autoHidden, overlapped, _sizedDock?.IsActionsOpen == true) is not null)
            SetAutoHidden(overlapped);
    }

    private void SetAutoHidden(bool hidden)
    {
        _autoHide.Stop();
        if (_autoHidden == hidden || _desktop is not { } child) return;
        _autoHidden = hidden;
        // A pause already keeps the child out of sight; ApplyPause settles it when the pause ends.
        if (IsSuspended) return;
        if (_surface is not { IsAlive: true } || !DesktopNative.IsWindow(child.Handle))
        {
            ScheduleRefresh("Desktop shelf surface was lost", true);
            return;
        }
        if (!hidden) child.ResumeFromHostActivity();
        // A Dock that cannot be hidden safely stays visible until the next overlap change.
        else if (!child.TryHideForAutoHide() && ReferenceEquals(_desktop, child)) _autoHidden = false;
        if (_autoHidden == hidden) AutoHiddenChanged?.Invoke(this, EventArgs.Empty);
    }

    // Stops only the Dock's idle motion while it cannot be seen; it stays shown and interactive.
    private void ApplyIdleMotion()
    {
        if (_disposed || _desktop is not { HostedContent: DockDesktopContentView dock } child) return;
        Rect? target = dock.HasIdleAnimation && DesktopNative.GetWindowRect(child.Handle, out var bounds) ? bounds.ToRect() : null;
        _activity?.TrackOcclusion(target, target is null ? 0 : _surface?.Root ?? 0);
        dock.SetIdleMotionPaused(_activity?.IsOccluded == true || _presence?.IsUnseen == true);
    }

    private void PositionCore(DesktopShelfWindow child, ExplorerDesktopSurface surface, DesktopMonitor monitor)
    {
        var dpi = DesktopNative.GetDpiForWindow(child.Handle);
        var scale = (dpi == 0 ? 96 : dpi) / 96.0;
        if (dpi != 0) _lastDpiScale = scale;
        if (_layout == HostLayout.Shelf)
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

        if (_layout == HostLayout.Dock)
        {
            var dock = (DockDesktopContentView)child.HostedContent;
            var workWidthDips = monitor.WorkArea.Width / scale;
            dock.AvailableWidth = workWidthDips; // Must precede PreferredWindowSize: the view reserves its full motion/control envelope.
            var dockPreferred = dock.PreferredWindowSize;
            if (dockPreferred.Width > workWidthDips + 0.01 || dockPreferred.Height > monitor.WorkArea.Height / scale + 0.01)
                throw new InvalidOperationException("This monitor is too small for the Dock's reserved motion envelope and controls.");
            var dockWidth = (int)Math.Ceiling(dockPreferred.Width * scale);
            var dockHeight = (int)Math.Ceiling(dockPreferred.Height * scale);
            var dockAnchor = dock.Anchor;
            var dockTargetX = monitor.WorkArea.Left + monitor.WorkArea.Width * Math.Clamp(DockHorizontalPosition, 0, 1);
            // Reference Liquid Dock positional policy: the stage includes its own bottom
            // clearance (Edge-Connected flush, Floating 26-DIP scaled gap), so the child
            // always maps flush to the selected work-area bottom, less any space the user keeps
            // under it. The legacy saved DockBottomOffset does not shift placement.
            var dockTargetY = ShelfPlacement.DockBottom(monitor.WorkArea, dockHeight, DockBottomSpace, scale);
            var dockLeft = Math.Clamp(dockTargetX - dockAnchor.X * scale, monitor.WorkArea.Left, monitor.WorkArea.Right - dockWidth);
            var dockTop = Math.Clamp(dockTargetY - dockAnchor.Y * scale, monitor.WorkArea.Top, monitor.WorkArea.Bottom - dockHeight);
            var point = new DesktopNative.NativePoint { X = (int)Math.Round(dockLeft), Y = (int)Math.Round(dockTop) };
            if (!DesktopNative.ScreenToClient(surface.IconView, ref point)) throw new Win32Exception("Could not map desktop coordinates.");
            if (!DesktopNative.SetWindowPos(child.Handle, 0, point.X, point.Y, dockWidth, dockHeight, DesktopNative.PositionFlags))
                throw new Win32Exception("Could not position the desktop Dock.");
            if (!DesktopNative.GetWindowRect(surface.IconView, out var dockParentBounds)
                || !DesktopNative.GetWindowRect(child.Handle, out var dockChildBounds)
                || !dockParentBounds.ToRect().Contains(dockChildBounds.ToRect()))
                throw new InvalidOperationException("Explorer's desktop surface does not cover this monitor.");
            return;
        }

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
        // WINEVENT_OUTOFCONTEXT, scoped to Explorer; split ranges to avoid waking for focus/selection/state churn.
        _eventHookLifecycle = DesktopNative.SetWinEventHook(DesktopNative.EventObjectCreate, DesktopNative.EventObjectHide,
            0, _shellEvent, processId, 0, 0);
        if (_eventHookLifecycle == 0)
            throw new Win32Exception("Could not observe desktop changes safely.");
        _eventHookLocation = DesktopNative.SetWinEventHook(DesktopNative.EventObjectLocationChange, DesktopNative.EventObjectLocationChange,
            0, _shellEvent, processId, 0, 0);
        if (_eventHookLocation == 0)
        {
            UnhookShell();
            throw new Win32Exception("Could not observe desktop changes safely.");
        }
    }

    private void OnShellEvent(nint hook, uint eventId, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (_disposed || !_requestedDesktop || window == 0 || _surface is not { } surface) return;
        if (window != surface.Root && window != surface.IconView && window != surface.IconList) return;
        // Ignore selection/focus churn; topology, visibility and icon geometry affect hosting.
        if (eventId is not (0x8000 or 0x8001 or 0x8002 or 0x8003 or 0x800B)) return;
        var rebuild = !surface.IsAlive;
        if (_dispatcher.CheckAccess()) ScheduleRefresh("Explorer desktop changed", rebuild);
        else _dispatcher.BeginInvoke(() => ScheduleRefresh("Explorer desktop changed", rebuild));
    }

    private nint NotificationMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        // 0x8013 is the display-state registration below, which says nothing about windows.
        if (message is 0x007E or 0x001A || message == 0x0218 && wParam != 0x8013) _activity?.CheckNow();
        if (_presence?.Process(message, wParam, lParam) == true) ApplyIdleMotion();
        if (_taskbarCreated != 0 && message == _taskbarCreated) ScheduleRefresh("Explorer restarted", true);
        if (message == 0x007E) ScheduleRefresh("Display or work area changed", true);
        if (message == 0x001A) SettingChanged(wParam.ToInt64());
        if (message == 0x0218 && wParam.ToInt64() is 7 or 18) ScheduleRefresh("Windows resumed", true);
        return 0;
    }

    // WM_SETTINGCHANGE is mostly unrelated to hosting (environment, policy, locale, theme);
    // the views observe theme, contrast and motion preferences themselves.
    private void SettingChanged(long parameter)
    {
        if (_disposed) return;
        if (!_requestedDesktop)
        {
            ScheduleRefresh("Display or work area changed", true); // Preview only re-reads Monitors.
            return;
        }
        var surfaceLost = _desktop is { } child && (_surface is not { IsAlive: true } || !DesktopNative.IsWindow(child.Handle));
        var action = ClassifySettingChange(_builtTopology, ReadTopology(DesktopNative.GetMonitors()), surfaceLost, parameter);
        if (action == SettingChangeAction.Rebuild) ScheduleRefresh("Display or work area changed", true);
        else if (action == SettingChangeAction.RefreshIcons) ScheduleRefresh("Desktop icon settings changed", false);
    }

    private static MonitorState[] ReadTopology(IReadOnlyList<DesktopMonitor> monitors) =>
        monitors.Select(m => new MonitorState(m, DesktopNative.GetDpiScaleForPhysicalRect(m.Bounds))).ToArray();

    internal static SettingChangeAction ClassifySettingChange(IReadOnlyList<MonitorState>? built,
        IReadOnlyList<MonitorState> current, bool surfaceLost, long parameter)
    {
        if (surfaceLost || built is null || !built.SequenceEqual(current)) return SettingChangeAction.Rebuild;
        // SPI actions that can move desktop icons (or re-parent the icon view) without moving a monitor:
        // wallpaper, icon spacing/font/metrics/images, non-client metrics and work area.
        return parameter is 0x0014 or 0x000D or 0x0018 or 0x0022 or 0x002A or 0x002E or 0x002F or 0x0058
            ? SettingChangeAction.RefreshIcons : SettingChangeAction.None;
    }

    private bool _manualPause;
    private bool _fullscreenPause;
    public bool IsManuallyPaused => _manualPause;

    public void SetManualPause(bool paused)
    {
        _manualPause = paused;
        ApplyPause();
    }

    private void ActivityChanged(bool paused)
    {
        _fullscreenPause = paused;
        ApplyPause();
    }

    private void ApplyPause()
    {
        var paused = _manualPause || _fullscreenPause;
        if (_disposed || _desktop is not { } child) return;
        // Native child generation guard: child interaction below (for example Show) may trigger
        // synchronous host state changes; do not apply status/refresh to a replaced child.
        var childGeneration = _childGeneration;
        var wasPaused = IsSuspended;
        IsSuspended = paused;
        if (paused)
        {
            _refresh.Stop();
            // Dock: reversible activity suppression. The visual exit plays, native input is
            // suppressed and the launch presentation (Aurora watcher, in-flight launch) keeps
            // running. Non-Dock or unsafe windows keep the destructive suspend.
            if (!child.TrySuppressForHostActivity()) child.SetSuspended(true);
        }
        else if (_rebuild || _surface is not { IsAlive: true } || !DesktopNative.IsWindow(child.Handle))
        {
            ScheduleRefresh("Desktop returned after fullscreen", true);
        }
        else
        {
            // Leaving a pause under an open window stays hidden, without first showing for the hide delay.
            if (wasPaused && _smartAutoHide && _activity?.IsOverlapped == true) { _autoHide.Stop(); _autoHidden = true; }
            if (!(_autoHidden && child.TryHideForAutoHide()) && ReferenceEquals(_desktop, child))
            {
                _autoHidden = false;
                child.ResumeFromHostActivity();
            }
            if (_pendingRefresh) ScheduleRefresh("Desktop returned after fullscreen", false);
        }
        if (childGeneration != _childGeneration || !ReferenceEquals(_desktop, child)) return;
        if (Mode == DesktopHostMode.Desktop)
            SetStatus(paused ? "Desktop paused (manual or fullscreen)" : $"Desktop mode on {_monitorDevice}");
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
                try
                {
                    var icons = await ReadIconsAsync(surface);
                    if (IsCurrent(generation) && ReferenceEquals(_desktop, child)) child.SetIconBounds(icons);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // Explorer can be briefly unreadable while applying a change; the rebuild path retries.
                    if (IsCurrent(generation) && ReferenceEquals(_desktop, child)) _rebuild = true;
                }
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
        if (_preferredSizeChanged is not null)
        {
            if (_sizedShelf is not null) _sizedShelf.PreferredSizeChanged -= _preferredSizeChanged;
            if (_sizedDock is not null) _sizedDock.PreferredSizeChanged -= _preferredSizeChanged;
        }
        if (_sizedDock is not null)
        {
            _sizedDock.RestingDockBoundsChanged -= Dock_RestingBoundsChanged;
            _sizedDock.ActionsClosed -= Dock_ActionsClosed;
        }
        _autoHide.Stop();
        _autoHidden = false;
        _sizedShelf = null; _sizedDock = null; _preferredSizeChanged = null;
        _activity?.Dispose();
        _activity = null;
        IsSuspended = false;
        _fullscreenPause = false;
        UnhookShell();
        var child = _desktop;
        _desktop = null;
        _surface = null;
        ++_childGeneration;
        if (child is null) return;
        // The child is closed immediately; resuming it first would only flash a frame.
        child.SurfaceLost -= Child_SurfaceLost;
        child.DesktopDpiChanged -= Child_DpiChanged;
        child.RegionFailed -= Child_RegionFailed;
        child.Release();
    }

    private void UnhookShell()
    {
        if (_eventHookLifecycle != 0)
        {
            DesktopNative.UnhookWinEvent(_eventHookLifecycle);
            _eventHookLifecycle = 0;
        }
        if (_eventHookLocation != 0)
        {
            DesktopNative.UnhookWinEvent(_eventHookLocation);
            _eventHookLocation = 0;
        }
    }

    public Rect GetActiveWorkArea()
    {
        var device = Mode == DesktopHostMode.Desktop ? _monitorDevice : _preferredMonitorDevice;
        var monitor = Monitors.FirstOrDefault(m => m.DeviceName == device)
            ?? Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors.FirstOrDefault();
        return monitor?.WorkArea ?? Rect.Empty;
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
        _autoHide.Tick -= AutoHideElapsed;
        _presence?.Dispose();
        _notifications.RemoveHook(NotificationMessage);
        _notifications.Dispose();
    }
}
