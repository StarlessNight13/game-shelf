using System;
using System.IO;

namespace GameShelf.App.Updates;

/// <summary>An installer downloaded and checksum-verified by <see cref="UpdateService"/>.</summary>
public sealed class StagedUpdate
{
    internal StagedUpdate(UpdateRelease release, string path, long length, string sha256, bool supportsSilentUpdate,
        bool supportsAutomaticRestart)
    {
        Release = release;
        Path = path;
        Length = length;
        Sha256 = sha256;
        SupportsSilentUpdate = supportsSilentUpdate;
        SupportsAutomaticRestart = supportsAutomaticRestart;
    }

    public UpdateRelease Release { get; }
    public string Path { get; }
    public long Length { get; }
    /// <summary>When false, the installer must be shown because it cannot reopen the app after a silent run.</summary>
    public bool SupportsSilentUpdate { get; }
    public bool SupportsAutomaticRestart { get; }
    internal string Sha256 { get; }
}
