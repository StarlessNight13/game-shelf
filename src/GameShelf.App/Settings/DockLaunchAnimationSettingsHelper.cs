using System.Windows.Controls;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>Settings-only helpers for the Dock Launch Animation selector.</summary>
internal static class DockLaunchAnimationSettingsHelper
{
    /// <summary>
    /// Populates the selector from the shared catalog so new modular animations
    /// appear without XAML edits. Item order matches the enum/catalog order.
    /// </summary>
    public static void PopulateSelector(ComboBox selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        selector.Items.Clear();
        foreach (var metadata in DockLaunchAnimationCatalog.All)
        {
            var item = new ComboBoxItem
            {
                Tag = metadata.Kind.ToString(),
                Content = metadata.DisplayName
            };
            System.Windows.Automation.AutomationProperties.SetName(item, metadata.DisplayName);
            selector.Items.Add(item);
        }
    }

    /// <summary>Selects the item whose Tag names <paramref name="kind"/>; falls back to the clamped index.</summary>
    public static bool TrySelectByTag(ComboBox selector, DockLaunchAnimationKind kind)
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

    /// <summary>Reads the selected kind from the item Tag, falling back to index/default.</summary>
    public static DockLaunchAnimationKind SelectedKind(ComboBox selector, DockLaunchAnimationKind fallback)
    {
        if (selector?.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<DockLaunchAnimationKind>(tag, out var kind) && Enum.IsDefined(kind))
            return kind;
        var index = selector?.SelectedIndex ?? -1;
        return index >= 0 && Enum.IsDefined((DockLaunchAnimationKind)index)
            ? (DockLaunchAnimationKind)index : fallback;
    }

    public static void PopulateAuroraColorModeSelector(ComboBox selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        selector.Items.Clear();
        Add(selector, nameof(DockAuroraColorMode.Rgb), "RGB");
        Add(selector, nameof(DockAuroraColorMode.GameIconColors), "Game icon colors");
        Add(selector, nameof(DockAuroraColorMode.SystemAccent), "System accent");
        Add(selector, nameof(DockAuroraColorMode.CustomColors), "Custom colors");
        selector.SelectedIndex = 0;
    }

    public static void PopulateAuroraColorMovementSelector(ComboBox selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        selector.Items.Clear();
        Add(selector, nameof(DockAuroraColorMovement.Static), "Static");
        Add(selector, nameof(DockAuroraColorMovement.Flowing), "Flowing");
        Add(selector, nameof(DockAuroraColorMovement.Breathing), "Breathing");
        selector.SelectedIndex = 1;
    }

    public static bool TrySelectAuroraColorMode(ComboBox selector, DockAuroraColorMode mode) =>
        TrySelectEnumTag(selector, mode.ToString());

    public static bool TrySelectAuroraColorMovement(ComboBox selector, DockAuroraColorMovement movement) =>
        TrySelectEnumTag(selector, movement.ToString());

    public static DockAuroraColorMode SelectedAuroraColorMode(ComboBox selector, DockAuroraColorMode fallback) =>
        Enum.TryParse<DockAuroraColorMode>(SelectedTag(selector), out var value) && Enum.IsDefined(value) ? value : fallback;

    public static DockAuroraColorMovement SelectedAuroraColorMovement(ComboBox selector, DockAuroraColorMovement fallback) =>
        Enum.TryParse<DockAuroraColorMovement>(SelectedTag(selector), out var value) && Enum.IsDefined(value) ? value : fallback;

    private static void Add(ComboBox selector, string tag, string content)
    {
        var item = new ComboBoxItem { Tag = tag, Content = content };
        System.Windows.Automation.AutomationProperties.SetName(item, content);
        selector.Items.Add(item);
    }

    private static string? SelectedTag(ComboBox selector) =>
        selector?.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : null;

    private static bool TrySelectEnumTag(ComboBox selector, string tag)
    {
        foreach (var item in selector.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string value && string.Equals(value, tag, StringComparison.Ordinal))
            {
                selector.SelectedItem = item;
                return true;
            }
        }
        return false;
    }
}
