using System.Diagnostics;
using System.IO;
using GameShelf.App.Launching;
using GameShelf.App.Playtime;
using GameShelf.Core.Catalog;

/// <summary>Which running process or Steam mark counts as which game.</summary>
internal static class PlaytimeProbeChecks
{
    internal static void Run(string root)
    {
        var executable = Path.Combine(root, "Manual game.exe");
        var chosen = Path.Combine(root, "Epic", "Game.exe");
        GameEntry Entry(string id, string source, string platformId, string? selected = null, InstallationState state = InstallationState.Installed, bool demo = false) =>
            new(id, id, source, "#000000", IsDemo: demo, Installation: new(source, platformId, Path.Combine(root, "Epic"), state, selected));
        var games = new[]
        {
            Entry("manual:a", "manual", "manual:a", executable), Entry("steam:10", "steam", "10"), Entry("steam:20", "steam", "20"),
            Entry("xbox:fixture!game", "xbox", "Fixture!Game"), Entry("epic:Chosen", "epic", "Chosen"), Entry("epic:Plain", "epic", "Plain"),
            Entry("steam:30", "steam", "30", state: InstallationState.Missing), Entry("demo-01", "manual", "demo-01", executable, demo: true)
        };
        var targets = PlaytimeTargets.Create(games, new Dictionary<string, string> { ["epic:Chosen"] = chosen });
        Require(targets.SteamApps.Count == 2 && targets.StoreApps.Count == 1 && targets.Paths.Count == 2, "The wrong games are watched.");
        Require(PlaytimeTargets.Create([games[5], games[7]], new Dictionary<string, string>()).IsEmpty,
            "An Epic game without a launch executable or a demo case is watched.");

        var seen = WindowsPlaytimeProbe.Match(targets,
        [
            new(1, executable.ToUpperInvariant(), 0, 500), new(2, executable, 0, 300), new(3, chosen, 0, 700),
            new(4, Path.Combine(root, "Epic", "CrashReporter.exe"), 1, 100), new(5, @"C:\Store\game.exe", 0, 900)
        ], process => process.ProcessId == 5 ? "fixture!GAME" : null, ["20", "99"]);
        Require(seen.Count == 4 && Start("manual:a") == 300 && Start("epic:Chosen") == 700 && Start("xbox:fixture!game") == 900
            && seen.Single(item => item.GameId == "steam:20").StartedUtc is null, "Running games were matched wrong.");
        long? Start(string id) => seen.Single(item => item.GameId == id).StartedUtc?.Ticks;

        // A launch executable adds the start time that Steam does not give.
        var both = PlaytimeTargets.Create([games[1]], new Dictionary<string, string> { ["steam:10"] = chosen });
        Require(WindowsPlaytimeProbe.Match(both, [new(3, chosen, 0, 700)], _ => null, ["10"]).Single().StartedUtc?.Ticks == 700,
            "The Steam mark hid the known process start.");

        if (!OperatingSystem.IsWindows()) return;
        // Read-only look at this machine: this process is found, the made-up games are not.
        var self = Entry("manual:self", "manual", "manual:self", Environment.ProcessPath);
        var native = new WindowsPlaytimeProbe().Capture(PlaytimeTargets.Create(
            [self, games[0], games[3], Entry("steam:4294967295", "steam", "4294967295")], new Dictionary<string, string>()));
        using var process = Process.GetCurrentProcess();
        Require(native?.Single() is { GameId: "manual:self", StartedUtc: { } started }
            && Math.Abs((started - process.StartTime.ToUniversalTime()).TotalSeconds) < 1, "The native look at running processes is wrong.");
        Console.WriteLine("PASS: playtime targets, matching and native process look-up.");
    }

    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
