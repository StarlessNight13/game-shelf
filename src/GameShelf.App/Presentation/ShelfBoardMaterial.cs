using System.Windows;
using System.Windows.Media;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation;

/// <summary>Creates static WPF surfaces for the shelf board.</summary>
internal static class ShelfBoardMaterial
{
    internal static readonly Color ClassicColor = Color.FromRgb(0x3A, 0x2D, 0x23);
    internal static readonly Color ClassicText = Color.FromRgb(0xF2, 0xF0, 0xE9);
    private static readonly Color ClassicMenu = Color.FromRgb(0x2B, 0x2D, 0x31);
    private static readonly Color ClassicMenuBorder = Color.FromRgb(0x45, 0x48, 0x4E);

    internal static Brush Create(Color color, BoardMaterial material)
    {
        switch (material)
        {
            case BoardMaterial.DarkMetal:
                color = Tint(color, Color.FromRgb(43, 50, 60), .7);
                return Gradient((0, Tint(color, Colors.White, .28)), (.11, Tint(color, Colors.White, .13)),
                    (.44, color), (.48, Tint(color, Colors.Black, .18)), (1, Tint(color, Colors.Black, .35)));
            case BoardMaterial.WarmWood:
                color = Tint(color, Color.FromRgb(143, 80, 42), .62);
                return Gradient((0, Tint(color, Colors.White, .18)), (.15, color), (.19, Tint(color, Colors.Black, .22)),
                    (.25, color), (.46, Tint(color, Colors.White, .1)), (.53, Tint(color, Colors.Black, .19)),
                    (.64, color), (.87, Tint(color, Colors.Black, .24)), (.91, color), (1, Tint(color, Colors.Black, .35)));
            case BoardMaterial.FrostedGlass:
                color = Tint(color, Color.FromRgb(123, 156, 170), .48);
                color.A = (byte)(color.A * .87);
                return Gradient((0, Tint(color, Colors.White, .48)), (.36, color),
                    (.47, Tint(color, Color.FromRgb(60, 112, 144), .35)), (1, color));
            default:
                return Solid(color);
        }
    }

    internal static Brush Compose(Brush material, ImageSource image, Size size, BoardAppearance style)
    {
        var imageBrush = new ImageBrush(image)
        {
            Stretch = style.ImageCrop switch
            {
                ImageCropMode.Fit => Stretch.Uniform,
                ImageCropMode.Stretch => Stretch.Fill,
                _ => Stretch.UniformToFill
            },
            AlignmentX = style.ImagePosition switch
            {
                ImagePosition.Left => AlignmentX.Left,
                ImagePosition.Right => AlignmentX.Right,
                _ => AlignmentX.Center
            },
            AlignmentY = style.ImagePosition switch
            {
                ImagePosition.Top => AlignmentY.Top,
                ImagePosition.Bottom => AlignmentY.Bottom,
                _ => AlignmentY.Center
            }
        };
        var bounds = new Rect(size);
        var rectangle = new RectangleGeometry(bounds);
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(material, null, rectangle));
        drawing.Children.Add(new GeometryDrawing(imageBrush, null, rectangle));
        if (style.Material is BoardMaterial.DarkMetal or BoardMaterial.WarmWood or BoardMaterial.FrostedGlass)
        {
            // Carry the finish across opaque image areas while retaining the image's own colors.
            var strength = style.Material == BoardMaterial.FrostedGlass ? .42 : .23;
            drawing.Children.Add(new GeometryDrawing(WithOpacity(material, strength), null, rectangle));
        }
        var brush = new DrawingBrush(drawing)
        {
            Viewbox = bounds,
            ViewboxUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
            Opacity = style.Opacity
        };
        brush.Freeze();
        return brush;
    }

    internal static (Brush Background, Brush Border, Brush Foreground) MenuPalette(
        BoardAppearance style, Brush material, Brush boardText)
    {
        var text = style.LinkMenuColors
            ? (boardText as SolidColorBrush)?.Color ?? ClassicText
            : ShelfBoardAppearance.ParseColor(style.MenuTextColor) ?? ClassicText;
        if (!style.LinkMenuColors)
        {
            var color = ShelfBoardAppearance.ParseColor(style.MenuBackground) ?? ClassicMenu;
            return (Solid(color), Solid(color == ClassicMenu ? ClassicMenuBorder : Tint(color, text, .16)), Solid(text));
        }

        var surface = material switch
        {
            SolidColorBrush solid => solid.Color,
            GradientBrush gradient when gradient.GradientStops.Count > 2 => gradient.GradientStops[2].Color,
            _ => ClassicColor
        };
        if (style.Material == BoardMaterial.Classic && surface == ClassicColor && text == ClassicText)
            return (Solid(ClassicMenu), Solid(ClassicMenuBorder), Solid(text));

        // Shift the popup surface away from its text to keep custom light and dark palettes legible.
        var lightText = text.R * .2126 + text.G * .7152 + text.B * .0722 >= 128;
        var background = Tint(surface, lightText ? Color.FromRgb(24, 25, 28) : Colors.White, .65);
        background.A = 255;
        return (Solid(background), Solid(Tint(background, text, .16)), Solid(text));
    }

    internal static Brush WithOpacity(Brush brush, double opacity)
    {
        if (opacity == 1) return brush;
        var translucent = brush.Clone();
        translucent.Opacity = opacity;
        translucent.Freeze();
        return translucent;
    }

    internal static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color Tint(Color source, Color tint, double amount)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromArgb(source.A, Mix(source.R, tint.R), Mix(source.G, tint.G), Mix(source.B, tint.B));
    }

    private static Brush Gradient(params (double Offset, Color Color)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        foreach (var (offset, color) in stops) brush.GradientStops.Add(new(color, offset));
        brush.Freeze();
        return brush;
    }
}
