using System.IO;
using Microsoft.Win32;
using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;

namespace GameShelf.App.Discovery;

public static class WindowsLibrarySources
{
    public static GameLibraryCatalog Create(ManualGameLibrarySource manual,
        IReadOnlyList<string>? steamRoots = null, IReadOnlyList<string>? epicManifests = null)
        => new([
            new LocatedSource("steam", () => new SteamLibrarySource(steamRoots is { Count: > 0 } ? steamRoots : SteamRoots())),
            new LocatedSource("epic", () => new EpicLibrarySource(epicManifests is { Count: > 0 } ? epicManifests :
                [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests")])),
            new XboxLibrarySource(new WindowsStorePackageReader()), manual
        ]);

    private static IReadOnlyList<string> SteamRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(@"Software\Valve\Steam");
            foreach (var name in new[] { "SteamPath", "InstallPath" })
                if (key?.GetValue(name) is string value && !string.IsNullOrWhiteSpace(value)) roots.Add(value);
        }
        return roots.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private sealed class LocatedSource(string sourceId, Func<IGameLibrarySource> create) : DiagnosticGameLibrarySource
    {
        public override string SourceId => sourceId;
        public override Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
            => create().ScanWithDiagnosticsAsync(cancellationToken);
    }
}
