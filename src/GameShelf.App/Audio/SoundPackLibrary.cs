using System.IO;
using System.Security;
using System.Text.Json;
using GameShelf.Core.Settings;

namespace GameShelf.App.Audio;

/// <summary>The user's own packs, one small JSON file each. Changes are stored at once, apart from settings.</summary>
public sealed class SoundPackLibrary
{
    public const int MaximumNameLength = 40;
    private const int MaximumBytes = 16 * 1024;
    private const string Description = "Your own pack.";
    private readonly string _root;

    public SoundPackLibrary(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _root = Path.Combine(Path.GetFullPath(dataDirectory), "sound-packs");
    }

    public IReadOnlyList<SoundPackInfo> List()
    {
        if (!Directory.Exists(_root)) return [];
        var packs = new List<SoundPackInfo>();
        foreach (var file in Directory.EnumerateFiles(_root, "*.json", SearchOption.TopDirectoryOnly))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (!IsSavedId(id)) continue;
            try { packs.Add(Read(id)); }
            catch (Exception exception) when (IsStorageError(exception)) { /* One damaged pack does not hide the others. */ }
        }
        return [.. packs.OrderBy(pack => pack.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public SoundPackInfo Save(string name, SoundSet sounds) => Write(Guid.NewGuid().ToString("N"), name, sounds);
    public SoundPackInfo Update(string id, SoundSet sounds) => Write(id, Read(id).Name, sounds);
    public SoundPackInfo Rename(string id, string name) => Write(id, name, Read(id).Sounds);
    public void Delete(string id) => File.Delete(PathOf(id));

    /// <summary>Why a name cannot be used, or null. <paramref name="except"/> is the pack being renamed.</summary>
    public string? CheckName(string name, string? except = null)
    {
        name = name.Trim();
        if (name.Length == 0) return "Enter a name.";
        if (name.Length > MaximumNameLength) return $"Use at most {MaximumNameLength} characters.";
        if (name.Any(char.IsControl)) return "Use printable characters only.";
        if (name.Equals("Custom", StringComparison.OrdinalIgnoreCase)
            || SoundCatalog.Packs.Any(pack => pack.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return "A built-in pack already uses this name.";
        return List().Any(pack => pack.Id != except && pack.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))
            ? "You already have a pack with this name." : null;
    }

    public static bool IsStorageError(Exception exception) =>
        exception is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or JsonException;

    private static bool IsSavedId(string id) => Guid.TryParseExact(id, "N", out var guid) && id == guid.ToString("N");

    private string PathOf(string id) => IsSavedId(id) ? Path.Combine(_root, id + ".json")
        : throw new InvalidDataException("Built-in packs cannot be changed.");

    private SoundPackInfo Read(string id)
    {
        using var stream = new FileStream(PathOf(id), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumBytes) throw new InvalidDataException("The sound pack is too large.");
        var pack = JsonSerializer.Deserialize<StoredPack>(stream, JsonSerializerOptions.Web);
        if (pack is not { Version: 1, Name: { } name, Sounds: { } sounds } || name.Trim().Length is 0 or > MaximumNameLength
            || name.Any(char.IsControl))
            throw new InvalidDataException("Unsupported sound pack.");
        sounds.Validate();
        return new(id, name.Trim(), Description, sounds);
    }

    private SoundPackInfo Write(string id, string name, SoundSet sounds)
    {
        if (CheckName(name, id) is { } problem) throw new InvalidDataException(problem);
        sounds.Validate();
        var path = PathOf(id);
        Directory.CreateDirectory(_root);
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new StoredPack(1, name.Trim(), sounds), JsonSerializerOptions.Web));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
        return new(id, name.Trim(), Description, sounds);
    }

    private sealed record StoredPack(int Version, string? Name, SoundSet? Sounds);
}
