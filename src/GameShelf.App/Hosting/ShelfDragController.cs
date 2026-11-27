using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using GameShelf.App.Controls;

namespace GameShelf.App.Hosting;

/// <summary>Opt-in pointer drag in physical pixels for either shelf window.</summary>
internal sealed class ShelfDragController : IDisposable
{
    private readonly FrameworkElement _grip;
    private readonly Func<Rect?> _workArea;
    private nint _handle;
    private Rect _bounds, _limit;
    private Point _pointer;
    private bool _enabled;

    internal ShelfDragController(FrameworkElement grip, Func<Rect?> workArea)
    {
        _grip = grip;
        _workArea = workArea;
        grip.MouseLeftButtonDown += MouseDown;
        grip.MouseMove += MouseMove;
        grip.MouseLeftButtonUp += MouseUp;
        grip.LostMouseCapture += CaptureLost;
        grip.Unloaded += Unloaded;
        IsEnabled = false;
    }

    internal bool IsEnabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (!value) EndDrag();
            // Clearing the local cursor restores the grip's own (the shelf board shows a hand).
            _grip.Cursor = value ? Cursors.SizeAll : null;
            _grip.ToolTip = value ? "Click for options. Drag to move the shelf within this monitor." : null;
        }
    }

    internal bool BeginDrag(Point screenPoint)
    {
        if (!IsEnabled || _workArea() is not Rect limit || limit.IsEmpty || limit.Width < 1 || limit.Height < 1
            || Window.GetWindow(_grip) is not { IsVisible: true } window) return false;
        var handle = new WindowInteropHelper(window).Handle;
        if (!DesktopNative.GetWindowRect(handle, out var bounds) || !Mouse.Capture(_grip)) return false;
        _handle = handle;
        _bounds = bounds.ToRect();
        _limit = limit;
        _pointer = screenPoint;
        return true;
    }

    internal void Move(Point screenPoint)
    {
        if (_handle == 0 || screenPoint == _pointer) return;
        // Consume motion even at an edge, so reversing moves immediately without a dead zone.
        var delta = screenPoint - _pointer;
        _pointer = screenPoint;
        var requested = _bounds;
        requested.Offset(delta);
        var bounded = ShelfPlacement.Clamp(_limit, requested);
        if (bounded == _bounds) return;
        var point = new DesktopNative.NativePoint { X = (int)Math.Round(bounded.Left), Y = (int)Math.Round(bounded.Top) };
        if ((DesktopNative.GetStyle(_handle) & DesktopNative.WsChild) != 0)
        {
            var parent = DesktopNative.GetParent(_handle);
            if (parent == 0 || !DesktopNative.ScreenToClient(parent, ref point)) { EndDrag(); return; }
        }
        if (!DesktopNative.SetWindowPos(_handle, 0, point.X, point.Y, (int)bounded.Width, (int)bounded.Height,
                0x0014)) // NOACTIVATE | NOZORDER: retain Explorer attachment and stacking.
        { EndDrag(); return; }
        _bounds = bounded;
    }

    internal void EndDrag()
    {
        _handle = 0;
        if (ReferenceEquals(Mouse.Captured, _grip)) Mouse.Capture(null);
    }

    private void MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_grip is ShelfMenu menu && menu.IsWidgetInteraction(e.OriginalSource)) return;
        if (e.LeftButton == MouseButtonState.Pressed && DesktopNative.GetCursorPos(out var point)
            && BeginDrag(new(point.X, point.Y))) e.Handled = true;
    }
    private void MouseMove(object sender, MouseEventArgs e)
    {
        if (_handle == 0) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
        if (DesktopNative.GetCursorPos(out var point)) Move(new(point.X, point.Y));
        e.Handled = true;
    }
    private void MouseUp(object sender, MouseButtonEventArgs e) { if (_handle != 0) { EndDrag(); e.Handled = true; } }
    private void CaptureLost(object sender, MouseEventArgs e) => _handle = 0;
    private void Unloaded(object sender, RoutedEventArgs e) => EndDrag();

    public void Dispose()
    {
        EndDrag();
        _grip.MouseLeftButtonDown -= MouseDown;
        _grip.MouseMove -= MouseMove;
        _grip.MouseLeftButtonUp -= MouseUp;
        _grip.LostMouseCapture -= CaptureLost;
        _grip.Unloaded -= Unloaded;
    }
}
