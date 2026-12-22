using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using GameShelf.App.Hosting;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Launching;

/// <summary>Read-only OS process/window snapshot; no commands or metadata participate.</summary>
internal readonly record struct RunningProcessSnapshot(
    int ProcessId,
    string? ExecutablePath,
    nint MainWindowHandle,
    long? StartTimeUtcTicks);

internal interface IRunningProcessProbe
{
    IReadOnlyList<RunningProcessSnapshot> Capture();

    /// <summary>
    /// Capture that may omit facts for untracked processes. Every live PID is still listed.
    /// Start time and window are required for owned PIDs and matching paths; a null matcher
    /// means no path identity is tracked.
    /// </summary>
    IReadOnlyList<RunningProcessSnapshot> Capture(IReadOnlySet<int> ownedProcessIds, Func<string, bool>? isTrackedPath)
        => Capture();
}

internal interface IRunningWindowActivator
{
    bool TryActivate(nint windowHandle, int expectedProcessId, long? expectedStartTimeUtcTicks);
}

/// <summary>
/// Bounded running-game observer shared by the Dock surface and launch activation.
/// Reliable capabilities only:
///  - exact validated manual executable path (already-running and observed),
///  - owned dispatch process PID + required start time (Executable launches, Store activation),
///  - validated executable path learned from an authorized fresh launch validation,
///  - confirmed window handle only when its owning PID and process start time are revalidated.
/// Platform-install directories are never treated as a game identity. Protocol launchers and
/// windowed helper/updater processes therefore never produce running indicators.
/// </summary>
internal sealed class GameRunningService : IDisposable
{
    private sealed class TrackedGame
    {
        public required string Id;
        public string? ExactExecutablePath;
    }

    private sealed record OwnedObservation(int ProcessId, long StartTimeUtcTicks);

    private readonly record struct ConfirmedWindow(int ProcessId, nint WindowHandle, long StartTimeUtcTicks);

    private readonly IRunningProcessProbe _probe;
    private readonly IRunningWindowActivator _activator;
    private readonly Dispatcher? _dispatcher;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _idleInterval;
    private readonly TimeProvider _time;
    private static readonly TimeSpan LaunchWindow = TimeSpan.FromSeconds(60);
    private long? _lastLaunch;
    private readonly object _gate = new();
    private readonly Dictionary<string, TrackedGame> _games = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<OwnedObservation>> _owned = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _observedExactPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConfirmedWindow> _windows = new(StringComparer.Ordinal);
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);
    private DispatcherTimer? _timer;
    private Task? _inFlight;
    private int _generation;
    private bool _hasExactExecutableGame;
    private bool _active;
    private bool _disposed;

    public GameRunningService(
        IRunningProcessProbe probe,
        IRunningWindowActivator activator,
        Dispatcher? dispatcher = null,
        TimeSpan? interval = null,
        TimeProvider? time = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _activator = activator ?? throw new ArgumentNullException(nameof(activator));
        _dispatcher = dispatcher;
        _interval = interval is { } value && value > TimeSpan.Zero ? value : TimeSpan.FromSeconds(2);
        var idle = TimeSpan.FromSeconds(6);
        _idleInterval = idle > _interval ? idle : _interval;
        _time = time ?? TimeProvider.System;
    }

    public event EventHandler? RunningChanged;

    public IReadOnlySet<string> RunningIds
    {
        get
        {
            lock (_gate) return new HashSet<string>(_running, StringComparer.Ordinal);
        }
    }

    public bool IsActive
    {
        get { lock (_gate) return _active; }
    }

    internal Task? InFlightRefreshForTesting
    {
        get { lock (_gate) return _inFlight; }
    }

    /// <summary>Fast while running or shortly after a launch; slower while only waiting.</summary>
    internal TimeSpan PollingInterval
    {
        get { lock (_gate) return PollingIntervalLocked(); }
    }

    private TimeSpan PollingIntervalLocked() =>
        _running.Count > 0 || (_lastLaunch is long launch && _time.GetElapsedTime(launch) < LaunchWindow)
            ? _interval : _idleInterval;

    private bool HasTrackableTargetsLocked() =>
        _hasExactExecutableGame || _owned.Count > 0 || _observedExactPaths.Count > 0;

    private void EnsureTimerState(bool shouldRun)
    {
        if (_dispatcher is null) return;
        if (_dispatcher.CheckAccess())
        {
            ApplyTimerState(shouldRun);
            return;
        }
        try { _ = _dispatcher.BeginInvoke(() => ApplyTimerState(shouldRun)); }
        catch (InvalidOperationException) { }
    }

    private void ApplyTimerState(bool shouldRun)
    {
        bool active;
        TimeSpan interval;
        lock (_gate)
        {
            if (_disposed)
            {
                _timer?.Stop();
                return;
            }
            active = shouldRun && _active && (HasTrackableTargetsLocked() || _running.Count > 0);
            interval = PollingIntervalLocked();
        }
        if (active)
        {
            _timer ??= CreateTimer();
            // Assigning restarts the countdown, so only assign real changes.
            if (_timer.Interval != interval) _timer.Interval = interval;
            if (!_timer.IsEnabled) _timer.Start();
        }
        else
        {
            _timer?.Stop();
        }
    }

    public void SetActive(bool active)
    {
        bool changed;
        bool shouldPoll;
        lock (_gate)
        {
            if (_disposed) return;
            if (_active == active)
            {
                if (!active) return;
            }
            _active = active;
            _generation++;
            if (!active)
            {
                changed = _running.Count > 0;
                ClearStateLocked();
                shouldPoll = false;
            }
            else
            {
                changed = false;
                shouldPoll = HasTrackableTargetsLocked() || _running.Count > 0;
            }
        }
        if (!active)
        {
            EnsureTimerState(false);
            if (changed) RaiseRunningChanged();
            return;
        }
        EnsureTimerState(shouldPoll);
        if (shouldPoll) _ = RefreshAsync();
    }

    private DispatcherTimer CreateTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher!);
        timer.Tick += (_, _) => _ = RefreshAsync();
        return timer;
    }

    /// <summary>
    /// Rebuilds tracked identities. Only manual/catalog-selected executable paths and
    /// dispatch-validated exact paths are strong identities; installed platform roots alone
    /// are retained only so owned dispatch evidence can associate with the game.
    /// </summary>
    public void SetLibrary(IReadOnlyList<GameEntry> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        var changed = false;
        var shouldPoll = false;
        lock (_gate)
        {
            if (_disposed) return;
            _generation++;
            _games.Clear();
            _hasExactExecutableGame = false;
            foreach (var game in games)
            {
                if (game.IsDemo || game.Id.StartsWith("demo-", StringComparison.Ordinal)) continue;
                if (game.Installation is not { } installation) continue;
                if (installation.State == InstallationState.Missing) continue;
                string? exact = null;
                if (installation.SourceId == "manual")
                {
                    exact = NormalizePath(installation.UserSelectedExecutable);
                    if (exact is not null) _hasExactExecutableGame = true;
                }
                _games[game.Id] = new TrackedGame { Id = game.Id, ExactExecutablePath = exact };
            }
            foreach (var id in _owned.Keys.Where(id => !_games.ContainsKey(id)).ToArray()) _owned.Remove(id);
            foreach (var id in _observedExactPaths.Keys.Where(id => !_games.ContainsKey(id)).ToArray())
                _observedExactPaths.Remove(id);
            changed = _running.Count > 0;
            ClearStateLocked();
            shouldPoll = _active && HasTrackableTargetsLocked();
        }
        if (changed) RaiseRunningChanged();
        EnsureTimerState(shouldPoll);
        if (shouldPoll) _ = RefreshAsync();
    }

    /// <summary>Records dispatch-time evidence. Does not publish running until a probe confirms it.</summary>
    public void ObserveLaunch(GameEntry game, LaunchProcessEvidence? evidence)
    {
        if (game.IsDemo || game.Id.StartsWith("demo-", StringComparison.Ordinal)) return;
        var shouldStartTimer = false;
        lock (_gate)
        {
            if (_disposed || !_games.TryGetValue(game.Id, out var track)) return;
            _lastLaunch = _time.GetTimestamp();
            shouldStartTimer = _active;
            if (evidence is not null)
            {
                // Invalidates any snapshot captured before this launch, so it cannot prune new evidence.
                _generation++;
                var evidencePath = NormalizePath(evidence.ExecutablePath);
                var pathIndependentlyMatches = evidencePath is not null
                    && track.ExactExecutablePath is not null
                    && string.Equals(evidencePath, track.ExactExecutablePath, StringComparison.OrdinalIgnoreCase);
                if (evidencePath is not null && (evidence.IsValidatedExecutableIdentity || pathIndependentlyMatches))
                {
                    if (!_observedExactPaths.TryGetValue(game.Id, out var paths))
                    {
                        paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        _observedExactPaths[game.Id] = paths;
                    }
                    paths.Add(evidencePath);
                }
                if (evidence.ProcessId > 0 && evidence.StartTimeUtcTicks is long start && start > 0)
                {
                    if (!_owned.TryGetValue(game.Id, out var list))
                    {
                        list = [];
                        _owned[game.Id] = list;
                    }
                    if (!list.Any(item => item.ProcessId == evidence.ProcessId && item.StartTimeUtcTicks == start))
                    {
                        list.Add(new OwnedObservation(evidence.ProcessId, start));
                    }
                }
            }
        }
        if (shouldStartTimer) EnsureTimerState(true);
    }

    /// <summary>
    /// Starts one bounded asynchronous probe snapshot. Single-flight: overlapping calls join
    /// the in-flight refresh, and stale completions after suspend/rebuild/dispose are dropped.
    /// The probe runs off the dispatcher so full process enumeration never blocks UI input.
    /// </summary>
    internal Task RefreshAsync()
    {
        lock (_gate)
        {
            if (_disposed || !_active) return Task.CompletedTask;
            if (!HasTrackableTargetsLocked() && _running.Count == 0) return Task.CompletedTask;
            if (_inFlight is { IsCompleted: false } running) return running;
            var generation = _generation;
            var ownedIds = _owned.Values.SelectMany(list => list).Select(item => item.ProcessId).ToHashSet();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var game in _games.Values)
                if (game.ExactExecutablePath is { } exact) paths.Add(exact);
            foreach (var observed in _observedExactPaths.Values) paths.UnionWith(observed);
            Func<string, bool>? isTrackedPath = paths.Count == 0
                ? null : path => NormalizePath(path) is { } normalized && paths.Contains(normalized);
            var probeTask = Task.Run<IReadOnlyList<RunningProcessSnapshot>?>(() =>
            {
                try { return _probe.Capture(ownedIds, isTrackedPath); }
                catch { return null; }
            });
            var task = PublishAfterProbeAsync(probeTask, generation);
            _inFlight = task;
            _ = task.ContinueWith(completed => OnRefreshCompleted(completed, generation),
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }

    private async Task PublishAfterProbeAsync(Task<IReadOnlyList<RunningProcessSnapshot>?> probeTask, int generation)
    {
        var snapshots = await probeTask.ConfigureAwait(false) ?? [];
        var changed = MatchAndUpdateLocked(generation, snapshots, out var stopTimer);
        // Also applies the fast/idle interval that follows from this result.
        EnsureTimerState(!stopTimer);
        if (!changed) return;
        if (_dispatcher is not null)
        {
            try
            {
                await _dispatcher.InvokeAsync(RaiseRunningChanged);
            }
            catch (TaskCanceledException) { }
            catch (InvalidOperationException) { }
        }
        else
        {
            RaiseRunningChanged();
        }
    }

    private void OnRefreshCompleted(Task completed, int generation)
    {
        bool retry;
        lock (_gate)
        {
            if (!ReferenceEquals(_inFlight, completed)) return;
            _inFlight = null;
            retry = _active && !_disposed && generation != _generation && (HasTrackableTargetsLocked() || _running.Count > 0);
        }
        if (retry) _ = RefreshAsync();
    }

    private bool MatchAndUpdateLocked(int generation, IReadOnlyList<RunningProcessSnapshot> snapshots, out bool stopTimer)
    {
        stopTimer = false;
        lock (_gate)
        {
            if (_disposed || !_active || generation != _generation) return false;
            var byPid = new Dictionary<int, RunningProcessSnapshot>(snapshots.Count);
            Dictionary<string, List<RunningProcessSnapshot>>? byPath = null;
            var matchPaths = _hasExactExecutableGame || _observedExactPaths.Count > 0;
            if (matchPaths) byPath = new Dictionary<string, List<RunningProcessSnapshot>>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < snapshots.Count; i++)
            {
                var snapshot = snapshots[i];
                if (snapshot.ProcessId <= 0) continue;
                byPid[snapshot.ProcessId] = snapshot;
                if (byPath is not null && snapshot.ExecutablePath is not null)
                {
                    var path = NormalizePath(snapshot.ExecutablePath);
                    if (path is not null)
                    {
                        if (!byPath.TryGetValue(path, out var bucket))
                        {
                            bucket = [];
                            byPath[path] = bucket;
                        }
                        bucket.Add(snapshot);
                    }
                }
            }

            var nextRunning = new HashSet<string>(StringComparer.Ordinal);
            var nextWindows = new Dictionary<string, ConfirmedWindow>(StringComparer.Ordinal);
            var matched = new List<RunningProcessSnapshot>();
            var matchedPids = new HashSet<int>();
            foreach (var (id, track) in _games)
            {
                matched.Clear();
                matchedPids.Clear();
                if (_owned.TryGetValue(id, out var owned))
                {
                    // Drop exited (absent from a successful snapshot) and reused PIDs.
                    owned.RemoveAll(observation =>
                        byPid.TryGetValue(observation.ProcessId, out var snapshot)
                            ? snapshot.StartTimeUtcTicks is long actual && actual != observation.StartTimeUtcTicks
                            : byPid.Count > 0);
                    if (owned.Count == 0)
                    {
                        _owned.Remove(id);
                    }
                    else
                    {
                        for (var i = 0; i < owned.Count; i++)
                        {
                            var observation = owned[i];
                            if (!byPid.TryGetValue(observation.ProcessId, out var snapshot)) continue;
                            // Required start time must be readable and match; missing/mismatched start never confirms.
                            if (snapshot.StartTimeUtcTicks is not long actual || actual != observation.StartTimeUtcTicks) continue;
                            if (matchedPids.Add(snapshot.ProcessId)) matched.Add(snapshot);
                        }
                    }
                }

                if (byPath is not null)
                {
                    if (track.ExactExecutablePath is { } exact && byPath.TryGetValue(exact, out var exactMatches))
                    {
                        for (var i = 0; i < exactMatches.Count; i++)
                        {
                            var snapshot = exactMatches[i];
                            if (matchedPids.Add(snapshot.ProcessId)) matched.Add(snapshot);
                        }
                    }
                    if (_observedExactPaths.TryGetValue(id, out var paths))
                    {
                        foreach (var observedPath in paths)
                        {
                            if (!byPath.TryGetValue(observedPath, out var pathMatches)) continue;
                            for (var i = 0; i < pathMatches.Count; i++)
                            {
                                var snapshot = pathMatches[i];
                                if (matchedPids.Add(snapshot.ProcessId)) matched.Add(snapshot);
                            }
                        }
                    }
                }

                if (matched.Count == 0) continue;
                nextRunning.Add(id);
                var bestPid = int.MaxValue;
                nint bestWindow = 0;
                long bestStart = 0;
                for (var i = 0; i < matched.Count; i++)
                {
                    var item = matched[i];
                    if (item.MainWindowHandle != 0 && item.StartTimeUtcTicks is long start && start > 0 && item.ProcessId < bestPid)
                    {
                        bestPid = item.ProcessId;
                        bestWindow = item.MainWindowHandle;
                        bestStart = start;
                    }
                }
                if (bestWindow != 0)
                    nextWindows[id] = new ConfirmedWindow(bestPid, bestWindow, bestStart);
            }

            var changed = !_running.SetEquals(nextRunning);
            _running.Clear();
            foreach (var id in nextRunning) _running.Add(id);
            _windows.Clear();
            foreach (var (id, window) in nextWindows) _windows[id] = window;
            stopTimer = !HasTrackableTargetsLocked() && _running.Count == 0;
            return changed;
        }
    }

    private void ClearStateLocked()
    {
        _running.Clear();
        _windows.Clear();
    }

    private void RaiseRunningChanged() => RunningChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Focuses a confirmed running game's own validated window; never scans or blocks.</summary>
    public bool TryActivateConfirmed(string gameId)
    {
        ConfirmedWindow window;
        lock (_gate)
        {
            if (_disposed || !_running.Contains(gameId) || !_windows.TryGetValue(gameId, out window))
                return false;
        }
        try { return _activator.TryActivate(window.WindowHandle, window.ProcessId, window.StartTimeUtcTicks); }
        catch { return false; }
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var full = Path.GetFullPath(path.Trim());
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        { return null; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _active = false;
            _generation++;
            _inFlight = null;
            _owned.Clear();
            _observedExactPaths.Clear();
            _games.Clear();
            ClearStateLocked();
        }
        if (_timer is not null)
        {
            _timer.Stop();
            _timer = null;
        }
    }
}

/// <summary>Production process snapshot reader; all access failures degrade to missing facts.</summary>
internal sealed class WindowsRunningProcessProbe : IRunningProcessProbe
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool K32EnumProcesses([Out] uint[] processIds, uint bufferBytes, out uint bytesReturned);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, ref char exeName, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(nint process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    private uint[] _pidBuffer = new uint[1024];

    public IReadOnlyList<RunningProcessSnapshot> Capture() =>
        Capture(new HashSet<int>(), static _ => true);

    public IReadOnlyList<RunningProcessSnapshot> Capture(IReadOnlySet<int> ownedProcessIds, Func<string, bool>? isTrackedPath)
    {
        var pids = EnumerateProcessIds(out var count);
        var result = new List<RunningProcessSnapshot>(count);
        if (count == 0) return result;

        var tracked = new List<int>();
        Span<char> pathBuffer = stackalloc char[1024];
        for (var i = 0; i < count; i++)
        {
            var pid = pids[i];
            if (pid == 0) continue;
            var id = unchecked((int)pid);
            if (id <= 0) continue;
            string? path = null;
            long? start = null;
            var owned = ownedProcessIds.Contains(id);
            var candidate = owned;
            var handle = owned || isTrackedPath is not null
                ? OpenProcess(ProcessQueryLimitedInformation, false, pid) : 0;
            if (handle != 0)
            {
                try
                {
                    var length = (uint)pathBuffer.Length;
                    if (isTrackedPath is not null
                        && QueryFullProcessImageNameW(handle, 0, ref MemoryMarshal.GetReference(pathBuffer), ref length) && length > 0)
                    {
                        path = new string(pathBuffer[..(int)length]);
                        candidate |= isTrackedPath(path);
                    }
                    if (candidate && GetProcessTimes(handle, out var creation, out _, out _, out _) && creation > 0)
                    {
                        try { start = DateTime.FromFileTimeUtc(creation).Ticks; }
                        catch (ArgumentOutOfRangeException) { }
                    }
                }
                finally { CloseHandle(handle); }
            }
            if (candidate) tracked.Add(result.Count);
            result.Add(new RunningProcessSnapshot(id, path, 0, start));
        }
        if (tracked.Count == 0) return result;

        var mainWindows = new Dictionary<int, nint>();
        DesktopNative.EnumWindows((hwnd, _) =>
        {
            if (DesktopNative.IsWindowVisible(hwnd) && DesktopNative.GetWindow(hwnd, DesktopNative.GwOwner) == 0)
            {
                DesktopNative.GetWindowThreadProcessId(hwnd, out var windowPid);
                if (windowPid != 0) mainWindows.TryAdd(checked((int)windowPid), hwnd);
            }
            return true;
        }, 0);
        foreach (var index in tracked)
            if (mainWindows.TryGetValue(result[index].ProcessId, out var window))
                result[index] = result[index] with { MainWindowHandle = window };
        return result;
    }

    private uint[] EnumerateProcessIds(out int count)
    {
        var buffer = _pidBuffer;
        while (true)
        {
            var capacityBytes = (uint)(buffer.Length * sizeof(uint));
            if (!K32EnumProcesses(buffer, capacityBytes, out var bytesReturned))
            {
                count = 0;
                return buffer;
            }
            if (bytesReturned < capacityBytes || buffer.Length >= 65536)
            {
                count = (int)(bytesReturned / sizeof(uint));
                _pidBuffer = buffer;
                return buffer;
            }
            buffer = new uint[buffer.Length * 2];
        }
    }

    internal static long? TryReadStartTimeUtcTicks(int processId)
    {
        if (processId <= 0) return null;
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == 0) return null;
        try
        {
            return GetProcessTimes(handle, out var creation, out _, out _, out _) && creation > 0
                ? DateTime.FromFileTimeUtc(creation).Ticks
                : null;
        }
        catch (ArgumentOutOfRangeException) { return null; }
        finally { CloseHandle(handle); }
    }
}

/// <summary>Validates window + owning PID + required process start time before focusing.</summary>
internal sealed class WindowsRunningWindowActivator : IRunningWindowActivator
{
    private const int SwRestore = 9;

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);

    public bool TryActivate(nint windowHandle, int expectedProcessId, long? expectedStartTimeUtcTicks)
    {
        if (!ValidateIdentity(windowHandle, expectedProcessId, expectedStartTimeUtcTicks,
                DesktopNative.IsWindow,
                handle => DesktopNative.GetWindowThreadProcessId(handle, out var processId) == 0
                    ? 0 : checked((int)processId),
                WindowsRunningProcessProbe.TryReadStartTimeUtcTicks))
            return false;
        if (DesktopNative.IsIconic(windowHandle)) ShowWindow(windowHandle, SwRestore);
        return DesktopNative.SetForegroundWindow(windowHandle);
    }

    internal static bool ValidateIdentity(
        nint windowHandle,
        int expectedProcessId,
        long? expectedStartTimeUtcTicks,
        Func<nint, bool> windowValid,
        Func<nint, int> windowOwnerProcessId,
        Func<int, long?> processStartTimeUtcTicks)
    {
        if (windowHandle == 0 || expectedProcessId <= 0
            || expectedStartTimeUtcTicks is not long expected || expected <= 0) return false;
        if (!windowValid(windowHandle)) return false;
        if (windowOwnerProcessId(windowHandle) != expectedProcessId) return false;
        var actual = processStartTimeUtcTicks(expectedProcessId);
        return actual is long actualTicks && actualTicks > 0 && actualTicks == expected;
    }
}
