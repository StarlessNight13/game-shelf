using GameShelf.Core.Playtime;

namespace GameShelf.App.Playtime;

/// <summary>Invented play sessions for reviewing the interface during development (--sample-playtime). Never saved.</summary>
internal static class SamplePlaytime
{
    internal const int Patterns = 6;

    /// <summary>
    /// Finished sessions, oldest first. The game's place in the library picks one of six patterns, so neighbors differ:
    /// a regular, a weekend marathon, a first try, one long abandoned, a daily habit, and never played.
    /// </summary>
    internal static IReadOnlyList<PlaySession> Create(string gameId, string title, int index, DateTimeOffset now)
    {
        var random = new Random(index + 1); // The same game keeps the same history between starts.
        (int DaysAgo, double Hours)[] plan = (index % Patterns) switch
        {
            0 => [.. Enumerable.Range(0, 40).Select(i => (1 + i * 2 + random.Next(2), 0.6 + 2.4 * random.NextDouble()))],
            1 => [(1, 4.8), (2, 3.6), (8, 4.4), (9, 2.9), (30, 4.6), (31, 3.8)],
            2 => [(0, 0.7)],
            3 => [.. Enumerable.Range(0, 18).Select(i => (75 + i * 3, 0.8 + 2 * random.NextDouble()))],
            4 => [.. Enumerable.Range(0, 120).Select(i => (i, 0.4 + 1.1 * random.NextDouble()))],
            _ => []
        };
        return [.. plan.OrderByDescending(item => item.DaysAgo).Select((item, i) =>
        {
            var end = now.AddDays(-item.DaysAgo).AddMinutes(-20 - random.Next(180));
            var length = TimeSpan.FromHours(item.Hours);
            // Some were interrupted, or paused by sleep, to show those states too.
            var slept = i % 7 == 3 ? 0.8 : 1;
            return new PlaySession(gameId, title, end - length, end, length.TotalSeconds * slept,
                i % 9 == 4 ? PlaySessionEnd.Interrupted : PlaySessionEnd.Exited);
        })];
    }
}
