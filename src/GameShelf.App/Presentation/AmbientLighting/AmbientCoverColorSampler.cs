using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameShelf.App.Presentation.AmbientLighting;

/// <summary>
/// Bounded dominant-color sampler for locally displayed cover artwork. It never
/// opens files, URLs or network streams: only an already-decoded <see cref="BitmapSource"/>
/// is read. Sampling downsamples to at most <see cref="MaximumSampleDimension"/> pixels
/// per side (at most 25 x 25 pixels, about 2.5 KiB) and uses one 4096-bin weighted
/// histogram. Successful and failed observations are weakly cached per bitmap
/// instance, so a replaced cached bitmap is sampled once and old bitmaps remain
/// collectible.
/// <para>
/// Pending measurement: the first observation of a new bitmap performs the
/// downscale/format conversion synchronously on the caller's UI thread. That is
/// intentionally kept simple and bounded; actual first-hover latency on Windows
/// has not been measured, so no asynchronous or incremental decoding path has
/// been added speculatively.
/// </para>
/// </summary>
public sealed class AmbientCoverColorSampler
{
    /// <summary>Longest side of the internal sample grid, in pixels.</summary>
    public const int MaximumSampleDimension = 24;

    private const int BinCount = 16 * 16 * 16;

    private sealed class SampleBox
    {
        public SampleBox(AmbientColorSample sample) => Sample = sample;
        public AmbientColorSample Sample { get; }
    }

    private readonly ConditionalWeakTable<BitmapSource, SampleBox> _samples = new();

    /// <summary>
    /// Returns the dominant color for <paramref name="artwork"/>, or
    /// <see cref="AmbientColorSample.None"/> when the source is missing, not an
    /// already-decoded local <see cref="BitmapSource"/>, download/URI-backed, or
    /// cannot be read. Call on the UI dispatcher unless the bitmap is frozen.
    /// </summary>
    public AmbientColorSample GetOrSample(ImageSource? artwork)
    {
        if (artwork is not BitmapSource bitmap) return AmbientColorSample.None;
        if (!bitmap.IsFrozen && !bitmap.Dispatcher.CheckAccess()) return AmbientColorSample.None;
        try
        {
            if (bitmap.IsDownloading) return AmbientColorSample.None;
            // Reject URI-backed images rather than risk waiting for or triggering a fetch.
            if (bitmap is BitmapImage image && image.UriSource is not null) return AmbientColorSample.None;
            if (bitmap.PixelWidth <= 0 || bitmap.PixelHeight <= 0) return AmbientColorSample.None;
            return _samples.GetValue(bitmap, static source => new SampleBox(SampleBitmap(source))).Sample;
        }
        catch (Exception exception) when (exception is NotSupportedException or ArgumentException
            or InvalidOperationException or OverflowException or COMException)
        {
            return AmbientColorSample.None;
        }
    }

    /// <summary>Drops the cached observation for one bitmap instance.</summary>
    public void Invalidate(BitmapSource artwork) => _samples.Remove(artwork);

    private static AmbientColorSample SampleBitmap(BitmapSource source)
    {
        var sourceWidth = source.PixelWidth;
        var sourceHeight = source.PixelHeight;
        if (sourceWidth <= 0 || sourceHeight <= 0) return AmbientColorSample.None;

        var longest = Math.Max(sourceWidth, sourceHeight);
        BitmapSource sampled = source;
        if (longest > MaximumSampleDimension)
        {
            var scale = MaximumSampleDimension / (double)longest;
            sampled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        }

        var width = sampled.PixelWidth;
        var height = sampled.PixelHeight;
        // Allow one pixel of rounding headroom from the scaler; reject anything larger.
        if (width <= 0 || height <= 0 || width > MaximumSampleDimension + 1 || height > MaximumSampleDimension + 1)
            return AmbientColorSample.None;

        var converted = new FormatConvertedBitmap();
        converted.BeginInit();
        converted.Source = sampled;
        converted.DestinationFormat = PixelFormats.Bgra32;
        converted.EndInit();

        var pixelCount = checked(width * height);
        var stride = checked(width * 4);
        var buffer = ArrayPool<byte>.Shared.Rent(checked(stride * height));
        var weights = ArrayPool<int>.Shared.Rent(BinCount);
        try
        {
            Array.Clear(weights, 0, BinCount);
            converted.CopyPixels(new System.Windows.Int32Rect(0, 0, width, height), buffer, stride, 0);

            var totalWeight = 0;
            for (var i = 0; i < pixelCount; i++)
            {
                var offset = i * 4;
                var alpha = buffer[offset + 3];
                if (alpha == 0) continue;
                var bin = ((buffer[offset + 2] >> 4) << 8)
                    | ((buffer[offset + 1] >> 4) << 4)
                    | (buffer[offset] >> 4);
                weights[bin] += alpha;
                totalWeight += alpha;
            }
            if (totalWeight == 0) return AmbientColorSample.None;

            var bestBin = 0;
            var bestWeight = -1;
            for (var bin = 0; bin < BinCount; bin++)
            {
                if (weights[bin] <= bestWeight) continue;
                bestWeight = weights[bin];
                bestBin = bin;
            }

            long sumRed = 0, sumGreen = 0, sumBlue = 0, sumAlpha = 0;
            for (var i = 0; i < pixelCount; i++)
            {
                var offset = i * 4;
                var alpha = buffer[offset + 3];
                if (alpha == 0) continue;
                var blue = buffer[offset];
                var green = buffer[offset + 1];
                var red = buffer[offset + 2];
                var bin = ((red >> 4) << 8) | ((green >> 4) << 4) | (blue >> 4);
                if (bin != bestBin) continue;
                sumRed += (long)red * alpha;
                sumGreen += (long)green * alpha;
                sumBlue += (long)blue * alpha;
                sumAlpha += alpha;
            }
            if (sumAlpha == 0) return AmbientColorSample.None;

            return new AmbientColorSample(true, Color.FromRgb(
                (byte)Math.Clamp((sumRed + sumAlpha / 2) / sumAlpha, 0, 255),
                (byte)Math.Clamp((sumGreen + sumAlpha / 2) / sumAlpha, 0, 255),
                (byte)Math.Clamp((sumBlue + sumAlpha / 2) / sumAlpha, 0, 255)));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            ArrayPool<int>.Shared.Return(weights);
        }
    }
}
