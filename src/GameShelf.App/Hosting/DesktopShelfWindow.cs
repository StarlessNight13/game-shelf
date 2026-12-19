using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameShelf.App.Presentation;
using GameShelf.App.Views;

namespace GameShelf.App.Hosting;

internal sealed class DesktopShelfWindow : Window
{
    private Rect[] _previousFaces = [];
    private Rect[] _previousExclusions = [];
    private Rect[] _iconBounds = [];
    private Rect _regionWindowBounds = Rect.Empty;
    private bool _regionDirty = true;
    private DispatcherOperation? _pendingRegionUpdate;
    private HwndSource? _source;
    private EventHandler? _contentRenderedHandler;
    private bool _closing;

    internal DesktopShelfWindow(IDesktopContentView content)
    {
        HostedContent = content;
        Style = null; // This transparent physical shelf has its own window surface.
        Title = "Game Shelf - Desktop";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        var size = content.PreferredWindowSize;
        Width = size.Width;
        Height = size.Height;
        // Content alignment is content-specific (shelf = Top, Dock = Stretch) and is
        // configured by each adapter; do not force it here.
        Content = content.View;
        content.InteractiveBoundsInvalidated += OnInteractiveBoundsInvalidated;
        SizeChanged += InvalidateInputRegion;
        LayoutUpdated += OnLayoutUpdated;
        _contentRenderedHandler = (_, _) => SetIconBounds(_iconBounds);
        ContentRendered += _contentRenderedHandler;
    }

    /// <summary>Backward-compatible constructor for the existing Shelf view.</summary>
    internal DesktopShelfWindow(ShelfView shelf) : this(new ShelfDesktopContentView(shelf)) { }


    /// <summary>Constructor for the Dock view.</summary>
    internal DesktopShelfWindow(DockView dock) : this(new DockDesktopContentView(dock)) { }

    internal IDesktopContentView HostedContent { get; }

    /// <summary>Compatibility alias used by existing callers/tests; typed as the content abstraction.</summary>
    internal IDesktopContentView Shelf => HostedContent;

    internal nint Handle { get; private set; }
    internal event EventHandler? SurfaceLost;
    internal event EventHandler? DesktopDpiChanged;
    internal event EventHandler? RegionFailed;

    internal void CreateHandle()
    {
        Handle = new WindowInteropHelper(this).EnsureHandle();
        _source = HwndSource.FromHwnd(Handle);
        _source?.AddHook(WindowMessage);
        ApplyRegion([]); // Nothing can intercept input before layout/icon checks are ready.
    }

    internal void SetIconBounds(Rect[] bounds)
    {
        _iconBounds = bounds;
        _regionDirty = true;
        UpdateInputRegion(this, EventArgs.Empty);
    }

    internal void SetSuspended(bool suspended)
    {
        HostedContent.SetSuspended(suspended);
        if (suspended)
        {
            Hide();
            ApplyRegion([]);
            _previousFaces = _previousExclusions = [];
            _regionDirty = true;
            _pendingRegionUpdate?.Abort();
            _pendingRegionUpdate = null;
        }
        else
        {
            Show(); // ShowActivated is false; retain the existing physical placement.
            UpdateLayout();
            SetIconBounds(_iconBounds);
        }
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = DesktopRegionDiagnostics.Measure(DesktopRegionDiagnostics.Operation.LayoutUpdated);
#endif
        UpdateInputRegion(sender, e);
    }

    private void UpdateInputRegion(object? sender, EventArgs e)
    {
        if (!_regionDirty || _closing || HostedContent.IsSuspended || Handle == 0 || !DesktopNative.IsWindow(Handle)) return;
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = DesktopRegionDiagnostics.Measure(DesktopRegionDiagnostics.Operation.Update);
#endif
        var scale = VisualTreeHelper.GetDpi(this);
        if (!DesktopNative.GetWindowRect(Handle, out var windowRect)) return;
        _regionWindowBounds = windowRect.ToRect();
        _regionDirty = false;
        var bounds = HostedContent.GetInteractiveBounds();
        var faces = new Rect[bounds.Count];
        for (var index = 0; index < bounds.Count; index++)
        {
            var rect = bounds[index];
            // Keep the existing focus ring and 10-DIP blur/3-DIP shadow intact.
            // Layered-window pixels with zero alpha still pass input to Explorer.
            rect.Inflate(8, 8);
            var left = Math.Floor(rect.Left * scale.DpiScaleX);
            var top = Math.Floor(rect.Top * scale.DpiScaleY);
            faces[index] = new Rect(left, top,
                Math.Ceiling(rect.Right * scale.DpiScaleX) - left,
                Math.Ceiling(rect.Bottom * scale.DpiScaleY) - top);
        }
        var exclusions = new Rect[_iconBounds.Length];
        for (var index = 0; index < exclusions.Length; index++)
        {
            var rect = _iconBounds[index];
            exclusions[index] = new Rect(rect.X - windowRect.Left, rect.Y - windowRect.Top, rect.Width, rect.Height);
        }
        if (_previousFaces.AsSpan().SequenceEqual(faces) && _previousExclusions.AsSpan().SequenceEqual(exclusions)) return;
        try
        {
            ApplyRegion(faces, exclusions);
            _previousFaces = faces;
            _previousExclusions = exclusions;
        }
        catch (Win32Exception)
        {
            _regionDirty = true;
            if (RegionFailed is null) throw;
            RegionFailed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void InvalidateInputRegion(object? sender, EventArgs e) => _regionDirty = true;

    private void OnInteractiveBoundsInvalidated(object? sender, EventArgs e)
    {
        // Transform-animated views (Dock) move/fade without layout. Consume
        // their rendered bounds through the existing coalesced dispatcher update; keep
        // Shelf's layout-driven path intact.
        if (HostedContent.UsesTransformMotion) ScheduleInputRegionUpdate();
        else InvalidateInputRegion(sender, e);
    }

    private void ScheduleInputRegionUpdate()
    {
        _regionDirty = true;
        if (_pendingRegionUpdate is { Status: DispatcherOperationStatus.Pending }) return;
        _pendingRegionUpdate = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _pendingRegionUpdate = null;
            UpdateInputRegion(this, EventArgs.Empty);
        });
    }

    private void ApplyRegion(Rect[] faces, Rect[]? exclusions = null)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = DesktopRegionDiagnostics.Measure(DesktopRegionDiagnostics.Operation.Apply);
#endif
        var region = DesktopNative.CreateRectRgn(0, 0, 0, 0);
        if (region == 0) throw new Win32Exception("Could not create the shelf input region.");
        try
        {
            foreach (var rect in faces) Combine(rect, 2); // RGN_OR
            foreach (var rect in exclusions ?? []) Combine(rect, 4); // RGN_DIFF: desktop icons have priority.
            if (DesktopNative.SetWindowRgn(Handle, region, true) == 0) throw new Win32Exception("Could not bound desktop input to the shelf.");
            region = 0; // Ownership transferred to Windows.
        }
        finally { if (region != 0) DesktopNative.DeleteObject(region); }

        void Combine(Rect rect, int operation)
        {
            var part = DesktopNative.CreateRectRgn((int)Math.Floor(rect.Left), (int)Math.Floor(rect.Top), (int)Math.Ceiling(rect.Right), (int)Math.Ceiling(rect.Bottom));
            if (part == 0) throw new Win32Exception("Could not create a shelf region rectangle.");
            try { if (DesktopNative.CombineRgn(region, region, part, operation) == 0) throw new Win32Exception("Could not combine shelf input regions."); }
            finally { DesktopNative.DeleteObject(part); }
        }
    }

    private nint WindowMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0047 && !_closing) // WM_WINDOWPOSCHANGED: screen-relative icon exclusions move with the child.
        {
            // SetWindowRgn also sends this message without moving/resizing the child.
            // Only a changed physical window rectangle invalidates those exclusions.
            if (!DesktopNative.GetWindowRect(Handle, out var bounds) || bounds.ToRect() != _regionWindowBounds)
                ScheduleInputRegionUpdate();
        }
        if (message == 0x0082 && !_closing) SurfaceLost?.Invoke(this, EventArgs.Empty); // WM_NCDESTROY
        if (message is 0x02E0 or 0x02E3)
        {
            ScheduleInputRegionUpdate();
            DesktopDpiChanged?.Invoke(this, EventArgs.Empty);
        }
        return 0;
    }

    internal void Release()
    {
        if (_closing) return;
        _closing = true;
        _pendingRegionUpdate?.Abort();
        _pendingRegionUpdate = null;
        HostedContent.InteractiveBoundsInvalidated -= OnInteractiveBoundsInvalidated;
        if (HostedContent is IDisposable disposableContent) disposableContent.Dispose();
        SizeChanged -= InvalidateInputRegion;
        LayoutUpdated -= OnLayoutUpdated;
        if (_contentRenderedHandler is not null)
        {
            ContentRendered -= _contentRenderedHandler;
            _contentRenderedHandler = null;
        }
        if (_source is { IsDisposed: false }) _source.RemoveHook(WindowMessage);
        // Destroy only our HWND; no detach/DPI reset is needed for a window being closed.
        Close();
    }
}
