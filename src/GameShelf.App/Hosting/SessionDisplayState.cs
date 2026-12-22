using System.Runtime.InteropServices;

namespace GameShelf.App.Hosting;

/// <summary>Session lock and console display state, delivered as messages to the host's hidden window.</summary>
internal sealed class SessionDisplayState : IDisposable
{
    internal static readonly Guid ConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");
    private nint _sessionWindow;
    private nint _power;

    internal bool IsLocked { get; private set; }
    internal bool IsDisplayOff { get; private set; }
    internal bool IsUnseen => IsLocked || IsDisplayOff;

    /// <summary>A failed registration only means that its signal never pauses anything.</summary>
    internal void Register(nint window)
    {
        if (DesktopNative.WTSRegisterSessionNotification(window, 0)) _sessionWindow = window; // This session only.
        var setting = ConsoleDisplayState;
        _power = DesktopNative.RegisterPowerSettingNotification(window, ref setting, 0); // Also reports the current state.
    }

    /// <summary>Returns true when a window message changed what the user can see.</summary>
    internal bool Process(int message, nint wParam, nint lParam)
    {
        var before = (IsLocked, IsDisplayOff);
        if (message == 0x02B1 && wParam == 7) IsLocked = true; // WM_WTSSESSION_CHANGE, WTS_SESSION_LOCK.
        else if (message == 0x02B1 && wParam == 8) IsLocked = IsDisplayOff = false; // Unlocking needs a lit display.
        else if (message == 0x0218 && wParam == 7) IsDisplayOff = false; // User-triggered resume.
        else if (message == 0x0218 && wParam == 0x8013 && lParam != 0 // PBT_POWERSETTINGCHANGE: GUID, length, data.
            && Marshal.PtrToStructure<Guid>(lParam) == ConsoleDisplayState && Marshal.ReadInt32(lParam, 16) >= 4)
            IsDisplayOff = Marshal.ReadInt32(lParam, 20) == 0; // 0 off, 1 on, 2 dimmed (still visible).
        return before != (IsLocked, IsDisplayOff);
    }

    public void Dispose()
    {
        if (_sessionWindow != 0) DesktopNative.WTSUnRegisterSessionNotification(_sessionWindow);
        if (_power != 0) DesktopNative.UnregisterPowerSettingNotification(_power);
        _sessionWindow = _power = 0;
    }
}
