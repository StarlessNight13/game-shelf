using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using GameShelf.App.Hosting;

namespace GameShelf.Hosting.SmokeTests;

// Test-only message history. No region queries, logging or allocation in the hook.
internal sealed class NativeRegionHistory : IDisposable
{
    private readonly HwndSource? _source;
    private readonly HwndSourceHook _hook;
    private readonly Entry[] _entries = new Entry[64];
    private int _next, _count;

    internal NativeRegionHistory(DesktopShelfWindow window)
    {
        _source = HwndSource.FromHwnd(window.Handle);
        _hook = Observe;
        _source?.AddHook(_hook);
    }

    private nint Observe(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message is not (0x0005 or 0x000F or 0x0018 or 0x0046 or 0x0047 or 0x007D or 0x0082 or 0x02E0 or 0x031A or 0x031E)) return 0;
        var position = message is 0x0046 or 0x0047 ? ReadPosition(lParam) : default;
        _entries[_next] = new(Stopwatch.GetTimestamp(), message, wParam, position);
        _next = (_next + 1) % _entries.Length;
        _count = Math.Min(_count + 1, _entries.Length);
        return 0;
    }

    private static WindowPosition ReadPosition(nint pointer)
    {
        if (pointer == 0) return default;
        var offset = 2 * nint.Size;
        return new()
        {
            X = Marshal.ReadInt32(pointer, offset), Y = Marshal.ReadInt32(pointer, offset + 4),
            Width = Marshal.ReadInt32(pointer, offset + 8), Height = Marshal.ReadInt32(pointer, offset + 12),
            Flags = unchecked((uint)Marshal.ReadInt32(pointer, offset + 16))
        };
    }

    internal string Describe()
    {
        var text = new StringBuilder("Native message history (QPC, message, parameter, position/flags):");
        for (var index = 0; index < _count; index++)
        {
            var entry = _entries[(_next - _count + index + _entries.Length) % _entries.Length];
            text.AppendLine().Append($"{entry.Qpc} 0x{entry.Message:X} {entry.Parameter} "
                + $"{entry.Position.X},{entry.Position.Y},{entry.Position.Width},{entry.Position.Height} flags=0x{entry.Position.Flags:X}");
        }
        return text.ToString();
    }

    public void Dispose() { if (_source is { IsDisposed: false }) _source.RemoveHook(_hook); }

    private struct WindowPosition
    {
        public int X, Y, Width, Height;
        public uint Flags;
    }
    private readonly record struct Entry(long Qpc, int Message, nint Parameter, WindowPosition Position);
}
