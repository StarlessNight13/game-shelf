using GameShelf.Core.Playtime;

/// <summary>Session rules on a fake clock, and history storage in a temporary folder.</summary>
internal static class PlaytimeChecks
{
    private static readonly DateTimeOffset Origin = new(2026, 12, 24, 18, 0, 0, TimeSpan.Zero);
    private static readonly Dictionary<string, string> Titles = new() { ["steam:1"] = "One", ["manual:2"] = "Two" };

    /// <summary>Wall and awake time move together unless the PC sleeps.</summary>
    private sealed class Clock
    {
        public DateTimeOffset Now = Origin;
        public TimeSpan Awake = TimeSpan.FromHours(5);
        public void Pass(double seconds) { Now = Now.AddSeconds(seconds); Awake += TimeSpan.FromSeconds(seconds); }
        public void Sleep(double seconds) => Now = Now.AddSeconds(seconds);
    }

    internal static async Task RunAsync()
    {
        Sessions();
        Restarts();
        Removal();
        await StorageAsync();
        Require(PlaytimeText.Duration(59) == "Under 1 m" && PlaytimeText.Duration(2700) == "45 m"
            && PlaytimeText.Duration(45000) == "12 h 30 m" && PlaytimeText.Duration(7200) == "2 h", "Durations are written wrong.");
        Console.WriteLine("PASS: play sessions, sleep, restarts, removal and history storage.");
    }

    private static bool Look(PlaytimeTracker tracker, Clock clock, params GameSighting[] seen) =>
        tracker.Observe(clock.Now, clock.Awake, seen, Titles);

    private static void Play(PlaytimeTracker tracker, Clock clock, double seconds, GameSighting game)
    {
        for (var passed = 0.0; passed < seconds; passed += 10) { clock.Pass(10); Look(tracker, clock, game); }
    }

    private static void Sessions()
    {
        var clock = new Clock();
        var tracker = new PlaytimeTracker();
        var game = new GameSighting("manual:2", clock.Now.AddSeconds(-8));
        Require(Look(tracker, clock, game) && Near(tracker.Total("manual:2")!.ActiveSeconds, 8), "A session must start with its process.");
        Play(tracker, clock, 300, game);
        clock.Sleep(3600);
        Play(tracker, clock, 100, game);
        Require(Near(tracker.Total("manual:2")!.ActiveSeconds, 408), "Sleep was counted as play time.");

        // A launcher hand-over leaves a short gap with a new process.
        clock.Pass(30);
        Require(!Look(tracker, clock), "A short absence ended the session.");
        game = new("manual:2", clock.Now);
        clock.Pass(10);
        Require(!Look(tracker, clock, game) && Near(tracker.Total("manual:2")!.ActiveSeconds, 448), "A restarted process split the session.");
        var end = clock.Now;
        clock.Pass(59);
        Require(!Look(tracker, clock), "The session ended inside the grace period.");
        clock.Pass(1);
        Require(Look(tracker, clock) && tracker.Sessions("manual:2").Single() is { End: PlaySessionEnd.Exited, Title: "Two" } done
            && done.EndedUtc == end && Near(done.ActiveSeconds, 448) && tracker.Total("manual:2")!.LastPlayedUtc == end,
            "An exited game must end at its last sighting.");

        // Too short to be play; unknown games are never recorded.
        game = new("steam:1", clock.Now);
        Look(tracker, clock, game, new GameSighting("other", clock.Now));
        Play(tracker, clock, 50, game);
        clock.Pass(60);
        Look(tracker, clock);
        Require(tracker.Total("steam:1") is null && tracker.Total("other") is null, "A failed start or unknown game was recorded.");

        // Two games at once, and a clock set back during play.
        Look(tracker, clock, new("steam:1", null), new("manual:2", clock.Now));
        clock.Now = clock.Now.AddHours(-2);
        clock.Awake += TimeSpan.FromSeconds(120);
        Look(tracker, clock, new("steam:1", null), new("manual:2", clock.Now));
        tracker.Stop();
        tracker.ToHistory().Validate();
        Require(Near(tracker.Total("steam:1")!.ActiveSeconds, 120) && tracker.Total("manual:2") is { Sessions: 2 } both && Near(both.ActiveSeconds, 568),
            "Parallel sessions or a changed clock were counted wrong.");

        // Tracking off and on again must not count the time in between.
        clock = new();
        tracker = new();
        game = new("manual:2", clock.Now);
        Look(tracker, clock, game);
        Play(tracker, clock, 100, game);
        tracker.Stop();
        clock.Pass(1000);
        tracker.Resume(clock.Now);
        Look(tracker, clock, game);
        Play(tracker, clock, 100, game);
        Require(tracker.Total("manual:2") is { Sessions: 2 } split && Near(split.ActiveSeconds, 200), "Untracked time was counted.");
    }

    private static void Restarts()
    {
        foreach (var steam in new[] { false, true })
        {
            var clock = new Clock();
            var tracker = new PlaytimeTracker();
            var id = steam ? "steam:1" : "manual:2";
            var game = new GameSighting(id, steam ? null : clock.Now);
            Look(tracker, clock, game);
            Play(tracker, clock, 100, game);
            var saved = tracker.ToHistory();
            saved.Validate();
            clock.Pass(300);
            var resumed = new PlaytimeTracker(saved);
            Look(resumed, clock, game);
            Require(resumed.Current(id) is { } open && Near(open.ActiveSeconds, 400) && resumed.Sessions(id).Count == 0,
                "Restarting Game Shelf split a session.");

            // Steam names no process, so a long gap cannot be the same session; a process can.
            clock.Pass(3600);
            var late = new PlaytimeTracker(resumed.ToHistory());
            Look(late, clock, game);
            Require(steam ? late.Sessions(id).Single().End == PlaySessionEnd.Interrupted && Near(late.Total(id)!.ActiveSeconds, 400)
                : late.Sessions(id).Count == 0 && Near(late.Total(id)!.ActiveSeconds, 4000), "A long gap was handled wrong.");

            // Gone or replaced while Game Shelf was closed.
            var gone = new PlaytimeTracker(saved);
            Require(Look(gone, clock) && gone.Sessions(id).Single() is { End: PlaySessionEnd.Interrupted } last && Near(last.ActiveSeconds, 100),
                "A session that ended unseen was lost.");
            if (steam) continue;
            var replaced = new PlaytimeTracker(saved);
            Look(replaced, clock, new GameSighting(id, clock.Now.AddSeconds(-20)));
            Require(replaced.Sessions(id).Count == 1 && Near(replaced.Current(id)!.ActiveSeconds, 20), "A new process continued the old session.");
            // The same process seen again after its session was closed only counts from there.
            var again = new PlaytimeTracker(saved);
            again.Stop();
            Look(again, clock, game);
            Require(Near(again.Total(id)!.ActiveSeconds, 100 + 3900), "Recorded time was counted twice: " + again.Total(id)!.ActiveSeconds);
        }
    }

    private static void Removal()
    {
        var clock = new Clock();
        var tracker = new PlaytimeTracker();
        foreach (var seconds in new[] { 100, 200 })
        {
            var game = new GameSighting("manual:2", clock.Now);
            Look(tracker, clock, game);
            Play(tracker, clock, seconds, game);
            tracker.Stop();
            clock.Pass(500);
        }
        var sessions = tracker.Sessions("manual:2");
        Require(sessions.Count == 2 && sessions[0].StartedUtc > sessions[1].StartedUtc, "Sessions must be listed newest first.");
        Require(tracker.Delete(sessions[0]) && !tracker.Delete(sessions[0]) && tracker.Total("manual:2") is { Sessions: 1 } rest
            && Near(rest.ActiveSeconds, 100) && rest.LastPlayedUtc == sessions[1].EndedUtc, "Deleting a session left its time in the total.");
        Require(tracker.Delete(sessions[1]) && tracker.Total("manual:2") is null, "Deleting the last session left a total.");

        var running = new GameSighting("manual:2", clock.Now);
        foreach (var all in new[] { false, true })
        {
            Look(tracker, clock, running);
            Play(tracker, clock, 100, running);
            if (all) tracker.ClearAll(clock.Now); else tracker.Clear("manual:2", clock.Now);
            Require(tracker.Total("manual:2") is null, "Clearing kept a total.");
            Look(tracker, clock, running);
            Play(tracker, clock, 70, running);
            Require(Near(tracker.Total("manual:2")!.ActiveSeconds, 70), "Cleared time of a running game came back.");
        }

        // Dropping old sessions keeps the lifetime total.
        var many = Enumerable.Range(0, PlaytimeHistory.MaximumSessions).Select(index =>
            new PlaySession("manual:2", "Two", Origin.AddHours(index - 9000), Origin.AddHours(index - 9000).AddMinutes(10), 600, PlaySessionEnd.Exited)).ToArray();
        var full = new PlaytimeTracker(new() { Sessions = many, Totals = new() { ["manual:2"] = new(600.0 * many.Length, many.Length, many[^1].EndedUtc) } });
        clock = new();
        running = new("manual:2", clock.Now);
        Look(full, clock, running);
        Play(full, clock, 100, running);
        full.Stop();
        full.ToHistory().Validate();
        Require(full.Sessions("manual:2").Count == PlaytimeHistory.MaximumSessions && full.Total("manual:2")!.Sessions == PlaytimeHistory.MaximumSessions + 1
            && Near(full.Total("manual:2")!.ActiveSeconds, 600.0 * many.Length + 100), "Trimming lowered the total.");
    }

    private static async Task StorageAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "GameShelf-playtime-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "nested", "playtime.json");
            var store = new PlaytimeStore(path);
            var empty = await store.LoadAsync();
            Require(empty is { CanSave: true, Warning: null } && empty.History.Sessions.Length == 0, "A missing history must be empty and writable.");
            PlaytimeHistory Sample(double seconds) => new()
            {
                Sessions = [new("steam:1", "Öne", Origin, Origin.AddMinutes(5), seconds, PlaySessionEnd.Interrupted)],
                Open = [new("manual:2", "Two", Origin, Origin.AddMinutes(1), 60, 999.5)],
                Totals = new() { ["steam:1"] = new(seconds, 1, Origin.AddMinutes(5)) }
            };
            await store.SaveAsync(Sample(100));
            await store.SaveAsync(Sample(200));
            var loaded = (await new PlaytimeStore(path).LoadAsync()).History;
            Require(loaded.Sessions.SequenceEqual(Sample(200).Sessions) && loaded.Open.SequenceEqual(Sample(200).Open)
                && loaded.Totals["steam:1"] == Sample(200).Totals["steam:1"], "The history did not round-trip.");

            // Damaged primary: the backup takes over and the damaged file is kept.
            await File.WriteAllTextAsync(path, "{ damaged");
            store = new(path);
            var recovered = await store.LoadAsync();
            Require(recovered is { CanSave: true, Warning: not null } && recovered.History.Sessions[0].ActiveSeconds == 100
                && Directory.GetFiles(Path.GetDirectoryName(path)!, "*.preserved-*").Length == 1, "The backup was not used or the damaged file was lost.");
            await store.SaveAsync(recovered.History);

            // Newer data is read-only until an explicit reset, which keeps it.
            const string newer = "{\"version\":2,\"future\":true}";
            await File.WriteAllTextAsync(path, newer);
            store = new(path);
            var future = await store.LoadAsync();
            Require(!future.CanSave && future.Warning is not null, "A newer history was treated as writable.");
            try { await store.SaveAsync(new()); throw new Exception("A newer history was overwritten."); } catch (InvalidDataException) { }
            Require(await File.ReadAllTextAsync(path) == newer, "A newer history changed.");
            await store.ResetAsync();
            Require((await store.LoadAsync()).History.Totals.Count == 0
                && Directory.GetFiles(Path.GetDirectoryName(path)!, "*.preserved-*").Any(file => File.ReadAllText(file) == newer), "Reset lost the newer history.");

            // Deleting must reach the backup as well.
            await store.SaveAsync(Sample(300));
            await store.SaveAsync(Sample(300));
            await store.SaveAsync(new(), purge: true);
            Require(!File.ReadAllText(store.BackupPath).Contains("steam:1") && !File.ReadAllText(path).Contains("steam:1"), "Deleted sessions stayed in the backup.");
            await store.SaveAsync(Sample(300));
            await store.SaveAsync(Sample(300));
            await store.ResetAsync();
            Require(Directory.GetFiles(Path.GetDirectoryName(path)!).All(file => !File.ReadAllText(file).Contains("steam:1") || file.Contains(".preserved-")),
                "A cleared history stayed on disk.");
            foreach (var bad in new[]
            {
                Sample(double.NaN), Sample(-1), Sample(1) with { Version = 2 },
                new PlaytimeHistory { Sessions = [new("a\n", "", Origin, Origin, 1, 0)] },
                new PlaytimeHistory { Sessions = [new("a", "", Origin, Origin.AddSeconds(-1), 1, 0)] }
            })
                try { await store.SaveAsync(bad); throw new Exception("An invalid history was saved."); } catch (InvalidDataException) { }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private static bool Near(double left, double right) => Math.Abs(left - right) < 0.01;
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
