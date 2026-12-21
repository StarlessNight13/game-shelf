using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace GameShelf.App.Updates;

/// <summary>Describes the supported, default per-user installation destination.</summary>
public sealed class InstallTarget
{
    internal InstallTarget(string directory) => Directory = Path.GetFullPath(directory);
    public string Directory { get; }
    public string ExecutablePath => Path.Combine(Directory, "GameShelf.App.exe");

    /// <summary>Returns null for portable or nonstandard installations.</summary>
    public static InstallTarget? TryDetect(string? executablePath = null, string? localAppDataPath = null)
    {
        if (!OperatingSystem.IsWindows()) return null;
        executablePath ??= Environment.ProcessPath;
        localAppDataPath ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(executablePath) || string.IsNullOrWhiteSpace(localAppDataPath)) return null;
        var executableDirectory = Path.GetDirectoryName(executablePath);
        if (string.IsNullOrWhiteSpace(executableDirectory)) return null;
        var expected = Path.GetFullPath(Path.Combine(localAppDataPath, "Programs", "GameShelf"));
        var actual = Path.GetFullPath(executableDirectory);
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetFileName(executablePath), "GameShelf.App.exe", StringComparison.OrdinalIgnoreCase)
            ? new InstallTarget(expected) : null;
    }
}

/// <summary>Starts a verified installer into the exact directory from which the supported installation runs.</summary>
public static class InstallerHandoff
{
    public static bool Start(StagedUpdate update, InstallTarget target)
        => Start(update, target, new WindowsInstallerProcessStarter());

    internal static bool Start(StagedUpdate update, InstallTarget target, IInstallerProcessStarter starter)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(starter);
        try
        {
            if (!File.Exists(update.Path) || new FileInfo(update.Path).Length != update.Length
                || !string.Equals(Path.GetFileName(update.Path), update.Release.InstallerAssetName, StringComparison.Ordinal)) return false;
            using var stream = File.OpenRead(update.Path);
            var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hash), Convert.FromHexString(update.Sha256))) return false;
            return starter.Start(update.Path, target.Directory, update.SupportsSilentUpdate, update.SupportsAutomaticRestart);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or CryptographicException
            or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }
}

internal interface IInstallerProcessStarter
{
    bool Start(string installerPath, string targetDirectory, bool silent, bool restartAfterInstall);
}

internal sealed class WindowsInstallerProcessStarter : IInstallerProcessStarter
{
    public bool Start(string installerPath, string targetDirectory, bool silent, bool restartAfterInstall)
    {
        using var process = Process.Start(CreateStartInfo(installerPath, targetDirectory, silent, restartAfterInstall));
        return process is not null;
    }

    internal static ProcessStartInfo CreateStartInfo(string installerPath, string targetDirectory, bool silent, bool restartAfterInstall)
    {
        var start = new ProcessStartInfo(installerPath) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(installerPath)! };
        if (silent)
        {
            start.ArgumentList.Add("/VERYSILENT");
            start.ArgumentList.Add("/SUPPRESSMSGBOXES");
            start.ArgumentList.Add("/SP-");
        }
        start.ArgumentList.Add("/NORESTART");
        start.ArgumentList.Add("/LOG=" + Path.ChangeExtension(installerPath, ".install.log"));
        start.ArgumentList.Add("/DIR=" + targetDirectory);
        if (restartAfterInstall) start.ArgumentList.Add("/RESTARTAPP=1");
        return start;
    }
}
