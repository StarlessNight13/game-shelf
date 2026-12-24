using System.IO;
using GameShelf.App.Discovery;
using GameShelf.Core.Playtime;
using Microsoft.Win32;

namespace GameShelf.App.Playtime;

/// <summary>Finds the local Steam client and its signed-in account, and reads that account's play time.</summary>
internal sealed class LocalSteamPlaytime(IReadOnlyList<string>? steamRoots)
{
    private readonly SteamPlaytimeReader _reader = new();

    internal Task<IReadOnlyDictionary<string, SteamPlaytime>?> ReadAsync() => Task.Run(async () =>
    {
        try
        {
            // The registry describes the installed client, not folders chosen for a test run.
            return steamRoots is { Count: > 0 } ? await _reader.ReadAsync(steamRoots)
                : await _reader.ReadAsync(WindowsLibrarySources.SteamRoots(), ActiveAccount());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    });

    private static uint ActiveAccount()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
        return key?.GetValue("ActiveUser") is int account ? unchecked((uint)account) : 0;
    }
}
