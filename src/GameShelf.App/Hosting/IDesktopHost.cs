using System.Windows;

namespace GameShelf.App.Hosting;

public enum DesktopHostMode { Preview, Desktop }

/// <summary>All bounds are physical screen pixels, including negative monitor origins.</summary>
public sealed record DesktopMonitor(string DeviceName, Rect Bounds, Rect WorkArea, bool IsPrimary)
{
    public override string ToString() => DeviceName + (IsPrimary ? " (primary)" : "");
}

public interface IDesktopHost : IDisposable
{
    DesktopHostMode Mode { get; }
    string Status { get; }
    bool IsSuspended { get; }
    bool IsAttaching { get; }
    IReadOnlyList<DesktopMonitor> Monitors { get; }
    event EventHandler? StateChanged;
    Task SetModeAsync(DesktopHostMode mode, string? monitorDevice = null);
}
