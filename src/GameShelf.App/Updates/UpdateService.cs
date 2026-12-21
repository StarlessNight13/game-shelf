using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GameShelf.App.Updates;

/// <summary>Checks pinned GitHub stable releases and stages the fixed-name per-user installer.</summary>
public sealed class UpdateService : IDisposable
{
    public const string Repository = "StarlessNight13/game-shelf";
    public const long MaximumInstallerBytes = 512L * 1024 * 1024;
    public static readonly TimeSpan DefaultOperationTimeout = TimeSpan.FromMinutes(10);
    private const int MaximumReleaseJsonBytes = 256 * 1024;
    private const int MaximumChecksumBytes = 1024;
    // Inno Setup truncates VersionInfoDescription to 60 characters, so every marker must fit within that field.
    internal const int MaximumInstallerMarkerLength = 60;
    internal const string RestartCapabilityMarker = "Game Shelf Setup (Updater Restart Support)";
    internal const string SilentUpdateCapabilityMarker = RestartCapabilityMarker + " (Silent Update)";
    private static readonly Regex StableTag = new(@"^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _stagingDirectory;
    private readonly Version _currentVersion;
    private readonly TimeSpan _operationTimeout;

    public UpdateService(HttpClient? httpClient = null, string? stagingDirectory = null, Version? currentVersion = null, TimeSpan? operationTimeout = null)
    {
        _httpClient = httpClient ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        _ownsHttpClient = httpClient is null;
        _stagingDirectory = Path.GetFullPath(stagingDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf", "Updates"));
        _currentVersion = NormalizeVersion(currentVersion ?? typeof(UpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0));
        _operationTimeout = operationTimeout ?? DefaultOperationTimeout;
        if (_operationTimeout <= TimeSpan.Zero && _operationTimeout != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(operationTimeout));
    }

    /// <summary>Returns the latest newer stable release, or null when the installed version is current.</summary>
    public async Task<UpdateRelease?> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CreateTimeout(cancellationToken, _operationTimeout, out var token);
        var (responseMessage, finalUri) = await SendGetAsync(
            new Uri("https://api.github.com/repos/StarlessNight13/game-shelf/releases/latest"), token, json: true).ConfigureAwait(false);
        using var response = responseMessage;
        response.EnsureSuccessStatusCode();
        EnsureFinalHost(finalUri, "api.github.com");
        var body = await ReadBoundedAsync(response.Content, MaximumReleaseJsonBytes, token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False
            || !root.TryGetProperty("prerelease", out var prerelease) || prerelease.ValueKind != JsonValueKind.False
            || !root.TryGetProperty("tag_name", out var tagValue) || tagValue.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("GitHub did not return a stable Game Shelf release.");

        var tag = tagValue.GetString()!;
        var match = StableTag.Match(tag);
        if (!match.Success
            || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            || !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
            throw new InvalidDataException("The stable release tag is not a supported numeric version.");

        var version = new Version(major, minor, patch);
        if (version <= _currentVersion) return null;

        // GitHub release metadata is untrusted. Asset links/sizes are deliberately not used to form requests.
        // The known name and HTTPS origin are derived only from the repository and validated numeric tag.
        var assets = root.TryGetProperty("assets", out var assetList) && assetList.ValueKind == JsonValueKind.Array
            ? assetList : throw new InvalidDataException("The stable release has no asset list.");
        var expected = $"GameShelf-{version}-win-x64-Setup.exe";
        var checksum = expected + ".sha256";
        var hasInstaller = false;
        var hasChecksum = false;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object
                || !asset.TryGetProperty("name", out var nameValue) || nameValue.ValueKind != JsonValueKind.String) continue;
            var name = nameValue.GetString();
            if (name == expected) hasInstaller = true;
            if (name == checksum) hasChecksum = true;
        }
        if (!hasInstaller || !hasChecksum)
            throw new InvalidDataException("The stable release is missing its expected installer or SHA-256 file.");

        return new UpdateRelease(version, tag);
    }

    /// <summary>Downloads the fixed installer asset, verifies its release checksum, then returns the staged file.</summary>
    public async Task<StagedUpdate> DownloadAsync(
        UpdateRelease release,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        using var timeout = CreateTimeout(cancellationToken, _operationTimeout, out var token);
        Directory.CreateDirectory(_stagingDirectory);
        var directory = Path.Combine(_stagingDirectory, release.Version.ToString() + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var installerPath = Path.Combine(directory, release.InstallerAssetName);
        try
        {
            var expectedHash = await DownloadChecksumAsync(release, token).ConfigureAwait(false);
            var (responseMessage, finalUri) = await SendGetAsync(release.InstallerUri, token).ConfigureAwait(false);
            using var response = responseMessage;
            response.EnsureSuccessStatusCode();
            EnsureFinalHost(finalUri, "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com");
            if (response.Content.Headers.ContentLength is long declared && (declared <= 0 || declared > MaximumInstallerBytes))
                throw new InvalidDataException("The installer size is outside the allowed limit.");

            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            long total = 0;
            string actualHash;
            await using (var output = new FileStream(installerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[64 * 1024];
                while (true)
                {
                    var read = await input.ReadAsync(buffer, token).ConfigureAwait(false);
                    if (read == 0) break;
                    total = checked(total + read);
                    if (total > MaximumInstallerBytes) throw new InvalidDataException("The installer exceeds the allowed size.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    if (response.Content.Headers.ContentLength is long length && length > 0)
                        progress?.Report(Math.Clamp((double)total / length, 0, 1));
                }
                await output.FlushAsync(token).ConfigureAwait(false);
                actualHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
            if (total <= 0 || !CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(actualHash), Convert.FromHexString(expectedHash)))
                throw new InvalidDataException("The installer SHA-256 did not match its release checksum.");
            var supportsSilentUpdate = ContainsInstallerMarker(installerPath, SilentUpdateCapabilityMarker);
            var supportsRestart = supportsSilentUpdate || ContainsInstallerMarker(installerPath, RestartCapabilityMarker);
            progress?.Report(1);
            return new StagedUpdate(release, installerPath, total, actualHash, supportsSilentUpdate, supportsRestart);
        }
        catch
        {
            try { Directory.Delete(directory, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Best-effort removal of a completed staged update owned by this service.</summary>
    public void Discard(StagedUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        try
        {
            var path = Path.GetFullPath(update.Path);
            var directory = Path.GetDirectoryName(path);
            var root = _stagingDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (directory is null || !Path.GetFullPath(directory).StartsWith(root, comparison)
                || !string.Equals(Path.GetFileName(path), update.Release.InstallerAssetName, StringComparison.Ordinal)) return;
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException) { }
    }

    private async Task<string> DownloadChecksumAsync(UpdateRelease release, CancellationToken cancellationToken)
    {
        var (responseMessage, finalUri) = await SendGetAsync(release.ChecksumUri, cancellationToken).ConfigureAwait(false);
        using var response = responseMessage;
        response.EnsureSuccessStatusCode();
        EnsureFinalHost(finalUri, "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com");
        var bytes = await ReadBoundedAsync(response.Content, MaximumChecksumBytes, cancellationToken).ConfigureAwait(false);
        var text = System.Text.Encoding.ASCII.GetString(bytes).Trim();
        var expectedName = Regex.Escape(release.InstallerAssetName);
        var match = Regex.Match(text, "^([a-fA-F0-9]{64})  " + expectedName + "$", RegexOptions.CultureInvariant);
        if (!match.Success) throw new InvalidDataException("The installer checksum file is malformed.");
        return match.Groups[1].Value.ToLowerInvariant();
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, int limit, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is long length && length > limit)
            throw new InvalidDataException("The release response exceeds the allowed size.");
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > limit) throw new InvalidDataException("The release response exceeds the allowed size.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static void EnsureFinalHost(Uri uri, params string[] allowedHosts)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 || Array.IndexOf(allowedHosts, uri.Host) < 0)
            throw new InvalidDataException("The GitHub response redirected outside its pinned HTTPS hosts.");
    }

    private async Task<(HttpResponseMessage Response, Uri FinalUri)> SendGetAsync(Uri uri, CancellationToken cancellationToken, bool json = false)
    {
        var allowedHosts = uri.Host == "api.github.com"
            ? new[] { "api.github.com" }
            : new[] { "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com" };
        var current = uri;
        for (var redirects = 0; redirects <= 5; redirects++)
        {
            EnsureAllowedUri(current, allowedHosts);
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.UserAgent.ParseAdd("GameShelf-Updater/1.0");
            if (json) request.Headers.Accept.ParseAdd("application/vnd.github+json");
            var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return (response, current);
            var location = response.Headers.Location;
            if (location is null || redirects == 5)
            {
                response.Dispose();
                throw new InvalidDataException("GitHub returned an invalid or excessive redirect chain.");
            }
            var next = location.IsAbsoluteUri ? location : new Uri(current, location);
            response.Dispose();
            EnsureAllowedUri(next, allowedHosts);
            current = next;
        }
        throw new InvalidDataException("GitHub returned an invalid or excessive redirect chain.");
    }

    private static void EnsureAllowedUri(Uri uri, string[] allowedHosts)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0
            || Array.IndexOf(allowedHosts, uri.Host) < 0)
            throw new InvalidDataException("The GitHub response redirected outside its pinned HTTPS hosts.");
    }

    private static CancellationTokenSource CreateTimeout(CancellationToken cancellationToken, TimeSpan duration, out CancellationToken token)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (duration != Timeout.InfiniteTimeSpan) timeout.CancelAfter(duration);
        token = timeout.Token;
        return timeout;
    }

    private static Version NormalizeVersion(Version version)
        => new(version.Major, Math.Max(0, version.Minor), Math.Max(0, version.Build));

    private static bool ContainsInstallerMarker(string path, string marker)
    {
        var utf8 = System.Text.Encoding.UTF8.GetBytes(marker);
        var utf16 = System.Text.Encoding.Unicode.GetBytes(marker);
        using var stream = File.OpenRead(path);
        var buffer = new byte[64 * 1024 + Math.Max(utf8.Length, utf16.Length)];
        var carry = 0;
        while (true)
        {
            var read = stream.Read(buffer, carry, 64 * 1024);
            if (read == 0) return false;
            var length = carry + read;
            if (Contains(buffer, length, utf8) || Contains(buffer, length, utf16)) return true;
            carry = Math.Min(Math.Max(utf8.Length, utf16.Length) - 1, length);
            Buffer.BlockCopy(buffer, length - carry, buffer, 0, carry);
        }
    }

    private static bool Contains(byte[] buffer, int length, byte[] pattern)
    {
        for (var i = 0; i <= length - pattern.Length; i++)
        {
            var j = 0;
            while (j < pattern.Length && buffer[i + j] == pattern[j]) j++;
            if (j == pattern.Length) return true;
        }
        return false;
    }

    public void Dispose()
    {
        if (_ownsHttpClient) _httpClient.Dispose();
    }
}
