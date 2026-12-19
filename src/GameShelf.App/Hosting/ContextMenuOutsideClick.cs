using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using GameShelf.App.Views;

namespace GameShelf.App.Hosting;

/// <summary>Dismisses an open menu or dropdown even when an outside click goes directly to Explorer.</summary>
internal sealed class ContextMenuOutsideClick : IDisposable
{
    private readonly System.Windows.Media.Visual _popup;
    private readonly Func<bool> _isOpen;
    private readonly Action _close;
    private readonly ShelfView _shelf;
    private readonly MouseCallback _callback;
    private nint _hook;

    internal ContextMenuOutsideClick(ContextMenu menu, ShelfView shelf)
        : this(menu, () => menu.IsOpen, () => menu.IsOpen = false, shelf) { }

    /// <param name="popup">Any visual hosted in the popup window whose bounds count as inside.</param>
    internal ContextMenuOutsideClick(System.Windows.Media.Visual popup, Func<bool> isOpen, Action close, ShelfView shelf)
    {
        _popup = popup;
        _isOpen = isOpen;
        _close = close;
        _shelf = shelf;
        _callback = OnMouseInput;
        _hook = SetWindowsHookEx(14, _callback, GetModuleHandle(null), 0); // WH_MOUSE_LL
    }

    internal bool IsActive => _hook != 0;

    private nint OnMouseInput(int code, nint message, nint data)
    {
        // Observe only button-down while this popup exists. Never consume clicks.
        try
        {
            if (code >= 0 && message is 0x0201 or 0x0204 or 0x0207 or 0x020B && _isOpen())
            {
                var point = Marshal.PtrToStructure<MouseData>(data).Point;
                if (System.Windows.PresentationSource.FromVisual(_popup) is HwndSource source
                    && DesktopNative.GetWindowRect(source.Handle, out var bounds)
                    && (point.X < bounds.Left || point.X >= bounds.Right || point.Y < bounds.Top || point.Y >= bounds.Bottom))
                {
                    // Leave clicks within the shelf to WPF's normal popup capture. Closing and
                    // rearranging cases before delivery could otherwise change the game under the pointer.
                    if (System.Windows.PresentationSource.FromVisual(_shelf) is HwndSource shelfSource
                        && DesktopNative.WindowFromPoint(point) == shelfSource.Handle)
                    {
                        var local = _shelf.PointFromScreen(new System.Windows.Point(point.X, point.Y));
                        if (_shelf.GetInteractiveBounds().Any(rect => rect.Contains(local)))
                            return CallNextHookEx(0, code, message, data);
                    }
                    // Release WPF and Win32 popup capture synchronously before Windows routes the outside button-down.
                    // ContextMenu.IsOpen = false can defer Popup destruction, leaving GetCapture() on the popup HWND.
                    System.Windows.Input.Mouse.Capture(null);
                    if (DesktopNative.GetCapture() == source.Handle) DesktopNative.ReleaseCapture();
                    _close();
                }
            }
        }
        catch (InvalidOperationException) { /* The popup may already be disconnected during close. */ }
        return CallNextHookEx(0, code, message, data);
    }

    public void Dispose()
    {
        if (_hook == 0) return;
        UnhookWindowsHookEx(_hook);
        _hook = 0;
        GC.KeepAlive(_callback);
    }

    private delegate nint MouseCallback(int code, nint message, nint data);
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        internal DesktopNative.NativePoint Point;
        internal uint MouseDataValue, Flags, Time;
        internal nuint ExtraInfo;
    }
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int type, MouseCallback callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
