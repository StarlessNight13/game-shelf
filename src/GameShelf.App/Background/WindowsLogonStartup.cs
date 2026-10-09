using System.IO;
using Microsoft.Win32;

namespace GameShelf.App.Background;

public interface ILogonStartup
{
    bool IsEnabled { get; }
    bool CanConfigure => true;
    void SetEnabled(bool enabled);
}

public sealed class IsolatedLogonStartup : ILogonStartup
{
    public bool IsEnabled => false;
    public bool CanConfigure => false;
    public void SetEnabled(bool enabled)
    { if (enabled) throw new InvalidOperationException("Logon startup is unavailable for an isolated data folder."); }
}

/// <summary>Only this application's fixed current-user Run entry; never evaluates stored commands.</summary>
public sealed class WindowsLogonStartup(string? executable, string valueName = "GameShelf") : ILogonStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string command && IsOwned(command);
        }
    }

    public void SetEnabled(bool enabled)
    {
        // Only disabling an existing owned entry is allowed from an unsupported launch location.
        var command = enabled ? BuildCommand(executable) : null;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
        var previous = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (previous is not null && (previous is not string text || !IsOwned(text)))
            throw new InvalidOperationException("A different startup entry uses this name. It was preserved.");
        if (enabled) key.SetValue(valueName, command!, RegistryValueKind.String);
        else key.DeleteValue(valueName, false);
    }

    internal static string BuildCommand(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 240 || !Path.IsPathFullyQualified(path)
            || path.StartsWith(@"\\", StringComparison.Ordinal) || path.Contains('"') || path.Any(char.IsControl)
            || !string.Equals(Path.GetFileName(path), "GameShelf.App.exe", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(path))
            throw new InvalidOperationException("Logon startup needs GameShelf.App.exe in a stable local folder. Move the app there and enable startup again.");
        return "\"" + path + "\" --logon";
    }

    private static bool IsOwned(string command)
    {
        if (!command.StartsWith('"') || !command.EndsWith("\" --logon", StringComparison.Ordinal)) return false;
        var path = command[1..^9];
        return path.Length is > 0 and <= 240 && !path.Contains('"') && !path.Any(char.IsControl)
            && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal)
            && string.Equals(Path.GetFileName(path), "GameShelf.App.exe", StringComparison.OrdinalIgnoreCase);
    }
}
