using System.IO;
using System.Windows;
using System.Windows.Media;
using GameShelf.App.Artwork;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation;

/// <summary>Resolved, frozen visuals for the shelf board under the cases.</summary>
public sealed record ShelfBoardAppearance(double Height, double Width, Brush Background, string Text, Brush Foreground)
{
    public static ShelfBoardAppearance Default { get; } = From(new UserSettings(), out _);

    /// <summary>Each corner's radius; WPF scales them down proportionally when they exceed the board's size.</summary>
    public CornerRadius CornerRadius { get; init; } = new(2);

    /// <summary>Option text size in the dropdown; the whole dropdown scales with it, never with Item size.</summary>
    public double DropdownFontSize { get; init; } = UserSettings.DefaultDropdownFontSize;

    /// <summary>Width 0 fits the board to the cases.</summary>
    public bool FitsCases => Width <= 0;

    /// <summary>
    /// Builds the board from saved preferences. An unreadable image falls back to the color and
    /// reports a warning; the image file is only ever decoded as a static PNG/JPEG.
    /// </summary>
    public static ShelfBoardAppearance From(UserSettings settings, out string? warning)
    {
        warning = null;
        Brush background = Solid(settings.BoardColor, Color.FromRgb(0x3A, 0x2D, 0x23));
        if (settings.BoardImagePath is { } path)
        {
            try
            {
                var image = LoadImage(path);
                var group = new DrawingGroup();
                group.Children.Add(new GeometryDrawing(background, null, new RectangleGeometry(new(0, 0, image.Width, image.Height))));
                group.Children.Add(new ImageDrawing(image, new(0, 0, image.Width, image.Height)));
                group.Freeze();
                var brush = new DrawingBrush(group) { Stretch = Stretch.UniformToFill };
                brush.Freeze();
                background = brush;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
                or ArgumentException or NotSupportedException)
            { warning = "The shelf board image could not be loaded; its color is shown instead."; }
        }
        return new(settings.BoardHeight, settings.BoardWidth, background, settings.BoardText,
            Solid(settings.BoardTextColor, Color.FromRgb(0xF2, 0xF0, 0xE9)))
        {
            CornerRadius = new(settings.BoardRadiusTopLeft, settings.BoardRadiusTopRight,
                settings.BoardRadiusBottomRight, settings.BoardRadiusBottomLeft),
            DropdownFontSize = settings.DropdownFontSize
        };
    }

    /// <summary>Reads and validates a board image (PNG/JPEG, at most 8 MB), decoded at up to 2048 × 512 pixels.</summary>
    public static ImageSource LoadImage(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("The shelf board image is missing.", path);
        if (info.Length is 0 or > ArtworkImage.MaximumBytes) throw new InvalidDataException("Image size is unsupported.");
        return ArtworkImage.Decode(File.ReadAllBytes(path), 2048, 512);
    }

    public static Color? ParseColor(string? value)
    {
        if (!UserSettings.IsHexColor(value)) return null;
        var hex = value![1..];
        byte Part(int index) => Convert.ToByte(hex.Substring(index, 2), 16);
        return hex.Length == 8 ? Color.FromArgb(Part(0), Part(2), Part(4), Part(6)) : Color.FromRgb(Part(0), Part(2), Part(4));
    }

    private static Brush Solid(string value, Color fallback)
    {
        var brush = new SolidColorBrush(ParseColor(value) ?? fallback);
        brush.Freeze();
        return brush;
    }
}
