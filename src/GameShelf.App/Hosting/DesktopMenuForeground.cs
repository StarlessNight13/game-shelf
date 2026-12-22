using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace GameShelf.App.Hosting;

internal sealed class DesktopMenuForeground : IDisposable
{
    private HwndSource? _menuHost;

    internal HwndSource? Open(Visual owner, UIElement target)
    {
        Dispose();
        if (PresentationSource.FromVisual(owner) is not HwndSource ownerSource
            || (DesktopNative.GetStyle(ownerSource.Handle) & DesktopNative.WsChild) == 0)
            return null;

        // Anchor the popup to our own top-level input queue instead of Explorer’s child.
        var origin = target.PointToScreen(new Point());
        var host = new HwndSource(new HwndSourceParameters("Game Shelf menu host")
        {
            WindowStyle = unchecked((int)DesktopNative.WsPopup) | 0x10000000, // WS_VISIBLE
            ExtendedWindowStyle = DesktopNative.WsExToolWindow,
            Width = 1, Height = 1, PositionX = (int)origin.X, PositionY = (int)origin.Y,
            UsesPerPixelOpacity = true
        });
        host.RootVisual = new Border();
        _menuHost = host;
        DesktopNative.SetForegroundWindow(host.Handle);
        return host;
    }

    internal void Release(HwndSource? host, bool deferDispose)
    {
        if (host is null) return;
        if (!host.IsDisposed) DesktopNative.PostMessage(host.Handle, 0, 0, 0);
        if (!deferDispose)
        {
            if (ReferenceEquals(_menuHost, host)) _menuHost = null;
            if (!host.IsDisposed) host.Dispose();
            return;
        }

        // Wait until MenuItem's InvokeClickAfterRender (Input priority) runs before destroying
        // the foreground owner, so opened dialogs inherit foreground rights.
        host.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (ReferenceEquals(_menuHost, host)) _menuHost = null;
            if (!host.IsDisposed) host.Dispose();
        });
    }

    public void Dispose()
    {
        var host = _menuHost;
        _menuHost = null;
        if (host is null || host.IsDisposed) return;
        DesktopNative.PostMessage(host.Handle, 0, 0, 0);
        host.Dispose();
    }
}
