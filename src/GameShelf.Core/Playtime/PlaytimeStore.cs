using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameShelf.Core.Playtime;

public sealed record PlaytimeLoadResult(PlaytimeHistory History, bool CanSave, string? Warning = null);

/// <summary>
/// Atomic storage for the play history with a last-good backup. Unreadable files are never overwritten:
/// they are moved aside when the backup can take over, and otherwise stay until an explicit reset.
/// File work runs on the thread pool.
/// </summary>
public sealed class PlaytimeStore(string path)
{
    public const int MaximumBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _canSave;
    public string FilePath { get; } = Path.GetFullPath(path);
    public string BackupPath => FilePath + ".bak";

    public Task<PlaytimeLoadResult> LoadAsync() => LockedAsync(() =>
    {
        _canSave = false;
        var result = Load();
        _canSave = result.CanSave;
        return result;
    });

    private PlaytimeLoadResult Load()
    {
        if (!File.Exists(FilePath) && !File.Exists(BackupPath)) return new(new(), true);
        const string preserved = "The play history could not be read, so nothing is being recorded. Clear all history to start again; the existing files are kept.";
        try
        {
            if (File.Exists(FilePath)) return new(Read(FilePath), true);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            // Damaged, not locked or newer: continue from the backup and keep the damaged file beside it.
            try
            {
                var backup = Read(BackupPath);
                File.Move(FilePath, FilePath + Suffix());
                return new(backup, true, "The play history was damaged. The last backup is in use and the damaged file is kept.");
            }
            catch (Exception failure) when (IsStorageError(failure)) { return new(new(), false, preserved); }
        }
        catch (Exception exception) when (IsStorageError(exception)) { return new(new(), false, preserved); }
        // Only the backup exists.
        try { return new(Read(BackupPath), true); }
        catch (Exception exception) when (IsStorageError(exception)) { return new(new(), false, preserved); }
    }

    /// <param name="purge">Also replaces the backup, so that deleted sessions do not live on in it.</param>
    public Task SaveAsync(PlaytimeHistory history, bool purge = false) => LockedAsync(() =>
    {
        if (!_canSave) throw new InvalidDataException("The preserved play history must be reset first.");
        Write(history);
        if (purge) Write(history);
        return true;
    });

    /// <summary>Starts an empty history. Readable files are deleted, as the user asked; unreadable ones are kept under another name.</summary>
    public Task ResetAsync() => LockedAsync(() =>
    {
        var suffix = Suffix();
        foreach (var file in new[] { FilePath, BackupPath })
        {
            if (!File.Exists(file)) continue;
            var readable = true;
            try { Read(file); }
            catch (Exception exception) when (IsStorageError(exception)) { readable = false; }
            if (readable) File.Delete(file);
            else File.Move(file, file + suffix);
        }
        Write(new());
        _canSave = true;
        return true;
    });

    private async Task<T> LockedAsync<T>(Func<T> work)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(work).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private void Write(PlaytimeHistory history)
    {
        history.Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(history, Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("The play history is too large.");
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(FilePath)) File.Replace(temporary, FilePath, BackupPath);
            else File.Move(temporary, FilePath);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static PlaytimeHistory Read(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumBytes) throw new InvalidDataException("The play history is too large.");
        using var document = JsonDocument.Parse(stream);
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var schema) || schema < 1)
            throw new InvalidDataException("Unsupported play history.");
        if (schema > 1) throw new NewerVersionException();
        var history = document.RootElement.Deserialize<PlaytimeHistory>(Json) ?? throw new InvalidDataException("The play history is empty.");
        history.Validate();
        return history;
    }

    private static string Suffix() => ".preserved-" + Guid.NewGuid().ToString("N");

    public static bool IsStorageError(Exception exception) =>
        exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;

    private sealed class NewerVersionException() : IOException("The play history is from a newer version.");
}
