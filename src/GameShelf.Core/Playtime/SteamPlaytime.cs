using System.Globalization;
using GameShelf.Core.Discovery;

namespace GameShelf.Core.Playtime;

/// <summary>What Steam itself knows about one game. It has no single sessions.</summary>
/// <param name="LastPlayedUtc">Null when Steam has no usable date.</param>
/// <param name="TwoWeeksSeconds">Steam's figure for the last two weeks; old values can stay behind in its file.</param>
public sealed record SteamPlaytime(double Seconds, DateTimeOffset? LastPlayedUtc, double TwoWeeksSeconds)
{
    /// <summary>
    /// The figures to show: the higher total and the later date. They describe the same play, so they are never added.
    /// The session count stays Game Shelf's own. A missing date is <see langword="default"/>.
    /// </summary>
    public static PlaytimeTotal? Combine(PlaytimeTotal? recorded, SteamPlaytime? steam)
    {
        if (steam is null) return recorded;
        var last = steam.LastPlayedUtc ?? default;
        return recorded is null ? new(steam.Seconds, 0, last)
            : recorded with
            {
                ActiveSeconds = Math.Max(recorded.ActiveSeconds, steam.Seconds),
                LastPlayedUtc = last > recorded.LastPlayedUtc ? last : recorded.LastPlayedUtc
            };
    }
}

/// <summary>
/// Reads play time from the signed-in account's local Steam configuration. Steam's files are never written, and an
/// unchanged file is not parsed again. Not safe for concurrent calls.
/// </summary>
public sealed class SteamPlaytimeReader
{
    private const int MaximumBytes = 16 * 1024 * 1024;
    private const ulong AccountBase = 76561197960265728; // SteamID64 of account number 0.
    /// <summary>Steam's launch. Earlier dates are placeholders for "unknown".</summary>
    private static readonly DateTimeOffset Earliest = new(2003, 9, 12, 0, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyDictionary<string, SteamPlaytime> None = new Dictionary<string, SteamPlaytime>();
    private (string Path, long Length, DateTime Written)? _read;
    private IReadOnlyDictionary<string, SteamPlaytime> _games = None;

    /// <param name="activeAccount">The account signed in now, or 0 to use the one signed in last.</param>
    /// <returns>Games by app ID, the same instance while nothing changed; null when Steam's files could not be read now.</returns>
    public async Task<IReadOnlyDictionary<string, SteamPlaytime>?> ReadAsync(IEnumerable<string> roots, uint activeAccount = 0,
        CancellationToken token = default)
    {
        try
        {
            foreach (var candidate in roots)
            {
                var root = ManifestIO.AbsolutePath(candidate);
                if (await FindAsync(root, activeAccount, token).ConfigureAwait(false) is not { } file) continue;
                var state = (file.FullName, file.Length, file.LastWriteTimeUtc);
                if (_read == state) return _games;
                var games = Parse(await ManifestIO.ReadAsync(file.FullName, token, MaximumBytes).ConfigureAwait(false));
                (_games, _read) = (games, state);
                return games;
            }
            (_games, _read) = (None, null);
            return None;
        }
        catch (Exception exception) when (ManifestIO.IsReadError(exception)) { return null; }
    }

    private static async Task<FileInfo?> FindAsync(string root, uint activeAccount, CancellationToken token)
    {
        FileInfo Config(string account) => new(Path.Combine(root, "userdata", account, "config", "localconfig.vdf"));
        // An account that is known but has no file yet has no play time; another account's would be wrong.
        if (activeAccount != 0)
            return Config(activeAccount.ToString(CultureInfo.InvariantCulture)) is { Exists: true } active ? active : null;
        var users = Path.Combine(root, "config", "loginusers.vdf");
        if (File.Exists(users))
        {
            var last = ValveKeyValues.Parse(await ManifestIO.ReadAsync(users, token).ConfigureAwait(false), allowDuplicates: true)["users"]?.Children
                .Where(user => ulong.TryParse(user.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > AccountBase && id - AccountBase <= uint.MaxValue)
                .OrderByDescending(user => user.Value.Text("MostRecent") == "1")
                .ThenByDescending(user => long.TryParse(user.Value.Text("Timestamp"), NumberStyles.None, CultureInfo.InvariantCulture, out var time) ? time : 0)
                .Select(user => (ulong.Parse(user.Key, CultureInfo.InvariantCulture) - AccountBase).ToString(CultureInfo.InvariantCulture))
                .FirstOrDefault();
            if (last is not null) return Config(last) is { Exists: true } file ? file : null;
        }
        // Without a list of accounts, only a single one is unambiguous.
        var folder = Path.Combine(root, "userdata");
        if (!Directory.Exists(folder)) return null;
        var files = Directory.GetDirectories(folder).Select(path => Config(Path.GetFileName(path))).Where(file => file.Exists).Take(2).ToArray();
        return files.Length == 1 ? files[0] : null;
    }

    private static Dictionary<string, SteamPlaytime> Parse(string text)
    {
        var apps = ValveKeyValues.Parse(text, allowDuplicates: true)["UserLocalConfigStore"]?["Software"]?["Valve"]?["Steam"]?["apps"]
            ?? throw new InvalidDataException("Missing Steam app list.");
        var games = new Dictionary<string, SteamPlaytime>(StringComparer.Ordinal);
        foreach (var (id, app) in apps.Children)
        {
            if (!uint.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var appId) || appId == 0) continue;
            var minutes = Number(app, "Playtime");
            DateTimeOffset? last = Number(app, "LastPlayed") is var stamp and > 0 ? DateTimeOffset.FromUnixTimeSeconds(stamp) : null;
            if (last < Earliest) last = null;
            if (minutes == 0) continue; // Owned, or started for less than a minute.
            games[appId.ToString(CultureInfo.InvariantCulture)] = new(minutes * 60.0, last, Number(app, "Playtime2wks") * 60.0);
        }
        return games;
    }

    private static uint Number(ValveKeyValues app, string key) =>
        uint.TryParse(app.Text(key), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
