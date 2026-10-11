using System.Runtime.InteropServices;
using System.Text;
using System.IO;
using System.Security.Cryptography;

namespace GameShelf.App.Artwork;

/// <summary>Generic credential in the current Windows user's Credential Manager. No plaintext files.</summary>
public sealed class WindowsArtworkKeyStore(string target = "GameShelf/SteamGridDB") : IArtworkKeyStore
{
    public static string TargetForDataDirectory(string? directory)
    {
        var normal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf");
        if (directory is null || string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)), normal, StringComparison.OrdinalIgnoreCase))
            return "GameShelf/SteamGridDB";
        // Diagnostic profiles must not read, replace or send the normal user's credential.
        var identity = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).ToUpperInvariant();
        return "GameShelf/SteamGridDB/Profile/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }
    public static bool IsValidKey(string? key) => key is { Length: >= 16 and <= 256 }
        && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public string? Read()
    {
        if (!CredRead(target, 1, 0, out var pointer))
        {
            if (Marshal.GetLastWin32Error() == 1168) return null;
            throw new ArtworkRequestException("Windows could not read the artwork credential.");
        }
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            if (credential.BlobSize is 0 or > 512) throw new ArtworkRequestException("Stored artwork credential is invalid. Replace or remove it.");
            var bytes = new byte[credential.BlobSize];
            Marshal.Copy(credential.Blob, bytes, 0, bytes.Length);
            try { return Encoding.Unicode.GetString(bytes); }
            finally { Array.Clear(bytes); }
        }
        finally { CredFree(pointer); }
    }

    public void Save(string key)
    {
        if (!IsValidKey(key)) throw new ArtworkRequestException("Enter a valid SteamGridDB API key.");
        var bytes = Encoding.Unicode.GetBytes(key);
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            var credential = new Credential { Type = 1, TargetName = target, BlobSize = (uint)bytes.Length, Blob = pointer, Persist = 2, UserName = "SteamGridDB" };
            if (!CredWrite(ref credential, 0)) throw new ArtworkRequestException("Windows could not save the artwork credential.");
        }
        finally
        {
            Array.Clear(bytes);
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            Marshal.FreeHGlobal(pointer);
        }
    }

    public void Remove()
    {
        if (!CredDelete(target, 1, 0) && Marshal.GetLastWin32Error() != 1168)
            throw new ArtworkRequestException("Windows could not remove the artwork credential.");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string? TargetName, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias, UserName;
    }
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredWrite(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr credential);
}
