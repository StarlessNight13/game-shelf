using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;
using GameShelf.Core.Artwork;

namespace GameShelf.App.Artwork;

public sealed record ArtworkSelection(string Blob, ArtworkFit Fit, string Source, string? ImageUrl = null, int? GridId = null, string? Author = null,
    ArtworkOrigin Origin = ArtworkOrigin.Manual, int? GameId = null);
public sealed record CachedArtworkFace(BitmapSource Image, ArtworkSelection Selection);
public sealed record CachedGameArtwork(CachedArtworkFace? Cover, CachedArtworkFace? Spine, bool HasError = false);
internal readonly record struct ArtworkCacheInspection(bool HasCover, bool HasSpine, bool SpineMatchesCover, bool SpineIsDerived, bool HasError);

/// <summary>Per-game atomic selections, immutable content blobs and cross-process write exclusion.</summary>
public sealed class ArtworkCache(string root)
{
    private const int MaxDecodedCacheEntries = 256;
    private static readonly JsonSerializerOptions SelectionJsonOptions = new() { MaxDepth = 8 };
    private static readonly ConcurrentDictionary<string, WeakReference<BitmapSource>> DecodedBlobCache = new(StringComparer.Ordinal);
    private sealed record Selections(int Version = 1, ArtworkSelection? Cover = null, ArtworkSelection? Spine = null);
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf", "artwork");
    private string DirectoryFor(string gameId) => Path.Combine(root, Hash(Encoding.UTF8.GetBytes(gameId)));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static BitmapSource? TryGetDecodedCached(string blobHash)
    {
        if (DecodedBlobCache.TryGetValue(blobHash, out var weak) && weak.TryGetTarget(out var image))
            return image;
        return null;
    }

    private static void CacheDecoded(string blobHash, BitmapSource image)
    {
        if (!image.IsFrozen) return;
        if (DecodedBlobCache.Count > MaxDecodedCacheEntries)
        {
            foreach (var pair in DecodedBlobCache)
                if (!pair.Value.TryGetTarget(out _))
                    DecodedBlobCache.TryRemove(pair.Key, out _);
        }
        DecodedBlobCache[blobHash] = new WeakReference<BitmapSource>(image);
    }

    public Task<CachedGameArtwork> LoadAsync(string gameId, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        Interlocked.Increment(ref ArtworkRefreshDiagnostics.Loads);
#endif
        var directory = DirectoryFor(gameId);
        // Fast path: selection.json and immutable content-addressed blobs are replaced atomically,
        // so reads ordinarily need no .write-lock. Retry once under the lock on a concurrent race.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var readLock = attempt == 1 && Directory.Exists(directory)
                    ? await AcquireWriteLockAsync(directory, cancellationToken) : null;
                var selections = await ReadSelectionsAsync(directory, cancellationToken);
                var cover = await LoadFaceAsync(directory, selections.Cover, cancellationToken, retryOnRace: attempt == 0);
                // Verified immutable blobs apply to both faces. Derived spines often use
                // the cover blob; share its frozen pixels while keeping face metadata.
                var spine = cover is not null && selections.Spine?.Blob == cover.Selection.Blob
                    ? new CachedArtworkFace(cover.Image, selections.Spine)
                    : await LoadFaceAsync(directory, selections.Spine, cancellationToken, retryOnRace: attempt == 0);
                return new CachedGameArtwork(cover, spine, selections.Cover is not null && cover is null || selections.Spine is not null && spine is null);
            }
            catch (Exception e) when (attempt == 0 && e is IOException or UnauthorizedAccessException && Directory.Exists(directory))
            {
                // Concurrent atomic replace/cleanup race; retry under the write lock.
            }
            catch (Exception e) when (IsStorageError(e)) { return new CachedGameArtwork(null, null, true); }
        }
        return new CachedGameArtwork(null, null, true);
    }, cancellationToken);

    internal Task<ArtworkCacheInspection> InspectAsync(string gameId, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var directory = DirectoryFor(gameId);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var readLock = attempt == 1 && Directory.Exists(directory)
                    ? await AcquireWriteLockAsync(directory, cancellationToken) : null;
                var selections = await ReadSelectionsAsync(directory, cancellationToken);
                var coverOk = await VerifyFaceHashAsync(directory, selections.Cover, cancellationToken, retryOnRace: attempt == 0);
                var spineOk = selections.Spine is not null && selections.Cover is not null && selections.Spine.Blob == selections.Cover.Blob
                    ? coverOk
                    : await VerifyFaceHashAsync(directory, selections.Spine, cancellationToken, retryOnRace: attempt == 0);
                var hasError = selections.Cover is not null && !coverOk || selections.Spine is not null && !spineOk;
                return new ArtworkCacheInspection(
                    coverOk,
                    spineOk,
                    selections.Cover is not null && selections.Spine?.Blob == selections.Cover.Blob,
                    selections.Spine?.Origin == ArtworkOrigin.Derived,
                    hasError);
            }
            catch (Exception e) when (attempt == 0 && e is IOException or UnauthorizedAccessException && Directory.Exists(directory))
            {
                // Concurrent atomic replace/cleanup race; retry under the write lock.
            }
            catch (Exception e) when (IsStorageError(e))
            {
                return new ArtworkCacheInspection(false, false, false, false, true);
            }
        }
        return new ArtworkCacheInspection(false, false, false, false, true);
    }, cancellationToken);

    public Task SaveAsync(string gameId, ArtworkFace face, byte[] bytes, ArtworkFit fit,
        ArtworkCandidate? candidate = null, CancellationToken cancellationToken = default, int? matchedGameId = null) => Task.Run(async () =>
    {
        var decoded = ArtworkImage.Decode(bytes); // Fully decode before any persisted selection changes.
        if (!Enum.IsDefined(face) || !Enum.IsDefined(fit) || matchedGameId is <= 0) throw new InvalidDataException();
        if (candidate is not null && (!SteamGridDbClient.IsImageUrl(candidate.ImageUrl) || candidate.Id <= 0 || candidate.Author.Length > 200)) throw new InvalidDataException();
        var directory = DirectoryFor(gameId);
        Directory.CreateDirectory(directory);
        using var writeLock = await AcquireWriteLockAsync(directory, cancellationToken);
        var selections = await ReadSelectionsAsync(directory, cancellationToken);
        var hash = Hash(bytes);
        var blob = hash + ".image";
        var selection = new ArtworkSelection(blob, fit, candidate is null ? "Local image" : "SteamGridDB", candidate?.ImageUrl.AbsoluteUri,
            candidate?.Id, candidate?.Author, GameId: matchedGameId);
        await WriteAtomicAsync(Path.Combine(directory, blob), bytes, cancellationToken);
        CacheDecoded(hash, decoded);
        var updated = face == ArtworkFace.Cover ? selections with { Cover = selection } : selections with { Spine = selection };
        if (face == ArtworkFace.Cover && (selections.Spine is null || selections.Spine.Origin == ArtworkOrigin.Derived))
            updated = updated with { Spine = selection with { Origin = ArtworkOrigin.Derived, Fit = ArtworkFit.CenterCrop } };
        await WriteAtomicAsync(Path.Combine(directory, "selection.json"), JsonSerializer.SerializeToUtf8Bytes(updated), cancellationToken);
        Cleanup(directory, updated);
    }, cancellationToken);

    /// <summary>Recheck under the write lock so an automatic job can never overwrite a manual choice.</summary>
    public Task<bool> SaveAutomaticAsync(string gameId, byte[] bytes, ArtworkCandidate candidate, int matchedGameId,
        CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var decoded = ArtworkImage.Decode(bytes);
        if (!SteamGridDbClient.IsImageUrl(candidate.ImageUrl) || candidate.Id <= 0 || candidate.Author.Length > 200 || matchedGameId <= 0)
            throw new InvalidDataException();
        var directory = DirectoryFor(gameId); Directory.CreateDirectory(directory);
        using var writeLock = await AcquireWriteLockAsync(directory, cancellationToken);
        var selections = await ReadSelectionsAsync(directory, cancellationToken);
        if (selections.Cover is not null) return false; // Includes unreadable faces: preserve their metadata and blob.
        var hash = Hash(bytes);
        var blob = hash + ".image";
        var cover = new ArtworkSelection(blob, ArtworkFit.CenterCrop, "SteamGridDB", candidate.ImageUrl.AbsoluteUri,
            candidate.Id, candidate.Author, ArtworkOrigin.Automatic, matchedGameId);
        await WriteAtomicAsync(Path.Combine(directory, blob), bytes, cancellationToken);
        CacheDecoded(hash, decoded);
        var updated = selections with { Cover = cover, Spine = selections.Spine ?? cover with { Origin = ArtworkOrigin.Derived } };
        await WriteAtomicAsync(Path.Combine(directory, "selection.json"), JsonSerializer.SerializeToUtf8Bytes(updated), cancellationToken);
        Cleanup(directory, updated);
        return true;
    }, cancellationToken);

    public Task<bool> DeriveSpineAsync(string gameId, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var directory = DirectoryFor(gameId);
        if (!Directory.Exists(directory)) return false;
        using var writeLock = await AcquireWriteLockAsync(directory, cancellationToken);
        var selections = await ReadSelectionsAsync(directory, cancellationToken);
        if (selections.Cover is null || selections.Spine is not null && selections.Spine.Origin != ArtworkOrigin.Derived) return false;
        if (await LoadFaceAsync(directory, selections.Cover, cancellationToken, retryOnRace: false) is null) throw new InvalidDataException();
        var derived = selections.Cover with { Origin = ArtworkOrigin.Derived, Fit = ArtworkFit.CenterCrop };
        if (derived == selections.Spine) return false;
        var updated = selections with { Spine = derived };
        await WriteAtomicAsync(Path.Combine(directory, "selection.json"), JsonSerializer.SerializeToUtf8Bytes(updated), cancellationToken);
        Cleanup(directory, updated); return true;
    }, cancellationToken);

    public Task ResetAsync(string gameId, ArtworkFace face, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        if (!Enum.IsDefined(face)) throw new InvalidDataException();
        var directory = DirectoryFor(gameId);
        Directory.CreateDirectory(directory);
        using var writeLock = await AcquireWriteLockAsync(directory, cancellationToken);
        var selections = await ReadSelectionsAsync(directory, cancellationToken);
        var updated = face == ArtworkFace.Cover ? selections with { Cover = null } : selections with { Spine = null };
        await WriteAtomicAsync(Path.Combine(directory, "selection.json"), JsonSerializer.SerializeToUtf8Bytes(updated), cancellationToken);
        Cleanup(directory, updated);
    }, cancellationToken);

    public Task SetFitAsync(string gameId, ArtworkFace face, ArtworkFit fit, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        if (!Enum.IsDefined(face) || !Enum.IsDefined(fit)) throw new InvalidDataException();
        var directory = DirectoryFor(gameId);
        Directory.CreateDirectory(directory);
        using var writeLock = await AcquireWriteLockAsync(directory, cancellationToken);
        var selections = await ReadSelectionsAsync(directory, cancellationToken);
        var selection = face == ArtworkFace.Cover ? selections.Cover : selections.Spine;
        if (selection is null) throw new InvalidDataException("No saved image for this face.");
        var updated = face == ArtworkFace.Cover ? selections with { Cover = selection with { Fit = fit } }
            : selections with { Spine = selection with { Fit = fit } };
        await WriteAtomicAsync(Path.Combine(directory, "selection.json"), JsonSerializer.SerializeToUtf8Bytes(updated), cancellationToken);
    }, cancellationToken);

    public static async Task<byte[]> ReadImageAsync(string path, CancellationToken cancellationToken = default)
    {
        using var stream = File.OpenRead(path);
        var length = stream.Length;
        if (length is 0 or > ArtworkImage.MaximumBytes) throw new InvalidDataException("Image size is unsupported.");
        var bytes = new byte[(int)length];
        await stream.ReadExactlyAsync(bytes, cancellationToken);
        return bytes;
    }

    private static async Task<Selections> ReadSelectionsAsync(string directory, CancellationToken cancellationToken)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        Interlocked.Increment(ref ArtworkRefreshDiagnostics.SelectionReads);
#endif
        var path = Path.Combine(directory, "selection.json");
        // File.Exists hides permission errors; only a genuinely missing file is an empty selection.
        byte[] bytes;
        try
        {
            using var stream = File.OpenRead(path);
            var length = stream.Length;
            if (length is 0 or > 16 * 1024) throw new InvalidDataException();
            bytes = new byte[(int)length];
            await stream.ReadExactlyAsync(bytes, cancellationToken);
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        var selections = JsonSerializer.Deserialize<Selections>(bytes, SelectionJsonOptions);
        if (selections is null || selections.Version != 1) throw new InvalidDataException();
        foreach (var selection in new[] { selections.Cover, selections.Spine })
        {
            if (selection is null) continue;
            if (selection.Blob is not { Length: 70 } || !selection.Blob.EndsWith(".image", StringComparison.Ordinal)
                || selection.Blob[..64].Any(c => !char.IsAsciiHexDigitLower(c)) || !Enum.IsDefined(selection.Fit)
                || !Enum.IsDefined(selection.Origin) || selection.GameId is <= 0
                || selection.Source is not ("Local image" or "SteamGridDB") || selection.Author?.Length > 200
                || (selection.ImageUrl is not null && (!Uri.TryCreate(selection.ImageUrl, UriKind.Absolute, out var url) || !SteamGridDbClient.IsImageUrl(url))))
                throw new InvalidDataException();
        }
        return selections;
    }

    private static async Task<CachedArtworkFace?> LoadFaceAsync(string directory, ArtworkSelection? selection, CancellationToken cancellationToken, bool retryOnRace)
    {
        if (selection is null) return null;
        try
        {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
            Interlocked.Increment(ref ArtworkRefreshDiagnostics.BlobReads);
#endif
            var bytes = await ReadImageAsync(Path.Combine(directory, selection.Blob), cancellationToken);
            var expectedHash = selection.Blob[..64];
            if (Hash(bytes) != expectedHash) return null;
            var image = TryGetDecodedCached(expectedHash);
            if (image is null)
            {
                image = ArtworkImage.Decode(bytes);
                CacheDecoded(expectedHash, image);
            }
            return new(image, selection);
        }
        catch (Exception e) when (retryOnRace && e is IOException or UnauthorizedAccessException) { throw; }
        catch (Exception e) when (IsStorageError(e)) { return null; }
    }

    private static async Task<bool> VerifyFaceHashAsync(string directory, ArtworkSelection? selection, CancellationToken cancellationToken, bool retryOnRace)
    {
        if (selection is null) return false;
        try
        {
            var bytes = await ReadImageAsync(Path.Combine(directory, selection.Blob), cancellationToken);
            return Hash(bytes) == selection.Blob[..64];
        }
        catch (Exception e) when (retryOnRace && e is IOException or UnauthorizedAccessException) { throw; }
        catch (Exception e) when (IsStorageError(e)) { return false; }
    }

    private static bool IsStorageError(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
        or ArgumentException or NotSupportedException or ArtworkRequestException;

    private static async Task<FileStream> AcquireWriteLockAsync(string directory, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return new FileStream(Path.Combine(directory, ".write-lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 20) { await Task.Delay(100, cancellationToken); }
        }
    }

    private static async Task WriteAtomicAsync(string destination, byte[] bytes, CancellationToken cancellationToken)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken);
                stream.Flush(true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void Cleanup(string directory, Selections selections)
    {
        // Cleanup failure must not turn a committed selection into a reported save failure.
        try
        {
            foreach (var blob in Directory.EnumerateFiles(directory, "*.image"))
                if (Path.GetFileName(blob) != selections.Cover?.Blob && Path.GetFileName(blob) != selections.Spine?.Blob)
                    try { File.Delete(blob); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
