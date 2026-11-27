namespace GameShelf.Core.Settings;

public enum BoardWidgetKind { GameCount, LibraryLabel, Search, Favorites, SourceFilter, Settings, Menu }
public enum BoardWidgetZone { Left, Center, Right }
public enum BoardMaterial { Classic, DarkMetal, WarmWood, FrostedGlass }
public enum ImageCropMode { Fit, Fill, Stretch }
public enum ImagePosition { Center, Top, Bottom, Left, Right }
public enum BoardFontWeight { Normal, Medium, SemiBold, Bold }

public sealed record BoardWidget(BoardWidgetKind Kind, bool Enabled, BoardWidgetZone Zone, int Order);

/// <summary>Appearance only. FrostedGlass is a color/material choice; it does not enable blur.</summary>
public sealed record BoardAppearance
{
    public BoardMaterial Material { get; init; } = BoardMaterial.Classic;
    public double Opacity { get; init; } = 1;
    public string BorderColor { get; init; } = "#B0121418";
    public double BorderThickness { get; init; } = 1;
    public double CornerRadius { get; init; } = 2;
    public bool Shadow { get; init; } = true;
    public bool Highlight { get; init; } = true;
    public string FontFamily { get; init; } = "Segoe UI";
    public double FontSize { get; init; } = 14;
    public BoardFontWeight FontWeight { get; init; } = BoardFontWeight.Bold;
    public double Spacing { get; init; } = 8;
    public ImageCropMode ImageCrop { get; init; } = ImageCropMode.Fill;
    public ImagePosition ImagePosition { get; init; } = ImagePosition.Center;
    public bool LinkMenuColors { get; init; } = true;
    public string MenuBackground { get; init; } = "#B0121418";
    public string MenuTextColor { get; init; } = "#F2F0E9";
    public double MenuSpacing { get; init; } = 8;
    public string Text { get; init; } = "GAME SHELF";
    public double TextSpacing { get; init; }

    public void Validate()
    {
        if (!Enum.IsDefined(Material) || !Enum.IsDefined(FontWeight) || !Enum.IsDefined(ImageCrop) || !Enum.IsDefined(ImagePosition)
            || !double.IsFinite(Opacity) || Opacity is < 0 or > 1
            || !double.IsFinite(BorderThickness) || BorderThickness is < 0 or > 12
            || !double.IsFinite(CornerRadius) || CornerRadius is < 0 or > UserSettings.MaximumBoardCornerRadius
            || !double.IsFinite(FontSize) || FontSize is < UserSettings.MinimumDropdownFontSize or > 72
            || !double.IsFinite(Spacing) || Spacing is < 0 or > 64
            || !double.IsFinite(MenuSpacing) || MenuSpacing is < 0 or > 64
            || !double.IsFinite(TextSpacing) || TextSpacing is < -4 or > 32
            || !UserSettings.IsHexColor(BorderColor) || !UserSettings.IsHexColor(MenuBackground) || !UserSettings.IsHexColor(MenuTextColor)
            || FontFamily is null || FontFamily.Length is 0 or > 128 || FontFamily.Any(char.IsControl)
            || Text is null || Text.Length > UserSettings.MaximumBoardTextLength || Text.Any(char.IsControl))
            throw new InvalidDataException("Unsupported board appearance values.");
    }
}

public sealed record BoardWidgetSettings
{
    public BoardAppearance Appearance { get; init; } = new();
    public BoardWidget[] Widgets { get; init; } = BoardWidgetDefaults.Create();
    public string[] FavoriteIds { get; init; } = [];
    public void Validate()
    {
        if (Appearance is null) throw new InvalidDataException("Invalid board appearance.");
        Appearance.Validate();
        if (Widgets is null || Widgets.Length != Enum.GetValues<BoardWidgetKind>().Length || Widgets.Any(w => w is null)
            || Widgets.Select(w => w?.Kind).Distinct().Count() != Widgets.Length
            || Enum.GetValues<BoardWidgetKind>().Except(Widgets.Select(w => w.Kind)).Any()
            || Widgets.Any(w => w is null || !Enum.IsDefined(w.Kind) || !Enum.IsDefined(w.Zone) || w.Order is < 0 or > 1000)
            || FavoriteIds is null || FavoriteIds.Length > 10000 || FavoriteIds.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 256 || id.Any(char.IsControl))
            || FavoriteIds.Distinct(StringComparer.Ordinal).Count() != FavoriteIds.Length)
            throw new InvalidDataException("Unsupported board widget values.");
    }
}

/// <summary>Reusable visual preset; deliberately excludes library, favorite, credential, placement and launch data.</summary>
public sealed record BoardStylePreset
{
    public int Version { get; init; } = 1;
    public string Name { get; init; } = "Custom";
    public BoardAppearance Appearance { get; init; } = new();
    public BoardWidget[] Widgets { get; init; } = BoardWidgetDefaults.Create();
    public double BoardHeight { get; init; } = 28;
    public double BoardWidth { get; init; }
    public string BoardColor { get; init; } = "#3A2D23";
    public string? BoardImagePath { get; init; }
    public string BoardText { get; init; } = "GAME SHELF";
    public string BoardTextColor { get; init; } = "#F2F0E9";
    public double BoardRadiusTopLeft { get; init; } = 2;
    public double BoardRadiusTopRight { get; init; } = 2;
    public double BoardRadiusBottomRight { get; init; } = 2;
    public double BoardRadiusBottomLeft { get; init; } = 2;
    public double DropdownFontSize { get; init; } = UserSettings.DefaultDropdownFontSize;

    public static BoardStylePreset Capture(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        return new() { Appearance = settings.BoardWidgets.Appearance, Widgets = settings.BoardWidgets.Widgets.ToArray(),
            BoardHeight = settings.BoardHeight, BoardWidth = settings.BoardWidth, BoardColor = settings.BoardColor,
            BoardImagePath = settings.BoardImagePath, BoardText = settings.BoardText, BoardTextColor = settings.BoardTextColor,
            BoardRadiusTopLeft = settings.BoardRadiusTopLeft, BoardRadiusTopRight = settings.BoardRadiusTopRight,
            BoardRadiusBottomRight = settings.BoardRadiusBottomRight, BoardRadiusBottomLeft = settings.BoardRadiusBottomLeft,
            DropdownFontSize = settings.DropdownFontSize };
    }

    public UserSettings ApplyTo(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Validate();
        return settings with { BoardWidgets = settings.BoardWidgets with { Appearance = Appearance, Widgets = Widgets.ToArray() },
            BoardHeight = BoardHeight, BoardWidth = BoardWidth, BoardColor = BoardColor, BoardImagePath = BoardImagePath,
            BoardText = BoardText, BoardTextColor = BoardTextColor, BoardRadiusTopLeft = BoardRadiusTopLeft,
            BoardRadiusTopRight = BoardRadiusTopRight, BoardRadiusBottomRight = BoardRadiusBottomRight,
            BoardRadiusBottomLeft = BoardRadiusBottomLeft, DropdownFontSize = DropdownFontSize };
    }

    public void Validate()
    {
        if (Version != 1 || Name is null || Name.Length is 0 or > 64 || Name.Any(char.IsControl)
            || BoardImagePath is not null && (BoardImagePath.Length is 0 or > UserSettings.MaximumBoardImagePathLength
                || BoardImagePath.Any(char.IsControl) || !Path.IsPathFullyQualified(BoardImagePath)))
            throw new InvalidDataException("Unsupported board style preset values.");
        new BoardWidgetSettings { Appearance = Appearance, Widgets = Widgets }.Validate();
        new UserSettings { BoardHeight = BoardHeight, BoardWidth = BoardWidth, BoardColor = BoardColor,
            BoardImagePath = BoardImagePath, BoardText = BoardText, BoardTextColor = BoardTextColor,
            BoardRadiusTopLeft = BoardRadiusTopLeft, BoardRadiusTopRight = BoardRadiusTopRight,
            BoardRadiusBottomRight = BoardRadiusBottomRight, BoardRadiusBottomLeft = BoardRadiusBottomLeft,
            DropdownFontSize = DropdownFontSize }.Validate();
    }
}

internal static class BoardWidgetDefaults
{
    public static BoardWidget[] Create() => Enum.GetValues<BoardWidgetKind>()
        .Select((kind, index) => new BoardWidget(kind, kind == BoardWidgetKind.GameCount,
            kind == BoardWidgetKind.GameCount ? BoardWidgetZone.Center : BoardWidgetZone.Right, index)).ToArray();
}
