namespace GameShelf.Core.Playtime;

public enum PlaySessionEnd
{
    /// <summary>The game was seen to stop.</summary>
    Exited,
    /// <summary>Tracking stopped before the game did; the end is the last time it was seen running.</summary>
    Interrupted
}

/// <summary>One finished session. Active time leaves out the time the PC was asleep.</summary>
public sealed record PlaySession(string GameId, string Title, DateTimeOffset StartedUtc, DateTimeOffset EndedUtc,
    double ActiveSeconds, PlaySessionEnd End);

/// <summary>A session still running at the last save, so a crash or restart does not lose it.</summary>
public sealed record OpenPlaySession(string GameId, string Title, DateTimeOffset StartedUtc, DateTimeOffset LastSeenUtc,
    double ActiveSeconds, double AwakeSeconds);

/// <summary>Lifetime figures, kept apart from the sessions so dropping old sessions never lowers them.</summary>
public sealed record PlaytimeTotal(double ActiveSeconds, int Sessions, DateTimeOffset LastPlayedUtc);

/// <summary>The saved history. It names games by library identity and never carries paths or launch data.</summary>
public sealed record PlaytimeHistory
{
    public const int MaximumSessions = 5000;
    public const int MaximumGames = 10000;

    public int Version { get; init; } = 1;
    public PlaySession[] Sessions { get; init; } = [];
    public OpenPlaySession[] Open { get; init; } = [];
    public Dictionary<string, PlaytimeTotal> Totals { get; init; } = new(StringComparer.Ordinal);

    public void Validate()
    {
        static bool Id(string? id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 512 && !id.Any(char.IsControl);
        static bool Text(string? title) => title is { Length: <= 300 };
        static bool Seconds(double value) => double.IsFinite(value) && value >= 0;
        if (Version != 1 || Sessions is null || Open is null || Totals is null
            || Sessions.Length > MaximumSessions || Open.Length > MaximumGames || Totals.Count > MaximumGames
            || Sessions.Any(item => item is null || !Id(item.GameId) || !Text(item.Title) || !Seconds(item.ActiveSeconds)
                || item.EndedUtc < item.StartedUtc || !Enum.IsDefined(item.End))
            || Open.Any(item => item is null || !Id(item.GameId) || !Text(item.Title) || !Seconds(item.ActiveSeconds)
                || !Seconds(item.AwakeSeconds) || item.LastSeenUtc < item.StartedUtc)
            || Open.Select(item => item.GameId).Distinct(StringComparer.Ordinal).Count() != Open.Length
            || Totals.Any(pair => !Id(pair.Key) || pair.Value is null || !Seconds(pair.Value.ActiveSeconds) || pair.Value.Sessions < 0))
            throw new InvalidDataException("Invalid playtime history.");
    }
}

public static class PlaytimeText
{
    /// <summary>"45 m", "12 h 30 m"; whole minutes, rounded down.</summary>
    public static string Duration(double seconds)
    {
        var minutes = (long)Math.Floor(Math.Max(0, seconds) / 60);
        if (minutes == 0) return "Under 1 m";
        return minutes < 60 ? $"{minutes} m" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} m";
    }
}
