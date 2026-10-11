using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using GameShelf.App.Presentation;
using GameShelf.App.Views;

namespace GameShelf.App.Hosting;

internal sealed class DesktopShelfWindow : Window
{
    private Rect[] _previousRegion = [];
    private Rect[] _iconBounds = [];
    private HwndSource? _source;
    private bool _closing;

    internal DesktopShelfWindow(ShelfView shelf)
    {
        Shelf = shelf;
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
        Width = 1040 * shelf.ItemScale;
        Height = shelf.Height + 8; // Drawing gutter for the existing case shadows/focus ring.
        shelf.VerticalAlignment = VerticalAlignment.Top;
        Content = shelf;
        LayoutUpdated += UpdateInputRegion;
        ContentRendered += (_, _) => SetIconBounds(_iconBounds);
    }

    internal ShelfView Shelf { get; }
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
        _previousRegion = [];
        UpdateInputRegion(this, EventArgs.Empty);
    }

    internal void SetSuspended(bool suspended)
    {
        Shelf.SetSuspended(suspended);
        if (suspended)
        {
            Hide();
            ApplyRegion([]);
            _previousRegion = [];
        }
        else
        {
            Show(); // ShowActivated is false; retain the existing physical placement.
            UpdateLayout();
            SetIconBounds(_iconBounds);
        }
    }

    private void UpdateInputRegion(object? sender, EventArgs e)
    {
        if (_closing || Shelf.IsSuspended || Handle == 0 || !DesktopNative.IsWindow(Handle)) return;
        var scale = VisualTreeHelper.GetDpi(this);
        if (!DesktopNative.GetWindowRect(Handle, out var windowRect)) return;
        var decoratedFaces = Shelf.GetInteractiveBounds().Select(rect =>
        {
            // Keep the existing focus ring and 10-DIP blur/3-DIP shadow intact.
            // Layered-window pixels with zero alpha still pass input to Explorer.
            rect.Inflate(8, 8);
            return rect;
        });
        var faces = decoratedFaces.Select(rect => new Rect(
            Math.Floor(rect.Left * scale.DpiScaleX), Math.Floor(rect.Top * scale.DpiScaleY),
            Math.Ceiling(rect.Right * scale.DpiScaleX) - Math.Floor(rect.Left * scale.DpiScaleX),
            Math.Ceiling(rect.Bottom * scale.DpiScaleY) - Math.Floor(rect.Top * scale.DpiScaleY))).ToArray();
        var exclusions = _iconBounds.Select(rect => new Rect(rect.X - windowRect.Left, rect.Y - windowRect.Top, rect.Width, rect.Height)).ToArray();
        var signature = faces.Concat(exclusions).ToArray();
        if (_previousRegion.SequenceEqual(signature)) return;
        try
        {
            ApplyRegion(faces, exclusions);
            _previousRegion = signature;
        }
        catch (Win32Exception)
        {
            if (RegionFailed is null) throw;
            RegionFailed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ApplyRegion(Rect[] faces, Rect[]? exclusions = null)
    {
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
            Dispatcher.BeginInvoke(() => UpdateInputRegion(this, EventArgs.Empty));
        if (message == 0x0082 && !_closing) SurfaceLost?.Invoke(this, EventArgs.Empty); // WM_NCDESTROY
        if (message is 0x02E0 or 0x02E3) DesktopDpiChanged?.Invoke(this, EventArgs.Empty);
        return 0;
    }

    internal void Release()
    {
        if (_closing) return;
        _closing = true;
        LayoutUpdated -= UpdateInputRegion;
        if (_source is { IsDisposed: false }) _source.RemoveHook(WindowMessage);
        // Destroy only our HWND; no detach/DPI reset is needed for a window being closed.
        Close();
    }
}
