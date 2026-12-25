using System.Windows.Controls;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>Settings-only helpers for the Dock Hover Animation selector.</summary>
internal static class DockHoverAnimationSettingsHelper
{
    public static readonly IReadOnlyList<DockHoverAnimationKind> AllKinds =
    [
        DockHoverAnimationKind.LiquidSwell,
        DockHoverAnimationKind.Tidal,
        DockHoverAnimationKind.Ripple,
        DockHoverAnimationKind.Accordion,
        DockHoverAnimationKind.Jelly,
        DockHoverAnimationKind.SpotlightSweep,
        DockHoverAnimationKind.None
    ];

    public static string DisplayName(DockHoverAnimationKind kind) => kind switch
    {
        DockHoverAnimationKind.Tidal => "Tidal",
        DockHoverAnimationKind.Ripple => "Ripple",
        DockHoverAnimationKind.Accordion => "Accordion",
        DockHoverAnimationKind.Jelly => "Jelly",
        DockHoverAnimationKind.SpotlightSweep => "Spotlight Sweep",
        DockHoverAnimationKind.None => "None",
        _ => "Liquid Swell"
    };

    public static string DescriptionFor(DockHoverAnimationKind kind) => kind switch
    {
        DockHoverAnimationKind.Tidal => "A broad, low swell rises slowly across many covers.",
        DockHoverAnimationKind.Ripple => "A ripple spreads along the Dock each time you reach a new cover.",
        DockHoverAnimationKind.Accordion => "The surface stays flat and the cover widens cleanly, with no bounce.",
        DockHoverAnimationKind.Jelly => "The cover and surface overshoot and wobble before settling.",
        DockHoverAnimationKind.SpotlightSweep => "A band of light crosses the cover once while the others dim.",
        DockHoverAnimationKind.None => "The cover opens at once, with no movement.",
        _ => "A rounded swell follows the pointer while the cover widens."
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

    public static bool TrySelectByTag(ComboBox selector, DockHoverAnimationKind kind)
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

    public static DockHoverAnimationKind SelectedKind(ComboBox selector, DockHoverAnimationKind fallback)
    {
        if (selector?.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<DockHoverAnimationKind>(tag, out var kind) && Enum.IsDefined(kind))
            return kind;
        return fallback;
    }
}
