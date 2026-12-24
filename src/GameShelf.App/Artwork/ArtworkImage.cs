using System.IO;
using System.Windows.Media.Imaging;

namespace GameShelf.App.Artwork;

public static class ArtworkImage
{
    public const int MaximumBytes = 8 * 1024 * 1024;

    public static BitmapSource Decode(byte[] bytes) => Decode(bytes, 660, 930);

    /// <summary>Validates and decodes a static PNG/JPEG, downscaling to fit the given pixel box.</summary>
    public static BitmapSource Decode(byte[] bytes, int maximumWidth, int maximumHeight)
        => Decode(bytes, maximumWidth, maximumHeight, maximumWidth, maximumHeight);

    /// <summary>
    /// Like <see cref="Decode(byte[])"/>, but downscales further while the image still fills the given box.
    /// Aspect is preserved and nothing is upscaled.
    /// </summary>
    internal static BitmapSource DecodeToFill(byte[] bytes, int fillWidth, int fillHeight)
        => Decode(bytes, ArtworkDecodeTarget.MaximumWidth, ArtworkDecodeTarget.MaximumHeight, fillWidth, fillHeight);

    /// <summary>
    /// <see cref="DecodeToFill"/> for wide hero images. The cover's 660-pixel width cap would leave a hero only about
    /// 210 pixels tall, less than Dock draws.
    /// </summary>
    internal static BitmapSource DecodeHero(byte[] bytes, int fillWidth, int fillHeight)
        => Decode(bytes, ArtworkDecodeTarget.HeroMaximumWidth, ArtworkDecodeTarget.MaximumHeight, fillWidth, fillHeight);

    private static BitmapSource Decode(byte[] bytes, int maximumWidth, int maximumHeight, int fillWidth, int fillHeight)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        Interlocked.Increment(ref ArtworkRefreshDiagnostics.Decodes);
#endif
        if (bytes.Length is 0 or > MaximumBytes) throw new InvalidDataException("Image size is unsupported.");
        // Do not let WIC select arbitrary installed codecs, animated formats or vector input.
        var png = bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var jpeg = bytes.AsSpan().StartsWith(new byte[] { 255, 216, 255 });
        if (!png && !jpeg) throw new InvalidDataException("Choose a PNG or JPEG image.");
        try
        {
            using var stream = new MemoryStream(bytes, false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (decoder.Frames.Count != 1) throw new InvalidDataException("Choose a static image.");
            var frame = decoder.Frames[0];
            if (frame.PixelWidth is <= 0 or > 4096 || frame.PixelHeight is <= 0 or > 4096
                || (long)frame.PixelWidth * frame.PixelHeight > 12_000_000)
                throw new InvalidDataException("Image dimensions are unsupported.");
            stream.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            var widthScale = fillWidth / (double)frame.PixelWidth;
            var heightScale = fillHeight / (double)frame.PixelHeight;
            var fitScale = Math.Min(1, Math.Min(maximumWidth / (double)frame.PixelWidth, maximumHeight / (double)frame.PixelHeight));
            if (Math.Max(widthScale, heightScale) < fitScale)
            {
                if (widthScale >= heightScale) bitmap.DecodePixelWidth = fillWidth;
                else bitmap.DecodePixelHeight = fillHeight;
            }
            else if (frame.PixelWidth > maximumWidth || frame.PixelHeight > maximumHeight)
            {
                if (frame.PixelWidth / (double)maximumWidth >= frame.PixelHeight / (double)maximumHeight) bitmap.DecodePixelWidth = maximumWidth;
                else bitmap.DecodePixelHeight = maximumHeight;
            }
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception exception) when (exception is NotSupportedException or ArgumentException or OverflowException or FormatException
            or System.Runtime.InteropServices.COMException)
        { throw new InvalidDataException("Image could not be decoded."); }
    }
}
