using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Launching;

/// <summary>Fresh local identity lookup, validation and shared mouse/keyboard repeat suppression.</summary>
internal sealed class GameLauncher(
    Func<string, CancellationToken, Task<GameEntry?>> find,
    ILaunchExecutor executor,
    TimeProvider? timeProvider = null,
    Func<string, string?>? executableOverride = null,
    Action<string>? elevationPrompting = null) : IGameLauncher
{
    private readonly object _gate = new();
    private readonly Dictionary<string, long?> _attempts = new(StringComparer.Ordinal);
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private const int ElevationRequired = 740; // ERROR_ELEVATION_REQUIRED
    private const int PromptDeclined = 1223; // ERROR_CANCELLED
    private static readonly TimeSpan RepeatDelay = TimeSpan.FromSeconds(2);

    public async Task<LaunchResult> LaunchAsync(GameEntry game, CancellationToken cancellationToken = default)
    {
        if (game.IsDemo || game.Id.StartsWith("demo-", StringComparison.Ordinal)) return Result(LaunchOutcome.PreviewOnly);
        if (game.Id.Length > 512 || game.Id.IndexOf(':') < 1) return Result(LaunchOutcome.InvalidTarget);
        lock (_gate)
        {
            foreach (var key in _attempts.Where(pair => pair.Value is long timestamp
                && _time.GetElapsedTime(timestamp) >= RepeatDelay).Select(pair => pair.Key).ToArray()) _attempts.Remove(key);
            if (_attempts.ContainsKey(game.Id)) return Result(LaunchOutcome.Suppressed);
            _attempts.Add(game.Id, null);
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var selected = executableOverride?.Invoke(game.Id);
            // Caller records can be stale or altered. Only fresh local provider facts authorize a request.
            var current = await find(game.Id, cancellationToken).ConfigureAwait(false);
            if (current is null) return Result(LaunchOutcome.Missing);
            if (current.Id != game.Id || current.IsDemo) return Result(LaunchOutcome.InvalidTarget);
            var request = await Task.Run(() => LaunchRequest.CreateAsync(current, cancellationToken, selected), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            LaunchProcessEvidence? evidence;
            try { evidence = await DispatchAsync(request, cancellationToken).ConfigureAwait(false); }
            catch (Win32Exception e) when (e.NativeErrorCode == ElevationRequired && request is LaunchRequest.Executable)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The user decides at the Windows prompt, which can stay open for any length of time.
                elevationPrompting?.Invoke(game.Id);
                evidence = await DispatchAsync((LaunchRequest.Executable)request with { Elevated = true }, cancellationToken).ConfigureAwait(false);
            }
            if (evidence is not null && request is LaunchRequest.Executable executable
                && evidence.ExecutablePath is not null
                && string.Equals(evidence.ExecutablePath, executable.Path, StringComparison.OrdinalIgnoreCase))
                evidence = evidence with { IsValidatedExecutableIdentity = true };
            // Accepted means Windows accepted dispatch, not that a game finished loading.
            return evidence is null ? Result(LaunchOutcome.Accepted) : Result(LaunchOutcome.Accepted) with { ProcessEvidence = evidence };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return Result(LaunchOutcome.Cancelled); }
        catch (Win32Exception e) when (e.NativeErrorCode == PromptDeclined) { return Result(LaunchOutcome.Cancelled); }
        catch (LaunchValidationException e) { return Result(e.Outcome); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return Result(LaunchOutcome.Missing); }
        catch (Exception e) when (e is UnauthorizedAccessException || e is Win32Exception { NativeErrorCode: 5 or ElevationRequired }
            || e is COMException { HResult: unchecked((int)0x80070005) }) { return Result(LaunchOutcome.AccessDenied); }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException) { return Result(LaunchOutcome.InvalidTarget); }
        catch (Win32Exception e) when (e.NativeErrorCode is 2 or 3 or 1155) { return Result(LaunchOutcome.Unavailable); }
        catch (COMException) { return Result(LaunchOutcome.Unavailable); }
        catch (Exception) { return Result(LaunchOutcome.Failed); }
        finally
        {
            lock (_gate)
            {
                if (cancellationToken.IsCancellationRequested) _attempts.Remove(game.Id);
                else _attempts[game.Id] = _time.GetTimestamp();
            }
        }
    }

    private async Task<LaunchProcessEvidence?> DispatchAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        if (executor is ILaunchEvidenceExecutor evidenceExecutor)
            return await evidenceExecutor.ExecuteWithEvidenceAsync(request, cancellationToken).ConfigureAwait(false);
        await executor.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        return null;
    }

    internal static LaunchResult Result(LaunchOutcome outcome) => new(outcome, outcome switch
    {
        LaunchOutcome.Accepted => "Launch request accepted. The game or its launcher may require login or updates.",
        LaunchOutcome.PreviewOnly => "This case is a visual demo only. Choose Installed games to launch your own games.",
        LaunchOutcome.Suppressed => "A launch was already requested for this game. Wait a moment before trying again.",
        LaunchOutcome.Missing => "This game is missing or its local source could not be read. Refresh the library; reinstall it or re-add the manual executable if needed.",
        LaunchOutcome.Incomplete => "This installation is incomplete. Finish installing or verify it in its launcher, then refresh the library.",
        LaunchOutcome.InvalidTarget => "The local launch identity or executable is invalid or unsupported. Refresh the library; use the platform launcher or re-add a local .exe.",
        LaunchOutcome.Unavailable => "The platform launcher or registered application is unavailable. Install or repair it and try launching there first.",
        LaunchOutcome.AccessDenied => "Windows denied this launch. Check the game's file permissions and security software, or try launching it directly.",
        LaunchOutcome.Cancelled => "Launch cancelled.",
        _ => "Windows could not accept the launch request. Try the platform launcher or selected executable directly, then refresh the library."
    });
}
