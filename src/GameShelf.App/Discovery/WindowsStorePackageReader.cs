using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using GameShelf.Core.Discovery;

namespace GameShelf.App.Discovery;

/// <summary>Only runs this fixed, read-only query. Provider metadata is never script input.</summary>
public sealed class WindowsStorePackageReader : IInstalledPackageReader
{
    private const int ErrorSuccess = 0;
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(
        string packageFamilyName, ref uint count, [Out] nint[]? packageFullNames, ref uint bufferLength, [Out] char[]? buffer);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagePathByFullName(string packageFullName, ref uint pathLength, [Out] char[]? path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int PackageFamilyNameFromFullName(string packageFullName, ref uint packageFamilyNameLength, [Out] char[]? packageFamilyName);

    private const string Query = """
        $ErrorActionPreference = 'Stop'
        [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
        $packages = @(Get-AppxPackage -PackageTypeFilter Main | Select-Object PackageFamilyName, InstallLocation)
        ConvertTo-Json -InputObject $packages -Compress -Depth 3
        """;

    /// <summary>
    /// Fast native lookup for a single Store package family without spawning PowerShell.
    /// Returns null when the API is unavailable or fails so callers can fall back to <see cref="ReadAsync"/>.
    /// </summary>
    internal static IReadOnlyList<InstalledPackage>? TryReadByFamilyName(string familyName)
    {
        if (string.IsNullOrWhiteSpace(familyName) || familyName.Length > 256
            || familyName.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')))
            return null;
        try
        {
            uint count = 0, bufferLength = 0;
            var status = GetPackagesByPackageFamily(familyName, ref count, null, ref bufferLength, null);
            if (status == ErrorSuccess && count == 0) return [];
            if (status != ErrorInsufficientBuffer || count == 0 || count > 4096 || bufferLength == 0) return null;

            var names = new nint[count];
            var buffer = new char[bufferLength];
            status = GetPackagesByPackageFamily(familyName, ref count, names, ref bufferLength, buffer);
            if (status != ErrorSuccess) return null;

            var result = new List<InstalledPackage>((int)count);
            for (var i = 0; i < count; i++)
            {
                var fullName = Marshal.PtrToStringUni(names[i]);
                if (string.IsNullOrEmpty(fullName)) continue;
                uint pathLength = 0;
                var pathStatus = GetPackagePathByFullName(fullName, ref pathLength, null);
                if (pathStatus != ErrorInsufficientBuffer || pathLength == 0 || pathLength > 32768) continue;
                var pathBuffer = new char[pathLength];
                if (GetPackagePathByFullName(fullName, ref pathLength, pathBuffer) != ErrorSuccess || pathLength == 0) continue;
                var length = pathLength > 0 && pathBuffer[pathLength - 1] == '\0' ? (int)pathLength - 1 : (int)pathLength;
                if (length <= 0) continue;
                var canonicalFamily = familyName;
                uint familyLength = 0;
                if (PackageFamilyNameFromFullName(fullName, ref familyLength, null) == ErrorInsufficientBuffer
                    && familyLength is > 0 and <= 257)
                {
                    var familyBuffer = new char[familyLength];
                    if (PackageFamilyNameFromFullName(fullName, ref familyLength, familyBuffer) == ErrorSuccess && familyLength > 0)
                    {
                        var trimmed = familyBuffer[familyLength - 1] == '\0' ? (int)familyLength - 1 : (int)familyLength;
                        if (trimmed > 0) canonicalFamily = new string(familyBuffer, 0, trimmed);
                    }
                }
                result.Add(new InstalledPackage(canonicalFamily, new string(pathBuffer, 0, length)));
            }
            return result;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException)
        { return null; }
    }

    public async Task<IReadOnlyList<InstalledPackage>> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(Query)) })
            start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        if (!process.Start()) throw new IOException("Store package enumeration could not start.");
        try
        {
            var output = ReadBoundedAsync(process.StandardOutput, deadline.Token);
            var error = ReadBoundedAsync(process.StandardError, deadline.Token);
            var exited = process.WaitForExitAsync(deadline.Token);
            var pending = new List<Task> { output, error, exited };
            // Observe a failed/oversized reader immediately instead of waiting for the helper timeout.
            while (pending.Count > 0)
            {
                var completed = await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(completed);
                await completed.ConfigureAwait(false);
            }
            if (process.ExitCode != 0) throw new IOException("Current-user Store package enumeration failed.");
            using var document = JsonDocument.Parse(await output.ConfigureAwait(false));
            if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > 4096)
                throw new InvalidDataException("Invalid Store package enumeration output.");
            return document.RootElement.EnumerateArray().Select(item => new InstalledPackage(
                item.GetProperty("PackageFamilyName").GetString() ?? "",
                item.GetProperty("InstallLocation").GetString() ?? "")).ToArray();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new TimeoutException("Current-user Store package enumeration timed out."); }
        finally
        {
            deadline.Cancel();
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken token)
    {
        var text = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            if (text.Length + count > 4 * 1024 * 1024) throw new InvalidDataException("Store package enumeration output exceeds its limit.");
            text.Append(buffer, 0, count);
        }
        return text.ToString();
    }
}
