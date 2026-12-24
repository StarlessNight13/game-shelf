using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using GameShelf.App.Launching;
using GameShelf.Core.Catalog;
using GameShelf.Core.Playtime;
using Microsoft.Win32;

namespace GameShelf.App.Playtime;

/// <summary>What identifies each game while it runs. Read-only observation; nothing here can launch anything.</summary>
internal sealed class PlaytimeTargets
{
    /// <summary>Exact executable path to game IDs: manual games and per-game launch executables.</summary>
    internal Dictionary<string, List<string>> Paths { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Steam app ID to game ID.</summary>
    internal Dictionary<string, string> SteamApps { get; } = new(StringComparer.Ordinal);
    /// <summary>Registered application ID (AUMID) to game ID.</summary>
    internal Dictionary<string, string> StoreApps { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal bool IsEmpty => Paths.Count == 0 && SteamApps.Count == 0 && StoreApps.Count == 0;

    /// <summary>
    /// Epic games have no exact identity: neither their manifests nor the launcher name a trusted process,
    /// and a process inside the install folder may be a helper. They count only with a launch executable.
    /// </summary>
    internal static PlaytimeTargets Create(IEnumerable<GameEntry> games, IReadOnlyDictionary<string, string> executables)
    {
        var targets = new PlaytimeTargets();
        foreach (var game in games)
        {
            if (game.IsDemo || game.Installation is not { } installation || installation.State == InstallationState.Missing) continue;
            targets.AddPath(executables.GetValueOrDefault(game.Id), game.Id);
            switch (installation.SourceId)
            {
                case "manual": targets.AddPath(installation.UserSelectedExecutable, game.Id); break;
                case "steam" when uint.TryParse(installation.PlatformId, out _): targets.SteamApps[installation.PlatformId] = game.Id; break;
                case "xbox": targets.StoreApps[installation.PlatformId] = game.Id; break;
            }
        }
        return targets;
    }

    private void AddPath(string? path, string gameId)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { path = Path.GetFullPath(path); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { return; }
        if (!Paths.TryGetValue(path, out var ids)) Paths[path] = ids = [];
        if (!ids.Contains(gameId)) ids.Add(gameId);
    }
}

internal interface IPlaytimeProbe
{
    /// <summary>The targets running now, or null when that could not be determined. Called off the UI thread, never concurrently.</summary>
    IReadOnlyList<GameSighting>? Capture(PlaytimeTargets targets);
}

internal sealed class WindowsPlaytimeProbe : IPlaytimeProbe
{
    private const string SteamKey = @"Software\Valve\Steam";
    private static readonly IReadOnlySet<int> NoOwned = new HashSet<int>();
    private readonly WindowsRunningProcessProbe _processes = new();
    /// <summary>A process keeps its application ID, so each one is asked only once.</summary>
    private Dictionary<(int ProcessId, long Start), string?> _applicationIds = [];

    public IReadOnlyList<GameSighting>? Capture(PlaytimeTargets targets)
    {
        try
        {
            IReadOnlyList<RunningProcessSnapshot> processes = [];
            var byPath = targets.Paths.Count > 0;
            var byApplication = targets.StoreApps.Count > 0;
            if (byPath || byApplication)
            {
                // Start times come only with matching paths; application IDs can belong to any process.
                processes = _processes.Capture(NoOwned, byApplication ? static _ => true : targets.Paths.ContainsKey);
                if (processes.Count == 0) return null; // Windows always has processes: the enumeration failed.
            }
            return Match(targets, processes, byApplication ? ReadApplicationIds(processes) : static _ => null,
                targets.SteamApps.Count > 0 ? RunningSteamApps(targets.SteamApps.Keys) : []);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or Win32Exception)
        { return null; }
    }

    /// <summary>One sighting per game, with its earliest process start when any is known.</summary>
    internal static IReadOnlyList<GameSighting> Match(PlaytimeTargets targets, IReadOnlyList<RunningProcessSnapshot> processes,
        Func<RunningProcessSnapshot, string?> applicationId, IEnumerable<string> steamApps)
    {
        var found = new Dictionary<string, DateTimeOffset?>(StringComparer.Ordinal);
        void Add(string gameId, long? startTicks)
        {
            DateTimeOffset? start = startTicks is { } ticks ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;
            var known = found.GetValueOrDefault(gameId);
            found[gameId] = known is null || start < known ? start ?? known : known;
        }
        foreach (var process in processes)
        {
            if (process.ExecutablePath is { } path && targets.Paths.TryGetValue(path, out var ids))
                foreach (var id in ids) Add(id, process.StartTimeUtcTicks);
            if (targets.StoreApps.Count > 0 && applicationId(process) is { } application
                && targets.StoreApps.TryGetValue(application, out var storeGame)) Add(storeGame, process.StartTimeUtcTicks);
        }
        foreach (var app in steamApps)
            if (targets.SteamApps.TryGetValue(app, out var steamGame)) Add(steamGame, null);
        return [.. found.Select(pair => new GameSighting(pair.Key, pair.Value))];
    }

    private Func<RunningProcessSnapshot, string?> ReadApplicationIds(IReadOnlyList<RunningProcessSnapshot> processes)
    {
        var next = new Dictionary<(int, long), string?>(processes.Count);
        foreach (var process in processes)
        {
            if (process.StartTimeUtcTicks is not { } start) continue; // Not accessible to this user.
            var key = (process.ProcessId, start);
            next[key] = _applicationIds.TryGetValue(key, out var known) ? known : ReadApplicationId(process.ProcessId);
        }
        _applicationIds = next;
        return process => process.StartTimeUtcTicks is { } start ? next.GetValueOrDefault((process.ProcessId, start)) : null;
    }

    private static string? ReadApplicationId(int processId)
    {
        var handle = OpenProcess(0x1000, false, (uint)processId); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle == 0) return null;
        try
        {
            var buffer = new char[256];
            var length = (uint)buffer.Length;
            // The length includes the terminator. Ordinary desktop processes report that they have no ID.
            return GetApplicationUserModelId(handle, ref length, buffer) == 0 && length > 1 ? new string(buffer, 0, (int)length - 1) : null;
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>
    /// Steam marks each running app in the current user's registry. The marks can outlive a crashed client,
    /// so they count only while the client that Steam itself names is alive.
    /// </summary>
    private static List<string> RunningSteamApps(IEnumerable<string> apps)
    {
        var running = new List<string>();
        using (var active = Registry.CurrentUser.OpenSubKey(SteamKey + @"\ActiveProcess"))
            if (active?.GetValue("pid") is not int pid || !IsSteam(pid)) return running;
        using var root = Registry.CurrentUser.OpenSubKey(SteamKey + @"\Apps");
        if (root is null) return running;
        foreach (var app in apps)
        {
            using var key = root.OpenSubKey(app);
            if (key?.GetValue("Running") is int and not 0) running.Add(app);
        }
        return running;
    }

    private static bool IsSteam(int processId)
    {
        if (processId <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(processId);
            return string.Equals(process.ProcessName, "steam", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) { return false; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(nint process, ref uint length, [Out] char[] applicationUserModelId);
}
