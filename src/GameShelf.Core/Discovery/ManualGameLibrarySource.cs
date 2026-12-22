using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameShelf.Core.Catalog;

namespace GameShelf.Core.Discovery;

public sealed record ManualGameEntry(string Id, string Title, string ExecutablePath);

/// <summary>Only explicitly selected executables are admitted; nothing here runs a process.</summary>
public sealed class ManualGameLibrarySource(string catalogPath) : DiagnosticGameLibrarySource
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    public override string SourceId => "manual";

    public async Task AddExecutableAsync(string selectedPath, CancellationToken cancellationToken = default)
    {
        var path = await ValidateExecutableAsync(selectedPath, cancellationToken).ConfigureAwait(false);
        var title = ManifestIO.Title(Path.GetFileNameWithoutExtension(path));
        var entry = new ManualGameEntry(Identity(path), title, path);
        await UpdateCatalogAsync(entries =>
        {
            entries.RemoveAll(e => e.Id == entry.Id);
            entries.Add(entry);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes a manual catalog entry by id. Only the catalog file changes; the game's executable is never touched.
    /// Returns false, without rewriting the catalog, when the id is not present.
    /// </summary>
    public async Task<bool> RemoveAsync(string id, CancellationToken cancellationToken = default)
        => await UpdateCatalogAsync(entries => entries.RemoveAll(e => e.Id == id) > 0, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Shared locked read-modify-write for the manual catalog. An unreadable or invalid existing catalog throws and is
    /// never replaced with an empty one. The catalog is rewritten atomically only when <paramref name="mutate"/> reports a change.
    /// </summary>
    private async Task<bool> UpdateCatalogAsync(Func<List<ManualGameEntry>, bool> mutate, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = (await ReadEntriesAsync(cancellationToken).ConfigureAwait(false)).ToList();
            if (!mutate(entries)) return false;
            var directory = Path.GetDirectoryName(Path.GetFullPath(catalogPath))!;
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, $"manual-{Guid.NewGuid():N}.tmp");
            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(entries.OrderBy(e => e.Id, StringComparer.Ordinal).ToArray());
                if (bytes.Length > ManifestIO.MaximumBytes) throw new InvalidDataException("Manual catalog exceeds size limit.");
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                    stream.Flush(flushToDisk: true);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, catalogPath, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return true;
        }
        finally { _gate.Release(); }
    }

    public override async Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await ReadEntriesAsync(cancellationToken).ConfigureAwait(false);
            var games = entries.Select(entry => new GameEntry(entry.Id, entry.Title, "MANUAL", "#564C7B",
                Installation: new(SourceId, entry.Id, Path.GetDirectoryName(entry.ExecutablePath)!,
                    File.Exists(entry.ExecutablePath) ? InstallationState.Installed : InstallationState.Missing,
                    UserSelectedExecutable: entry.ExecutablePath))).ToArray();
            return new(games, []);
        }
        catch (Exception e) when (ManifestIO.IsReadError(e))
        { return new([], [new("manual-catalog-unavailable", "The manual catalog is unreadable or invalid. It was preserved; restore it before adding entries.", LibraryIssueSeverity.Error)]); }
        finally { _gate.Release(); }
    }

    private async Task<IReadOnlyList<ManualGameEntry>> ReadEntriesAsync(CancellationToken token)
    {
        string text;
        try { text = await ManifestIO.ReadAsync(catalogPath, token).ConfigureAwait(false); }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        var entries = JsonSerializer.Deserialize<ManualGameEntry[]>(text) ?? throw new InvalidDataException("Invalid manual catalog.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry is null) throw new InvalidDataException("Invalid manual catalog entry.");
            var path = ManifestIO.AbsolutePath(entry.ExecutablePath);
            _ = ManifestIO.Title(entry.Title);
            if (!string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)
                || entry.Id != Identity(path) || !ids.Add(entry.Id)) throw new InvalidDataException("Invalid manual identity.");
        }
        return entries;
    }

    public static string Identity(string path)
        => "manual:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));

    /// <summary>Revalidates an explicit selection without executing it. Returns the canonical path.</summary>
    public static async Task<string> ValidateExecutableAsync(string selectedPath, CancellationToken token = default)
    {
        var path = ManifestIO.AbsolutePath(selectedPath);
        if (new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network)
            throw new InvalidDataException("Choose an executable on a local drive.");
        if (!string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a local Windows executable (.exe).");
        if (path[Path.GetPathRoot(path)!.Length..].Contains(':'))
            throw new InvalidDataException("Alternate data streams are not executable selections.");
        // A local-looking link or junction can redirect execution to a network target.
        // Require the actual path; the file picker can select it directly instead.
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Choose the actual executable path, without links or junctions.");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        var header = new byte[64];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        if (header[0] != 'M' || header[1] != 'Z') throw new InvalidDataException("The selected file is not a Windows executable.");
        var offset = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(60));
        if (offset < 64 || offset > stream.Length - 24) throw new InvalidDataException("Invalid executable header.");
        stream.Position = offset;
        var pe = new byte[24];
        await stream.ReadExactlyAsync(pe, token).ConfigureAwait(false);
        if (!pe.AsSpan(0, 4).SequenceEqual("PE\0\0"u8)
            || (BinaryPrimitives.ReadUInt16LittleEndian(pe.AsSpan(22)) & 0x2002) != 0x0002)
            throw new InvalidDataException("Choose an executable application, not a DLL or shortcut.");
        return path;
    }
}
