using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameShelf.App.Hosting;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>Scene-to-host request for the shared Aurora ambient light.</summary>
public sealed record DockAuroraAmbientRequest(
    string Key,
    DockLaunchAnimationSpec Spec,
    IReadOnlyList<DockLaunchRgba> Palette,
    string? GameTintHex,
    bool HighContrast,
    double OriginFraction,
    TimeSpan Emergence);

/// <summary>Host boundary that renders Aurora ambient light outside the Dock view (live overlay or embedded preview).</summary>
public interface IDockAuroraAmbientPresenter
{
    IDockAuroraAmbientSession Begin(DockAuroraAmbientRequest request);
}

public interface IDockAuroraAmbientSession : IDisposable
{
    bool IsActive { get; }
    void BeginEmergence(TimeSpan duration);
    void CompleteFade(TimeSpan duration, Action? completed = null);
    void Cancel();
}

/// <summary>No-op ambient session used when no overlay host is available.</summary>
public sealed class NullAuroraAmbientSession : IDockAuroraAmbientSession
{
    private bool _completed;
    public bool IsActive => false;
    public void BeginEmergence(TimeSpan duration) { }
    public void CompleteFade(TimeSpan duration, Action? completed = null)
    {
        if (_completed) return;
        _completed = true;
        completed?.Invoke();
    }
    public void Cancel() { }
    public void Dispose() { }
}

/// <summary>No-op ambient boundary used when no overlay is available (detached tests/diagnostics).</summary>
public sealed class NullAuroraAmbientPresenter : IDockAuroraAmbientPresenter
{
    public static NullAuroraAmbientPresenter Instance { get; } = new();
    public IDockAuroraAmbientSession Begin(DockAuroraAmbientRequest request) => new NullAuroraAmbientSession();
}

/// <summary>
/// Top-level, click-through, non-activating overlay window hosting one ambient layer.
/// Positioned in physical pixels next to the actual taskbar edge; never fullscreen and
/// closed/released by its session on completion, cancellation, failure or app shutdown.
/// </summary>
public sealed class AuroraAmbientOverlay : Window
{
    private const int WmDpiChanged = 0x02E0;
    private readonly AuroraAmbientLayer _layer = new();
    private readonly AuroraOverlayPlacement _placement;
    private readonly DockAuroraAmbientRequest _request;
    private HwndSource? _source;
    private bool _boundsApplied;
    private bool _disposed;
    private double _dpiScale;

    public AuroraAmbientOverlay(AuroraOverlayPlacement placement, DockAuroraAmbientRequest request)
    {
        _placement = placement;
        _request = request;
        _dpiScale = placement.EffectiveDpiScale;
        Title = "Game Shelf Aurora";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = false;
        IsHitTestVisible = false;
        Focusable = false;
        UseLayoutRounding = false;
        SnapsToDevicePixels = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = _layer;
        // Explicit DIP bounds from the physical placement before the window is shown; the
        // ambient layer's desired size is near-zero until arranged, so WPF must not size it.
        ApplyDipBounds();
        SourceInitialized += (_, _) => OnSourceReady();
        Loaded += (_, _) => { ApplyDipBounds(); ApplyNativeBounds(); };
    }

    internal AuroraAmbientLayer Layer => _layer;
    internal AuroraOverlayPlacement Placement => _placement;
    internal bool NativeBoundsApplied => _boundsApplied;
    internal double DpiScale => _dpiScale;
    internal bool IsClickThrough
    {
        get
        {
            if (_source is null) return false;
            var style = DesktopNative.GetExStyle(_source.Handle);
            return (style & DesktopNative.WsExTransparent) != 0
                && (style & DesktopNative.WsExNoActivate) != 0
                && (style & DesktopNative.WsExToolWindow) != 0;
        }
    }

    public void ShowWithoutActivation()
    {
        if (_disposed) return;
        _layer.Configure(_request.Spec, _request.Palette, _placement.Edge, _placement.OriginFraction,
            HighContrastColor());
        ApplyDipBounds();
        Show();
        ApplyNativeBounds();
    }

    public void BeginEmergence(TimeSpan duration)
    {
        if (_disposed) return;
        _layer.BeginEmergence(duration);
    }

    private Color? HighContrastColor() => _request.HighContrast ? SystemColors.HighlightColor : null;

    private void OnSourceReady()
    {
        if (_disposed) return;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        try
        {
            var style = DesktopNative.GetExStyle(handle);
            style |= DesktopNative.WsExTransparent | DesktopNative.WsExNoActivate
                | DesktopNative.WsExToolWindow | DesktopNative.WsExLayered;
            DesktopNative.SetExStyle(handle, style);
        }
        catch { /* best effort styling; layered/transparent already prevents input for transparent pixels */ }
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WndProc);
        ApplyDipBounds();
        ApplyNativeBounds();
    }

    private void ApplyDipBounds()
    {
        if (_disposed || _placement.Rect.IsEmpty) return;
        var scale = double.IsFinite(_dpiScale) && _dpiScale > 0 ? _dpiScale : 1;
        Left = _placement.Rect.Left / scale;
        Top = _placement.Rect.Top / scale;
        Width = Math.Max(1, _placement.Rect.Width / scale);
        Height = Math.Max(1, _placement.Rect.Height / scale);
    }

    private void ApplyNativeBounds()
    {
        if (_disposed) return;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        var rect = _placement.Rect;
        if (rect.IsEmpty) return;
        var ok = DesktopNative.SetWindowPos(handle, 0, (int)Math.Round(rect.Left), (int)Math.Round(rect.Top),
            Math.Max(1, (int)Math.Round(rect.Width)), Math.Max(1, (int)Math.Round(rect.Height)),
            DesktopNative.NoActivateNoZOrderShowFlags);
        if (!ok) return;
        _boundsApplied = true;
        UpdateLayout();
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmDpiChanged)
        {
            var dpi = (uint)(wParam.ToInt64() & 0xFFFF);
            if (dpi > 0) _dpiScale = dpi / 96.0;
            // Reapply off the DPI-change message; WPF's own handling still runs.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed) return;
                ApplyDipBounds();
                ApplyNativeBounds();
            }));
            return 0;
        }
        if (message == 0x0021) // WM_MOUSEACTIVATE -> MA_NOACTIVATE
        {
            handled = true;
            return 3;
        }
        if (message == 0x0084) // WM_NCHITTEST -> HTTRANSPARENT
        {
            handled = true;
            return -1;
        }
        return 0;
    }

    public void CloseAndRelease()
    {
        if (_disposed) return;
        _disposed = true;
        _layer.Release();
        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
            _source = null;
        }
        try { Close(); } catch { /* already closed */ }
    }
}

/// <summary>Presenter for one live Dock view/window; owns its overlay session.</summary>
public sealed class AuroraOverlayPresenter : IDockAuroraAmbientPresenter, IDisposable
{
    private readonly Func<DockLaunchAnimationSpec, AuroraOverlayPlacement> _placement;
    private readonly List<OverlaySession> _sessions = [];
    private bool _disposed;

    public AuroraOverlayPresenter(Func<DockLaunchAnimationSpec, AuroraOverlayPlacement> placement)
    {
        _placement = placement;
    }

    public int ActiveSessionCount => _sessions.Count(session => session.IsActive);

    public IDockAuroraAmbientSession Begin(DockAuroraAmbientRequest request)
    {
        if (_disposed) return new NullAuroraAmbientSession();
        OverlaySession? session = null;
        try
        {
            session = new OverlaySession(this, request, _placement(request.Spec));
            _sessions.Add(session);
            session.Show();
            return session;
        }
        catch
        {
            // Never let an unavailable overlay delay or fail the launch. The scene still
            // completes its dock transition/ignition; cleanup restores everything.
            session?.Dispose();
            return new NullAuroraAmbientSession();
        }
    }

    private void Remove(OverlaySession session)
    {
        _sessions.Remove(session);
    }

    public void CancelAll()
    {
        foreach (var session in _sessions.ToArray()) session.Cancel();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelAll();
        _sessions.Clear();
    }

    private sealed class OverlaySession : IDockAuroraAmbientSession
    {
        private readonly AuroraOverlayPresenter _owner;
        private readonly AuroraAmbientOverlay _overlay;
        private bool _disposed;
        private bool _active = true;

        public OverlaySession(AuroraOverlayPresenter owner, DockAuroraAmbientRequest request, AuroraOverlayPlacement placement)
        {
            _owner = owner;
            _overlay = new AuroraAmbientOverlay(placement, request);
        }

        public bool IsActive => _active && !_disposed;

        public void Show()
        {
            _overlay.ShowWithoutActivation();
        }

        public void BeginEmergence(TimeSpan duration)
        {
            if (_disposed) return;
            _overlay.BeginEmergence(duration);
        }

        public void CompleteFade(TimeSpan duration, Action? completed = null)
        {
            if (_disposed)
            {
                completed?.Invoke();
                return;
            }
            _active = false;
            _overlay.Layer.CompleteFade(duration, () =>
            {
                completed?.Invoke();
                Dispose();
            });
        }

        public void Cancel()
        {
            if (_disposed) return;
            _active = false;
            _overlay.Layer.Cancel();
            Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _active = false;
            _overlay.CloseAndRelease();
            _owner.Remove(this);
        }
    }
}

/// <summary>Presenter for the embedded Settings preview (never creates a real desktop overlay).</summary>
public sealed class EmbeddedAuroraPresenter : IDockAuroraAmbientPresenter
{
    private readonly Panel _host;
    private readonly AuroraGlowEdge _edge;
    private readonly Func<Color?> _highContrastColor;
    private AuroraAmbientLayer? _layer;

    public EmbeddedAuroraPresenter(Panel host, AuroraGlowEdge edge = AuroraGlowEdge.Bottom, Func<Color?>? highContrastColor = null)
    {
        _host = host;
        _edge = edge;
        _highContrastColor = highContrastColor ?? (() => null);
    }

    internal AuroraAmbientLayer? Layer => _layer;
    internal int ActiveLayerCount => _host.Children.OfType<AuroraAmbientLayer>().Count(layer => layer.IsActive);

    public IDockAuroraAmbientSession Begin(DockAuroraAmbientRequest request)
    {
        Cancel();
        var layer = new AuroraAmbientLayer();
        _layer = layer;
        _host.Children.Add(layer);
        layer.Configure(request.Spec, request.Palette, _edge, request.OriginFraction, _highContrastColor());
        return new EmbeddedSession(this, layer);
    }

    public void Cancel()
    {
        foreach (var layer in _host.Children.OfType<AuroraAmbientLayer>().ToArray())
        {
            layer.Cancel();
            layer.Release();
            _host.Children.Remove(layer);
        }
        _layer = null;
    }

    private sealed class EmbeddedSession : IDockAuroraAmbientSession
    {
        private readonly EmbeddedAuroraPresenter _owner;
        private readonly AuroraAmbientLayer _layer;
        private bool _disposed;
        private bool _active = true;

        public EmbeddedSession(EmbeddedAuroraPresenter owner, AuroraAmbientLayer layer)
        {
            _owner = owner;
            _layer = layer;
        }

        public bool IsActive => _active && !_disposed;

        public void BeginEmergence(TimeSpan duration)
        {
            if (_disposed) return;
            _layer.BeginEmergence(duration);
        }

        public void CompleteFade(TimeSpan duration, Action? completed = null)
        {
            if (_disposed)
            {
                completed?.Invoke();
                return;
            }
            _active = false;
            _layer.CompleteFade(duration, () =>
            {
                completed?.Invoke();
                Dispose();
            });
        }

        public void Cancel()
        {
            if (_disposed) return;
            _active = false;
            Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _active = false;
            _layer.Cancel();
            _layer.Release();
            if (_owner._host.Children.Contains(_layer)) _owner._host.Children.Remove(_layer);
            if (ReferenceEquals(_owner._layer, _layer)) _owner._layer = null;
        }
    }
}
