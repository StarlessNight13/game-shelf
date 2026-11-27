using System;
using System.IO;

namespace GameShelf.App.Updates;

/// <summary>An installer downloaded and checksum-verified by <see cref="UpdateService"/>.</summary>
public sealed class StagedUpdate
{
    internal StagedUpdate(UpdateRelease release, string path, long length, string sha256, bool supportsAutomaticRestart)
    {
        Release = release;
        Path = path;
        Length = length;
        Sha256 = sha256;
        SupportsAutomaticRestart = supportsAutomaticRestart;
    }

    public UpdateRelease Release { get; }
    public string Path { get; }
    public long Length { get; }
    public bool SupportsAutomaticRestart { get; }
    internal string Sha256 { get; }
}
