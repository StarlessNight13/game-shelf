using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameShelf.App.Details;

/// <summary>The game a layout draws: where it is and what it looks like.</summary>
/// <param name="Bounds">Physical screen pixels.</param>
/// <param name="Outline">Silhouette in DIPs from the top-left of <paramref name="Bounds"/>; null for a plain rectangle.</param>
internal sealed record LitGame(Rect Bounds, Geometry? Outline, BitmapSource? Artwork);

/// <summary>A layout whose games can be lit up to show their details.</summary>
internal interface IGameDetailsSource
{
    /// <summary>Null when the game is not on screen.</summary>
    LitGame? GetLitGame(string gameId);

    /// <summary>Keeps this game enlarged whatever the pointer and focus do; null returns to normal hover.</summary>
    void HoldGame(string? gameId);
}

internal static class DetailsGesture
{
    /// <summary>
    /// Ctrl or Shift, without Alt (AltGr reports Ctrl+Alt). The desktop-hosted views get clicks without keyboard
    /// focus, where WPF's own key state can be stale, so the physical keys count too.
    /// </summary>
    internal static bool IsHeld()
    {
        var keys = Keyboard.Modifiers;
        if ((keys & ModifierKeys.Alt) != 0 || Down(0x12)) return false;
        return (keys & (ModifierKeys.Control | ModifierKeys.Shift)) != 0 || Down(0x11) || Down(0x10);
    }

    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}
