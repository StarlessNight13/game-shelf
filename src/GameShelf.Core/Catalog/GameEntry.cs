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
    bool IsDemo = false,
    GameInstallation? Installation = null);

public enum InstallationState { Installed, Incomplete, Missing }

/// <summary>Discovery facts only. These values never authorize process execution.</summary>
public sealed record GameInstallation(
    string SourceId,
    string PlatformId,
    string InstallDirectory,
    InstallationState State,
    string? UserSelectedExecutable = null);
