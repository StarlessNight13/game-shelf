using System.Buffers.Binary;
using System.Text.Json;
using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;

var root = Path.Combine(Path.GetTempPath(), "GameShelf-discovery-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var steam = Path.Combine(root, "Steam");
    var second = Path.Combine(root, "Second");
    var steamApps = Path.Combine(steam, "steamapps");
    Directory.CreateDirectory(steamApps);
    Directory.CreateDirectory(Path.Combine(second, "steamapps", "common", "Fixture Adventure"));
    Directory.CreateDirectory(Path.Combine(steamApps, "common", "Fixture Adventure"));
    var steamFixture = Fixture("steam-game.acf");
    await File.WriteAllTextAsync(Path.Combine(steamApps, "appmanifest_101.acf"), steamFixture);
    await File.WriteAllTextAsync(Path.Combine(second, "steamapps", "appmanifest_101.acf"), steamFixture);
    await File.WriteAllTextAsync(Path.Combine(second, "steamapps", "appmanifest_102.acf"), steamFixture.Replace("101", "102").Replace("\"4\"", "\"2\""));
    await File.WriteAllTextAsync(Path.Combine(steamApps, "appmanifest_103.acf"), steamFixture.Replace("101", "103").Replace("\"installdir\" \"Fixture Adventure\"", "\"installdir\" \"Missing\""));
    await File.WriteAllTextAsync(Path.Combine(steamApps, "libraryfolders.vdf"), Libraries("steam-libraryfolders.vdf"));
    var steamSource = new SteamLibrarySource([steam]);
    var scan = await steamSource.ScanWithDiagnosticsAsync();
    Require(scan.Games.Count == 4 && scan.Games.All(g => g.Title == "Fixture \"Adventure\""), "Steam nested fields or escaped titles were parsed incorrectly.");
    Require(scan.Games.Single(g => g.Id == "steam:102").Installation?.State == InstallationState.Incomplete, "Steam incomplete installation misclassified.");
    Require(scan.Games.Single(g => g.Id == "steam:103").Installation?.State == InstallationState.Missing, "Steam missing installation misclassified.");
    await File.WriteAllTextAsync(Path.Combine(steamApps, "libraryfolders.vdf"), Libraries("steam-legacy.vdf"));
    Require((await steamSource.ScanAsync()).Count == 4, "Legacy library folders lost installations.");
    await File.WriteAllTextAsync(Path.Combine(steamApps, "appmanifest_104.acf"), steamFixture.Replace("101", "104").Replace("\"installdir\" \"Fixture Adventure\"", "\"installdir\" \"..\\..\\escape\""));
    await File.WriteAllTextAsync(Path.Combine(steamApps, "appmanifest_105.acf"), "\"AppState\" { \"appid\" \"105\"");
    await File.WriteAllTextAsync(Path.Combine(steamApps, "appmanifest_106.acf"), new string('x', 1024 * 1024 + 1));
    await File.WriteAllTextAsync(Path.Combine(steamApps, "appmanifest_107.acf"), steamFixture); // ID does not match filename.
    await File.WriteAllTextAsync(Path.Combine(steamApps, "appmanifest_108.acf"), steamFixture.Replace("101", "108").Replace("\"appid\" \"108\"", "\"appid\" \"108\" \"appid\" \"109\""));
    await File.WriteAllTextAsync(Path.Combine(steamApps, "libraryfolders.vdf"), "malformed {");
    Directory.CreateDirectory(Path.Combine(steam, "config"));
    await File.WriteAllTextAsync(Path.Combine(steam, "config", "libraryfolders.vdf"), Libraries("steam-libraryfolders.vdf"));
    scan = await steamSource.ScanWithDiagnosticsAsync();
    Require(scan.Games.Count == 4 && scan.Issues.Count(i => i.Code == "invalid-manifest") == 5,
        "Steam malformed/traversal/oversized/ambiguous manifests were not isolated.");
    Require(scan.Issues.Any(i => i.Code == "invalid-library-index"), "Steam index failure was not reported.");

    var epicDirectory = Path.Combine(root, "EpicData");
    var epicInstall = Path.Combine(root, "RelocatedEpicGame");
    Directory.CreateDirectory(epicDirectory);
    Directory.CreateDirectory(epicInstall);
    var epicText = Fixture("epic-game.item").Replace("{INSTALL}", JsonEncoded(epicInstall));
    await File.WriteAllTextAsync(Path.Combine(epicDirectory, "game.item"), epicText);
    await File.WriteAllTextAsync(Path.Combine(epicDirectory, "duplicate.item"), epicText);
    await File.WriteAllTextAsync(Path.Combine(epicDirectory, "incomplete.item"), epicText.Replace("fixture-app", "incomplete-app").Replace("\"bIsIncompleteInstall\": false", "\"bIsIncompleteInstall\": true"));
    await File.WriteAllTextAsync(Path.Combine(epicDirectory, "dlc.item"), epicText.Replace("\"AppName\": \"fixture-app\"", "\"AppName\": \"dlc-app\""));
    await File.WriteAllTextAsync(Path.Combine(epicDirectory, "engine.item"), epicText.Replace("\"games\"", "\"engines\""));
    await File.WriteAllTextAsync(Path.Combine(epicDirectory, "corrupt.item"), "{");
    await File.WriteAllTextAsync(Path.Combine(epicDirectory, "null.item"), "null");
    var epicSource = new EpicLibrarySource([epicDirectory]);
    var epicScan = await epicSource.ScanWithDiagnosticsAsync();
    Require(epicScan.Games.Count == 3 && epicScan.Issues.Count == 2, "Epic DLC/engine filtering or failure isolation failed.");
    Require(epicScan.Games.Single(g => g.Id == "epic:incomplete-app").Installation?.State == InstallationState.Incomplete, "Epic incomplete state failed.");
    Require(epicScan.Games.All(g => g.LaunchTarget is null), "Epic metadata escaped into a launch target.");

    var xboxDirectory = Path.Combine(root, "XboxGame");
    Directory.CreateDirectory(xboxDirectory);
    await File.WriteAllTextAsync(Path.Combine(xboxDirectory, "MicrosoftGame.config"), Fixture("MicrosoftGame.config"));
    await File.WriteAllTextAsync(Path.Combine(xboxDirectory, "AppxManifest.xml"), Fixture("AppxManifest.xml"));
    await File.WriteAllBytesAsync(Path.Combine(xboxDirectory, "Game.exe"), PortableExecutable());
    var xboxSource = new XboxLibrarySource(new Packages([new("Fixture.Game_abc123", xboxDirectory), new("Ordinary.StoreApp_abc123", epicInstall)]));
    var xboxScan = await xboxSource.ScanWithDiagnosticsAsync();
    Require(xboxScan.Games.Count == 1 && xboxScan.Games[0].Installation?.PlatformId == "Fixture.Game_abc123!Game", "Xbox registered ID or Store-app filtering failed.");
    Require(xboxScan.Issues.Any(i => i.Code == "coverage-limited"), "Xbox coverage limitation was hidden.");
    await File.WriteAllTextAsync(Path.Combine(xboxDirectory, "MicrosoftGame.config"), Fixture("MicrosoftGame.config").Replace(" Id=\"Game\"", ""));
    Require((await xboxSource.ScanAsync()).Count == 1, "Xbox default IDs were not resolved from registered executable metadata.");
    await File.WriteAllTextAsync(Path.Combine(xboxDirectory, "MicrosoftGame.config"), "<!DOCTYPE Game [<!ENTITY file SYSTEM 'file:///must-not-read'>]><Game>&file;</Game>");
    var malformedXbox = await xboxSource.ScanWithDiagnosticsAsync();
    Require(malformedXbox.Games.Count == 0 && malformedXbox.Issues.Any(i => i.Code == "package-unavailable"), "Xbox unsafe XML was accepted.");
    await File.WriteAllTextAsync(Path.Combine(xboxDirectory, "MicrosoftGame.config"), Fixture("MicrosoftGame.config"));

    var manualPath = Path.Combine(root, "UserData", "manual-games.json");
    var manual = new ManualGameLibrarySource(manualPath);
    var chosen = Path.Combine(root, "ChosenGame.exe");
    await File.WriteAllBytesAsync(chosen, PortableExecutable());
    await manual.AddExecutableAsync(chosen);
    await manual.AddExecutableAsync(chosen);
    Require((await new ManualGameLibrarySource(manualPath).ScanAsync()).Count == 1, "Manual entry did not persist or deduplicate across instances.");
    var manualId = (await manual.ScanAsync())[0].Id;
    File.Delete(chosen);
    var missingManual = (await manual.ScanAsync())[0];
    Require(missingManual.Id == manualId && missingManual.Installation?.State == InstallationState.Missing, "Missing manual executable was lost.");
    var badExecutable = Path.Combine(root, "Fake.exe");
    await File.WriteAllTextAsync(badExecutable, "this is not an executable");
    await RejectAsync(() => manual.AddExecutableAsync(badExecutable));
    await RejectAsync(() => manual.AddExecutableAsync(Path.Combine(root, "shortcut.lnk")));
    var corruptPath = Path.Combine(root, "corrupt-manual.json");
    await File.WriteAllTextAsync(corruptPath, "corrupt storage");
    var corruptManual = new ManualGameLibrarySource(corruptPath);
    Require((await corruptManual.ScanWithDiagnosticsAsync()).Issues.Count == 1, "Invalid manual storage was not reported.");
    await File.WriteAllBytesAsync(chosen, PortableExecutable());
    await RejectAsync(() => corruptManual.AddExecutableAsync(chosen));
    Require(await File.ReadAllTextAsync(corruptPath) == "corrupt storage", "Invalid manual storage was overwritten.");
    Require(!Directory.GetFiles(Path.GetDirectoryName(manualPath)!, "*.tmp").Any(), "Manual temporary file was leaked.");

    // Removal changes only the catalog; executables stay on disk and remaining entries are kept.
    var removalPath = Path.Combine(root, "UserData", "removal-manual.json");
    var removal = new ManualGameLibrarySource(removalPath);
    var removeA = Path.Combine(root, "RemoveA.exe");
    var removeB = Path.Combine(root, "RemoveB.exe");
    await File.WriteAllBytesAsync(removeA, PortableExecutable());
    await File.WriteAllBytesAsync(removeB, PortableExecutable());
    await removal.AddExecutableAsync(removeA);
    await removal.AddExecutableAsync(removeB);
    var removalGames = await removal.ScanAsync();
    var removeIdA = removalGames.Single(g => g.Installation?.UserSelectedExecutable?.EndsWith("RemoveA.exe", StringComparison.OrdinalIgnoreCase) == true).Id;
    var removeIdB = removalGames.Single(g => g.Installation?.UserSelectedExecutable?.EndsWith("RemoveB.exe", StringComparison.OrdinalIgnoreCase) == true).Id;
    Require(await removal.RemoveAsync(removeIdA), "Existing manual entry was not removed.");
    var afterRemove = await new ManualGameLibrarySource(removalPath).ScanAsync();
    Require(afterRemove.Count == 1 && afterRemove[0].Id == removeIdB, "Remove dropped or kept the wrong manual entries.");
    Require(File.Exists(removeA) && File.Exists(removeB), "Removing a manual entry touched a game executable.");
    var catalogBeforeUnknown = await File.ReadAllBytesAsync(removalPath);
    Require(!await removal.RemoveAsync("manual:unknown"), "Unknown manual id reported as removed.");
    var catalogAfterUnknown = await File.ReadAllBytesAsync(removalPath);
    Require(catalogBeforeUnknown.SequenceEqual(catalogAfterUnknown), "Unknown manual id rewrote the catalog.");
    var corruptRemovePath = Path.Combine(root, "corrupt-remove.json");
    await File.WriteAllTextAsync(corruptRemovePath, "corrupt storage");
    await RejectAsync(() => new ManualGameLibrarySource(corruptRemovePath).RemoveAsync(removeIdB));
    Require(await File.ReadAllTextAsync(corruptRemovePath) == "corrupt storage", "Corrupt manual catalog was overwritten by remove.");
    await removal.AddExecutableAsync(removeA);
    var afterReAdd = await removal.ScanAsync();
    Require(afterReAdd.Count == 2 && afterReAdd.Any(g => g.Id == removeIdA) && afterReAdd.Any(g => g.Id == removeIdB),
        "Adding after removal did not restore the manual entry.");
    Require(!Directory.GetFiles(Path.GetDirectoryName(removalPath)!, "*.tmp").Any(), "Manual removal leaked a temporary file.");

    var catalog =new GameLibraryCatalog([steamSource, epicSource, xboxSource, manual, new FailingSource()]);
    var snapshot = await catalog.RefreshAsync();
    Require(snapshot.Games.Count == 7 && snapshot.Games.Select(g => g.Id).Distinct().Count() == 7, "Aggregation conflated platforms or failed exact-ID deduplication.");
    Require(snapshot.Providers.Single(p => p.SourceId == "broken").Issues.Single().Code == "provider-failed", "Unavailable provider lost its error report.");
    Require(snapshot.Games.All(g => !g.IsDemo && g.LaunchTarget is null), "Installed entries implied launching or demos.");
    var secondSnapshot = await new GameLibraryCatalog([manual, xboxSource, epicSource, steamSource]).RefreshAsync();
    Require(snapshot.Games.Select(g => g.Id).SequenceEqual(secondSnapshot.Games.Select(g => g.Id)), "Catalog ordering changes between instances or provider order.");
    Require((await new SteamLibrarySource([]).ScanAsync()).Count == 0 && (await new EpicLibrarySource([Path.Combine(root, "Absent")]).ScanAsync()).Count == 0,
        "Empty installations did not stay empty.");
    Require((await new GameLibraryCatalog([]).RefreshAsync()).Games.Count == 0, "Empty catalog inserted demos.");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    foreach (var source in new IGameLibrarySource[] { steamSource, epicSource, xboxSource, manual })
        await CancelledAsync(() => source.ScanWithDiagnosticsAsync(cancelled.Token));
    await CancelledAsync(() => catalog.RefreshAsync(cancelled.Token));
    var delayed = new DelayedSource();
    using var activeCancellation = new CancellationTokenSource();
    var running = new GameLibraryCatalog([delayed]).RefreshAsync(activeCancellation.Token);
    await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
    activeCancellation.Cancel();
    await CancelledAsync(() => running.WaitAsync(TimeSpan.FromSeconds(5)));
    Console.WriteLine("PASS: Steam/Epic/Xbox fixtures, bounds/traversal, partial failures, stable ordering, manual persistence and cancellation.");

    string Libraries(string file) => Fixture(file).Replace("{ROOT}", steam.Replace("\\", "\\\\")).Replace("{SECOND}", second.Replace("\\", "\\\\"));
}
finally { Directory.Delete(root, recursive: true); }

static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
static string JsonEncoded(string value) => JsonSerializer.Serialize(value)[1..^1];
static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
static async Task RejectAsync(Func<Task> action)
{
    try { await action(); }
    catch (Exception e) when (e is IOException or InvalidDataException or JsonException) { return; }
    throw new Exception("Invalid manual input was accepted.");
}
static async Task CancelledAsync(Func<Task> action)
{
    try { await action(); }
    catch (OperationCanceledException) { return; }
    throw new Exception("A cancelled scan returned results.");
}
static byte[] PortableExecutable()
{
    // Minimal synthetic PE-header fixture; never executed or distributed as artwork.
    var data = new byte[256];
    data[0] = (byte)'M'; data[1] = (byte)'Z';
    BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(60), 128);
    "PE\0\0"u8.CopyTo(data.AsSpan(128));
    BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(150), 0x0002);
    return data;
}
sealed class Packages(IReadOnlyList<InstalledPackage> packages) : IInstalledPackageReader
{
    public Task<IReadOnlyList<InstalledPackage>> ReadAsync(CancellationToken cancellationToken)
    { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(packages); }
}
sealed class FailingSource : DiagnosticGameLibrarySource
{
    public override string SourceId => "broken";
    public override Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
        => throw new IOException("Provider error with private data that must not reach reports.");
}
sealed class DelayedSource : DiagnosticGameLibrarySource
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public override string SourceId => "delayed";
    public override async Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        Started.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return new([], []);
    }
}
