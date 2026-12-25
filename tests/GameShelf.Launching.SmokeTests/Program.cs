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
    await CheckElevationAsync();
    await CheckFreshSourcesAsync();
    await CheckRepeatAndCancellationAsync();
    await CheckRunningServiceAsync();
    await CheckRunningPollingAsync();
    PlaytimeProbeChecks.Run(root);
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

async Task CheckElevationAsync()
{
    var selected = Path.Combine(root, "Elevated game.exe");
    await File.WriteAllBytesAsync(selected, Pe());
    var manual = new ManualGameLibrarySource(Path.Combine(root, "elevated-manual.json"));
    await manual.AddExecutableAsync(selected);
    var game = (await manual.ScanAsync()).Single();
    var prompts = new List<string>();
    GameLauncher Prompting(GameEntry current, RecordingExecutor executor)
        => new((_, _) => Task.FromResult<GameEntry?>(current), executor, elevationPrompting: prompts.Add);

    var executor = new RecordingExecutor { Failure = new Win32Exception(740) };
    Require((await Prompting(game, executor).LaunchAsync(game)).Outcome == LaunchOutcome.Accepted
        && executor.Requests is [LaunchRequest.Executable { Elevated: false } first, LaunchRequest.Executable { Elevated: true } second]
        && second == first with { Elevated = true } && prompts.SequenceEqual([game.Id]),
        "An executable requiring elevation was not retried once with the same validated target.");

    executor = new() { Failure = new Win32Exception(740), ElevatedFailure = new Win32Exception(1223, "SECRET") };
    var declined = await Prompting(game, executor).LaunchAsync(game);
    Require(declined is { Outcome: LaunchOutcome.Cancelled, IsError: false } && !declined.Message.Contains("SECRET")
        && executor.Requests.Count == 2, "Declining the permission prompt was reported as an error or retried.");

    prompts.Clear();
    executor = new() { Failure = new Win32Exception(5) };
    Require((await Prompting(game, executor).LaunchAsync(game)).Outcome == LaunchOutcome.AccessDenied
        && executor.Requests.Count == 1 && prompts.Count == 0, "Plain access denial requested elevation.");
    var steam = Game("steam", "123");
    executor = new() { Failure = new Win32Exception(740) };
    Require((await Prompting(steam, executor).LaunchAsync(steam)).Outcome == LaunchOutcome.AccessDenied
        && executor.Requests.Count == 1 && prompts.Count == 0, "A platform protocol was elevated.");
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

async Task CheckRunningServiceAsync()
{
    var sharedRoot = Path.Combine(root, "SharedInstallRoot");
    var manualPath = Path.Combine(root, "Manual Game.exe");
    var manual = new GameEntry("manual:fixture", "Manual Fixture", "MANUAL", "#000000",
        LaunchTarget: "cmd /c must-never-run",
        Installation: new("manual", "manual:fixture", root, InstallationState.Installed,
            UserSelectedExecutable: manualPath));
    var steam = new GameEntry("steam:123", "Steam Fixture", "STEAM", "#000000",
        LaunchTarget: "cmd /c must-never-run",
        Installation: new("steam", "123", sharedRoot, InstallationState.Installed));
    var epic = new GameEntry("epic:Fixture", "Epic Fixture", "EPIC", "#000000",
        LaunchTarget: "cmd /c must-never-run",
        Installation: new("epic", "Fixture", sharedRoot, InstallationState.Installed));
    var storeDirectory = Path.Combine(root, "StoreGame");
    var store = new GameEntry("xbox:fixture!game", "Store Fixture", "XBOX", "#000000",
        Installation: new("xbox", "Fixture!Game", storeDirectory, InstallationState.Installed));
    var demo = new GameEntry("demo-01", "Demo", "Fixture", "#000000", IsDemo: true,
        Installation: new("manual", "demo-01", root, InstallationState.Installed,
            UserSelectedExecutable: manualPath));

    var probe = new FakeRunningProbe();
    var activator = new FakeWindowActivator();
    using var service = new GameRunningService(probe, activator);
    var changed = 0;
    service.RunningChanged += (_, _) => changed++;
    service.SetLibrary([steam, epic, manual, store, demo]);

    // Windowed helper/updater processes under a shared install root are never game identities.
    probe.Snapshots =
    [
        new(111, Path.Combine(sharedRoot, "helper.exe"), 0x100, 1000),
        new(112, Path.Combine(sharedRoot, "CrashReporter.exe"), 0x101, 1001),
        new(113, manualPath, 0x200, 2000)
    ];
    service.SetActive(true);
    await service.RefreshAsync();
    Require(service.RunningIds.SetEquals([manual.Id]) && changed == 1,
        "Only the exact validated manual executable path may confirm running; shared-root windowed helpers must not.");

    activator.Calls.Clear();
    Require(service.TryActivateConfirmed(manual.Id)
            && activator.Calls.SequenceEqual([((nint)0x200, 113, 2000L)])
            && !service.TryActivateConfirmed(demo.Id),
        "Confirmed focus must pass PID, start time and window handle, and demos never focus.");
    activator.Result = false;
    Require(!service.TryActivateConfirmed(manual.Id), "Failed window activation was reported as focused.");
    activator.Result = true;

    // Owned PID evidence requires a readable, matching start time at observation and probe.
    probe.Snapshots = [new(444, null, 0x300, 4000)];
    service.ObserveLaunch(store, new LaunchProcessEvidence(444, null, null));
    await service.RefreshAsync();
    Require(!service.RunningIds.Contains(store.Id),
        "Owned Store PID evidence without a start time was accepted.");
    service.ObserveLaunch(store, new LaunchProcessEvidence(444, null, 4000));
    probe.Snapshots = [new(444, null, 0x300, null)];
    await service.RefreshAsync();
    Require(!service.RunningIds.Contains(store.Id),
        "Owned PID match accepted when the current process start time was unreadable.");
    probe.Snapshots = [new(444, null, 0x300, 9999)];
    await service.RefreshAsync();
    Require(!service.RunningIds.Contains(store.Id),
        "Owned PID match accepted a reused PID with a different start time.");
    probe.Snapshots = [new(444, null, 0x300, 4000)];
    await service.RefreshAsync();
    Require(!service.RunningIds.Contains(store.Id),
        "A rejected reused-PID observation remained eligible and matched later.");
    service.ObserveLaunch(store, new LaunchProcessEvidence(444, null, 4000));
    await service.RefreshAsync();
    Require(service.RunningIds.Contains(store.Id),
        "Owned Store PID evidence with matching start time did not confirm running.");

    // A launched executable path is retained only when flagged as freshly validated.
    probe.Snapshots = [new(222, manualPath, 0x222, 2222)];
    service.ObserveLaunch(steam, new LaunchProcessEvidence(0, manualPath, null));
    await service.RefreshAsync();
    Require(!service.RunningIds.Contains(steam.Id),
        "Unvalidated launch path evidence was trusted as a game identity.");
    service.ObserveLaunch(steam, new LaunchProcessEvidence(222, manualPath, 2222) { IsValidatedExecutableIdentity = true });
    await service.RefreshAsync();
    Require(service.RunningIds.Contains(steam.Id),
        "Fresh validated executable launch identity did not confirm running.");

    // Rebuild/library changes clear state and drop identities of removed games.
    probe.Snapshots = [];
    service.SetLibrary([manual]);
    await service.RefreshAsync();
    Require(service.RunningIds.Count == 0,
        "Library rebuild retained running state for removed games.");
    probe.Snapshots = [new(113, manualPath, 0x200, 2000)];
    await service.RefreshAsync();
    Require(service.RunningIds.SetEquals([manual.Id]) && !service.RunningIds.Contains(steam.Id),
        "Rebuilt library retained removed game running state.");

    // Production focus validator rechecks window ownership, PID and start time.
    Require(WindowsRunningWindowActivator.ValidateIdentity(0x100, 111, 1000,
                _ => true, _ => 111, _ => 1000)
            && !WindowsRunningWindowActivator.ValidateIdentity(0x100, 111, null,
                _ => true, _ => 111, _ => 1000)
            && !WindowsRunningWindowActivator.ValidateIdentity(0x100, 111, 1000,
                _ => false, _ => 111, _ => 1000)
            && !WindowsRunningWindowActivator.ValidateIdentity(0x100, 111, 1000,
                _ => true, _ => 112, _ => 1000)
            && !WindowsRunningWindowActivator.ValidateIdentity(0x100, 111, 1000,
                _ => true, _ => 111, _ => null)
            && !WindowsRunningWindowActivator.ValidateIdentity(0x100, 111, 1000,
                _ => true, _ => 111, _ => 999),
        "Production focus validation must reject missing expected start, invalid window, wrong owner, unreadable start and stale PID start.");

    service.Dispose();
    service.Dispose();

    // Async single-flight probe: blocking capture runs off the caller, coalesces overlaps,
    // drops stale results on suspend/library change, and never publishes after dispose.
    var blocking = new BlockingRunningProbe { Snapshots = [new(113, manualPath, 0x200, 2000)] };
    using var asyncService = new GameRunningService(blocking, new FakeWindowActivator());
    var asyncEvents = 0;
    asyncService.RunningChanged += (_, _) => asyncEvents++;
    asyncService.SetLibrary([manual, steam]);
    blocking.BlockNext();
    asyncService.SetActive(true);
    await blocking.Entered.WaitAsync(TimeSpan.FromSeconds(5));
    var activeRefresh = asyncService.InFlightRefreshForTesting
        ?? throw new Exception("Active service did not start a refresh.");
    var coalesced = asyncService.RefreshAsync();
    Require(ReferenceEquals(coalesced, activeRefresh) && !coalesced.IsCompleted && blocking.EnteredCount == 1
            && blocking.MaxConcurrent == 1,
        "Blocking probe overlapped or blocked the caller instead of single-flight async capture.");
    blocking.Release();
    await coalesced;
    Require(asyncService.RunningIds.SetEquals([manual.Id]) && blocking.MaxConcurrent == 1,
        "Async probe did not publish confirmed running state or overlapped capture.");

    blocking.BlockNext();
    var staleTask = asyncService.RefreshAsync();
    await blocking.Entered.WaitAsync(TimeSpan.FromSeconds(5));
    asyncService.SetActive(false);
    blocking.Release();
    await staleTask;
    Require(asyncService.RunningIds.Count == 0,
        "Suspended/stale probe published running state after invalidation.");

    Require(asyncService.RefreshAsync().IsCompleted,
        "Inactive service should not start a new probe.");

    // Stale completion from the old library must not republish after a rebuild changes the generation.
    blocking.Snapshots = [new(113, manualPath, 0x200, 2000)];
    blocking.BlockNext();
    asyncService.SetActive(true);
    await blocking.Entered.WaitAsync(TimeSpan.FromSeconds(5));
    var libraryRefresh = asyncService.InFlightRefreshForTesting!;
    var eventsBeforeLibraryChange = asyncEvents;
    blocking.Snapshots = [];
    asyncService.SetLibrary([manual]);
    blocking.Release();
    await libraryRefresh;
    await asyncService.RefreshAsync();
    Require(asyncService.RunningIds.Count == 0 && asyncEvents == eventsBeforeLibraryChange,
        "Stale library-change probe published running state for the replaced library.");

    blocking.BlockNext();
    var pendingOnDispose = asyncService.RefreshAsync();
    await blocking.Entered.WaitAsync(TimeSpan.FromSeconds(5));
    var pendingTask = asyncService.InFlightRefreshForTesting!;
    asyncService.Dispose();
    blocking.Release();
    await pendingTask;
    Require(asyncService.RunningIds.Count == 0,
        "Disposed service published stale running state after in-flight probe completed.");

    // Launcher forwards optional executor evidence and marks fresh executable identity validated.
    var evidenceGame = Game("steam", "123");
    var evidenceExecutor = new EvidenceExecutor(new LaunchProcessEvidence(555, root, 5555));
    var evidenceResult = await new GameLauncher((_, _) => Task.FromResult<GameEntry?>(evidenceGame), evidenceExecutor)
        .LaunchAsync(evidenceGame);
    Require(evidenceResult.Outcome == LaunchOutcome.Accepted
            && evidenceResult.ProcessEvidence == new LaunchProcessEvidence(555, root, 5555)
            && !evidenceResult.ProcessEvidence!.IsValidatedExecutableIdentity,
        "GameLauncher did not forward optional dispatch process evidence safely.");

    // Idle skip: a library with zero trackable identities must not invoke the process probe
    // until ObserveLaunch adds an owned PID or validated path.
    var idleProbe = new BlockingRunningProbe { Snapshots = [new(777, null, 0x700, 7000)] };
    using var idleService = new GameRunningService(idleProbe, new FakeWindowActivator());
    idleService.SetLibrary([steam, epic]);
    idleService.SetActive(true);
    await idleService.RefreshAsync();
    Require(idleProbe.EnteredCount == 0 && idleService.RunningIds.Count == 0,
        "GameRunningService polled processes when no trackable identities existed.");
    idleService.ObserveLaunch(steam, new LaunchProcessEvidence(777, null, 7000));
    await idleService.RefreshAsync();
    Require(idleProbe.EnteredCount == 1 && idleService.RunningIds.SetEquals([steam.Id]),
        "GameRunningService did not resume polling after ObserveLaunch added an owned PID.");
}

async Task CheckRunningPollingAsync()
{
    var gamePath = Path.Combine(root, "Spawned game.exe");
    var store = new GameEntry("xbox:fixture!game", "Store Fixture", "XBOX", "#000000",
        Installation: new("xbox", "Fixture!Game", root, InstallationState.Installed));
    var fast = TimeSpan.FromSeconds(2);
    var idle = TimeSpan.FromSeconds(6);

    var time = new TestTime();
    var probe = new BlockingRunningProbe();
    using var service = new GameRunningService(probe, new FakeWindowActivator(), time: time);
    service.SetLibrary([store]);
    service.SetActive(true);
    Require(service.PollingInterval == idle, "Waiting service did not use the idle interval.");
    service.ObserveLaunch(store, new LaunchProcessEvidence(10, null, 100));
    Require(service.PollingInterval == fast, "A launch did not restore fast polling.");
    probe.Snapshots = [new(10, null, 0x10, 100)];
    await service.RefreshAsync();
    time.Advance(TimeSpan.FromSeconds(61));
    Require(service.RunningIds.Contains(store.Id) && service.PollingInterval == fast, "A running game was polled slowly.");
    probe.Snapshots = [];
    await service.RefreshAsync();
    Require(service.PollingInterval == idle, "Polling did not back off after the launch window.");
    probe.Snapshots = [new(10, null, 0x10, 100)];
    await service.RefreshAsync();
    Require(service.RunningIds.Contains(store.Id), "An empty (failed) snapshot pruned owned evidence.");
    probe.Snapshots = [new(11, null, 0, null)];
    await service.RefreshAsync();
    var captures = probe.EnteredCount;
    await service.RefreshAsync();
    Require(service.RunningIds.Count == 0 && probe.EnteredCount == captures, "An exited owned PID kept polling alive.");

    // A snapshot captured before ObserveLaunch must not prune the new observation.
    service.ObserveLaunch(store, new LaunchProcessEvidence(20, null, 200));
    probe.Snapshots = [new(11, null, 0, null)];
    probe.BlockNext();
    var stale = service.RefreshAsync();
    await probe.Entered.WaitAsync(TimeSpan.FromSeconds(5));
    service.ObserveLaunch(store, new LaunchProcessEvidence(30, null, 300));
    probe.Snapshots = [new(30, null, 0x30, 300)];
    probe.Release();
    await stale;
    await service.RefreshAsync();
    Require(service.RunningIds.Contains(store.Id), "A stale snapshot pruned a newer launch observation.");

    // The launcher exits after spawning the game: the validated path still matches.
    service.ObserveLaunch(store, new LaunchProcessEvidence(40, gamePath, 400) { IsValidatedExecutableIdentity = true });
    probe.Snapshots = [new(41, gamePath, 0x41, 410)];
    await service.RefreshAsync();
    Require(service.RunningIds.Contains(store.Id), "Pruning the launcher PID lost the observed game path.");
    probe.Snapshots = [new(11, null, 0, null)];
    time.Advance(TimeSpan.FromSeconds(61));
    await service.RefreshAsync();
    Require(service.RunningIds.Count == 0 && service.PollingInterval == idle, "Exited game did not return to idle polling.");

    // Read-only native capture of this test process: facts are gathered only for tracked identities.
    if (!OperatingSystem.IsWindows()) return;
    IRunningProcessProbe native = new WindowsRunningProcessProbe();
    var self = Environment.ProcessId;
    var selfPath = Environment.ProcessPath!;
    var byOwner = native.Capture(new HashSet<int> { self }, null);
    Require(byOwner.Single(item => item.ProcessId == self) is { StartTimeUtcTicks: > 0, ExecutablePath: null }
            && byOwner.Where(item => item.ProcessId != self).All(item => item.StartTimeUtcTicks is null && item.MainWindowHandle == 0),
        "Owned-only native capture queried untracked processes or lost the owned start time.");
    var byPath = native.Capture(new HashSet<int>(), path => string.Equals(path, selfPath, StringComparison.OrdinalIgnoreCase));
    Require(byPath.Single(item => item.ProcessId == self) is { StartTimeUtcTicks: > 0, ExecutablePath: not null },
        "Path-matched native capture did not report identity facts.");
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
    internal Exception? ElevatedFailure { get; init; }
    internal Task? Wait { get; init; }
    internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async Task ExecuteAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request);
        Entered.TrySetResult();
        var failure = request is LaunchRequest.Executable { Elevated: true } ? ElevatedFailure : Failure;
        if (failure is not null) throw failure;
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

internal sealed class FakeRunningProbe : IRunningProcessProbe
{
    internal IReadOnlyList<RunningProcessSnapshot> Snapshots { get; set; } = [];
    public IReadOnlyList<RunningProcessSnapshot> Capture() => Snapshots;
}

internal sealed class BlockingRunningProbe : IRunningProcessProbe
{
    private TaskCompletionSource _gate = CompletedGate();
    private TaskCompletionSource _entered = NewGate();
    private int _inFlight;
    private int _maxConcurrent;
    private int _enteredCount;

    internal IReadOnlyList<RunningProcessSnapshot> Snapshots { get; set; } = [];
    internal int EnteredCount => Volatile.Read(ref _enteredCount);
    internal int MaxConcurrent => Volatile.Read(ref _maxConcurrent);
    internal Task Entered => Volatile.Read(ref _entered).Task;

    internal void BlockNext()
    {
        Volatile.Write(ref _gate, NewGate());
        Volatile.Write(ref _entered, NewGate());
    }

    internal void Release() => Volatile.Read(ref _gate).TrySetResult();

    public IReadOnlyList<RunningProcessSnapshot> Capture()
    {
        var result = Snapshots;
        var gate = Volatile.Read(ref _gate);
        var entered = Volatile.Read(ref _entered);
        Interlocked.Increment(ref _enteredCount);
        var concurrent = Interlocked.Increment(ref _inFlight);
        while (true)
        {
            var current = Volatile.Read(ref _maxConcurrent);
            if (concurrent <= current || Interlocked.CompareExchange(ref _maxConcurrent, concurrent, current) == current) break;
        }
        entered.TrySetResult();
        try { gate.Task.GetAwaiter().GetResult(); }
        finally { Interlocked.Decrement(ref _inFlight); }
        return result;
    }

    private static TaskCompletionSource NewGate() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource CompletedGate()
    {
        var gate = NewGate();
        gate.SetResult();
        return gate;
    }
}

internal sealed class FakeWindowActivator : IRunningWindowActivator
{
    internal List<(nint Handle, int ProcessId, long? StartTimeUtcTicks)> Calls { get; } = [];
    internal bool Result { get; set; } = true;
    public bool TryActivate(nint windowHandle, int expectedProcessId, long? expectedStartTimeUtcTicks)
    {
        Calls.Add((windowHandle, expectedProcessId, expectedStartTimeUtcTicks));
        return Result;
    }
}

internal sealed class EvidenceExecutor(LaunchProcessEvidence evidence) : ILaunchEvidenceExecutor
{
    internal LaunchRequest? Request { get; private set; }
    public async Task ExecuteAsync(LaunchRequest request, CancellationToken cancellationToken)
        => await ExecuteWithEvidenceAsync(request, cancellationToken);
    public Task<LaunchProcessEvidence?> ExecuteWithEvidenceAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Request = request;
        return Task.FromResult<LaunchProcessEvidence?>(evidence);
    }
}
