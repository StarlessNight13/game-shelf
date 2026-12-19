using System.Windows.Controls;
using GameShelf.App.Presentation;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>Settings-only helpers for the Dock Background selector and its custom color pickers.</summary>
internal static class DockBackgroundSettingsHelper
{
    /// <summary>
    /// Normalizes color-picker output to #RRGGBB, dropping any picker alpha so
    /// the opacity/tint-opacity sliders are the sole transparency control.
    /// </summary>
    public static string NormalizePickerColor(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        var color = ShelfBoardAppearance.ParseColor(trimmed);
        return color is { } parsed ? $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}" : trimmed;
    }

    /// <summary>
    /// Reads a dock custom color/tint for the preview and draft: a valid typed
    /// hex value (including #AARRGGBB) is normalized to #RRGGBB so typed alpha
    /// cannot double-dim with the opacity sliders, and a valid fallback is
    /// normalized the same way. Invalid text falls back like the other color
    /// reads so validation can still report it. Core storage/resolver
    /// acceptance of #AARRGGBB for external JSON is unchanged.
    /// </summary>
    public static string NormalizeHexColor(string? value, string fallback)
    {
        var text = value?.Trim();
        if (UserSettings.IsHexColor(text)) return NormalizePickerColor(text);
        var trimmedFallback = fallback.Trim();
        return UserSettings.IsHexColor(trimmedFallback) ? NormalizePickerColor(trimmedFallback) : fallback;
    }

    /// <summary>
    /// Selects the Dock Background item whose Tag names <paramref name="kind"/>,
    /// independent of item order. Falls back to the clamped enum index (then
    /// the first item) when no Tag matches; returns whether a Tag matched.
    /// </summary>
    public static bool TrySelectByTag(ComboBox selector, DockBackgroundKind kind)
    {
        ArgumentNullException.ThrowIfNull(selector);
        foreach (var item in selector.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag && string.Equals(tag, kind.ToString(), StringComparison.Ordinal))
            {
                selector.SelectedItem = item;
                return true;
            }
        }
        if (selector.Items.Count > 0)
        {
            var index = (int)kind;
            selector.SelectedIndex = index >= 0 && index < selector.Items.Count ? index : 0;
        }
        return false;
    }
}
