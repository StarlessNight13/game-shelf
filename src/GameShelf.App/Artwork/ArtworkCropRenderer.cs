using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Presentation;
using GameShelf.Core.Artwork;

namespace GameShelf.App.Artwork;

public static class ArtworkCropRenderer
{
    public static (double Width, double Height) GetImageDimensions(BitmapSource image) =>
        image.PixelWidth > 0 && image.PixelHeight > 0
            ? (image.PixelWidth, image.PixelHeight)
            : (image.Width, image.Height);

    public static ArtworkCropLayout ComputeSpineLayout(BitmapSource image, ArtworkCrop? crop)
    {
        var (width, height) = GetImageDimensions(image);
        return (crop ?? ArtworkCrop.Default).ComputeLayout(width, height, ShelfMetrics.SpineInnerWidth, ShelfMetrics.CaseInnerHeight);
    }

    public static ImageBrush? CreateSpineBrush(BitmapSource? image, ArtworkFit fit, ArtworkCrop? crop, bool freeze = true)
    {
        if (image is null) return null;
        ImageBrush brush;
        if (fit == ArtworkFit.Fit)
        {
            brush = new ImageBrush(image) { Stretch = Stretch.Uniform };
        }
        else
        {
            var layout = ComputeSpineLayout(image, crop);
            brush = new ImageBrush(image)
            {
                Stretch = Stretch.Fill,
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewbox = new Rect(layout.ViewboxX, layout.ViewboxY, layout.ViewboxWidth, layout.ViewboxHeight)
            };
        }
        if (freeze) brush.Freeze();
        return brush;
    }

    public static void ApplyToSpineBrush(ImageBrush brush, BitmapSource image, ArtworkCrop? crop)
    {
        var layout = ComputeSpineLayout(image, crop);
        brush.ImageSource = image;
        brush.Stretch = Stretch.Fill;
        brush.ViewboxUnits = BrushMappingMode.RelativeToBoundingBox;
        brush.Viewbox = new Rect(layout.ViewboxX, layout.ViewboxY, layout.ViewboxWidth, layout.ViewboxHeight);
    }
}
