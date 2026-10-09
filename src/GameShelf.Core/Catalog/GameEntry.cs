namespace GameShelf.Core.Catalog;

/// <summary>
/// UI-neutral representation of a game. LaunchTarget is inert metadata until Phase 5.
/// </summary>
public sealed record GameEntry(
    string Id,
    string Title,
    string Platform,
    string CoverTint,
    string? LaunchTarget = null,
    bool IsDemo = false);
