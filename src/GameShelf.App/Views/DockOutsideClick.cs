using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows;

namespace GameShelf.App.Views;

/// <summary>Scoped, non-consuming dismissal for a Dock popup that is open over Explorer.</summary>
internal sealed class DockOutsideClick : IDisposable
{
    private readonly Visual _popup;
    private readonly Func<bool> _isOpen;
    private readonly Action _close;
    private readonly Callback _callback;
    private nint _hook;

    internal DockOutsideClick(Visual popup, Func<bool> isOpen, Action close, DockView owner)
    {
        _popup = popup; _isOpen = isOpen; _close = close;
        _callback = OnMouse;
        _hook = SetWindowsHookEx(14, _callback, GetModuleHandle(null), 0);
    }

    private nint OnMouse(int code, nint message, nint data)
    {
        try
        {
            if (code >= 0 && message is 0x0201 or 0x0204 or 0x0207 or 0x020B && _isOpen()
                && PresentationSource.FromVisual(_popup) is HwndSource source
                && GetWindowRect(source.Handle, out var rect))
            {
                var point = Marshal.PtrToStructure<MouseData>(data).Point;
                if (point.X < rect.Left || point.X >= rect.Right || point.Y < rect.Top || point.Y >= rect.Bottom)
                    _close();
            }
        }
        catch (InvalidOperationException) { }
        return CallNextHookEx(0, code, message, data);
    }

    public void Dispose()
    {
        if (_hook == 0) return;
        UnhookWindowsHookEx(_hook); _hook = 0; GC.KeepAlive(_callback);
    }

    private delegate nint Callback(int code, nint message, nint data);
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseData { internal NativePoint Point; internal uint MouseDataValue, Flags, Time; internal nuint ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { internal int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)] private static extern nint SetWindowsHookEx(int type, Callback callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
