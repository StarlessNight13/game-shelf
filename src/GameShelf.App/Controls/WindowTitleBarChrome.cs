using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GameShelf.App.Controls;

/// <summary>
/// Styles native DWM window title bars on Fluent dark dialogs so the caption strip
/// remains visually distinct from the dark window body in active and inactive states,
/// while yielding back to system colors under High Contrast and failing silently on Windows 10.
/// </summary>
internal static class WindowTitleBarChrome
{
    internal const uint DwmwaUseImmersiveDarkMode = 20;
    internal const uint DwmwaCaptionColor = 35;
    internal const uint DwmwaTextColor = 36;
    internal const uint DwmwaColorDefault = 0xFFFFFFFFu;

    private const int WmSettingChange = 0x001A;
    private const int WmThemeChanged = 0x031A;
    private const int WmDwmCompositionChanged = 0x031E;
    private const int ENotImpl = unchecked((int)0x80004001);

    internal static readonly uint ActiveCaptionColor = ToColorRef(0x36, 0x3B, 0x44);
    internal static readonly uint ActiveTextColor = ToColorRef(0xF5, 0xF7, 0xFA);
    internal static readonly uint InactiveCaptionColor = ToColorRef(0x2E, 0x32, 0x3A);
    internal static readonly uint InactiveTextColor = ToColorRef(0xCB, 0xD0, 0xD9);

    private static readonly ConditionalWeakTable<Window, Attachment> Attachments = new();

    internal readonly record struct TitleBarPalette(bool UseDarkMode, uint CaptionColor, uint TextColor);

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int SetDwmAttribute(nint hwnd, uint attribute, ref uint value, int size);

    /// <summary>Packs RGB bytes into a Win32 COLORREF (0x00BBGGRR).</summary>
    internal static uint ToColorRef(byte red, byte green, byte blue) =>
        (uint)(red | (green << 8) | (blue << 16));

    internal static TitleBarPalette ResolvePalette(bool isActive, bool highContrast)
    {
        if (highContrast)
            return new TitleBarPalette(UseDarkMode: false, DwmwaColorDefault, DwmwaColorDefault);

        return isActive
            ? new TitleBarPalette(UseDarkMode: true, ActiveCaptionColor, ActiveTextColor)
            : new TitleBarPalette(UseDarkMode: true, InactiveCaptionColor, InactiveTextColor);
    }

    internal static void ApplyToHandle(nint handle, bool isActive, bool highContrast,
        Func<nint, uint, uint, int>? setAttribute = null)
    {
        if (handle == 0) return;

        var setter = setAttribute ?? SetAttributeSafe;
        var palette = ResolvePalette(isActive, highContrast);

        if (!highContrast)
            _ = setter(handle, DwmwaUseImmersiveDarkMode, palette.UseDarkMode ? 1u : 0u);

        _ = setter(handle, DwmwaCaptionColor, palette.CaptionColor);
        _ = setter(handle, DwmwaTextColor, palette.TextColor);
    }

    internal static void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (Attachments.TryGetValue(window, out var existing))
        {
            if (!existing.IsDisposed) return;
            Attachments.Remove(window);
        }

        var attachment = new Attachment(window);
        Attachments.Add(window, attachment);

        if (new WindowInteropHelper(window).Handle != 0)
            attachment.OnSourceReady();
    }

    internal static bool IsAttached(Window window) =>
        window is not null && Attachments.TryGetValue(window, out var attachment) && !attachment.IsDisposed;

    private static int SetAttributeSafe(nint handle, uint attribute, uint value)
    {
        try
        {
            return SetDwmAttribute(handle, attribute, ref value, sizeof(uint));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return ENotImpl;
        }
    }

    private sealed class Attachment
    {
        private readonly Window _window;
        private HwndSource? _hwndSource;
        private bool _sourceReady;
        private bool _systemParametersSubscribed;
        private bool _reapplyQueued;
        private bool _disposed;

        internal bool IsDisposed => _disposed;

        internal Attachment(Window window)
        {
            _window = window;
            _window.SourceInitialized += Window_SourceInitialized;
            _window.Loaded += Window_Loaded;
            _window.Activated += Window_ActivationChanged;
            _window.Deactivated += Window_ActivationChanged;
            _window.Closed += Window_Closed;
        }

        internal void OnSourceReady()
        {
            if (_disposed) return;

            if (!_sourceReady)
            {
                _sourceReady = true;
                if (PresentationSource.FromVisual(_window) is HwndSource source)
                {
                    _hwndSource = source;
                    _hwndSource.AddHook(WndProc);
                    _hwndSource.Disposed += HwndSource_Disposed;
                }
                SubscribeSystemParameters();
            }

            Apply();
            QueueReapply();
        }

        private void Window_SourceInitialized(object? sender, EventArgs e) => OnSourceReady();

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_sourceReady) QueueReapply();
        }

        private void Window_ActivationChanged(object? sender, EventArgs e)
        {
            if (_sourceReady) Apply();
        }

        private void Window_Closed(object? sender, EventArgs e) => Dispose();

        private void HwndSource_Disposed(object? sender, EventArgs e) => Dispose();

        private void SystemParameters_StaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_disposed || e.PropertyName != nameof(SystemParameters.HighContrast)) return;

            if (_window.Dispatcher.CheckAccess())
                QueueReapply();
            else
                _window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, QueueReapply);
        }

        private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
        {
            if (!_disposed && msg is WmThemeChanged or WmDwmCompositionChanged or WmSettingChange)
                QueueReapply();
            return 0;
        }

        private void Apply()
        {
            if (_disposed) return;
            var handle = new WindowInteropHelper(_window).Handle;
            if (handle == 0) return;
            ApplyToHandle(handle, _window.IsActive, SystemParameters.HighContrast);
        }

        private void QueueReapply()
        {
            if (_disposed || _reapplyQueued) return;
            _reapplyQueued = true;
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                _reapplyQueued = false;
                Apply();
            });
        }

        private void SubscribeSystemParameters()
        {
            if (_systemParametersSubscribed) return;
            _systemParametersSubscribed = true;
            SystemParameters.StaticPropertyChanged += SystemParameters_StaticPropertyChanged;
        }

        private void UnsubscribeSystemParameters()
        {
            if (!_systemParametersSubscribed) return;
            _systemParametersSubscribed = false;
            SystemParameters.StaticPropertyChanged -= SystemParameters_StaticPropertyChanged;
        }

        private void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _window.SourceInitialized -= Window_SourceInitialized;
            _window.Loaded -= Window_Loaded;
            _window.Activated -= Window_ActivationChanged;
            _window.Deactivated -= Window_ActivationChanged;
            _window.Closed -= Window_Closed;

            if (_hwndSource is not null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource.Disposed -= HwndSource_Disposed;
                _hwndSource = null;
            }

            UnsubscribeSystemParameters();
            Attachments.Remove(_window);
        }
    }
}
