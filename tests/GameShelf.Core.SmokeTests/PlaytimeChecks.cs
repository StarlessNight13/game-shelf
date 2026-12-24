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
        Stats();
        await SteamAsync();
        await StorageAsync();
        Require(PlaytimeText.Duration(59) == "Under 1 m" && PlaytimeText.Duration(2700) == "45 m"
            && PlaytimeText.Duration(45000) == "12 h 30 m" && PlaytimeText.Duration(7200) == "2 h", "Durations are written wrong.");
        Console.WriteLine("PASS: play sessions, sleep, restarts, removal and history storage.");
    }

    private static void Stats()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test+2", TimeSpan.FromHours(2), "test", "test");
        var now = new DateTimeOffset(2026, 12, 24, 20, 0, 0, TimeSpan.Zero);
        Require(PlaytimeStats.Create(null, [], null, now, zone) is null, "A game without history has no statistics.");
        PlaySession Session(DateTimeOffset start, double hours, double active) => new("g", "G", start, start.AddHours(hours), active, PlaySessionEnd.Exited);
        // 23:00 to 01:00 local time across midnight, half of it asleep; one session outside the chart; one of no length.
        var sessions = new[]
        {
            Session(new(2026, 12, 22, 21, 0, 0, TimeSpan.Zero), 2, 3600), Session(new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero), 5, 18000),
            Session(new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero), 0, 120)
        };
        var open = new OpenPlaySession("g", "G", now.AddMinutes(-30), now, 1800, 0);
        // The total also covers sessions that are no longer kept.
        var stats = PlaytimeStats.Create(new(36000, 8, now), sessions, open, now, zone)!;
        Require(stats is { TotalSeconds: 36000, Sessions: 8, IsPlaying: true } && Near(stats.AverageSeconds, 4500) && Near(stats.LongestSeconds, 18000),
            "Totals, average or longest session are wrong.");
        Require(stats.DailySeconds.Count == PlaytimeStats.Days && Near(stats.DailySeconds[^1], 1800) && Near(stats.DailySeconds[^2], 1800)
            && Near(stats.DailySeconds[^3], 1800) && Near(stats.DailySeconds[1], 120) && Near(stats.DailySeconds.Sum(), 5520),
            "Sessions must be split at local midnight: " + string.Join(",", stats.DailySeconds));
        Require(Near(stats.WeekSeconds, 5400), "The last seven days are wrong.");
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

    /// <summary>Invented Steam folders; the real client is never read here.</summary>
    private static async Task SteamAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "GameShelf-steam-playtime-" + Guid.NewGuid().ToString("N"));
        try
        {
            string Config(uint account) => Path.Combine(root, "userdata", account.ToString(), "config", "localconfig.vdf");
            void Write(uint account, string apps)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Config(account))!);
                File.WriteAllText(Config(account), "\"UserLocalConfigStore\" { \"x\" \"1\" \"x\" \"2\" \"Software\" { \"valve\" { \"Steam\" { \"Apps\" { " + apps + " } } } } }");
            }
            static string App(string id, string minutes, string last, string weeks = "0") =>
                $"\"{id}\" {{ \"LastPlayed\" \"{last}\" \"Playtime\" \"{minutes}\" \"Playtime2wks\" \"{weeks}\" }} ";
            var reader = new SteamPlaytimeReader();
            Require(await reader.ReadAsync([root]) is { Count: 0 }, "A PC without Steam must have no figures.");

            Write(11, App("20", "90", "1700000000", "30") + App("30", "0", "1700000000") + App("40", "5", "86400") + App("oops", "5", "5") + App("50", "-3", "x"));
            var games = (await reader.ReadAsync([root]))!;
            Require(games.Count == 2 && games["20"] == new SteamPlaytime(5400, DateTimeOffset.FromUnixTimeSeconds(1700000000), 1800)
                && games["40"] == new SteamPlaytime(300, null, 0), "Steam's figures were read wrong.");
            Require(ReferenceEquals(games, await reader.ReadAsync([root])), "An unchanged file must not be parsed again.");

            // Several accounts: never a guess, never another account's hours.
            Write(22, App("20", "600", "1700000000"));
            Require(await reader.ReadAsync([root]) is { Count: 0 }, "Two accounts without a sign-in list are ambiguous.");
            Require((await reader.ReadAsync([root], 11))!["20"].Seconds == 5400 && await reader.ReadAsync([root], 33) is { Count: 0 }, "The signed-in account must win.");
            Directory.CreateDirectory(Path.Combine(root, "config"));
            void Users(string first, string second) => File.WriteAllText(Path.Combine(root, "config", "loginusers.vdf"),
                $"\"users\" {{ \"{76561197960265728 + 11}\" {{ {first} }} \"{76561197960265728 + 22}\" {{ {second} }} }}");
            Users("\"timestamp\" \"100\"", "\"timestamp\" \"200\"");
            Require((await reader.ReadAsync([root]))!["20"].Seconds == 36000, "The latest sign-in must win while Steam is closed.");
            Users("\"MostRecent\" \"1\" \"timestamp\" \"100\"", "\"MostRecent\" \"0\" \"timestamp\" \"200\"");
            Require((await reader.ReadAsync([root]))!["20"].Seconds == 5400, "Steam's own mark must win over the time.");
            File.WriteAllText(Config(11), "\"UserLocalConfigStore\" { \"Soft");
            Require(await reader.ReadAsync([root]) is null, "A half-written file must count as unreadable, not as no play time.");
            File.WriteAllText(Config(11), "\"Other\" { }");
            Require(await reader.ReadAsync([root]) is null, "An unknown format must count as unreadable.");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }

        var steam = new SteamPlaytime(36000, Origin.AddDays(-3), 7200);
        Require(SteamPlaytime.Combine(null, null) is null && SteamPlaytime.Combine(null, steam) == new PlaytimeTotal(36000, 0, Origin.AddDays(-3))
            && SteamPlaytime.Combine(new(600, 2, Origin), steam) == new PlaytimeTotal(36000, 2, Origin)
            && SteamPlaytime.Combine(new(40000, 2, Origin.AddDays(-9)), steam) == new PlaytimeTotal(40000, 2, Origin.AddDays(-3)),
            "Steam's figures must be compared with the recorded ones, never added.");
        var mixed = PlaytimeStats.Create(new(600, 2, Origin), [], null, Origin, TimeZoneInfo.Utc, steam)!;
        Require(mixed is { TotalSeconds: 36000, TotalFromSteam: true, AverageSeconds: 300, SteamTwoWeeksSeconds: 7200 }, "The average must use recorded sessions only.");
        Require(PlaytimeStats.Create(null, [], null, Origin.AddDays(30), TimeZoneInfo.Utc, steam) is { Sessions: 0, AverageSeconds: 0, SteamTwoWeeksSeconds: 0 },
            "An old two-week figure must not be shown.");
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
