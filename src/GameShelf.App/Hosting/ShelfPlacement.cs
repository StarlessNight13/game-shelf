using System.Windows;

namespace GameShelf.App.Hosting;

internal static class ShelfPlacement
{
    public static Rect Calculate(Rect workArea, double width, double height, double scale, double horizontal, double bottom)
    {
        width = Math.Min(width, workArea.Width);
        height = Math.Min(height, workArea.Height);
        return new(workArea.Left + (workArea.Width - width) * Math.Clamp(horizontal, 0, 1),
            Math.Max(workArea.Top, workArea.Bottom - height - Math.Clamp(bottom, 0, 200) * scale), width, height);
    }

    /// <summary>Physical pixels; clamps the full drawing surface, including its gutters.</summary>
    public static Rect Clamp(Rect workArea, Rect requested)
    {
        var width = Math.Min(requested.Width, workArea.Width);
        var height = Math.Min(requested.Height, workArea.Height);
        return new(Math.Clamp(requested.Left, workArea.Left, workArea.Right - width),
            Math.Clamp(requested.Top, workArea.Top, workArea.Bottom - height), width, height);
    }
}
