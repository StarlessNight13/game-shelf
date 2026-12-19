using System.Windows.Media;

namespace GameShelf.App.Presentation;

/// <summary>
/// Dark obsidian palette for the Dock. The translucent tray tint does not provide
/// live desktop backdrop blur; the classic finish is the opaque fallback.
/// </summary>
internal static class DockAppearance
{
    internal static readonly Color Base = Color.FromRgb(0x09, 0x0A, 0x0B);
    internal static readonly Color Elevated = Color.FromRgb(0x10, 0x12, 0x14);
    internal static readonly Color Muted = Color.FromRgb(0x1C, 0x1F, 0x22);
    internal static readonly Color Border = Color.FromRgb(0x25, 0x29, 0x2D);
    internal static readonly Color Primary = Color.FromRgb(0xE1, 0x14, 0x21);
    internal static readonly Color Brand = Color.FromRgb(0x6D, 0x00, 0x15);
    internal static readonly Color Accent = Color.FromRgb(0x47, 0x12, 0x16);
    internal static readonly Color Foreground = Color.FromRgb(0xFA, 0xFA, 0xFA);
    private static readonly Color ClassicTrayColor = Elevated;
    private static readonly Color ClassicBorderColor = Border;
    private static readonly Color FrostedTrayColor = Color.FromArgb(0xB8, 0x09, 0x0A, 0x0B);
    private static readonly Brush ClassicTray = FrozenSolid(ClassicTrayColor);
    private static readonly Brush ClassicBorder = FrozenSolid(ClassicBorderColor);
    private static readonly Brush FrostedTray = FrozenSolid(FrostedTrayColor);
    private static readonly Brush FrostedBorder = FrozenSolid(ClassicBorderColor);

    internal static Brush TrayBrush(bool frostedGlass) => frostedGlass ? FrostedTray : ClassicTray;
    internal static Brush TrayBorderBrush(bool frostedGlass) => frostedGlass ? FrostedBorder : ClassicBorder;

    private static SolidColorBrush FrozenSolid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
