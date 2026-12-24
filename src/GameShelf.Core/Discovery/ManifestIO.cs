using System.Text;
using System.Xml;
using System.Xml.Linq;
using GameShelf.Core.Catalog;

namespace GameShelf.Core.Discovery;

public abstract class DiagnosticGameLibrarySource : IGameLibrarySource
{
    public abstract string SourceId { get; }
    public abstract Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default);
    public async Task<IReadOnlyList<GameEntry>> ScanAsync(CancellationToken cancellationToken = default)
        => (await ScanWithDiagnosticsAsync(cancellationToken).ConfigureAwait(false)).Games;
}

internal static class ManifestIO
{
    internal const int MaximumBytes = 1024 * 1024;

    internal static async Task<string> ReadAsync(string path, CancellationToken token, int maximumBytes = MaximumBytes)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
        if (stream.Length > maximumBytes) throw new InvalidDataException("Manifest exceeds size limit.");
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        var buffer = new char[4096];
        var text = new StringBuilder();
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            if (text.Length + count > maximumBytes) throw new InvalidDataException("Manifest exceeds size limit.");
            text.Append(buffer, 0, count);
        }
        return text.ToString();
    }

    internal static XDocument Xml(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings
        { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumBytes });
        return XDocument.Load(reader);
    }

    internal static string Title(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 256 || value.Any(char.IsControl))
            throw new InvalidDataException("Invalid game title.");
        return value.Trim();
    }

    internal static string AbsolutePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value)
            || value.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("Expected an absolute local path.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
    }

    internal static string ChildPath(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
            throw new InvalidDataException("Expected a relative installation path.");
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var child = Path.GetFullPath(Path.Combine(parent, relative));
        if (!child.StartsWith(parent, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Installation path escapes its library.");
        return child;
    }

    internal static string[] Files(string directory, string pattern, List<LibraryIssue> issues)
    {
        try { return Directory.GetFiles(directory, pattern).Order(StringComparer.OrdinalIgnoreCase).ToArray(); }
        catch (DirectoryNotFoundException)
        {
            issues.Add(new("directory-not-found", "A library directory was not found.", LibraryIssueSeverity.Information));
            return [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            issues.Add(new("directory-unavailable", "A library directory could not be read."));
            return [];
        }
    }

    internal static bool IsReadError(Exception exception)
        => exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Text.Json.JsonException or XmlException or FormatException or OverflowException;
}
