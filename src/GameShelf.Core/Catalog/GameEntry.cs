namespace GameShelf.Core.Catalog;

/// <summary>
/// UI-neutral representation of a game. Legacy LaunchTarget is never an execution instruction.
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
    string? UserSelectedExecutable = null,
    EpicCatalogIdentity? EpicIdentity = null);

/// <summary>Local Epic manifest identity facts; never a command or URL.</summary>
public sealed record EpicCatalogIdentity(string NamespaceId, string CatalogItemId);
