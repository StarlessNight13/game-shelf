using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media.Imaging;

namespace GameShelf.App.Artwork;

/// <summary>Explicit, offline sample artwork only. No downloads or metadata/launch actions.</summary>
public static class PreviewArtwork
{
    private const long MaximumFileBytes = 8 * 1024 * 1024;
    private const int MaxCacheEntries = 256;
    private readonly record struct CacheKey(string Path, long LastWriteTicks, long Length, string Face);
    private static readonly ConcurrentDictionary<CacheKey, WeakReference<BitmapSource>> Cache = new();

    public static BitmapSource? Load(string? directory, string gameId, string face)
    {
        if (string.IsNullOrWhiteSpace(directory)
            || gameId.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')
            || face is not ("cover" or "spine"))
        {
            return null;
        }

        foreach (var extension in new[] { ".png", ".jpg" })
        {
            try
            {
                var path = Path.Combine(directory, $"{gameId}.{face}{extension}");
                if (!File.Exists(path)) continue;
                var info = new FileInfo(path);
                if (info.Length is 0 or > MaximumFileBytes) continue;
                var key = new CacheKey(info.FullName, info.LastWriteTimeUtc.Ticks, info.Length, face);
                if (Cache.TryGetValue(key, out var weak) && weak.TryGetTarget(out var cached))
                    return cached;
                using var stream = File.OpenRead(path);
                if (stream.Length is 0 or > MaximumFileBytes) continue;

                // Inspect dimensions before decoding; keep both file and decoded size bounded.
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var frame = decoder.Frames[0];
                if (frame.PixelWidth is <= 0 or > 8192 || frame.PixelHeight is <= 0 or > 8192) continue;
                stream.Position = 0;
                var maximumWidth = face == "spine" ? 100 : 588;
                var maximumHeight = face == "spine" ? 860 : 884;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                if (frame.PixelWidth > maximumWidth || frame.PixelHeight > maximumHeight)
                {
                    if ((double)frame.PixelWidth / maximumWidth >= (double)frame.PixelHeight / maximumHeight)
                        bitmap.DecodePixelWidth = maximumWidth;
                    else
                        bitmap.DecodePixelHeight = maximumHeight;
                }
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                if (Cache.Count > MaxCacheEntries)
                {
                    foreach (var pair in Cache)
                        if (!pair.Value.TryGetTarget(out _))
                            Cache.TryRemove(pair.Key, out _);
                }
                Cache[key] = new WeakReference<BitmapSource>(bitmap);
                return bitmap;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or NotSupportedException or ArgumentException or OverflowException)
            {
                // Missing, inaccessible or malformed local samples use the demo fallback.
            }
        }

        return null;
    }
}
