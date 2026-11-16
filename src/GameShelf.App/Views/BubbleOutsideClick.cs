using System.Runtime.InteropServices;
using System.Windows.Interop;
using GameShelf.App.Hosting;

namespace GameShelf.App.Views;

/// <summary>Collapses the Action Bubble ring on outside clicks without consuming them.</summary>
internal sealed class BubbleOutsideClick : IDisposable
{
    private readonly ActionBubbleView _view;
    private readonly MouseCallback _callback;
    private nint _hook;

    internal BubbleOutsideClick(ActionBubbleView view)
    {
        _view = view;
        _callback = OnMouseInput;
        _hook = SetWindowsHookEx(14, _callback, GetModuleHandle(null), 0); // WH_MOUSE_LL
    }

    internal bool IsActive => _hook != 0;

    private nint OnMouseInput(int code, nint message, nint data)
    {
        try
        {
            if (code >= 0 && message is 0x0201 or 0x0204 or 0x0207 or 0x020B
                && _view.IsExpanded && !_view.IsSuspended)
            {
                var point = Marshal.PtrToStructure<MouseData>(data).Point;
                var screenPoint = new System.Windows.Point(point.X, point.Y);
                if (System.Windows.PresentationSource.FromVisual(_view) is HwndSource source)
                {
                    bool inside;
                    try
                    {
                        if (DesktopNative.GetWindowRect(source.Handle, out var bounds)
                            && (point.X < bounds.Left || point.X >= bounds.Right
                                || point.Y < bounds.Top || point.Y >= bounds.Bottom))
                        {
                            inside = false;
                        }
                        else
                        {
                            var local = _view.PointFromScreen(screenPoint);
                            inside = _view.GetInteractiveBounds().Any(rect => rect.Contains(local));
                        }
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        inside = true; // tolerate errors; do not collapse on uncertainty
                    }

                    if (!inside)
                    {
                        _view.Dispatcher.BeginInvoke(() =>
                        {
                            if (_view.IsExpanded && !_view.IsSuspended) _view.SetExpanded(false);
                        });
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Never let an exception escape a WH_MOUSE_LL callback.
        }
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