using System.Windows.Controls;

namespace GameShelf.App.Settings;

/// <summary>A reusable category surface; the dialog owns navigation and its fixed footer.</summary>
public sealed class SettingsPage : ContentControl;

/// <summary>Stable navigation entries; mode-specific pages hide outside their layout.</summary>
public enum SettingsCategory
{
    General,
    /// <summary>Shown only while sound effects are on.</summary>
    Sounds,
    ShelfOptions,
    DockOptions,
    Library,
    Artwork,
    Appearance
}
