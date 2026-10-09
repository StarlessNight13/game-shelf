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
                foreach (var file in ManifestIO.Files(directory, "*.item", issues))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        using var document = JsonDocument.Parse(await ManifestIO.ReadAsync(file, cancellationToken).ConfigureAwait(false));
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
                        if (!categories.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "games")) continue;
                        if (!Flag("bIsExecutable", true)) continue;
                        var parent = Text("MainGameAppName");
                        if (!string.IsNullOrEmpty(parent) && !string.Equals(parent, appName, StringComparison.Ordinal)) continue;
                        var installedAt = ManifestIO.AbsolutePath(Text("InstallLocation"));
                        var state = !Directory.Exists(installedAt) ? InstallationState.Missing
                            : Flag("bIsIncompleteInstall") || Flag("bNeedsValidation") ? InstallationState.Incomplete : InstallationState.Installed;
                        // LaunchExecutable, LaunchCommand and URLs are deliberately ignored.
                        games.Add(new($"epic:{Uri.EscapeDataString(appName)}", ManifestIO.Title(Text("DisplayName")), "EPIC", "#7B343B",
                            Installation: new(SourceId, appName, installedAt, state,
                                EpicIdentity: Text("CatalogNamespace") is string ns && Text("CatalogItemId") is string catalog
                                    ? new(ns, catalog) : null)));
                    }
                    catch (Exception e) when (ManifestIO.IsReadError(e))
                    { issues.Add(new("invalid-manifest", "An Epic manifest was skipped because it was unreadable, invalid or lacked game classification.")); }
                }
            }
            catch (Exception e) when (ManifestIO.IsReadError(e))
            { issues.Add(new("invalid-root", "An Epic manifest directory was invalid.")); }
        }
        return new(games, issues);
    }
}
