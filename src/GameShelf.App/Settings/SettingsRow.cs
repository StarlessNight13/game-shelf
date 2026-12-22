using System.Windows;
using System.Windows.Controls;

namespace GameShelf.App.Settings;

/// <summary>One row inside a settings group: glyph, header, secondary line and a trailing control (the content).</summary>
public sealed class SettingsRow : ContentControl
{
    public static readonly DependencyProperty GlyphProperty = Register(nameof(Glyph));
    public static readonly DependencyProperty HeaderProperty = Register(nameof(Header));
    public static readonly DependencyProperty DescriptionProperty = Register(nameof(Description));

    public string? Glyph { get => (string?)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string? Header { get => (string?)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public string? Description { get => (string?)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    private static DependencyProperty Register(string name) =>
        DependencyProperty.Register(name, typeof(string), typeof(SettingsRow), new PropertyMetadata(null));
}
