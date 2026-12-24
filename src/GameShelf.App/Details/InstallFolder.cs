using System.Diagnostics;
using System.IO;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Details;

/// <summary>
/// Shows a game's folder in Explorer. The path is a discovery fact from a store manifest, so it is checked again and
/// only ever opened as a folder. Unrelated to launching: it never creates a launch request.
/// </summary>
internal static class InstallFolder
{
    /// <summary>Whether the menu offers it, from what the last scan found; does not touch the disk.</summary>
    internal static bool IsOffered(GameEntry game) =>
        game is { IsDemo: false, Installation: { State: not InstallationState.Missing, InstallDirectory.Length: > 0 } };

    /// <summary>The existing local folder with a closing separator, or null.</summary>
    internal static string? Find(GameEntry game)
    {
        if (!IsOffered(game)) return null;
        try
        {
            var path = game.Installation!.InstallDirectory;
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return null;
            path = Path.GetFullPath(path);
            var root = Path.GetPathRoot(path)!;
            if (path[root.Length..].Contains(':') || new DriveInfo(root).DriveType == DriveType.Network || !Directory.Exists(path)) return null;
            // The separator keeps the shell from taking "Game" for "Game.exe" beside it.
            return Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>"explore" exists for folders only, so the shell refuses anything it could run.</summary>
    internal static ProcessStartInfo CreateStartInfo(string folder) => new(folder) { UseShellExecute = true, Verb = "explore", ErrorDialog = false };

    internal static void Open(string folder) { using var _ = Process.Start(CreateStartInfo(folder)); }
}
