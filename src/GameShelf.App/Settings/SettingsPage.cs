using System.Windows.Controls;

namespace GameShelf.App.Settings;

/// <summary>A reusable category surface; the dialog owns navigation and its fixed footer.</summary>
public sealed class SettingsPage : HeaderedContentControl;

/// <summary>Stable navigation entries; mode-specific pages hide outside their layout.</summary>
public enum SettingsCategory
{
    General,
    ShelfOptions,
    DockOptions,
    Library,
    Artwork,
    Appearance
}
