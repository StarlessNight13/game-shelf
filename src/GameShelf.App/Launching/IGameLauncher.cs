using GameShelf.Core.Catalog;

namespace GameShelf.App.Launching;

public enum LaunchOutcome { Accepted, PreviewOnly, Suppressed, Missing, Incomplete, InvalidTarget, Unavailable, AccessDenied, Failed, Cancelled }

public sealed record LaunchResult(LaunchOutcome Outcome, string Message)
{
    public bool IsError => Outcome is LaunchOutcome.Missing or LaunchOutcome.Incomplete or LaunchOutcome.InvalidTarget
        or LaunchOutcome.Unavailable or LaunchOutcome.AccessDenied or LaunchOutcome.Failed;

    /// <summary>Non-command process identity observed at dispatch time, when the executor can prove one.</summary>
    public LaunchProcessEvidence? ProcessEvidence { get; init; }
}

/// <summary>
/// OS process identity captured during an authorized dispatch. Used only to observe whether a
/// game is running or which confirmed window to focus; never used to construct launch commands.
/// </summary>
public sealed record LaunchProcessEvidence(int ProcessId, string? ExecutablePath, long? StartTimeUtcTicks)
{
    /// <summary>True only when the executable path came from the freshly validated launch request.</summary>
    public bool IsValidatedExecutableIdentity { get; init; }
}

public interface IGameLauncher
{
    Task<LaunchResult> LaunchAsync(GameEntry game, CancellationToken cancellationToken = default);
}
