using GameShelf.Core.Catalog;

namespace GameShelf.App.Launching;

public enum LaunchOutcome { Accepted, PreviewOnly, Suppressed, Missing, Incomplete, InvalidTarget, Unavailable, AccessDenied, Failed, Cancelled }

public sealed record LaunchResult(LaunchOutcome Outcome, string Message)
{
    public bool IsError => Outcome is LaunchOutcome.Missing or LaunchOutcome.Incomplete or LaunchOutcome.InvalidTarget
        or LaunchOutcome.Unavailable or LaunchOutcome.AccessDenied or LaunchOutcome.Failed;
}

public interface IGameLauncher
{
    Task<LaunchResult> LaunchAsync(GameEntry game, CancellationToken cancellationToken = default);
}
