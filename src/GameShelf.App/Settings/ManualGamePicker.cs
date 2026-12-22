using System.IO;
using System.Text.Json;
using System.Windows;
using GameShelf.App.Controls;
using Microsoft.Win32;

namespace GameShelf.App.Settings;

/// <summary>The "add a game" picker and failure message, shared by the shelf menu and Settings.</summary>
internal static class ManualGamePicker
{
    public const string FailureTitle = "Could not add game";
    public const string FailureMessage =
        "The executable or manual catalog could not be verified. Choose a local .exe and check that the manual catalog is readable. Existing data was preserved.";

    /// <summary>Returns the chosen path, or null when the picker was cancelled.</summary>
    public static string? Pick(Window? owner)
    {
        var picker = new OpenFileDialog { Title = "Choose a local game executable", Filter = "Windows executable (*.exe)|*.exe", CheckFileExists = true, Multiselect = false };
        return picker.ShowDialog(owner) == true ? picker.FileName : null;
    }

    public static bool IsAddFailure(Exception exception) =>
        exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or JsonException;

    public static void ShowFailure(Window? owner) => FluentDialog.Show(owner, FailureMessage, FailureTitle);
}
