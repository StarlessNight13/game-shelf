using System.IO;
using Microsoft.Win32;
using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;

namespace GameShelf.App.Discovery;

public static class WindowsLibrarySources
{
    public static GameLibraryCatalog Create(ManualGameLibrarySource manual,
        IReadOnlyList<string>? steamRoots = null, IReadOnlyList<string>? epicManifests = null)
        => new(new[] { "steam", "epic", "xbox", "manual" }.Select(id => Source(id, manual, steamRoots, epicManifests)!));

    /// <summary>Fresh local lookup in just the selected provider; artwork never participates.</summary>
    public static async Task<GameEntry?> FindAsync(string gameId, ManualGameLibrarySource manual,
        IReadOnlyList<string>? steamRoots = null, IReadOnlyList<string>? epicManifests = null,
        CancellationToken cancellationToken = default)
    {
        var separator = gameId.IndexOf(':');
        if (separator < 1) return null;
        var sourceId = gameId[..separator];
        var identity = gameId[(separator + 1)..];
        if (sourceId == "steam")
        {
            var roots = steamRoots is { Count: > 0 } ? steamRoots : SteamRoots();
            return await new SteamLibrarySource(roots).FindByAppIdAsync(identity, cancellationToken).ConfigureAwait(false);
        }
        if (sourceId == "xbox")
        {
            var bang = identity.IndexOf('!');
            if (bang > 0)
            {
                var family = identity[..bang];
                var packages = WindowsStorePackageReader.TryReadByFamilyName(family);
                if (packages is not null)
                {
                    var targeted = await new GameLibraryCatalog([new XboxLibrarySource(new StaticPackageReader(packages))])
                        .RefreshAsync(cancellationToken).ConfigureAwait(false);
                    return targeted.Games.FirstOrDefault(game => game.Id == gameId);
                }
            }
        }
        var source = Source(sourceId, manual, steamRoots, epicManifests);
        if (source is null) return null;
        var snapshot = await new GameLibraryCatalog([source]).RefreshAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Games.FirstOrDefault(game => game.Id == gameId);
    }

    private sealed class StaticPackageReader(IReadOnlyList<InstalledPackage> packages) : IInstalledPackageReader
    {
        public Task<IReadOnlyList<InstalledPackage>> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(packages);
    }

    private static IGameLibrarySource? Source(string id, ManualGameLibrarySource manual,
        IReadOnlyList<string>? steamRoots, IReadOnlyList<string>? epicManifests) => id switch
    {
        "steam" => new LocatedSource("steam", () => new SteamLibrarySource(steamRoots is { Count: > 0 } ? steamRoots : SteamRoots())),
        "epic" => new LocatedSource("epic", () => new EpicLibrarySource(epicManifests is { Count: > 0 } ? epicManifests :
            [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests")])),
        "xbox" => new XboxLibrarySource(new WindowsStorePackageReader()),
        "manual" => manual,
        _ => null
    };

    internal static IReadOnlyList<string> SteamRoots()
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
