using System.Windows.Controls;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>Settings-only helpers for the Dock Idle Animation selector.</summary>
internal static class DockIdleAnimationSettingsHelper
{
    public static readonly IReadOnlyList<DockIdleAnimationKind> AllKinds =
    [
        DockIdleAnimationKind.None,
        DockIdleAnimationKind.Liquid,
        DockIdleAnimationKind.SurfaceSheen,
        DockIdleAnimationKind.Ripples,
        DockIdleAnimationKind.BreathingTide
    ];

    public static string DisplayName(DockIdleAnimationKind kind) => kind switch
    {
        DockIdleAnimationKind.Liquid => "Liquid",
        DockIdleAnimationKind.SurfaceSheen => "Surface Sheen",
        DockIdleAnimationKind.Ripples => "Ripples",
        DockIdleAnimationKind.BreathingTide => "Breathing Tide",
        _ => "None"
    };

    public static string DescriptionFor(DockIdleAnimationKind kind) => kind switch
    {
        DockIdleAnimationKind.Liquid => "The dock's background and outer shape gently deform and flow like a liquid surface while keeping icons and text sharp.",
        DockIdleAnimationKind.SurfaceSheen => "Soft highlights drift across the Dock surface.",
        DockIdleAnimationKind.Ripples => "Occasional ripples spread along the top edge and fade away.",
        DockIdleAnimationKind.BreathingTide => "The top edge swells gently from the center and settles in a slow rhythm.",
        _ => "The dock remains completely stationary."
    };

    public static void PopulateSelector(ComboBox selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        selector.Items.Clear();
        foreach (var kind in AllKinds)
        {
            var name = DisplayName(kind);
            var item = new ComboBoxItem { Tag = kind.ToString(), Content = name };
            System.Windows.Automation.AutomationProperties.SetName(item, name);
            selector.Items.Add(item);
        }
        selector.SelectedIndex = 0;
    }

    public static bool TrySelectByTag(ComboBox selector, DockIdleAnimationKind kind)
    {
        ArgumentNullException.ThrowIfNull(selector);
        var target = kind.ToString();
        foreach (var item in selector.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag && string.Equals(tag, target, StringComparison.Ordinal))
            {
                selector.SelectedItem = item;
                return true;
            }
        }
        if (selector.Items.Count > 0) selector.SelectedIndex = 0;
        return false;
    }

    public static DockIdleAnimationKind SelectedKind(ComboBox selector, DockIdleAnimationKind fallback)
    {
        if (selector?.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<DockIdleAnimationKind>(tag, out var kind) && Enum.IsDefined(kind))
            return kind;
        return fallback;
    }
}
