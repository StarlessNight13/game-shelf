using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using GameShelf.Core.Discovery;

namespace GameShelf.App.Discovery;

/// <summary>Only runs this fixed, read-only query. Provider metadata is never script input.</summary>
public sealed class WindowsStorePackageReader : IInstalledPackageReader
{
    private const string Query = """
        $ErrorActionPreference = 'Stop'
        [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
        $packages = @(Get-AppxPackage -PackageTypeFilter Main | Select-Object PackageFamilyName, InstallLocation)
        ConvertTo-Json -InputObject $packages -Compress -Depth 3
        """;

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
