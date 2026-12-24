using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;
using GameShelf.Core.Artwork;

namespace GameShelf.App.Artwork;

public sealed record ArtworkSelection(string Blob, ArtworkFit Fit, string Source, string? ImageUrl = null, int? GridId = null, string? Author = null,
    ArtworkOrigin Origin = ArtworkOrigin.Manual, int? GameId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ArtworkCrop? Crop = null);
public sealed record CachedArtworkFace(BitmapSource Image, ArtworkSelection Selection);
public sealed record CachedGameArtwork(CachedArtworkFace? Cover, CachedArtworkFace? Spine, bool HasError = false, CachedArtworkFace? Hero = null,
    CachedArtworkFace? Logo = null);
internal readonly record struct ArtworkCacheInspection(bool HasCover, bool HasSpine, bool SpineMatchesCover, bool SpineIsDerived, bool HasError);

/// <summary>Per-game atomic selections, immutable content blobs and cross-process write exclusion.</summary>
public sealed class ArtworkCache(string root)
{
    private const int MaxDecodedCacheEntries = 256;
    private static readonly JsonSerializerOptions SelectionJsonOptions = new() { MaxDepth = 8 };
    private static readonly ConcurrentDictionary<(string Hash, int Width, int Height), WeakReference<BitmapSource>> DecodedBlobCache = new();
    private const int MaxVerifiedEntries = 4096;
    // Blobs whose content matched their name in this process, with the file state that was hashed.
    private static readonly ConcurrentDictionary<string, (long Length, DateTime LastWriteUtc)> VerifiedBlobs = new(StringComparer.OrdinalIgnoreCase);
    private sealed record Selections(int Version = 1, ArtworkSelection? Cover = null, ArtworkSelection? Spine = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ArtworkSelection? Hero = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ArtworkSelection? Logo = null)
    {
        public ArtworkSelection? For(ArtworkFace face) => face switch
        { ArtworkFace.Cover => Cover, ArtworkFace.Spine => Spine, ArtworkFace.Hero => Hero, _ => Logo };
        public Selections With(ArtworkFace face, ArtworkSelection? selection) => face switch
        {
            ArtworkFace.Cover => this with { Cover = selection },
            ArtworkFace.Spine => this with { Spine = selection },
            ArtworkFace.Hero => this with { Hero = selection },
            _ => this with { Logo = selection }
        };
    }
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf", "artwork");
    private string DirectoryFor(string gameId) => Path.Combine(root, Hash(Encoding.UTF8.GetBytes(gameId)));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static BitmapSource? TryGetDecodedCached((string Hash, int Width, int Height) key)
    {
        if (DecodedBlobCache.TryGetValue(key, out var weak) && weak.TryGetTarget(out var image))
            return image;
        return null;
    }

    private static void CacheDecoded((string Hash, int Width, int Height) key, BitmapSource image)
    {
        if (!image.IsFrozen) return;
        if (DecodedBlobCache.Count > MaxDecodedCacheEntries)
        {
            foreach (var pair in DecodedBlobCache)
                if (!pair.Value.TryGetTarget(out _))
                    DecodedBlobCache.TryRemove(pair.Key, out _);
        }
        DecodedBlobCache[key] = new WeakReference<BitmapSource>(image);
    }

    public Task<CachedGameArtwork> LoadAsync(string gameId, CancellationToken cancellationToken = default)
        => LoadAsync(gameId, ArtworkDecodeTarget.Full, cancellationToken);

    /// <summary>Loads the faces decoded no larger than <paramref name="target"/> needs, including this game's spine zoom.</summary>
    public Task<CachedGameArtwork> LoadAsync(string gameId, ArtworkDecodeTarget target, CancellationToken cancellationToken = default) => Task.Run(async () =>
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
                var spineZoom = selections.Spine is { Fit: ArtworkFit.CenterCrop, Crop: { } crop } ? crop.Zoom : 1;
                var sharedBlob = selections.Cover is not null && selections.Spine?.Blob == selections.Cover.Blob;
                var cover = await LoadFaceAsync(directory, selections.Cover, target.CoverFill(sharedBlob ? spineZoom : null),
                    cancellationToken, retryOnRace: attempt == 0);
                // Verified immutable blobs apply to both faces. Derived spines often use
                // the cover blob; share its frozen pixels while keeping face metadata.
                var spine = cover is not null && selections.Spine?.Blob == cover.Selection.Blob
                    ? new CachedArtworkFace(cover.Image, selections.Spine)
                    : await LoadFaceAsync(directory, selections.Spine, target.SpineFill(spineZoom), cancellationToken, retryOnRace: attempt == 0);
                var wantsHero = target.IncludesHero && selections.Hero is not null;
                var hero = wantsHero ? await LoadFaceAsync(directory, selections.Hero, (target.CoverWidth, target.CoverHeight),
                    cancellationToken, retryOnRace: attempt == 0, ArtworkFace.Hero) : null;
                var wantsLogo = target.IncludesHero && selections.Logo is not null;
                var logo = wantsLogo ? await LoadFaceAsync(directory, selections.Logo,
                    (ArtworkDecodeTarget.LogoMaximumWidth, ArtworkDecodeTarget.LogoMaximumHeight),
                    cancellationToken, retryOnRace: attempt == 0, ArtworkFace.Logo) : null;
                return new CachedGameArtwork(cover, spine, selections.Cover is not null && cover is null
                    || selections.Spine is not null && spine is null || wantsHero && hero is null || wantsLogo && logo is null, hero, logo);
            }
            catch (Exception e) when (attempt == 0 && e is IOException or UnauthorizedAccessException && Directory.Exists(directory))
            {
                // Concurrent atomic replace/cleanup race; retry under the write lock.
            }
            catch (Exception e) when (IsStorageError(e)) { return new CachedGameArtwork(null, null, true); }
        }
        return new CachedGameArtwork(null, null, true);
    }, cancellationToken);

    /// <summary>Only the saved logo, without reading the other faces; null when there is none or it cannot be read.</summary>
    internal Task<BitmapSource?> LoadLogoAsync(string gameId, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var directory = DirectoryFor(gameId);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // As in LoadAsync: the second try waits for a writer.
                using var readLock = attempt == 1 && Directory.Exists(directory)
                    ? await AcquireWriteLockAsync(directory, cancellationToken) : null;
                var logo = await LoadFaceAsync(directory, (await ReadSelectionsAsync(directory, cancellationToken)).Logo,
                    (ArtworkDecodeTarget.LogoMaximumWidth, ArtworkDecodeTarget.LogoMaximumHeight),
                    cancellationToken, retryOnRace: attempt == 0, ArtworkFace.Logo);
                return logo?.Image;
            }
            catch (Exception e) when (attempt == 0 && e is IOException or UnauthorizedAccessException && Directory.Exists(directory)) { }
            catch (Exception e) when (IsStorageError(e)) { return null; }
        }
    }, cancellationToken);

    /// <summary>
    /// List thumbnail of the saved cover, decoded to fit the given pixel box off the calling thread. Strictly read-only:
    /// no lock file, repair, cleanup or network. Its brief open handle can still delay a concurrent atomic replace,
    /// which the writer retries.
    /// </summary>
    public Task<BitmapSource?> LoadThumbnailAsync(string gameId, int maximumWidth, int maximumHeight,
        CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        const FileShare share = FileShare.ReadWrite | FileShare.Delete;
        var directory = DirectoryFor(gameId);
        try
        {
            var cover = (await ReadSelectionsAsync(directory, cancellationToken, share)).Cover;
            if (cover is null) return null;
            var bytes = await ReadImageAsync(Path.Combine(directory, cover.Blob), share, cancellationToken);
            if (Hash(bytes) != cover.Blob[..64]) return null;
            cancellationToken.ThrowIfCancellationRequested();
            return (BitmapSource?)ArtworkImage.Decode(bytes, maximumWidth, maximumHeight);
        }
        catch (Exception e) when (IsStorageError(e)) { return null; }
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
                var hasError = selections.Cover is not null && !coverOk || selections.Spine is not null && !spineOk
                    || selections.Hero is not null && !await VerifyFaceHashAsync(directory, selections.Hero, cancellationToken, retryOnRace: attempt == 0)
                    || selections.Logo is not null && !await VerifyFaceHashAsync(directory, selections.Logo, cancellationToken, retryOnRace: attempt == 0);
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
        ArtworkCandidate? candidate = null, CancellationToken cancellationToken = default, int? matchedGameId = null,
        ArtworkCrop? crop = null, ArtworkCrop? derivedSpineCrop = null) => Task.Run(async () =>
    {
        var decoded = ArtworkImage.Decode(bytes); // Fully decode before any persisted selection changes.
        if (!Enum.IsDefined(face) || !Enum.IsDefined(fit) || matchedGameId is <= 0
            || (crop is not null && !crop.IsValid) || (derivedSpineCrop is not null && !derivedSpineCrop.IsValid))
            throw new InvalidDataException();
        if (candidate is not null && (!SteamGridDbClient.IsImageUrl(candidate.ImageUrl) || candidate.Id <= 0 || candidate.Author.Length > 200)) throw new InvalidDataException();
        var directory = DirectoryFor(gameId);
        Directory.CreateDirectory(directory);
        using var writeLock = await AcquireWriteLockAsync(directory, cancellationToken);
        var selections = await ReadSelectionsAsync(directory, cancellationToken);
        var hash = Hash(bytes);
        var blob = hash + ".image";
        var normalizedCrop = fit == ArtworkFit.CenterCrop ? crop?.NormalizeOrNull() : null;
        var normalizedDerivedCrop = derivedSpineCrop?.NormalizeOrNull();
        var selection = new ArtworkSelection(blob, fit, candidate is null ? "Local image" : "SteamGridDB", candidate?.ImageUrl.AbsoluteUri,
            candidate?.Id, candidate?.Author, GameId: matchedGameId, Crop: normalizedCrop);
        await WriteAtomicAsync(Path.Combine(directory, blob), bytes, cancellationToken);
        if (face is ArtworkFace.Cover or ArtworkFace.Spine) // Heroes and logos have their own decodes.
            CacheDecoded((hash, ArtworkDecodeTarget.MaximumWidth, ArtworkDecodeTarget.MaximumHeight), decoded);
        var updated = selections.With(face, selection);
        if (face == ArtworkFace.Cover && (selections.Spine is null || selections.Spine.Origin == ArtworkOrigin.Derived))
        {
            var spineCrop = normalizedDerivedCrop ?? (selections.Spine is { Origin: ArtworkOrigin.Derived } existing && existing.Blob == blob ? existing.Crop : null);
            updated = updated with { Spine = selection with { Origin = ArtworkOrigin.Derived, Fit = ArtworkFit.CenterCrop, Crop = spineCrop } };
        }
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
        CacheDecoded((hash, ArtworkDecodeTarget.MaximumWidth, ArtworkDecodeTarget.MaximumHeight), decoded);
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
        if (await LoadFaceAsync(directory, selections.Cover, (ArtworkDecodeTarget.MaximumWidth, ArtworkDecodeTarget.MaximumHeight),
                cancellationToken, retryOnRace: false) is null) throw new InvalidDataException();
        var derived = selections.Spine is { Origin: ArtworkOrigin.Derived } existing && existing.Blob == selections.Cover.Blob
            ? selections.Cover with { Origin = ArtworkOrigin.Derived, Fit = existing.Fit, Crop = existing.Crop }
            : selections.Cover with { Origin = ArtworkOrigin.Derived, Fit = ArtworkFit.CenterCrop, Crop = null };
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
        var updated = selections.With(face, null);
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
        var selection = selections.For(face);
        if (selection is null) throw new InvalidDataException("No saved image for this face.");
        var updated = selections.With(face, selection with { Fit = fit });
        await WriteAtomicAsync(Path.Combine(directory, "selection.json"), JsonSerializer.SerializeToUtf8Bytes(updated), cancellationToken);
    }, cancellationToken);

    public Task SetPresentationAsync(string gameId, ArtworkFace face, ArtworkFit fit, ArtworkCrop? crop, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        if (!Enum.IsDefined(face) || !Enum.IsDefined(fit) || (crop is not null && !crop.IsValid)) throw new InvalidDataException();
        var directory = DirectoryFor(gameId);
        Directory.CreateDirectory(directory);
        using var writeLock = await AcquireWriteLockAsync(directory, cancellationToken);
        var selections = await ReadSelectionsAsync(directory, cancellationToken);
        var selection = selections.For(face);
        if (selection is null) throw new InvalidDataException("No saved image for this face.");
        var updatedSelection = selection with { Fit = fit, Crop = crop?.NormalizeOrNull() };
        var updated = selections.With(face, updatedSelection);
        await WriteAtomicAsync(Path.Combine(directory, "selection.json"), JsonSerializer.SerializeToUtf8Bytes(updated), cancellationToken);
    }, cancellationToken);

    public static Task<byte[]> ReadImageAsync(string path, CancellationToken cancellationToken = default)
        => ReadImageAsync(path, FileShare.Read, cancellationToken);

    private static async Task<byte[]> ReadImageAsync(string path, FileShare share, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, share);
        return await ReadImageAsync(stream, cancellationToken);
    }

    private static async Task<byte[]> ReadImageAsync(FileStream stream, CancellationToken cancellationToken)
    {
        var length = stream.Length;
        if (length is 0 or > ArtworkImage.MaximumBytes) throw new InvalidDataException("Image size is unsupported.");
        var bytes = new byte[(int)length];
        await stream.ReadExactlyAsync(bytes, cancellationToken);
        return bytes;
    }

    private static async Task<Selections> ReadSelectionsAsync(string directory, CancellationToken cancellationToken, FileShare share = FileShare.Read)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        Interlocked.Increment(ref ArtworkRefreshDiagnostics.SelectionReads);
#endif
        var path = Path.Combine(directory, "selection.json");
        // File.Exists hides permission errors; only a genuinely missing file is an empty selection.
        byte[] bytes;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, share);
            var length = stream.Length;
            if (length is 0 or > 16 * 1024) throw new InvalidDataException();
            bytes = new byte[(int)length];
            await stream.ReadExactlyAsync(bytes, cancellationToken);
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        var selections = JsonSerializer.Deserialize<Selections>(bytes, SelectionJsonOptions);
        if (selections is null || selections.Version != 1) throw new InvalidDataException();
        foreach (var selection in new[] { selections.Cover, selections.Spine, selections.Hero, selections.Logo })
        {
            if (selection is null) continue;
            if (selection.Blob is not { Length: 70 } || !selection.Blob.EndsWith(".image", StringComparison.Ordinal)
                || selection.Blob[..64].Any(c => !char.IsAsciiHexDigitLower(c)) || !Enum.IsDefined(selection.Fit)
                || !Enum.IsDefined(selection.Origin) || selection.GameId is <= 0
                || (selection.Crop is not null && !selection.Crop.IsValid)
                || selection.Source is not ("Local image" or "SteamGridDB") || selection.Author?.Length > 200
                || (selection.ImageUrl is not null && (!Uri.TryCreate(selection.ImageUrl, UriKind.Absolute, out var url) || !SteamGridDbClient.IsImageUrl(url))))
                throw new InvalidDataException();
        }
        return selections;
    }

    private static async Task<CachedArtworkFace?> LoadFaceAsync(string directory, ArtworkSelection? selection, (int Width, int Height) fill,
        CancellationToken cancellationToken, bool retryOnRace, ArtworkFace face = ArtworkFace.Cover)
    {
        if (selection is null) return null;
        try
        {
            var path = Path.Combine(directory, selection.Blob);
            // The same blob decodes differently as a hero or logo, so those need their own cache entries.
            var key = ((face switch { ArtworkFace.Hero => "hero:", ArtworkFace.Logo => "logo:", _ => "" }) + selection.Blob[..64], fill.Width, fill.Height);
            // An unchanged file that was hashed before needs no second read while its pixels are still in use.
            if (IsVerified(path) && TryGetDecodedCached(key) is { } shared) return new(shared, selection);
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
            Interlocked.Increment(ref ArtworkRefreshDiagnostics.BlobReads);
#endif
            var bytes = await ReadBlobAsync(path, selection.Blob[..64], cancellationToken);
            if (bytes is null) return null;
            var image = TryGetDecodedCached(key);
            if (image is null)
            {
                image = face switch
                {
                    ArtworkFace.Hero => ArtworkImage.DecodeHero(bytes, fill.Width, fill.Height),
                    ArtworkFace.Logo => ArtworkImage.Decode(bytes, fill.Width, fill.Height),
                    _ => ArtworkImage.DecodeToFill(bytes, fill.Width, fill.Height)
                };
                CacheDecoded(key, image);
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
            var path = Path.Combine(directory, selection.Blob);
            return IsVerified(path) || await ReadBlobAsync(path, selection.Blob[..64], cancellationToken) is not null;
        }
        catch (Exception e) when (retryOnRace && e is IOException or UnauthorizedAccessException) { throw; }
        catch (Exception e) when (IsStorageError(e)) { return false; }
    }

    /// <summary>The blob's bytes, or null when they no longer match its name.</summary>
    private static async Task<byte[]?> ReadBlobAsync(string path, string expectedHash, CancellationToken cancellationToken)
    {
        // Writers are refused while this handle is open, so the recorded state is the one hashed.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var state = (stream.Length, File.GetLastWriteTimeUtc(stream.SafeFileHandle));
        var bytes = await ReadImageAsync(stream, cancellationToken);
        if (Hash(bytes) != expectedHash)
        {
            VerifiedBlobs.TryRemove(path, out _);
            return null;
        }
        if (VerifiedBlobs.Count >= MaxVerifiedEntries) VerifiedBlobs.Clear();
        VerifiedBlobs[path] = state;
        return bytes;
    }

    private static bool IsVerified(string path)
    {
        if (!VerifiedBlobs.TryGetValue(path, out var state)) return false;
        var file = new FileInfo(path);
        return file.Exists && file.Length == state.Length && file.LastWriteTimeUtc == state.LastWriteUtc;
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
            // Windows refuses to replace a file that a reader has open, whatever it shares. Reads are short.
            for (var attempt = 0; ; attempt++)
            {
                try { File.Move(temporary, destination, true); break; }
                catch (Exception e) when (attempt < 40 && IsInUse(e)) { await Task.Delay(25, cancellationToken); }
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    // Access denied, or the Win32 sharing and lock violations.
    private static bool IsInUse(Exception e) => e is UnauthorizedAccessException || e is IOException && (e.HResult & 0xFFFF) is 32 or 33;

    private static void Cleanup(string directory, Selections selections)
    {
        // Cleanup failure must not turn a committed selection into a reported save failure.
        try
        {
            foreach (var blob in Directory.EnumerateFiles(directory, "*.image"))
                if (Path.GetFileName(blob) is var name && name != selections.Cover?.Blob && name != selections.Spine?.Blob && name != selections.Hero?.Blob
                    && name != selections.Logo?.Blob)
                    try { File.Delete(blob); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
