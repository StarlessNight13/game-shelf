using System.Windows.Controls;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>Settings-only helpers for Dock visibility animation selectors.</summary>
internal static class DockVisibilityAnimationSettingsHelper
{
    public const string ReverseAppearanceTag = "ReverseAppearance";

    /// <summary>Qualitative speed label plus the retained numeric percent.</summary>
    public static string DescribeSpeed(double percent)
    {
        var name = Math.Abs(percent - 100) < 0.001 ? "Normal" : percent < 100 ? "Slow" : "Fast";
        return $"{name} ({percent:0}%)";
    }

    /// <summary>Qualitative intensity label plus the retained numeric percent.</summary>
    public static string DescribeIntensity(double percent)
    {
        var name = Math.Abs(percent - 100) < 0.001 ? "Medium" : percent < 100 ? "Gentle" : "Strong";
        return $"{name} ({percent:0}%)";
    }

    /// <summary>
    /// True when something actually animates. Reverse Appearance resolves to the
    /// appearance kind, so None on both must hide speed/intensity.
    /// </summary>
    public static bool Animates(DockVisibilityAnimationKind appearance, DockVisibilityAnimationKind? disappearance) =>
        appearance != DockVisibilityAnimationKind.None || (disappearance ?? appearance) != DockVisibilityAnimationKind.None;

    public static void PopulateAppearanceSelector(ComboBox selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        selector.Items.Clear();
        foreach (var kind in DockVisibilityAnimationCatalog.AllKinds)
            selector.Items.Add(MakeItem(kind.ToString(), DockVisibilityAnimationCatalog.DisplayName(kind)));
        selector.SelectedIndex = 0;
    }

    public static void PopulateDisappearanceSelector(ComboBox selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        selector.Items.Clear();
        selector.Items.Add(MakeItem(ReverseAppearanceTag, "Reverse Appearance"));
        foreach (var kind in DockVisibilityAnimationCatalog.AllKinds)
            selector.Items.Add(MakeItem(kind.ToString(), DockVisibilityAnimationCatalog.DisplayName(kind)));
        selector.SelectedIndex = 0;
    }

    public static string DescriptionFor(DockVisibilityAnimationKind kind) =>
        DockVisibilityAnimationCatalog.DescriptionFor(kind);

    public static string EffectiveDescription(DockVisibilityAnimationKind appearance, DockVisibilityAnimationKind? disappearance)
    {
        var effective = disappearance ?? appearance;
        var desc = DescriptionFor(effective);
        return disappearance is null ? $"Reverse Appearance: {desc}" : desc;
    }

    public static bool TrySelectAppearance(ComboBox selector, DockVisibilityAnimationKind kind) =>
        TrySelectTag(selector, kind.ToString());

    public static bool TrySelectDisappearance(ComboBox selector, DockVisibilityAnimationKind? kind) =>
        TrySelectTag(selector, kind?.ToString() ?? ReverseAppearanceTag);

    public static DockVisibilityAnimationKind SelectedAppearance(ComboBox selector, DockVisibilityAnimationKind fallback) =>
        TryParseKind(SelectedTag(selector), out var kind) ? kind : fallback;

    /// <summary>Returns null for Reverse Appearance.</summary>
    public static DockVisibilityAnimationKind? SelectedDisappearance(ComboBox selector)
    {
        var tag = SelectedTag(selector);
        if (string.Equals(tag, ReverseAppearanceTag, StringComparison.Ordinal)) return null;
        return TryParseKind(tag, out var kind) ? kind : null;
    }

    private static ComboBoxItem MakeItem(string tag, string name)
    {
        var item = new ComboBoxItem { Tag = tag, Content = name };
        System.Windows.Automation.AutomationProperties.SetName(item, name);
        return item;
    }

    private static string? SelectedTag(ComboBox selector) =>
        selector?.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : null;

    private static bool TrySelectTag(ComboBox selector, string tag)
    {
        foreach (var item in selector.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string value && string.Equals(value, tag, StringComparison.Ordinal))
            {
                selector.SelectedItem = item;
                return true;
            }
        }
        if (selector.Items.Count > 0) selector.SelectedIndex = 0;
        return false;
    }

    private static bool TryParseKind(string? tag, out DockVisibilityAnimationKind kind)
    {
        if (Enum.TryParse(tag, out kind) && Enum.IsDefined(kind)) return true;
        kind = default;
        return false;
    }
}
