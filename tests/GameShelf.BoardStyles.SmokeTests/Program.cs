using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Artwork;
using GameShelf.App.Settings;
using GameShelf.Core.Settings;

internal static class Program
{
    // Uses only temporary files and WPF's bitmap codec. No app or window is started.
    [STAThread]
    private static int Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "GameShelf.BoardStyles." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            TestRoundTrip(root);
            TestBounds(root);
            TestInvalidBundles(root);
            Console.WriteLine("Board style storage and portable bundle checks passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void TestRoundTrip(string root)
    {
        var localRoot = Path.Combine(root, "local");
        var sharedRoot = Path.Combine(root, "received");
        var local = new BoardStyleLibrary(localRoot);
        var received = new BoardStyleLibrary(sharedRoot);
        var plain = local.Save(new BoardStylePreset { Name = " Plain ", BoardText = "Games" });
        var plainBundle = Path.Combine(root, "plain.zip");
        var plainExport = local.Export(plain.Id, plainBundle, includeImage: true);
        Assert(!plainExport.ImageBundled && plainExport.Notice is null, "Image-free styles export without a notice.");
        var plainImport = received.Import(plainBundle);
        Assert(plainImport.Name == "Plain" && plainImport.Preset.BoardText == "Games" && plainImport.Preset.BoardImagePath is null,
            "Image-free styles preserve their names and appearance.");

        foreach (var extension in new[] { ".png", ".jpg" })
        {
            BitmapEncoder encoder = extension == ".png" ? new PngBitmapEncoder() : new JpegBitmapEncoder();
            var pixels = EncodeImage(encoder);
            var selected = Path.Combine(root, "private-source" + extension);
            File.WriteAllBytes(selected, pixels);
            var settings = new UserSettings { BoardImagePath = selected, BoardText = "My Games" };
            var saved = local.Save(BoardStylePreset.Capture(settings) with { Name = "With " + extension });
            var reloaded = new BoardStyleLibrary(localRoot).List().Single(entry => entry.Id == saved.Id);
            Assert(reloaded.Preset.BoardImagePath == selected, "A user-selected local image path survives reopening the library.");

            var bundled = Path.Combine(root, "with-image" + extension + ".zip");
            var export = local.Export(saved.Id.ToUpperInvariant(), bundled, includeImage: true);
            Assert(export.ImageBundled && export.Notice is null, "The explicitly included local image is bundled.");
            var imported = received.Import(bundled);
            var owned = imported.Preset.BoardImagePath ?? throw new InvalidOperationException("Missing owned image.");
            Assert(Path.GetDirectoryName(owned) == Path.Combine(sharedRoot, "board-styles", "assets")
                && Path.GetExtension(owned) == extension && File.ReadAllBytes(owned).SequenceEqual(pixels),
                "Import writes an image of the correct type under its own data directory.");
            Assert(new BoardStyleLibrary(sharedRoot).List().Single(entry => entry.Id == imported.Id).Preset.BoardImagePath == owned,
                "The imported image reference survives reopening the library.");

            var renamed = received.Rename(imported.Id.ToUpperInvariant(), " Renamed ");
            var duplicate = received.Duplicate(renamed.Id.ToUpperInvariant(), "Copy");
            Assert(renamed.Id == imported.Id && renamed.Name == "Renamed" && renamed.Preset.BoardImagePath == owned
                && duplicate.Id != imported.Id && duplicate.Name == "Copy", "Rename and duplicate preserve preset identity and appearance.");
            var applied = renamed.Preset.ApplyTo(new UserSettings());
            Assert(received.Delete(renamed.Id.ToUpperInvariant()) && !received.Delete(renamed.Id), "Delete accepts either ID casing.");
            Assert(applied.BoardImagePath == owned && File.Exists(owned), "Deleting a style preserves the image in already applied settings.");
            var copiedBundle = Path.Combine(root, "copy" + extension + ".zip");
            Assert(received.Export(duplicate.Id, copiedBundle, includeImage: true).ImageBundled,
                "A duplicate can still bundle its image after the original is deleted.");

            var omitted = Path.Combine(root, "no-image" + extension + ".zip");
            File.Move(selected, selected + ".moved");
            var omission = local.Export(saved.Id, omitted, includeImage: false);
            Assert(!omission.ImageBundled && omission.Notice is not null, "Omitting the image requires no accessible source.");
            using (var zip = ZipFile.OpenRead(omitted))
            {
                Assert(zip.Entries.Count == 1 && zip.Entries[0].FullName == "style.json", "An image-free export has a single manifest.");
                using var stream = zip.Entries[0].Open();
                using var json = JsonDocument.Parse(stream);
                var preset = json.RootElement.GetProperty("Preset");
                Assert(!preset.TryGetProperty("BoardImagePath", out _) && !preset.TryGetProperty("Artwork", out _)
                    && !preset.TryGetProperty("FavoriteIds", out _) && !preset.TryGetProperty("LaunchTarget", out _)
                    && !json.RootElement.GetRawText().Contains("private-source", StringComparison.Ordinal),
                    "The portable manifest excludes local image references and unrelated settings.");
            }

            Assert(received.Import(omitted).Preset.BoardImagePath is null, "Importing an omitted image leaves the image path empty.");
            Assert(!local.Export(saved.Id, omitted, includeImage: true).ImageBundled, "A missing source can still be exported without an image.");
            File.Move(selected + ".moved", selected);
            Assert(local.Delete(saved.Id) && File.Exists(selected), "Deleting a local preset leaves the selected file alone.");
        }
    }

    private static void TestBounds(string root)
    {
        var boundsRoot = Path.Combine(root, "bounds");
        var library = new BoardStyleLibrary(boundsRoot);
        var oversizedBundle = Path.Combine(root, "large.zip");
        WriteSizedFile(oversizedBundle, BoardStyleLibrary.MaximumBundleBytes + 1);
        Reject(() => library.Import(oversizedBundle), "oversized bundle", "10 MB");

        var imagePath = Path.Combine(boundsRoot, "image.png");
        Directory.CreateDirectory(boundsRoot);
        File.WriteAllBytes(imagePath, EncodeImage(new PngBitmapEncoder()));
        var saved = library.Save(new BoardStylePreset { BoardImagePath = imagePath });
        WriteSizedFile(imagePath, ArtworkImage.MaximumBytes + 1);
        Reject(() => library.Save(saved.Preset), "oversized local image on save", "8 MB");
        var destination = Path.Combine(root, "existing.zip");
        File.WriteAllText(destination, "original export");
        Reject(() => library.Export(saved.Id, destination, includeImage: true), "oversized local image on export", "8 MB");
        Assert(File.ReadAllText(destination) == "original export", "Rejected export preserves existing bytes.");

        var tooWide = EncodeImage(new PngBitmapEncoder(), width: 4097);
        File.WriteAllBytes(imagePath, tooWide);
        Reject(() => library.Save(saved.Preset), "PNG whose dimensions exceed the decoder limit", "dimensions");
        File.WriteAllBytes(imagePath, [137, 80, 78, 71, 13, 10, 26, 10]);
        Reject(() => library.Save(saved.Preset), "truncated PNG with a valid signature");
        Reject(() => library.Save(saved.Preset with { BoardImagePath = imagePath + ":stream" }), "alternate stream path", "local drive");
        Reject(() => library.Save(saved.Preset with { BoardImagePath = @"\\example.invalid\share\image.png" }), "network image path", "local drive");

        var oversizedManifest = Path.Combine(boundsRoot, "board-styles", Guid.NewGuid().ToString("N") + ".json");
        WriteSizedFile(oversizedManifest, BoardStyleLibrary.MaximumManifestBytes + 1);
        Assert(library.List().Single().Id == saved.Id, "Listing skips an oversized manifest without losing the valid preset.");
        Reject(() => library.Export(Path.GetFileNameWithoutExtension(oversizedManifest), destination, includeImage: false),
            "oversized local manifest on direct access", "256 KB");
    }

    private static void TestInvalidBundles(string root)
    {
        var invalidRoot = Path.Combine(root, "invalid");
        var library = new BoardStyleLibrary(invalidRoot);
        var bundle = Path.Combine(root, "invalid.zip");
        var manifest = Manifest();
        var imageManifest = Manifest(hasImage: true);
        var png = EncodeImage(new PngBitmapEncoder());

        void RejectBundle(string reason, params (string Name, byte[] Contents)[] entries)
        {
            WriteBundle(bundle, entries);
            Reject(() => library.Import(bundle), reason);
        }

        RejectBundle("malformed JSON", ("style.json", "{broken"u8.ToArray()));
        RejectBundle("duplicate JSON properties", ("style.json", """{"Version":1,"Version":1,"HasImage":false,"Preset":{}}"""u8.ToArray()));
        RejectBundle("missing bundle version", ("style.json", """{"HasImage":false,"Preset":{}}"""u8.ToArray()));
        RejectBundle("unsupported bundle version", ("style.json", """{"Version":2,"HasImage":false,"Preset":{}}"""u8.ToArray()));
        RejectBundle("unrelated credential field", ("style.json", """{"Version":1,"HasImage":false,"Preset":{"ApiKey":"dummy"}}"""u8.ToArray()));
        RejectBundle("absolute image path", ("style.json", Manifest(new BoardStylePreset { BoardImagePath = Path.Combine(root, "path.png") })));
        RejectBundle("relative image path", ("style.json", Manifest(new BoardStylePreset { BoardImagePath = "../path.png" })));
        RejectBundle("external WPF font reference", ("style.json", Manifest(new BoardStylePreset
        {
            Appearance = new BoardAppearance { FontFamily = "https://example.invalid/font#Name" }
        })));
        RejectBundle("case variant of the manifest name", ("Style.json", manifest));
        RejectBundle("duplicate ZIP manifest entry", ("style.json", manifest), ("style.json", manifest));
        RejectBundle("unexpected ZIP entry", ("style.json", manifest), ("extra.txt", []));
        RejectBundle("traversal ZIP entry", ("style.json", manifest), ("../outside.png", png));
        RejectBundle("missing manifest", ("board-image", png));
        RejectBundle("missing declared image", ("style.json", imageManifest));
        RejectBundle("undeclared image", ("style.json", manifest), ("board-image", png));
        RejectBundle("malformed image", ("style.json", imageManifest), ("board-image", "GIF89a"u8.ToArray()));
        RejectBundle("oversized compressed manifest", ("style.json", new byte[BoardStyleLibrary.MaximumManifestBytes + 1]));
        RejectBundle("oversized compressed image", ("style.json", imageManifest), ("board-image", new byte[ArtworkImage.MaximumBytes + 1]));

        // The first bytes are valid JSON. Underreport the uncompressed size in the central directory.
        var payload = new byte[BoardStyleLibrary.MaximumManifestBytes + 1];
        manifest.CopyTo(payload, 0);
        payload.AsSpan(manifest.Length).Fill((byte)' ');
        WriteBundle(bundle, [("style.json", payload)]);
        var forged = File.ReadAllBytes(bundle);
        var centralDirectory = BinaryPrimitives.ReadInt32LittleEndian(forged.AsSpan(forged.Length - 6, 4));
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(centralDirectory, 4)) == 0x02014B50,
            "Oversized decompression fixture locates the central directory entry.");
        BinaryPrimitives.WriteInt32LittleEndian(forged.AsSpan(centralDirectory + 24, 4), manifest.Length);
        File.WriteAllBytes(bundle, forged);
        Reject(() => library.Import(bundle), "actual decompressed length exceeds the declared length");

        File.WriteAllText(bundle, "Not a ZIP archive");
        Reject(() => library.Import(bundle), "malformed ZIP archive");
        Assert(library.List().Count == 0 && !Directory.Exists(invalidRoot) && !File.Exists(Path.Combine(root, "outside.png")),
            "Rejected imports create no presets, owned assets or extracted paths.");
    }

    private static byte[] EncodeImage(BitmapEncoder encoder, int width = 2)
    {
        var stride = width * 3;
        var pixels = new byte[stride * 2];
        Array.Fill(pixels, (byte)110);
        var bitmap = BitmapSource.Create(width, 2, 96, 96, PixelFormats.Bgr24, null, pixels, stride);
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static byte[] Manifest(BoardStylePreset? preset = null, bool hasImage = false) =>
        JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Preset = preset ?? new BoardStylePreset(), HasImage = hasImage });

    private static void WriteSizedFile(string file, long size)
    {
        using var stream = File.Create(file);
        stream.SetLength(size);
    }

    private static void WriteBundle(string path, (string Name, byte[] Contents)[] entries)
    {
        using var stream = File.Create(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, contents) in entries)
        {
            using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            entry.Write(contents);
        }
    }

    private static void Reject(Action action, string description, string? messagePart = null)
    {
        try
        {
            action();
        }
        catch (InvalidDataException error)
        {
            Assert(messagePart is null || error.Message.Contains(messagePart, StringComparison.OrdinalIgnoreCase),
                $"Unexpected error for {description}. {error.Message}");
            return;
        }
        throw new InvalidOperationException($"Expected rejection for {description}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
