using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace GameShelf.App.Background;

public sealed class TrayController : IDisposable
{
    private const int CallbackMessage = 0x8001;
    private readonly HwndSource _source;
    private readonly ContextMenu _menu = new();
    private readonly uint _taskbarCreated;
    private NotifyIconData _data;
    private nint _ownedIcon;
    private bool _disposed;
    public bool IsAvailable { get; private set; }
    public event EventHandler? AvailabilityChanged;
    public event EventHandler? ShowRequested;
    internal nint Handle => _source.Handle;
    internal ContextMenu Menu => _menu;

    public uint PauseMessage { get; set; }
    public Func<bool, bool>? SetPauseRequested { get; set; }

    public TrayController(Action show, Action settings, Action refresh, Action preview, Action hide, Action exit,
        string? controlWindowName = null, Action? togglePause = null, Func<bool>? isPaused = null)
    {
        _source = new HwndSource(new HwndSourceParameters(controlWindowName ?? "Game Shelf tray")
        { WindowStyle = unchecked((int)0x80000000), Width = 0, Height = 0, PositionX = -32000, PositionY = -32000 });
        _source.AddHook(Message);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        ShowRequested += (_, _) => show();
        Add("Show controls", show);
        Add("Settings…", settings);
        Add("Refresh library", refresh);
        Add("Preview mode", preview);
        Add("Hide desktop controls", hide);
        if (togglePause is not null)
        {
            var pause = new MenuItem { Header = "Pause Game Shelf", IsCheckable = true };
            pause.Click += (_, _) => togglePause();
            _menu.Opened += (_, _) => pause.IsChecked = isPaused?.Invoke() == true;
            _menu.Items.Add(pause);
        }
        _menu.Items.Add(new Separator());
        Add("Exit", exit);
        _menu.Closed += (_, _) => PostMessage(_source.Handle, 0, 0, 0);
        // The app's own icon, read from the exe; the stock application icon is only a fallback
        // (for example when hosted by dotnet.exe during development).
        _ownedIcon = LoadAppIcon();
        _data = new NotifyIconData
        {
            Size = Marshal.SizeOf<NotifyIconData>(), Window = _source.Handle, Id = 1,
            Flags = 1 | 2 | 4 | 128, Callback = CallbackMessage, Icon = _ownedIcon != 0 ? _ownedIcon : LoadIcon(0, (nint)32512),
            Tip = "Game Shelf", Info = "", InfoTitle = ""
        };
        Recreate();
    }

    /// <summary>Small (system tray size) icon embedded in the running exe, or 0 when it has none.</summary>
    private static nint LoadAppIcon()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path) || !string.Equals(Path.GetFileName(path), "GameShelf.App.exe", StringComparison.OrdinalIgnoreCase))
            return 0;
        nint[] small = [0];
        return ExtractIconEx(path, 0, null, small, 1) >= 1 ? small[0] : 0;
    }

    private void Add(string text, Action action)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => action();
        _menu.Items.Add(item);
    }

    internal void Recreate()
    {
        if (_disposed) return;
        ShellNotifyIcon(2, ref _data);
        IsAvailable = ShellNotifyIcon(0, ref _data);
        if (IsAvailable) { _data.Version = 4; IsAvailable = ShellNotifyIcon(4, ref _data); }
        if (!IsAvailable) ShellNotifyIcon(2, ref _data);
        AvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    private nint Message(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (_disposed) return 0;
        if (PauseMessage != 0 && message == PauseMessage && SetPauseRequested is not null)
        {
            handled = true;
            return SetPauseRequested(wParam != 0) ? 2 : 1;
        }
        if (_taskbarCreated != 0 && message == _taskbarCreated) Recreate();
        if (message == CallbackMessage)
        {
            handled = true;
            var notification = lParam.ToInt64() & 0xffff;
            if (notification is 0x400 or 0x401) ShowRequested?.Invoke(this, EventArgs.Empty);
            if (notification == 0x7b)
            {
                SetForegroundWindow(_source.Handle);
                _menu.Placement = PlacementMode.MousePoint;
                _menu.IsOpen = true;
            }
        }
        return 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _menu.IsOpen = false;
        ShellNotifyIcon(2, ref _data);
        IsAvailable = false;
        _source.RemoveHook(Message);
        _source.Dispose();
        // LoadIcon returns a shared system icon (never destroyed); the extracted app icon is ours to release.
        if (_ownedIcon != 0) { DestroyIcon(_ownedIcon); _ownedIcon = 0; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShellNotifyIcon(uint action, ref NotifyIconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll")] private static extern nint LoadIcon(nint instance, nint name);
    [DllImport("shell32.dll", EntryPoint = "ExtractIconExW", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, nint[]? large, nint[]? small, uint count);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
}
