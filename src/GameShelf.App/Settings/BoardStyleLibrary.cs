using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameShelf.App.Artwork;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

public sealed record BoardStyleEntry(string Id, string Name, BoardStylePreset Preset);
public sealed record BoardStyleExportResult(bool ImageBundled, string? Notice);

/// <summary>Offline, explicitly rooted storage for visual board presets and portable style bundles.</summary>
public sealed class BoardStyleLibrary
{
    public const int MaximumManifestBytes = 256 * 1024;
    public const int MaximumBundleBytes = 10 * 1024 * 1024;
    private const string ManifestEntry = "style.json";
    private const string ImageEntry = "board-image";

    // Reflected ZIP CRC-32 lookup table, four bits at a time.
    private static readonly uint[] ZipCrc32 =
    [
        0x00000000, 0x1DB71064, 0x3B6E20C8, 0x26D930AC,
        0x76DC4190, 0x6B6B51F4, 0x4DB26158, 0x5005713C,
        0xEDB88320, 0xF00F9344, 0xD6D6A3E8, 0xCB61B38C,
        0x9B64C2B0, 0x86D3D2D4, 0xA00AE278, 0xBDBDF21C
    ];

    private static readonly JsonSerializerOptions LocalJson = new()
    {
        MaxDepth = 32,
        AllowDuplicateProperties = false
    };

    private static readonly JsonSerializerOptions PortableJson = new(LocalJson)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly string _root;

    public BoardStyleLibrary(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _root = Path.Combine(Path.GetFullPath(dataDirectory), "board-styles");
    }

    public IReadOnlyList<BoardStyleEntry> List()
    {
        if (!Directory.Exists(_root))
            return [];

        var output = new List<BoardStyleEntry>();
        foreach (var file in Directory.EnumerateFiles(_root, "*.json", SearchOption.TopDirectoryOnly))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (!Guid.TryParseExact(id, "N", out var guid) || id != guid.ToString("N"))
                continue;

            try
            {
                output.Add(ReadEntry(id));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException)
            {
                // A damaged or inaccessible preset does not prevent access to other presets.
            }
        }

        return output.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public BoardStyleEntry Save(BoardStylePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        preset = Prepare(preset);
        if (preset.BoardImagePath is { } path)
            ReadImage(path);

        return WritePreset(NewId(), preset);
    }

    public BoardStyleEntry Duplicate(string id, string name)
    {
        var entry = Find(id);
        return WritePreset(NewId(), entry.Preset with { Name = NormalizeName(name) });
    }

    public BoardStyleEntry Rename(string id, string name)
    {
        var entry = Find(id);
        return WritePreset(entry.Id, entry.Preset with { Name = NormalizeName(name) }, overwrite: true);
    }

    public bool Delete(string id)
    {
        var path = EntryPath(NormalizeId(id));
        try
        {
            File.GetAttributes(path);
            File.Delete(path);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }

        // Imported assets may still be referenced by applied settings and duplicated presets.
        return true;
    }

    public BoardStyleExportResult Export(string id, string filePath, bool includeImage)
    {
        var entry = Find(id);
        var preset = entry.Preset with { BoardImagePath = null };
        ValidatePortablePreset(preset);
        byte[]? image = null;
        if (includeImage && entry.Preset.BoardImagePath is { } path)
        {
            try
            {
                image = ReadImage(path);
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                // A preset whose source image has moved can still be shared without it.
            }
        }

        var manifest = SerializeManifest(new Bundle(1, preset, image is not null), PortableJson);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(zip, ManifestEntry, manifest);
            if (image is not null)
                WriteEntry(zip, ImageEntry, image);
        }
        if (output.Length > MaximumBundleBytes)
            throw new InvalidDataException("Style bundle exceeds 10 MB.");

        WriteAtomic(Path.GetFullPath(filePath), output.GetBuffer().AsSpan(0, (int)output.Length), overwrite: true);
        var notice = entry.Preset.BoardImagePath is not null && image is null ? "Board image omitted from export." : null;
        return new(image is not null, notice);
    }

    public BoardStyleEntry Import(string filePath)
    {
        using var input = OpenBoundedFile(filePath, MaximumBundleBytes, "Style bundle exceeds 10 MB.");
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        if (zip.Entries.Count is < 1 or > 2 || zip.Entries.Any(entry => entry.FullName != ManifestEntry && entry.FullName != ImageEntry)
            || zip.Entries.Select(entry => entry.FullName).Distinct(StringComparer.Ordinal).Count() != zip.Entries.Count)
            throw new InvalidDataException("Unsupported style bundle entries.");

        var manifestEntry = zip.GetEntry(ManifestEntry) ?? throw new InvalidDataException("Style manifest is missing.");
        var manifest = ReadBounded(manifestEntry, MaximumManifestBytes, "Style manifest exceeds 256 KB.");
        var bundle = DeserializeManifest<Bundle>(manifest, PortableJson);
        if (bundle.Version != 1 || bundle.Preset is null)
            throw new InvalidDataException("Unsupported style manifest version or preset.");

        ValidatePortablePreset(bundle.Preset);
        var preset = Prepare(bundle.Preset);
        var imageEntry = zip.GetEntry(ImageEntry);
        if (bundle.HasImage != (imageEntry is not null))
            throw new InvalidDataException("Style image declaration does not match the bundle.");

        var id = NewId();
        if (imageEntry is null)
            return WritePreset(id, preset);

        var image = ReadBounded(imageEntry, ArtworkImage.MaximumBytes, "Board image exceeds 8 MB.");
        ValidateImage(image);
        var assetPath = Path.Combine(_root, "assets", id + (image[0] == 137 ? ".png" : ".jpg"));
        preset = Prepare(preset with { BoardImagePath = assetPath });
        WriteAtomic(assetPath, image, overwrite: false);
        try
        {
            return WritePreset(id, preset);
        }
        catch
        {
            TryDelete(assetPath);
            throw;
        }
    }

    private static BoardStylePreset Prepare(BoardStylePreset preset)
    {
        preset.Validate();
        var name = preset.Name.Trim();
        if (name.Length == 0)
            throw new InvalidDataException("Style name must contain a printable character.");

        var path = preset.BoardImagePath;
        if (path is not null)
        {
            var root = Path.GetPathRoot(path);
            if (root is not { Length: 3 } || !char.IsAsciiLetter(root[0]) || root[1] != ':'
                || path.AsSpan(2).ContainsAny(":<>|\"?*"))
                throw new InvalidDataException("Choose a board image on a local drive.");

            path = Path.GetFullPath(path);
        }

        var prepared = preset with { Name = name, BoardImagePath = path };
        prepared.Validate();
        return prepared;
    }

    private static void ValidatePortablePreset(BoardStylePreset preset)
    {
        if (preset.BoardImagePath is not null)
            throw new InvalidDataException("A portable style cannot contain a board image path.");

        // WPF font references can include a URI or a file location followed by a family name.
        if (preset.Appearance?.FontFamily is { } family && family.AsSpan().ContainsAny("/\\:#"))
            throw new InvalidDataException("Choose an installed font family for a portable style.");
    }

    private BoardStyleEntry Find(string id) => ReadEntry(NormalizeId(id));

    private string EntryPath(string id) => Path.Combine(_root, id + ".json");

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static string NormalizeId(string id) =>
        Guid.TryParseExact(id, "N", out var guid) ? guid.ToString("N") : throw new ArgumentException("Invalid style id.", nameof(id));

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || name.Any(char.IsControl))
            throw new ArgumentException("Style name must be 1–64 printable characters.", nameof(name));

        return name.Trim();
    }

    private BoardStyleEntry ReadEntry(string id)
    {
        const string sizeError = "Style file exceeds 256 KB.";
        using var stream = OpenBoundedFile(EntryPath(id), MaximumManifestBytes, sizeError);
        var bytes = ReadBounded(stream, stream.Length, MaximumManifestBytes, sizeError);
        var preset = Prepare(DeserializeManifest<BoardStylePreset>(bytes, LocalJson));
        return new(id, preset.Name, preset);
    }

    private BoardStyleEntry WritePreset(string id, BoardStylePreset preset, bool overwrite = false)
    {
        var manifest = SerializeManifest(preset, LocalJson);
        WriteAtomic(EntryPath(id), manifest, overwrite);
        return new(id, preset.Name, preset);
    }

    private static T DeserializeManifest<T>(byte[] bytes, JsonSerializerOptions options) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(bytes, options) ?? throw new InvalidDataException("Style manifest is empty.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Style manifest contains invalid JSON or unsupported fields.", error);
        }
    }

    private static byte[] SerializeManifest<T>(T manifest, JsonSerializerOptions options)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, options);
        if (bytes.Length > MaximumManifestBytes)
            throw new InvalidDataException("Style manifest exceeds 256 KB.");

        return bytes;
    }

    private static byte[] ReadImage(string path)
    {
        const string sizeError = "Board image exceeds 8 MB.";
        using var stream = OpenBoundedFile(path, ArtworkImage.MaximumBytes, sizeError);
        var bytes = ReadBounded(stream, stream.Length, ArtworkImage.MaximumBytes, sizeError);
        ValidateImage(bytes);
        return bytes;
    }

    private static void ValidateImage(byte[] bytes) => ArtworkImage.Decode(bytes, 2048, 512);

    private static FileStream OpenBoundedFile(string path, int maximumBytes, string sizeError)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            CheckLength(stream.Length, maximumBytes, sizeError);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static byte[] ReadBounded(ZipArchiveEntry entry, int maximumBytes, string sizeError)
    {
        CheckLength(entry.Length, maximumBytes, sizeError);
        using var stream = entry.Open();
        var bytes = ReadBounded(stream, entry.Length, maximumBytes, sizeError);
        // ZipArchive can stop at the declared uncompressed length even if the payload continues.
        var crc = uint.MaxValue;
        foreach (var value in bytes)
        {
            crc ^= value;
            crc = (crc >> 4) ^ ZipCrc32[crc & 0xF];
            crc = (crc >> 4) ^ ZipCrc32[crc & 0xF];
        }
        if (~crc != entry.Crc32)
            throw new InvalidDataException("Style bundle entry failed its checksum.");

        return bytes;
    }

    private static byte[] ReadBounded(Stream stream, long length, int maximumBytes, string sizeError)
    {
        CheckLength(length, maximumBytes, sizeError);
        var bytes = new byte[(int)length];
        try
        {
            stream.ReadExactly(bytes);
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("Style file or bundle entry is shorter than its declared size.", error);
        }

        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Style file or bundle entry exceeds its declared size.");

        return bytes;
    }

    private static void CheckLength(long length, int maximumBytes, string sizeError)
    {
        if (length < 0 || length > maximumBytes)
            throw new InvalidDataException(sizeError);
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] bytes)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        stream.Write(bytes);
    }

    private static void WriteAtomic(string path, ReadOnlySpan<byte> bytes, bool overwrite)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + NewId() + ".tmp";
        var created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
            }

            File.Move(temporary, path, overwrite);
        }
        finally
        {
            if (created)
                TryDelete(temporary);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Preserve the original write error if cleanup also fails.
        }
    }

    private sealed record Bundle(int Version, BoardStylePreset Preset, bool HasImage);
}
