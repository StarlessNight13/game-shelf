using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using GameShelf.App.Hosting;

namespace GameShelf.App.Details;

/// <summary>A transparent top-level window placed in physical pixels, off the taskbar and Alt+Tab.</summary>
internal sealed class SpotlightWindow : Window
{
    private readonly bool _clickThrough;
    private Rect _bounds;
    private double _scale;

    /// <param name="clickThrough">For the light, which must never take a click or the focus.</param>
    internal SpotlightWindow(string title, bool clickThrough)
    {
        _clickThrough = clickThrough;
        Title = title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = !clickThrough;
        IsHitTestVisible = !clickThrough;
        Focusable = !clickThrough;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SourceInitialized += (_, _) => Initialize();
    }

    internal void Place(Rect bounds, double scale)
    {
        (_bounds, _scale) = (bounds, scale);
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0)
        {
            (Left, Top, Width, Height) = (bounds.Left / scale, bounds.Top / scale, bounds.Width / scale, bounds.Height / scale);
            return;
        }
        DesktopNative.SetWindowPos(handle, 0, (int)bounds.Left, (int)bounds.Top, (int)bounds.Width, (int)bounds.Height,
            0x0010 | 0x0004); // NOACTIVATE | NOZORDER
    }

    private void Initialize()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var style = DesktopNative.GetExStyle(handle) | DesktopNative.WsExToolWindow;
        if (_clickThrough) style |= DesktopNative.WsExTransparent | DesktopNative.WsExNoActivate;
        DesktopNative.SetExStyle(handle, style);
        HwndSource.FromHwnd(handle)?.AddHook(OnMessage);
        Place(_bounds, _scale);
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        // Moving to a monitor with another scale makes WPF resize the window; put it back afterwards.
        if (message == 0x02E0) Dispatcher.BeginInvoke(() => { if (IsLoaded) Place(_bounds, _scale); });
        return 0;
    }
}
