using System.IO;
using System.Windows.Media.Imaging;

namespace GameShelf.App.Artwork;

public static class ArtworkImage
{
    public const int MaximumBytes = 8 * 1024 * 1024;

    public static BitmapSource Decode(byte[] bytes) => Decode(bytes, 660, 930);

    /// <summary>Validates and decodes a static PNG/JPEG, downscaling to fit the given pixel box.</summary>
    public static BitmapSource Decode(byte[] bytes, int maximumWidth, int maximumHeight)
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
            if (frame.PixelWidth > maximumWidth || frame.PixelHeight > maximumHeight)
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
