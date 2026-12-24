namespace GameShelf.Core.Playtime;

/// <summary>Figures shown for one game, derived from its history. Nothing here is stored.</summary>
/// <param name="DailySeconds">Active time per local calendar day, oldest first; the last entry is today.</param>
public sealed record PlaytimeStats(double TotalSeconds, int Sessions, DateTimeOffset LastPlayedUtc, bool IsPlaying,
    double AverageSeconds, double LongestSeconds, double WeekSeconds, IReadOnlyList<double> DailySeconds)
{
    public const int Days = 14;
    /// <summary>The total is Steam's own, because it is higher than what was recorded.</summary>
    public bool TotalFromSteam { get; init; }
    /// <summary>Steam's figure for the last two weeks; 0 when unknown.</summary>
    public double SteamTwoWeeksSeconds { get; init; }

    /// <summary>
    /// Null when nothing is known. The average covers every session ever recorded; the longest session and the daily
    /// figures cover the sessions still kept. Steam only contributes to the total, last played and two-week figures.
    /// </summary>
    /// <param name="recorded">Totals that already include <paramref name="current"/>.</param>
    public static PlaytimeStats? Create(PlaytimeTotal? recorded, IReadOnlyList<PlaySession> sessions, OpenPlaySession? current,
        DateTimeOffset now, TimeZoneInfo zone, SteamPlaytime? steam = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(zone);
        if (SteamPlaytime.Combine(recorded, steam) is not { } total) return null;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        // The start of each day, and the end of the last one.
        var midnights = new DateTimeOffset[Days + 1];
        for (var i = 0; i <= Days; i++) midnights[i] = Midnight(today.AddDays(i - Days + 1));
        var daily = new double[Days];
        var longest = 0.0;
        foreach (var session in sessions) Add(session.StartedUtc, session.EndedUtc, session.ActiveSeconds);
        if (current is not null) Add(current.StartedUtc, current.LastSeenUtc, current.ActiveSeconds);
        return new(total.ActiveSeconds, total.Sessions, total.LastPlayedUtc, current is not null,
            recorded is { Sessions: > 0 } ? recorded.ActiveSeconds / recorded.Sessions : 0, longest, daily.TakeLast(7).Sum(), daily)
        {
            TotalFromSteam = steam is not null && steam.Seconds > (recorded?.ActiveSeconds ?? 0),
            SteamTwoWeeksSeconds = steam?.LastPlayedUtc > now.AddDays(-14) ? steam.TwoWeeksSeconds : 0
        };

        void Add(DateTimeOffset start, DateTimeOffset end, double active)
        {
            longest = Math.Max(longest, active);
            var length = (end - start).TotalSeconds;
            for (var i = 0; i < Days; i++)
            {
                var (from, to) = (midnights[i], midnights[i + 1]);
                if (length <= 0) { if (start >= from && start < to) daily[i] += active; continue; }
                // Sleep has no recorded position inside a session, so active time is spread evenly over it.
                var overlap = ((end < to ? end : to) - (start > from ? start : from)).TotalSeconds;
                if (overlap > 0) daily[i] += active * overlap / length;
            }
        }

        // Clock changes can make a day 23 or 25 hours long, or skip midnight itself.
        DateTimeOffset Midnight(DateOnly day)
        {
            var local = day.ToDateTime(TimeOnly.MinValue);
            while (zone.IsInvalidTime(local)) local = local.AddMinutes(30);
            return new(local, zone.GetUtcOffset(local));
        }
    }
}
