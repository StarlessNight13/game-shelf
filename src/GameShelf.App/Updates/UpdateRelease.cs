using System;

namespace GameShelf.App.Updates;

/// <summary>A stable Game Shelf release whose asset locations are derived from its validated tag.</summary>
public sealed class UpdateRelease
{
    internal UpdateRelease(Version version, string tag)
    {
        Version = version;
        Tag = tag;
        InstallerAssetName = $"GameShelf-{version}-win-x64-Setup.exe";
        InstallerUri = new Uri($"https://github.com/StarlessNight13/game-shelf/releases/download/{tag}/{InstallerAssetName}");
        ChecksumUri = new Uri(InstallerUri.AbsoluteUri + ".sha256");
    }

    public Version Version { get; }
    public string Tag { get; }
    public string InstallerAssetName { get; }
    public Uri InstallerUri { get; }
    internal Uri ChecksumUri { get; }
}
