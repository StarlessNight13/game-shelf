using System.IO;
using System.Windows;
using System.Windows.Media;
using GameShelf.App.Artwork;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation;

/// <summary>Resolved, frozen visuals for the shelf board under the cases.</summary>
public sealed record ShelfBoardAppearance(double Height, double Width, Brush Background, string Text, Brush Foreground)
{
    public BoardWidgetSettings Widgets { get; init; } = new();
    public static ShelfBoardAppearance Default { get; } = From(new UserSettings(), out _);

    internal BoardAppearance Style => Widgets?.Appearance ?? new();
    private ImageSource? Image { get; init; }
    private Brush? Material { get; init; }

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
        var widgets = settings.BoardWidgets ?? new BoardWidgetSettings();
        var style = widgets.Appearance ?? new BoardAppearance();
        var color = ParseColor(settings.BoardColor) ?? ShelfBoardMaterial.ClassicColor;
        var material = ShelfBoardMaterial.Create(color, style.Material);
        ImageSource? image = null;
        if (settings.BoardImagePath is { } path)
        {
            try
            {
                image = LoadImage(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
                or ArgumentException or NotSupportedException)
            { warning = "The shelf board image could not be loaded; its color is shown instead."; }
        }
        var background = image is null
            ? ShelfBoardMaterial.WithOpacity(material, style.Opacity)
            : ShelfBoardMaterial.Compose(material, image, new(image.Width, image.Height), style);
        return new(settings.BoardHeight, settings.BoardWidth, background, settings.BoardText ?? string.Empty,
            ShelfBoardMaterial.Solid(ParseColor(settings.BoardTextColor) ?? ShelfBoardMaterial.ClassicText))
        {
            CornerRadius = new(settings.BoardRadiusTopLeft, settings.BoardRadiusTopRight,
                settings.BoardRadiusBottomRight, settings.BoardRadiusBottomLeft),
            DropdownFontSize = settings.DropdownFontSize,
            Widgets = widgets,
            Image = image,
            Material = material
        };
    }

    /// <summary>Resolves cropping against the actual dimensions of the board inside its outline.</summary>
    public Brush BackgroundFor(Size size) => Image is { } image && Material is { } material
        && double.IsFinite(size.Width) && double.IsFinite(size.Height) && size.Width > 0 && size.Height > 0
        ? ShelfBoardMaterial.Compose(material, image, size, Style)
        : Background;

    internal bool HasImage => Image is not null;

    // The linked palette uses the material's base tint rather than sampling private artwork.
    public (Brush Background, Brush Border, Brush Foreground) MenuPalette =>
        ShelfBoardMaterial.MenuPalette(Style, Material ?? Background, Foreground);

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

}
