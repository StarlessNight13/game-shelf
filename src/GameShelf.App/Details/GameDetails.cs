using GameShelf.App.Playtime;
using GameShelf.Core.Catalog;
using GameShelf.Core.Playtime;
using GameShelf.Core.Settings;

namespace GameShelf.App.Details;

/// <summary>Everything the details panel shows for one game, as display text.</summary>
/// <param name="IsWaiting">The message only says that nothing has been recorded yet.</param>
/// <param name="Message">Shown instead of missing figures, or next to them when they are no longer updated.</param>
internal sealed record GameDetails(string Title, string Summary, PlaytimeStats? Stats, string LastPlayed, string? Message, string Notes,
    bool IsWaiting)
{
    private const string NoSessions = "No play sessions recorded yet. Playtime appears here after you play for at least a minute.";
    private const string OnlySteam = "Sessions and the daily chart start with the next time you play while Game Shelf is running.";

    /// <param name="game">The game with the user's own title applied.</param>
    internal static GameDetails Create(GameEntry game, UserSettings settings, PlaytimeService? playtime, DateTimeOffset now, TimeZoneInfo zone)
    {
        var sample = playtime?.IsSample == true;
        var stats = game.IsDemo && !sample || playtime is null ? null
            : PlaytimeStats.Create(playtime.Recorded(game.Id), playtime.Sessions(game.Id), playtime.Current(game.Id), now, zone,
                playtime.Steam(game.Id));
        var summary = new[]
        {
            game.Platform,
            game.IsDemo ? "Demo" : game.Installation?.State switch
            {
                InstallationState.Installed => "Installed", InstallationState.Incomplete => "Not fully installed",
                InstallationState.Missing => "Files missing", _ => null
            },
            settings.BoardWidgets.FavoriteIds.Contains(game.Id, StringComparer.Ordinal) ? "★ Favorite" : null,
            stats?.IsPlaying == true ? "Playing now" : null,
            sample ? "Sample data" : null
        };
        var message = game.IsDemo && !sample ? "Demo games are placeholders, so there is no playtime to show."
            : playtime is null ? "Playtime is not available yet."
            : playtime.Warning
                ?? (!playtime.IsTracking ? "Playtime tracking is off. Turn it on under Settings → Library & sources."
                : !sample && !playtime.CanObserve(game) ? "This game cannot be tracked by itself. Choose its launch executable under Edit metadata to record it."
                : stats is null ? NoSessions
                : stats.Sessions == 0 ? OnlySteam
                : null);
        return new(game.Title, string.Join(" · ", summary.Where(part => !string.IsNullOrWhiteSpace(part))), stats,
            stats is null ? "" : Day(stats, now, zone), message, settings.Metadata.GetValueOrDefault(game.Id)?.Notes.Trim() ?? "",
            message is NoSessions or OnlySteam);
    }

    private static string Day(PlaytimeStats stats, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (stats.IsPlaying) return "Now";
        if (stats.LastPlayedUtc == default) return "Unknown";
        var played = TimeZoneInfo.ConvertTime(stats.LastPlayedUtc, zone).Date;
        return (TimeZoneInfo.ConvertTime(now, zone).Date - played).Days switch
        {
            0 => "Today", 1 => "Yesterday", _ => played.ToString("d")
        };
    }
}
