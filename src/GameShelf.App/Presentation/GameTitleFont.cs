using System.Windows.Media;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation;

/// <summary>One entry in the title font selector; a null name keeps each layout's own font.</summary>
internal sealed record GameTitleFontChoice(string? Name, string Label)
{
    public FontFamily Sample => GameTitleFont.Resolve(Name, GameTitleFont.ShelfDefault);
}

internal static class GameTitleFont
{
    internal const string ShelfDefault = "Segoe UI";
    internal const string DockDefault = "Inter, Segoe UI";
    /// <summary>Shelf title sizes at 100%.</summary>
    internal const double ShelfSpineSize = 19;
    internal const double ShelfCoverSize = 30;

    /// <summary>The layout's own font also covers a chosen font that is no longer installed.</summary>
    internal static FontFamily Resolve(string? name, string layoutDefault) =>
        new(name is not null && UserSettings.IsFontFamilyName(name) ? $"{name}, {layoutDefault}" : layoutDefault);

    /// <summary>Installed fonts, plus a saved one that is currently missing.</summary>
    internal static IReadOnlyList<GameTitleFontChoice> Choices(string? saved)
    {
        var choices = Fonts.SystemFontFamilies.Select(family => family.Source)
            .Where(UserSettings.IsFontFamilyName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(name => new GameTitleFontChoice(name, name))
            .Prepend(new(null, "Default"))
            .ToList();
        if (saved is not null && Find(choices, saved) is null) choices.Add(new(saved, saved + " (not installed)"));
        return choices;
    }

    internal static GameTitleFontChoice? Find(IEnumerable<GameTitleFontChoice> choices, string? name) =>
        choices.FirstOrDefault(choice => string.Equals(choice.Name, name, StringComparison.OrdinalIgnoreCase));
}
