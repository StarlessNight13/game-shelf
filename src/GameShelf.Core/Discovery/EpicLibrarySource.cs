using System.Text.Json;
using GameShelf.Core.Catalog;

namespace GameShelf.Core.Discovery;

public sealed class EpicLibrarySource(IEnumerable<string> manifestDirectories) : DiagnosticGameLibrarySource
{
    public override string SourceId => "epic";

    public override async Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        var games = new List<GameEntry>();
        var issues = new List<LibraryIssue>();
        foreach (var candidate in manifestDirectories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var directory = ManifestIO.AbsolutePath(candidate);
                var files = ManifestIO.Files(directory, "*.item", issues).ToArray();
                if (files.Length == 0) continue;
                var results = new (GameEntry? Game, LibraryIssue? Issue)[files.Length];
                await Parallel.ForEachAsync(Enumerable.Range(0, files.Length),
                    new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken },
                    async (index, ct) =>
                    {
                        try
                        {
                            using var document = JsonDocument.Parse(await ManifestIO.ReadAsync(files[index], ct).ConfigureAwait(false));
                            var item = document.RootElement;
                            if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected manifest object.");
                            string? Text(string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                            bool Flag(string key, bool fallback = false)
                                => item.TryGetProperty(key, out var value) ? value.ValueKind switch
                                { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new InvalidDataException("Invalid manifest flag.") } : fallback;
                            var appName = Text("AppName");
                            if (string.IsNullOrWhiteSpace(appName) || appName.Length > 256 || appName.Any(char.IsControl))
                                throw new InvalidDataException("Invalid app name.");
                            if (!item.TryGetProperty("AppCategories", out var categories) || categories.ValueKind != JsonValueKind.Array)
                                throw new InvalidDataException("Missing game classification.");
                            if (!categories.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "games")) return;
                            if (!Flag("bIsExecutable", true)) return;
                            var parent = Text("MainGameAppName");
                            if (!string.IsNullOrEmpty(parent) && !string.Equals(parent, appName, StringComparison.Ordinal)) return;
                            var installedAt = ManifestIO.AbsolutePath(Text("InstallLocation"));
                            var state = !Directory.Exists(installedAt) ? InstallationState.Missing
                                : Flag("bIsIncompleteInstall") || Flag("bNeedsValidation") ? InstallationState.Incomplete : InstallationState.Installed;
                            // LaunchExecutable, LaunchCommand and URLs are deliberately ignored.
                            results[index] = (new($"epic:{Uri.EscapeDataString(appName)}", ManifestIO.Title(Text("DisplayName")), "EPIC", "#7B343B",
                                Installation: new(SourceId, appName, installedAt, state,
                                    EpicIdentity: Text("CatalogNamespace") is string ns && Text("CatalogItemId") is string catalog
                                        ? new(ns, catalog) : null)), null);
                        }
                        catch (Exception e) when (ManifestIO.IsReadError(e))
                        { results[index] = (null, new("invalid-manifest", "An Epic manifest was skipped because it was unreadable, invalid or lacked game classification.")); }
                    }).ConfigureAwait(false);
                for (var i = 0; i < results.Length; i++)
                {
                    if (results[i].Game is { } game) games.Add(game);
                    if (results[i].Issue is { } issue) issues.Add(issue);
                }
            }
            catch (Exception e) when (ManifestIO.IsReadError(e))
            { issues.Add(new("invalid-root", "An Epic manifest directory was invalid.")); }
        }
        return new(games, issues);
    }
}
