using System.Xml.Linq;
using GameShelf.Core.Catalog;

namespace GameShelf.Core.Discovery;

/// <summary>A current-user registered package, provided by a Windows-only enumeration adapter.</summary>
public sealed record InstalledPackage(string FamilyName, string InstallLocation);
public interface IInstalledPackageReader
{
    Task<IReadOnlyList<InstalledPackage>> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>Recognizes readable GDK games; it is not an exhaustive Game Pass catalog.</summary>
public sealed class XboxLibrarySource(IInstalledPackageReader packages) : DiagnosticGameLibrarySource
{
    public override string SourceId => "xbox";

    public override async Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        var games = new List<GameEntry>();
        var issues = new List<LibraryIssue>
        {
            new("coverage-limited", "Xbox/Store discovery covers current-user packages with readable GDK game metadata. Legacy, protected and unregistered Game Pass games may be absent.", LibraryIssueSeverity.Information)
        };
        var packageList = (await packages.ReadAsync(cancellationToken).ConfigureAwait(false)).ToArray();
        var perPackage = new (List<GameEntry> Games, List<LibraryIssue> Issues)[packageList.Length];
        await Parallel.ForEachAsync(Enumerable.Range(0, packageList.Length),
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken },
            async (index, ct) =>
            {
                var package = packageList[index];
                var localGames = new List<GameEntry>();
                var localIssues = new List<LibraryIssue>();
                try
                {
                    var root = ManifestIO.AbsolutePath(package.InstallLocation);
                    if (string.IsNullOrWhiteSpace(package.FamilyName) || package.FamilyName.Length > 256
                        || package.FamilyName.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')))
                        throw new InvalidDataException("Invalid package identity.");
                    var configPath = Path.Combine(root, "MicrosoftGame.config");
                    if (!File.Exists(configPath)) return;
                    var config = ManifestIO.Xml(await ManifestIO.ReadAsync(configPath, ct).ConfigureAwait(false));
                    if (config.Root?.Name.LocalName != "Game") throw new InvalidDataException("Invalid game config.");
                    var executables = config.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "ExecutableList")?.Elements()
                        .Where(e => e.Name.LocalName == "Executable").ToArray() ?? [];
                    var shell = config.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "ShellVisuals");
                    var manifestPath = Path.Combine(root, "AppxManifest.xml");
                    if (!File.Exists(manifestPath))
                    {
                        localIssues.Add(new("unregistered-game", "A GDK game had no readable registered package manifest."));
                        return;
                    }
                    string packageManifest;
                    try { packageManifest = await ManifestIO.ReadAsync(manifestPath, ct).ConfigureAwait(false); }
                    catch (FileNotFoundException)
                    {
                        localIssues.Add(new("unregistered-game", "A GDK game had no readable registered package manifest."));
                        return;
                    }
                    var manifest = ManifestIO.Xml(packageManifest);
                    if (manifest.Root?.Name.LocalName != "Package") throw new InvalidDataException("Invalid package manifest.");
                    var applications = manifest.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "Applications")?.Elements()
                        .Where(e => e.Name.LocalName == "Application").ToArray() ?? [];
                    foreach (var executable in executables)
                    {
                        if (string.Equals((string?)executable.Attribute("IsDevOnly"), "true", StringComparison.OrdinalIgnoreCase)) continue;
                        var device = (string?)executable.Attribute("TargetDeviceFamily");
                        if (device is not null && !string.Equals(device, "PC", StringComparison.OrdinalIgnoreCase)) continue;
                        var executableName = (string?)executable.Attribute("Name") ?? "";
                        var target = ManifestIO.ChildPath(root, executableName);
                        // The packaged manifest supplies default/generated IDs. Match by explicit Id or executable path.
                        var requestedId = (string?)executable.Attribute("Id");
                        var matches = applications.Where(a => requestedId is not null
                            ? (string?)a.Attribute("Id") == requestedId
                            : string.Equals(((string?)a.Attribute("Executable"))?.Replace('/', '\\'), executableName.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (matches.Length != 1)
                        {
                            localIssues.Add(new("unregistered-game", "A GDK game executable could not be matched to a registered application ID."));
                            continue;
                        }
                        var applicationId = (string?)matches[0].Attribute("Id");
                        if (string.IsNullOrWhiteSpace(applicationId) || applicationId.Length > 64
                            || applicationId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-')))
                            throw new InvalidDataException("Invalid application ID.");
                        var aumid = package.FamilyName + "!" + applicationId;
                        var title = ManifestIO.Title((string?)executable.Attribute("OverrideDisplayName") ?? (string?)shell?.Attribute("DefaultDisplayName"));
                        localGames.Add(new($"xbox:{aumid.ToLowerInvariant()}", title, "XBOX / STORE", "#465F82",
                            Installation: new(SourceId, aumid, root, File.Exists(target) ? InstallationState.Installed : InstallationState.Missing)));
                    }
                }
                catch (FileNotFoundException) { /* Ordinary Store apps need not have a GDK config. */ }
                catch (DirectoryNotFoundException)
                { localIssues.Add(new("package-missing", "An installed package location is no longer available.")); }
                catch (Exception e) when (ManifestIO.IsReadError(e))
                { localIssues.Add(new("package-unavailable", "A package's game metadata could not be read or validated. No package permissions were changed.")); }
                finally
                {
                    if (localGames.Count > 0 || localIssues.Count > 0)
                        perPackage[index] = (localGames, localIssues);
                }
            }).ConfigureAwait(false);
        foreach (var entry in perPackage)
        {
            if (entry.Games is not null) games.AddRange(entry.Games);
            if (entry.Issues is not null) issues.AddRange(entry.Issues);
        }
        return new(games, issues);
    }
}
