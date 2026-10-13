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

/// <summary>Per-game atomic selections, immutable content blobs and cross-process write exclusion.</summary>
public sealed class ArtworkCache(string root)
{
    private sealed record Selections(int Version = 1, ArtworkSelection? Cover = null, ArtworkSelection? Spine = null);
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf", "artwork");
    private string DirectoryFor(string gameId) => Path.Combine(root, Hash(Encoding.UTF8.GetBytes(gameId)));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public Task<CachedGameArtwork> LoadAsync(string gameId, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        Interlocked.Increment(ref ArtworkRefreshDiagnostics.Loads);
#endif
        try
        {
            var directory = DirectoryFor(gameId);
            using var readLock = Directory.Exists(directory) ? await AcquireWriteLockAsync(directory, cancellationToken) : null;
            var selections = await ReadSelectionsAsync(directory, cancellationToken);
            var cover = await LoadFaceAsync(directory, selections.Cover, cancellationToken);
            // The lock and verified immutable blob apply to both faces. Derived spines
            // often use the cover blob; share its frozen pixels while keeping face metadata.
            var spine = cover is not null && selections.Spine?.Blob == cover.Selection.Blob
                ? new CachedArtworkFace(cover.Image, selections.Spine)
                : await LoadFaceAsync(directory, selections.Spine, cancellationToken);
            return new CachedGameArtwork(cover, spine, selections.Cover is not null && cover is null || selections.Spine is not null && spine is null);
        }
        catch (Exception e) when (IsStorageError(e)) { return new CachedGameArtwork(null, null, true); }
    }, cancellationToken);

    public Task SaveAsync(string gameId, ArtworkFace face, byte[] bytes, ArtworkFit fit,
        ArtworkCandidate? candidate = null, CancellationToken cancellationToken = default, int? matchedGameId = null) => Task.Run(async () =>
    {
        ArtworkImage.Decode(bytes); // Fully decode before any persisted selection changes.
        if (!Enum.IsDefined(face) || !Enum.IsDefined(fit) || matchedGameId is <= 0) throw new InvalidDataException();
        if (candidate is not null && (!SteamGridDbClient.IsImageUrl(candidate.ImageUrl) || candidate.Id <= 0 || candidate.Author.Length > 200)) throw new InvalidDataException();
        var directory = DirectoryFor(gameId);
        Directory.CreateDirectory(directory);
        using var writeLock = await AcquireWriteLockAsync(directory, cancellationToken);
        var selections = await ReadSelectionsAsync(directory, cancellationToken);
        var blob = Hash(bytes) + ".image";
        var selection = new ArtworkSelection(blob, fit, candidate is null ? "Local image" : "SteamGridDB", candidate?.ImageUrl.AbsoluteUri,
            candidate?.Id, candidate?.Author, GameId: matchedGameId);
        await WriteAtomicAsync(Path.Combine(directory, blob), bytes, cancellationToken);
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
        ArtworkImage.Decode(bytes);
        if (!SteamGridDbClient.IsImageUrl(candidate.ImageUrl) || candidate.Id <= 0 || candidate.Author.Length > 200 || matchedGameId <= 0)
            throw new InvalidDataException();
        var directory = DirectoryFor(gameId); Directory.CreateDirectory(directory);
        using var writeLock = await AcquireWriteLockAsync(directory, cancellationToken);
        var selections = await ReadSelectionsAsync(directory, cancellationToken);
        if (selections.Cover is not null) return false; // Includes unreadable faces: preserve their metadata and blob.
        var blob = Hash(bytes) + ".image";
        var cover = new ArtworkSelection(blob, ArtworkFit.CenterCrop, "SteamGridDB", candidate.ImageUrl.AbsoluteUri,
            candidate.Id, candidate.Author, ArtworkOrigin.Automatic, matchedGameId);
        await WriteAtomicAsync(Path.Combine(directory, blob), bytes, cancellationToken);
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
        if (await LoadFaceAsync(directory, selections.Cover, cancellationToken) is null) throw new InvalidDataException();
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
        if (stream.Length is 0 or > ArtworkImage.MaximumBytes) throw new InvalidDataException("Image size is unsupported.");
        return await SteamGridDbClient.ReadBoundedAsync(stream, ArtworkImage.MaximumBytes, cancellationToken);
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
            if (stream.Length is 0 or > 16 * 1024) throw new InvalidDataException();
            bytes = await SteamGridDbClient.ReadBoundedAsync(stream, 16 * 1024, cancellationToken);
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        var selections = JsonSerializer.Deserialize<Selections>(bytes, new JsonSerializerOptions { MaxDepth = 8 });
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

    private static async Task<CachedArtworkFace?> LoadFaceAsync(string directory, ArtworkSelection? selection, CancellationToken cancellationToken)
    {
        if (selection is null) return null;
        try
        {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
            Interlocked.Increment(ref ArtworkRefreshDiagnostics.BlobReads);
#endif
            var bytes = await ReadImageAsync(Path.Combine(directory, selection.Blob), cancellationToken);
            if (Hash(bytes) != selection.Blob[..64]) return null;
            return new(ArtworkImage.Decode(bytes), selection);
        }
        catch (Exception e) when (IsStorageError(e)) { return null; }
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
