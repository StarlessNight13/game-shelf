using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using GameShelf.App.Discovery;
using GameShelf.App.Launching;
using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;

// An owned subprocess fixture. Production launching passes no arguments; proof is test-only inherited state.
if (Environment.GetEnvironmentVariable("GAMESHELF_OWNED_LAUNCH_PROOF") is string proof)
{
    await File.WriteAllTextAsync(proof, JsonSerializer.Serialize(new
    { WorkingDirectory = Environment.CurrentDirectory, ArgumentCount = Environment.GetCommandLineArgs().Length - 1, ProcessId = Environment.ProcessId }));
    return;
}

var root = Path.Combine(Path.GetTempPath(), "GameShelf-launch-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    await CheckRequestsAsync();
    await CheckManualAsync();
    await CheckFreshSourcesAsync();
    await CheckRepeatAndCancellationAsync();
    await CheckNativeExecutionAsync();
    Console.WriteLine("PASS: validated platform identities, fresh local sources, inert demos, manual PE/path checks, repeats/cancellation, sanitized errors and owned Windows process creation.");
}
finally { Directory.Delete(root, recursive: true); }

GameEntry Game(string source, string platformId, string? id = null, EpicCatalogIdentity? epic = null)
    => new(id ?? (source == "xbox" ? "xbox:" + platformId.ToLowerInvariant() : source + ":" + platformId),
        "Untrusted title & launch text", "Untrusted platform", "#000000", LaunchTarget: "cmd.exe /c must-never-run",
        Installation: new(source, platformId, root, InstallationState.Installed, EpicIdentity: epic));

GameLauncher Launcher(GameEntry? current, RecordingExecutor executor, TimeProvider? time = null)
    => new((_, _) => Task.FromResult(current), executor, time);

async Task CheckRequestsAsync()
{
    var steam = Game("steam", "123");
    var executor = new RecordingExecutor();
    Require((await Launcher(steam, executor).LaunchAsync(steam)).Outcome == LaunchOutcome.Accepted, "Valid Steam request failed.");
    Require(executor.Requests.Single() is LaunchRequest.Protocol { Uri: "steam://run/123", Scheme: "steam" }, "Steam used metadata, arguments or wrong action.");
    var epic = Game("epic", "Artifact_1", epic: new("Namespace-1", "Catalog.2"));
    executor = new();
    Require((await Launcher(epic, executor).LaunchAsync(epic)).Outcome == LaunchOutcome.Accepted, "Valid Epic request failed.");
    Require(executor.Requests.Single() is LaunchRequest.Protocol
    { Uri: "com.epicgames.launcher://apps/Namespace-1%3ACatalog.2%3AArtifact_1?action=launch&silent=true" }, "Epic URI identity/escaping failed.");
    var xbox = Game("xbox", "Fixture.Game_ab123!Game");
    executor = new();
    Require((await Launcher(xbox, executor).LaunchAsync(xbox)).Outcome == LaunchOutcome.Accepted
        && executor.Requests.Single() is LaunchRequest.StoreApplication { Aumid: "Fixture.Game_ab123!Game" }, "Xbox used shell text instead of AUMID.");

    var invalid = new List<GameEntry>();
    invalid.AddRange(new[] { "0", "01", "+1", "4294967296", "12?x=1", "1//-bad", "1\n", "steam://run/1" }.Select(id => Game("steam", id)));
    invalid.Add(Game("steam", "123", id: "steam:456"));
    invalid.Add(Game("epic", "Artifact_1")); // No fallback to deprecated AppName-only format.
    invalid.AddRange(new[] { "../bad", "a&action=other", "a%3Ab", "a/b", "a b", "a\n", "é", ".." }
        .Select(id => Game("epic", id, epic: new("ns", "catalog"))));
    invalid.Add(Game("epic", "app", epic: new("ns/evil", "catalog")));
    invalid.Add(Game("epic", "app", epic: new("ns", "catalog?evil")));
    invalid.AddRange(new[] { "Family!Game!Other", "Family!Game & run", "Family!", "Family/evil!Game", "Family!Game_Name" }
        .Select(id => Game("xbox", id)));
    invalid.Add(Game("unknown", "123"));
    foreach (var game in invalid)
    {
        executor = new();
        Require((await Launcher(game, executor).LaunchAsync(game)).Outcome == LaunchOutcome.InvalidTarget
            && executor.Requests.Count == 0, "Invalid identity dispatched: " + game.Id);
    }
    executor = new();
    var findCalled = false;
    var demoLauncher = new GameLauncher((_, _) => { findCalled = true; return Task.FromResult<GameEntry?>(steam); }, executor);
    Require((await demoLauncher.LaunchAsync(steam with { IsDemo = true })).Outcome == LaunchOutcome.PreviewOnly
        && !findCalled && executor.Requests.Count == 0, "Demo looked up or launched an installed target.");
    Require((await demoLauncher.LaunchAsync(steam with { Id = "demo-01" })).Outcome == LaunchOutcome.PreviewOnly, "Demo ID launched without its flag.");
    Require((await Launcher(steam with { Installation = steam.Installation! with { State = InstallationState.Incomplete } }, executor)
        .LaunchAsync(steam)).Outcome == LaunchOutcome.Incomplete, "Incomplete game dispatched.");
    Require((await Launcher(null, executor).LaunchAsync(steam)).Outcome == LaunchOutcome.Missing, "Removed entry was not reported.");
    Require((await Launcher(xbox, executor).LaunchAsync(steam)).Outcome == LaunchOutcome.InvalidTarget, "Lookup identity mismatch dispatched.");
    var missing = steam with { Installation = steam.Installation! with { InstallDirectory = Path.Combine(root, "Missing") } };
    Require((await Launcher(missing, executor).LaunchAsync(missing)).Outcome == LaunchOutcome.Missing, "Removed installation directory dispatched.");

    // Ignore the caller's executable, generic URL and title even for the right catalog ID.
    executor = new();
    var alteredCaller = steam with { Installation = new("manual", "forged", root, InstallationState.Installed, "C:\\untrusted.exe") };
    Require((await Launcher(steam, executor).LaunchAsync(alteredCaller)).Outcome == LaunchOutcome.Accepted
        && executor.Requests.Single() is LaunchRequest.Protocol, "Caller metadata influenced execution.");
    foreach (var (exception, outcome) in new (Exception, LaunchOutcome)[]
    {
        (new Win32Exception(1155, "SECRET path and token"), LaunchOutcome.Unavailable),
        (new Win32Exception(5, "SECRET path and token"), LaunchOutcome.AccessDenied),
        (new Win32Exception(740, "SECRET path and token"), LaunchOutcome.AccessDenied),
        (new IOException("SECRET path and token"), LaunchOutcome.Failed)
    })
    {
        executor = new() { Failure = exception };
        var result = await Launcher(steam, executor).LaunchAsync(steam);
        Require(result.Outcome == outcome && !result.Message.Contains("SECRET"), "Native error was unsanitized or misclassified.");
    }
}

async Task CheckManualAsync()
{
    var selected = Path.Combine(root, "Selected game with spaces.exe");
    await File.WriteAllBytesAsync(selected, Pe());
    var manual = new ManualGameLibrarySource(Path.Combine(root, "manual.json"));
    await manual.AddExecutableAsync(selected);
    var game = (await manual.ScanAsync()).Single();
    var executor = new RecordingExecutor();
    Require((await Launcher(game, executor).LaunchAsync(game)).Outcome == LaunchOutcome.Accepted
        && executor.Requests.Single() is LaunchRequest.Executable { Path: var path, WorkingDirectory: var cwd }
        && path == selected && cwd == root, "Manual path was split into a command or working directory was lost.");
    var steam = Game("steam", "123");
    var redirected = new RecordingExecutor();
    GameLauncher WithOverride() => new((_, _) => Task.FromResult<GameEntry?>(steam), redirected,
        executableOverride: id => id == steam.Id ? selected : null);
    Require((await WithOverride().LaunchAsync(steam)).Outcome == LaunchOutcome.Accepted
        && redirected.Requests.Single() is LaunchRequest.Executable chosen && chosen.Path == selected
        && chosen.WorkingDirectory == root, "Saved executable did not replace platform dispatch.");
    var badIdentity = game with { Id = "manual:" + new string('0', 64) };
    executor = new();
    Require((await Launcher(badIdentity, executor).LaunchAsync(badIdentity)).Outcome == LaunchOutcome.InvalidTarget, "Manual path/ID mismatch launched.");
    await File.WriteAllTextAsync(selected, "replacement is not a PE executable");
    Require((await WithOverride().LaunchAsync(steam)).Outcome == LaunchOutcome.InvalidTarget
        && redirected.Requests.Count == 1, "Invalid override dispatched or fell back to the platform.");
    Require((await Launcher(game, executor).LaunchAsync(game)).Outcome == LaunchOutcome.InvalidTarget && executor.Requests.Count == 0, "Replaced manual executable was not revalidated.");
    await File.WriteAllBytesAsync(selected, Pe(dll: true));
    Require((await Launcher(game, executor).LaunchAsync(game)).Outcome == LaunchOutcome.InvalidTarget, "DLL disguised as .exe launched.");
    File.Delete(selected);
    Require((await Launcher(game, executor).LaunchAsync(game)).Outcome == LaunchOutcome.Missing, "Removed manual target dispatched.");
    foreach (var unsafePath in new[] { @"\\server\share\game.exe", "relative.exe", @"C:\game.cmd", @"C:\game.lnk" })
    {
        var unsafeGame = game with { Installation = game.Installation! with { UserSelectedExecutable = unsafePath } };
        Require((await Launcher(unsafeGame, executor).LaunchAsync(unsafeGame)).Outcome == LaunchOutcome.InvalidTarget, "Non-local/executable target was accepted.");
    }
}

async Task CheckFreshSourcesAsync()
{
    var steamRoot = Path.Combine(root, "Steam");
    var apps = Path.Combine(steamRoot, "steamapps");
    var installedAt = Path.Combine(apps, "common", "Fixture");
    Directory.CreateDirectory(installedAt);
    var manifest = Path.Combine(apps, "appmanifest_123.acf");
    await File.WriteAllTextAsync(manifest, "\"AppState\" { \"appid\" \"123\" \"name\" \"Fixture\" \"StateFlags\" \"4\" \"installdir\" \"Fixture\" }");
    var manual = new ManualGameLibrarySource(Path.Combine(root, "empty-manual.json"));
    var executor = new RecordingExecutor();
    var launcher = new GameLauncher((id, token) => WindowsLibrarySources.FindAsync(id, manual, [steamRoot], [], token), executor);
    Require((await launcher.LaunchAsync(Game("steam", "123"))).Outcome == LaunchOutcome.Accepted, "Fresh Steam provider could not resolve.");
    File.Delete(manifest);
    executor = new();
    launcher = new((id, token) => WindowsLibrarySources.FindAsync(id, manual, [steamRoot], [], token), executor);
    Require((await launcher.LaunchAsync(Game("steam", "123"))).Outcome == LaunchOutcome.Missing && executor.Requests.Count == 0, "Stale Steam entry launched after removal.");

    var epicRoot = Path.Combine(root, "EpicData");
    Directory.CreateDirectory(epicRoot);
    var epicManifest = Path.Combine(epicRoot, "fixture.item");
    await File.WriteAllTextAsync(epicManifest, JsonSerializer.Serialize(new
    { AppName = "Artifact", CatalogNamespace = "ns", CatalogItemId = "catalog", DisplayName = "Fixture", AppCategories = new[] { "games" },
        InstallLocation = installedAt, LaunchCommand = "cmd /c bad", LaunchExecutable = "..\\bad.exe" }));
    executor = new();
    launcher = new((id, token) => WindowsLibrarySources.FindAsync(id, manual, [], [epicRoot], token), executor);
    Require((await launcher.LaunchAsync(Game("epic", "Artifact"))).Outcome == LaunchOutcome.Accepted
        && executor.Requests.Single() is LaunchRequest.Protocol { Uri: "com.epicgames.launcher://apps/ns%3Acatalog%3AArtifact?action=launch&silent=true" }, "Fresh Epic identity facts lost or launch text used.");
}

async Task CheckRepeatAndCancellationAsync()
{
    var game = Game("steam", "123");
    var time = new TestTime();
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var executor = new RecordingExecutor { Wait = release.Task };
    var launcher = Launcher(game, executor, time);
    var first = launcher.LaunchAsync(game);
    await executor.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Require((await launcher.LaunchAsync(game)).Outcome == LaunchOutcome.Suppressed, "Concurrent duplicate dispatched.");
    release.SetResult();
    Require((await first).Outcome == LaunchOutcome.Accepted, "First request was lost.");
    Require((await launcher.LaunchAsync(game)).Outcome == LaunchOutcome.Suppressed && executor.Requests.Count == 1, "Rapid second click dispatched.");
    time.Advance(TimeSpan.FromSeconds(3));
    Require((await launcher.LaunchAsync(game)).Outcome == LaunchOutcome.Accepted && executor.Requests.Count == 2, "Repeat guard never released.");
    var resolving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    executor = new();
    launcher = new(async (_, token) => { resolving.SetResult(); await Task.Delay(Timeout.Infinite, token); return game; }, executor);
    using var cancel = new CancellationTokenSource();
    var pending = launcher.LaunchAsync(game, cancel.Token);
    await resolving.Task;
    cancel.Cancel();
    Require((await pending).Outcome == LaunchOutcome.Cancelled && executor.Requests.Count == 0, "Cancelled lookup dispatched.");
    launcher = new((_, _) => { cancel.Cancel(); return Task.FromResult<GameEntry?>(game); }, executor);
    Require((await launcher.LaunchAsync(game, cancel.Token)).Outcome == LaunchOutcome.Cancelled && executor.Requests.Count == 0, "Pre-cancelled invocation dispatched.");
}

async Task CheckNativeExecutionAsync()
{
    // Copy only owned compiled test artifacts to a local directory with spaces, away from the WSL share.
    var fixtureDirectory = Path.Combine(root, "Owned native fixture");
    Directory.CreateDirectory(fixtureDirectory);
    foreach (var file in Directory.GetFiles(AppContext.BaseDirectory)) File.Copy(file, Path.Combine(fixtureDirectory, Path.GetFileName(file)));
    var selected = Path.Combine(fixtureDirectory, "GameShelf.Launching.SmokeTests.exe");
    var manual = new ManualGameLibrarySource(Path.Combine(root, "native-manual.json"));
    await manual.AddExecutableAsync(selected);
    var game = (await manual.ScanAsync()).Single();
    var proof = Path.Combine(fixtureDirectory, "launch-proof.json");
    var previous = Environment.GetEnvironmentVariable("GAMESHELF_OWNED_LAUNCH_PROOF");
    Environment.SetEnvironmentVariable("GAMESHELF_OWNED_LAUNCH_PROOF", proof);
    try
    {
        var launcher = new GameLauncher((id, token) => WindowsLibrarySources.FindAsync(id, manual, cancellationToken: token), new WindowsLaunchExecutor());
        Require((await launcher.LaunchAsync(game)).Outcome == LaunchOutcome.Accepted, "Owned Windows process creation failed.");
        for (var i = 0; i < 100 && !File.Exists(proof); i++) await Task.Delay(50);
        Require(File.Exists(proof), "Owned process produced no proof.");
        // The child is still finishing its atomic OS file close; read with a short bounded retry.
        string? text = null;
        for (var i = 0; i < 50; i++)
        {
            try { text = await File.ReadAllTextAsync(proof); if (text.Length > 0) break; }
            catch (IOException) { }
            await Task.Delay(50);
        }
        using var evidence = JsonDocument.Parse(text!);
        Require(evidence.RootElement.GetProperty("WorkingDirectory").GetString() == fixtureDirectory
            && evidence.RootElement.GetProperty("ArgumentCount").GetInt32() == 0, "Native launch changed cwd or introduced arguments.");
        try
        {
            using var child = Process.GetProcessById(evidence.RootElement.GetProperty("ProcessId").GetInt32());
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (ArgumentException) { /* Owned child already exited. */ }
    }
    finally { Environment.SetEnvironmentVariable("GAMESHELF_OWNED_LAUNCH_PROOF", previous); }
    var native = new WindowsLaunchExecutor();
    try { await native.ExecuteAsync(new LaunchRequest.Protocol("gameshelf-missing://fixture", "gameshelf-missing-" + Guid.NewGuid().ToString("N")), default); throw new Exception("Missing protocol handler accepted."); }
    catch (Win32Exception e) when (e.NativeErrorCode == 1155) { }
    var nonexistent = Game("xbox", "GameShelf.Nonexistent_ab123!Game");
    var activation = await new GameLauncher((_, _) => Task.FromResult<GameEntry?>(nonexistent), native).LaunchAsync(nonexistent);
    Require(activation.Outcome == LaunchOutcome.Unavailable,
        "Actual COM activation of a nonexistent registration returned " + activation.Outcome + ".");
}

static byte[] Pe(bool dll = false)
{
    var bytes = new byte[128];
    bytes[0] = (byte)'M'; bytes[1] = (byte)'Z';
    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(60), 64);
    "PE\0\0"u8.CopyTo(bytes.AsSpan(64));
    BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(86), (ushort)(dll ? 0x2002 : 0x0002));
    return bytes;
}

static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }

internal sealed class RecordingExecutor : ILaunchExecutor
{
    internal List<LaunchRequest> Requests { get; } = [];
    internal Exception? Failure { get; init; }
    internal Task? Wait { get; init; }
    internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async Task ExecuteAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request);
        Entered.TrySetResult();
        if (Failure is not null) throw Failure;
        if (Wait is not null) await Wait.WaitAsync(cancellationToken);
    }
}

internal sealed class TestTime : TimeProvider
{
    private long _timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _timestamp;
    internal void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
}
