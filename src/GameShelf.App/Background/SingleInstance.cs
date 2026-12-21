using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace GameShelf.App.Background;

/// <summary>One writer per user, data directory and interactive session; no polling or argument forwarding.</summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly bool _owns;
    public uint ActivationMessage { get; }
    public string ControlWindowName { get; }
    public uint PauseMessage { get; }
    public bool IsPrimary => _owns;

    public SingleInstance(string dataDirectory)
    {
        var identity = WindowsIdentity.GetCurrent().User!.Value + "|" + dataDirectory.ToUpperInvariant();
        var suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        var name = "GameShelf." + suffix;
        ControlWindowName = name + ".Control";
        PauseMessage = RegisterWindowMessage(name + ".Pause");
        ActivationMessage = RegisterWindowMessage(name + ".ShowControls");
        _mutex = new Mutex(true, @"Local\" + name, out _owns);
        if (!_owns && ActivationMessage != 0) PostMessage((nint)0xffff, ActivationMessage, 0, 0);
    }

    public void Dispose() { if (_owns) _mutex.ReleaseMutex(); _mutex.Dispose(); }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
