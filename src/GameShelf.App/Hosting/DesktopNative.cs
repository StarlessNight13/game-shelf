using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace GameShelf.App.Hosting;

internal static class DesktopNative
{
    internal const int GwlStyle = -16;
    internal const int GwlExStyle = -20;
    internal const int WsExToolWindow = 0x00000080;
    internal const int WsExTransparent = 0x00000020;
    internal const int WsExLayered = 0x00080000;
    internal const int WsExNoActivate = 0x08000000;
    internal const int WsExAppWindow = 0x00040000;
    internal const uint LwaAlpha = 0x00000002;
    internal const long WsChild = 0x40000000, WsPopup = 0x80000000;
    internal const uint PositionFlags = 0x0010 | 0x0020; // NOACTIVATE | FRAMECHANGED
    internal const uint NoActivateNoZOrderShowFlags = 0x0010 | 0x0004 | 0x0040; // NOACTIVATE | NOZORDER | SHOWWINDOW
    internal const uint EventObjectCreate = 0x8000, EventObjectHide = 0x8003, EventObjectLocationChange = 0x800B;
    internal const uint GwOwner = 4;
    internal const uint MonitorDefaultToNearest = 2;
    internal delegate bool WindowCallback(nint window, nint parameter);
    internal delegate bool MonitorCallback(nint monitor, nint dc, ref NativeRect rect, nint parameter);
    internal delegate void WinEventCallback(nint hook, uint eventId, nint window, int objectId, int childId, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        internal int Left, Top, Right, Bottom;
        internal readonly Rect ToRect() => new(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top));
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint { internal int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MonitorInfo
    {
        internal int Size;
        internal NativeRect Monitor, Work;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Device;
    }

    [DllImport("user32.dll")] internal static extern bool EnumWindows(WindowCallback callback, nint parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint FindWindowEx(nint parent, nint after, string className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
    private static extern int GetClassNameBuffer(nint window, ref char name, int length);
    [DllImport("user32.dll")] internal static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] internal static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] internal static extern nint GetCapture();
    [DllImport("user32.dll")] internal static extern bool ReleaseCapture();
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] internal static extern int GetFrameBounds(nint window, uint attribute, out NativeRect bounds, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] internal static extern int GetCloaked(nint window, uint attribute, out int cloaked, int size);
    [DllImport("shell32.dll")] internal static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] internal static extern int GetWindowRgnBox(nint window, out NativeRect bounds);
    [DllImport("user32.dll")] internal static extern bool GetLayeredWindowAttributes(nint window, out uint colorKey, out byte alpha, out uint flags);
    [DllImport("wtsapi32.dll")] internal static extern bool WTSRegisterSessionNotification(nint window, uint flags);
    [DllImport("wtsapi32.dll")] internal static extern bool WTSUnRegisterSessionNotification(nint window);
    [DllImport("user32.dll")] internal static extern nint RegisterPowerSettingNotification(nint recipient, ref Guid setting, uint flags);
    [DllImport("user32.dll")] internal static extern bool UnregisterPowerSettingNotification(nint registration);
    [DllImport("user32.dll")] internal static extern nint GetParent(nint window);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] internal static extern nint GetWindowDpiAwarenessContext(nint window);
    [DllImport("user32.dll")] internal static extern bool AreDpiAwarenessContextsEqual(nint first, nint second);
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint window);
    [DllImport("shcore.dll")] internal static extern int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] internal static extern nint MonitorFromRect(ref NativeRect rect, uint flags);
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint SetParent(nint child, nint parent);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] private static extern nint GetWindowLongPtr64(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)] private static extern int GetWindowLong32(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] private static extern nint SetWindowLongPtr64(nint window, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)] private static extern int SetWindowLong32(nint window, int index, int value);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool GetWindowRect(nint window, out NativeRect rect);
    [DllImport("user32.dll")] internal static extern bool ScreenToClient(nint window, ref NativePoint point);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] internal static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nuint result);
    [DllImport("user32.dll")] internal static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(nint hook);
    [DllImport("gdi32.dll")] internal static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] internal static extern bool SetRectRgn(nint region, int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] internal static extern int CombineRgn(nint target, nint first, nint second, int operation);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(nint region);
    [DllImport("user32.dll", SetLastError = true)] internal static extern int SetWindowRgn(nint window, nint region, bool redraw);

    internal static long GetStyle(nint window) => nint.Size == 8 ? GetWindowLongPtr64(window, GwlStyle).ToInt64() : (uint)GetWindowLong32(window, GwlStyle);
    internal static long GetExStyle(nint window) => nint.Size == 8 ? GetWindowLongPtr64(window, GwlExStyle).ToInt64() : (uint)GetWindowLong32(window, GwlExStyle);

    internal static void SetStyle(nint window, long style)
    {
        Marshal.SetLastPInvokeError(0);
        var previous = nint.Size == 8 ? SetWindowLongPtr64(window, GwlStyle, (nint)style) : (nint)SetWindowLong32(window, GwlStyle, unchecked((int)style));
        if (previous == 0 && Marshal.GetLastPInvokeError() != 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    internal static void SetExStyle(nint window, long style)
    {
        Marshal.SetLastPInvokeError(0);
        var previous = nint.Size == 8 ? SetWindowLongPtr64(window, GwlExStyle, (nint)style) : (nint)SetWindowLong32(window, GwlExStyle, unchecked((int)style));
        if (previous == 0 && Marshal.GetLastPInvokeError() != 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    internal static string ClassName(nint window)
    {
        Span<char> buffer = stackalloc char[256];
        var length = GetClassNameBuffer(window, ref MemoryMarshal.GetReference(buffer), buffer.Length);
        return length > 0 ? new string(buffer[..length]) : string.Empty;
    }

    internal static bool IsShellWindowClass(nint window)
    {
        Span<char> buffer = stackalloc char[256];
        var length = GetClassNameBuffer(window, ref MemoryMarshal.GetReference(buffer), buffer.Length);
        if (length <= 0) return false;
        ReadOnlySpan<char> name = buffer[..length];
        return name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "#32769";
    }

    /// <summary>Effective DPI scale (DIP to physical) of the monitor nearest a physical-pixel rect, or null when unavailable.</summary>
    internal static double? GetDpiScaleForPhysicalRect(Rect physicalRect)
    {
        if (physicalRect.IsEmpty || !double.IsFinite(physicalRect.Left) || !double.IsFinite(physicalRect.Top)
            || !double.IsFinite(physicalRect.Width) || !double.IsFinite(physicalRect.Height)) return null;
        try
        {
            var native = new NativeRect
            {
                Left = (int)Math.Round(physicalRect.Left),
                Top = (int)Math.Round(physicalRect.Top),
                Right = (int)Math.Round(physicalRect.Right),
                Bottom = (int)Math.Round(physicalRect.Bottom)
            };
            var monitor = MonitorFromRect(ref native, MonitorDefaultToNearest);
            if (monitor == 0) return null;
            // shcore GetDpiForMonitor returns an HRESULT; MDT_EFFECTIVE_DPI = 0.
            if (GetDpiForMonitor(monitor, 0, out var dpiX, out _) != 0) return null;
            return dpiX > 0 ? dpiX / 96.0 : null;
        }
        catch { return null; }
    }

    internal static IReadOnlyList<DesktopMonitor> GetMonitors()
    {
        var monitors = new List<DesktopMonitor>();
        EnumDisplayMonitors(0, 0, (nint monitor, nint dc, ref NativeRect rect, nint parameter) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
            if (GetMonitorInfo(monitor, ref info)) monitors.Add(new(info.Device, info.Monitor.ToRect(), info.Work.ToRect(), (info.Flags & 1) != 0));
            return true;
        }, 0);
        return monitors.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.DeviceName, StringComparer.Ordinal).ToArray();
    }
}
