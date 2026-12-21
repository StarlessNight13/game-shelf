using System;
using System.IO;

namespace GameShelf.App.Updates;

/// <summary>An installer downloaded and checksum-verified by <see cref="UpdateService"/>.</summary>
public sealed class StagedUpdate
{
    internal StagedUpdate(UpdateRelease release, string path, long length, string sha256, bool supportsSilentUpdate)
    {
        Release = release;
        Path = path;
        Length = length;
        Sha256 = sha256;
        SupportsSilentUpdate = supportsSilentUpdate;
    }

    public UpdateRelease Release { get; }
    public string Path { get; }
    public long Length { get; }
    public bool SupportsSilentUpdate { get; }
    internal string Sha256 { get; }
}
