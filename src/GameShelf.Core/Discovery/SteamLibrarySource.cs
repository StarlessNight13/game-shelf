using System.Globalization;
using GameShelf.Core.Catalog;

namespace GameShelf.Core.Discovery;

public sealed class SteamLibrarySource(IEnumerable<string> installationRoots) : DiagnosticGameLibrarySource
{
    public override string SourceId => "steam";

    public async Task<GameEntry?> FindByAppIdAsync(string appId, CancellationToken cancellationToken = default)
    {
        if (!uint.TryParse(appId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed == 0)
            return null;
        var canonical = parsed.ToString(CultureInfo.InvariantCulture);
        var issues = new List<LibraryIssue>();
        var libraries = await DiscoverLibrariesAsync(issues, cancellationToken).ConfigureAwait(false);
        var fileName = $"appmanifest_{canonical}.acf";
        foreach (var library in libraries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = Path.Combine(library, "steamapps", fileName);
            if (!File.Exists(file)) continue;
            var (game, _) = await ParseManifestAsync(library, file, cancellationToken).ConfigureAwait(false);
            if (game is not null && game.Id == $"steam:{canonical}") return game;
        }
        return null;
    }

    public override async Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        var games = new List<GameEntry>();
        var issues = new List<LibraryIssue>();
        var libraries = await DiscoverLibrariesAsync(issues, cancellationToken).ConfigureAwait(false);

        foreach (var library in libraries)
        {
            var files = ManifestIO.Files(Path.Combine(library, "steamapps"), "appmanifest_*.acf", issues).ToArray();
            if (files.Length == 0) continue;
            var results = new (GameEntry? Game, LibraryIssue? Issue)[files.Length];
            await Parallel.ForEachAsync(Enumerable.Range(0, files.Length),
                new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken },
                async (index, ct) => results[index] = await ParseManifestAsync(library, files[index], ct).ConfigureAwait(false))
                .ConfigureAwait(false);
            for (var i = 0; i < results.Length; i++)
            {
                if (results[i].Game is { } game) games.Add(game);
                if (results[i].Issue is { } issue) issues.Add(issue);
            }
        }
        if (libraries.Count == 0) issues.Add(new("not-found", "Steam was not found. You can choose its folder explicitly.", LibraryIssueSeverity.Information));
        issues.Add(new("classification-limited", "Steam install manifests can also include tools; app type is not inferred from a title.", LibraryIssueSeverity.Information));
        return new(games, issues);
    }

    private async Task<SortedSet<string>> DiscoverLibrariesAsync(List<LibraryIssue> issues, CancellationToken cancellationToken)
    {
        var libraries = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in installationRoots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var root = ManifestIO.AbsolutePath(candidate);
                libraries.Add(root);
                foreach (var subdirectory in new[] { "steamapps", "config" })
                {
                    var file = Path.Combine(root, subdirectory, "libraryfolders.vdf");
                    if (!File.Exists(file)) continue;
                    try
                    {
                        var folders = ValveKeyValues.Parse(await ManifestIO.ReadAsync(file, cancellationToken).ConfigureAwait(false))["libraryfolders"]
                            ?? throw new InvalidDataException("Missing libraryfolders root.");
                        foreach (var (key, folder) in folders.Children)
                        {
                            if (!uint.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out _)) continue;
                            try { libraries.Add(ManifestIO.AbsolutePath(folder.Value ?? folder.Text("path"))); }
                            catch (Exception e) when (ManifestIO.IsReadError(e))
                            { issues.Add(new("invalid-library-path", "A Steam library location was invalid.")); }
                        }
                    }
                    catch (FileNotFoundException) { }
                    catch (DirectoryNotFoundException) { }
                    catch (Exception e) when (ManifestIO.IsReadError(e))
                    { issues.Add(new("invalid-library-index", "A Steam library index could not be read; other libraries are still scanned.")); }
                }
            }
            catch (Exception e) when (ManifestIO.IsReadError(e))
            { issues.Add(new("invalid-root", "A Steam installation root was invalid.")); }
        }
        return libraries;
    }

    private async Task<(GameEntry? Game, LibraryIssue? Issue)> ParseManifestAsync(string library, string file, CancellationToken cancellationToken)
    {
        try
        {
            var state = ValveKeyValues.Parse(await ManifestIO.ReadAsync(file, cancellationToken).ConfigureAwait(false))["AppState"]
                ?? throw new InvalidDataException("Missing AppState.");
            if (!uint.TryParse(state.Text("appid"), NumberStyles.None, CultureInfo.InvariantCulture, out var appId) || appId == 0)
                throw new InvalidDataException("Invalid app ID.");
            var id = appId.ToString(CultureInfo.InvariantCulture);
            if (!string.Equals(Path.GetFileName(file), $"appmanifest_{id}.acf", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Manifest ID mismatch.");
            if (!uint.TryParse(state.Text("StateFlags"), NumberStyles.None, CultureInfo.InvariantCulture, out var flags))
                throw new InvalidDataException("Invalid installation state.");
            var directory = ManifestIO.ChildPath(Path.Combine(library, "steamapps", "common"), state.Text("installdir") ?? "");
            var installationState = !Directory.Exists(directory) ? InstallationState.Missing
                : (flags & 4) != 0 ? InstallationState.Installed : InstallationState.Incomplete;
            return (new($"steam:{id}", ManifestIO.Title(state.Text("name")), "STEAM", "#384F63",
                Installation: new(SourceId, id, directory, installationState)), null);
        }
        catch (Exception e) when (ManifestIO.IsReadError(e))
        { return (null, new("invalid-manifest", "A Steam app manifest was skipped because it was unreadable or invalid.")); }
    }
}
