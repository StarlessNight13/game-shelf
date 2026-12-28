using GameShelf.Core.Catalog;

namespace GameShelf.Core.Settings;

/// <summary>Preferences only; never supplies launch commands, credentials or artwork URLs.</summary>
public sealed record UserSettings
{
    public const double MinimumShelfItemScale = 0.5;
    public const double MaximumShelfItemScale = 1.5;
    public const double MinimumBoardHeight = 8;
    public const double MaximumBoardHeight = 120;
    public const double MinimumBoardWidth = 200;
    public const double MaximumBoardWidth = 4000;
    public const int MaximumBoardTextLength = 64;
    public const double MaximumBoardCornerRadius = 60;
    public const double MinimumDropdownFontSize = 10;
    public const double MaximumDropdownFontSize = 28;
    public const double DefaultDropdownFontSize = 14;
    public const double MinimumDockIconSize = 32;
    public const double MaximumDockIconSize = 64;
    public const double DefaultDockIconSize = 40;
    public const double DefaultDockWidth = 1040;
    public const double MinimumDockWidth = 320;
    public const double MaximumDockWidth = 7680;
    public const double DefaultDockHeight = 280;
    public const double MinimumDockHeight = 224;
    public const double MaximumDockHeight = 448;
    public const double DefaultDockHorizontalPosition = 0.5;
    public const double DefaultDockBottomOffset = 12;
    public const bool DefaultDockShadow = false;
    public const double MinimumDockShadowOpacity = 0;
    public const double MaximumDockShadowOpacity = 1;
    public const double DefaultDockShadowOpacity = 0.5;
    public const double MaximumDockBottomOffset = 200;
    public const double MaximumDockBottomSpace = 200;
    public const double MinimumDockHoverAnimationSpeedPercent = 50;
    public const double MaximumDockHoverAnimationSpeedPercent = 200;
    public const double DefaultDockHoverAnimationSpeedPercent = 100;
    public const double MinimumDockHoverAnimationIntensityPercent = 50;
    public const double MaximumDockHoverAnimationIntensityPercent = 150;
    public const double DefaultDockHoverAnimationIntensityPercent = 100;
    public const double MinimumDockLaunchAnimationSpeed = 0.5;
    public const double MaximumDockLaunchAnimationSpeed = 2.0;
    public const double DefaultDockLaunchAnimationSpeed = 1.0;
    public const double MinimumDockLaunchAnimationIntensity = 0.5;
    public const double MaximumDockLaunchAnimationIntensity = 1.5;
    public const double DefaultDockLaunchAnimationIntensity = 1.0;
    public const string DefaultDockLaunchAnimationColor = "#E11421";
    public const double MinimumDockAuroraBrightness = 0.5;
    public const double MaximumDockAuroraBrightness = 1.5;
    public const double DefaultDockAuroraBrightness = 1.0;
    public const double MinimumDockAuroraGlowHeight = 40;
    public const double MaximumDockAuroraGlowHeight = 140;
    public const double DefaultDockAuroraGlowHeight = 80;
    public const double MinimumDockAuroraMorphIntensity = 0.5;
    public const double MaximumDockAuroraMorphIntensity = 1.5;
    public const double DefaultDockAuroraMorphIntensity = 1.0;
    public const double MinimumDockVisibilityAnimationSpeedPercent = 50;
    public const double MaximumDockVisibilityAnimationSpeedPercent = 200;
    public const double DefaultDockVisibilityAnimationSpeedPercent = 100;
    public const double MinimumDockVisibilityAnimationIntensityPercent = 50;
    public const double MaximumDockVisibilityAnimationIntensityPercent = 150;
    public const double DefaultDockVisibilityAnimationIntensityPercent = 100;
    public const bool DefaultDockSmartAutoHide = false;
    public const double DefaultSoundEffectsVolumePercent = 50;
    public const bool DefaultDynamicAmbientLightingEnabled = false;
    public const double MinimumDynamicAmbientLightingIntensityPercent = 25;
    public const double MaximumDynamicAmbientLightingIntensityPercent = 150;
    public const double DefaultDynamicAmbientLightingIntensityPercent = 100;
    public const double MinimumDynamicAmbientLightingRadiusDip = 40;
    public const double MaximumDynamicAmbientLightingRadiusDip = 240;
    public const double DefaultDynamicAmbientLightingRadiusDip = 120;
    public const double MinimumDynamicAmbientLightingTransitionSpeedPercent = 50;
    public const double MaximumDynamicAmbientLightingTransitionSpeedPercent = 200;
    public const double DefaultDynamicAmbientLightingTransitionSpeedPercent = 100;
    public const string DefaultDockAuroraCustomColor1 = "#FF4D6D";
    public const string DefaultDockAuroraCustomColor2 = "#4D8BFF";
    public const string DefaultDockAuroraCustomColor3 = "#45E0B0";
    public const double MinimumTitleSizePercent = 75;
    public const double MaximumTitleSizePercent = 200;
    public const double DefaultTitleSizePercent = 100;
    public const int MaximumBoardImagePathLength = 1024;
    public int Version { get; init; } = 1;
    public bool InstalledLibrary { get; init; }
    public bool DesktopMode { get; init; } = true;
    public bool EnableShelfDragging { get; init; }
    public bool AutomaticArtwork { get; init; } = true;
    public string? MonitorDevice { get; init; }
    public double HorizontalPosition { get; init; } = 0.5;
    public double BottomOffset { get; init; } = 12;
    public double ShelfItemScale { get; init; } = 1;
    /// <summary>Shelf board under the cases, in units at 100% item size.</summary>
    public double BoardHeight { get; init; } = 28;
    /// <summary>0 fits the board to the cases; otherwise a fixed width at 100% item size.</summary>
    public double BoardWidth { get; init; }
    public string BoardColor { get; init; } = "#3A2D23";
    /// <summary>Optional local PNG/JPEG drawn over the board color; only ever decoded as an image.</summary>
    public string? BoardImagePath { get; init; }
    public string BoardText { get; init; } = "GAME SHELF";
    public string BoardTextColor { get; init; } = "#F2F0E9";
    /// <summary>Per-corner board radii, in units at 100% item size.</summary>
    public double BoardRadiusTopLeft { get; init; } = 2;
    public double BoardRadiusTopRight { get; init; } = 2;
    public double BoardRadiusBottomRight { get; init; } = 2;
    public double BoardRadiusBottomLeft { get; init; } = 2;
    /// <summary>Option text size in the board's dropdown; independent of Item size and the board.</summary>
    public double DropdownFontSize { get; init; } = DefaultDropdownFontSize;
    public LayoutMode Layout { get; init; } = LayoutMode.Shelf;
    // Retired layout preferences are retained only for old settings compatibility.
    public BubbleAppearance BubbleAppearance { get; init; } = BubbleAppearance.Circle;
    public BoardWidgetSettings BoardWidgets { get; init; } = new();
    public double BubbleHorizontalPosition { get; init; } = 1;
    public double BubbleVerticalPosition { get; init; } = 0;
    /// <summary>Legacy size retained for loading older settings; no longer exposed in Settings.</summary>
    public double DockIconSize { get; init; } = DefaultDockIconSize;
    public double DockWidthPercent { get; init; } = 100;
    public double DockCornerRadius { get; init; } = 20;
    private double? _dockHeight;
    private double? _dockWidth;
    /// <summary>Dock motion envelope height in DIPs; icons scale proportionally.</summary>
    public double DockHeight { get => _dockHeight ?? DockIconSize * 7; init => _dockHeight = value; }
    /// <summary>Horizontal viewport in DIPs, bounded by the selected work area.</summary>
    public double DockWidth { get => _dockWidth ?? DefaultDockWidth * DockIconSize / DefaultDockIconSize; init => _dockWidth = value; }
    /// <summary>Dock center across the selected monitor's work area, normalized to 0–1.</summary>
    public double DockHorizontalPosition { get; init; } = DefaultDockHorizontalPosition;
    /// <summary>Distance in DIPs between the dock and the selected work area's bottom edge.</summary>
    public double DockBottomOffset { get; init; } = DefaultDockBottomOffset;
    /// <summary>
    /// Free space in DIPs kept under the Dock, for bars that do not reserve room on the desktop. Separate from the
    /// retired <see cref="DockBottomOffset"/>, whose saved values never applied to the current Dock.
    /// </summary>
    public double DockBottomSpace { get; init; }
    public DockStyle DockStyle { get; init; } = DockStyle.Separate;
    /// <summary>Dock anchor shape: edge-connected (default) or floating above the work-area edge.</summary>
    public DockAnchorMode DockAnchorMode { get; init; } = DockAnchorMode.EdgeConnected;
    /// <summary>Dock tray background material; appearance only.</summary>
    public DockBackgroundKind DockBackground { get; init; } = DockBackgroundKind.Mica;
    public string DockBackgroundCustomColor { get; init; } = "#101214";
    public double DockBackgroundCustomOpacity { get; init; } = 0.72;
    public string DockBackgroundCustomTintColor { get; init; } = "#101214";
    public double DockBackgroundCustomTintOpacity { get; init; } = 0.72;
    public double DockBackgroundCustomLuminosity { get; init; } = 0.5;
    /// <summary>Shows the detached Dock tray shadow; the Connected style omits it.</summary>
    public bool DockShadow { get; init; } = DefaultDockShadow;
    /// <summary>Detached Dock shadow opacity, 0–1.</summary>
    public double DockShadowOpacity { get; init; } = DefaultDockShadowOpacity;
    /// <summary>Dock launch animation; appearance/feedback only, never a launch instruction.</summary>
    public DockLaunchAnimationKind DockLaunchAnimation { get; init; } = DockLaunchAnimationKind.SpringBounce;
    public double DockLaunchAnimationSpeed { get; init; } = DefaultDockLaunchAnimationSpeed;
    public double DockLaunchAnimationIntensity { get; init; } = DefaultDockLaunchAnimationIntensity;
    /// <summary>#RRGGBB or #AARRGGBB effect color; only kinds that support color use it.</summary>
    public string DockLaunchAnimationColor { get; init; } = DefaultDockLaunchAnimationColor;
    /// <summary>Shared Aurora ambient-light color source.</summary>
    public DockAuroraColorMode DockAuroraColorMode { get; init; } = DockAuroraColorMode.Rgb;
    public double DockAuroraBrightness { get; init; } = DefaultDockAuroraBrightness;
    /// <summary>Initial ambient glow spread above the taskbar, in logical pixels.</summary>
    public double DockAuroraGlowHeight { get; init; } = DefaultDockAuroraGlowHeight;
    public DockAuroraColorMovement DockAuroraColorMovement { get; init; } = DockAuroraColorMovement.Flowing;
    public string DockAuroraCustomColor1 { get; init; } = DefaultDockAuroraCustomColor1;
    public string DockAuroraCustomColor2 { get; init; } = DefaultDockAuroraCustomColor2;
    public string DockAuroraCustomColor3 { get; init; } = DefaultDockAuroraCustomColor3;
    /// <summary>Liquid Morph deformation amplitude multiplier.</summary>
    public double DockAuroraMorphIntensity { get; init; } = DefaultDockAuroraMorphIntensity;
    /// <summary>Dock appearance (show) visibility animation; appearance only.</summary>
    public DockVisibilityAnimationKind DockAppearanceAnimation { get; init; } = DockVisibilityAnimationKind.Unfold;
    /// <summary>Dock disappearance (hide) visibility animation; null means reverse Appearance.</summary>
    public DockVisibilityAnimationKind? DockDisappearanceAnimation { get; init; }
    /// <summary>Visibility animation speed as percent (100 = normal). Applies to Appearance and Disappearance.</summary>
    public double DockVisibilityAnimationSpeedPercent { get; init; } = DefaultDockVisibilityAnimationSpeedPercent;
    /// <summary>Visibility animation intensity as percent (100 = medium). Applies to Appearance and Disappearance.</summary>
    public double DockVisibilityAnimationIntensityPercent { get; init; } = DefaultDockVisibilityAnimationIntensityPercent;
    /// <summary>When true, Dock visibility animations are suppressed if Windows reduced motion is enabled.</summary>
    public bool DockRespectReducedMotion { get; init; } = true;
    /// <summary>Desktop-hosted Dock hides while another window overlaps it and returns when the space is clear; default off.</summary>
    public bool DockSmartAutoHide { get; init; } = DefaultDockSmartAutoHide;
    /// <summary>How the Dock reacts when a cover is hovered or focused.</summary>
    public DockHoverAnimationKind DockHoverAnimation { get; init; } = DockHoverAnimationKind.LiquidSwell;
    /// <summary>Hover animation speed as percent (100 = normal).</summary>
    public double DockHoverAnimationSpeedPercent { get; init; } = DefaultDockHoverAnimationSpeedPercent;
    /// <summary>Hover animation effect strength as percent (100 = normal); cover widths do not depend on it.</summary>
    public double DockHoverAnimationIntensityPercent { get; init; } = DefaultDockHoverAnimationIntensityPercent;
    /// <summary>Dock idle animation while visible and not actively transitioning.</summary>
    public DockIdleAnimationKind DockIdleAnimation { get; init; } = DockIdleAnimationKind.None;
    /// <summary>Shared Shelf/Dock Dynamic Ambient Lighting around the active cover; appearance only, default off.</summary>
    public bool DynamicAmbientLightingEnabled { get; init; } = DefaultDynamicAmbientLightingEnabled;
    /// <summary>Ambient-light strength as percent (100 = medium).</summary>
    public double DynamicAmbientLightingIntensityPercent { get; init; } = DefaultDynamicAmbientLightingIntensityPercent;
    /// <summary>Ambient-light reach from the active cover, in DIPs.</summary>
    public double DynamicAmbientLightingRadiusDip { get; init; } = DefaultDynamicAmbientLightingRadiusDip;
    /// <summary>Ambient-light transition speed as percent (100 = normal).</summary>
    public double DynamicAmbientLightingTransitionSpeedPercent { get; init; } = DefaultDynamicAmbientLightingTransitionSpeedPercent;

    /// <summary>Retired Dock launch animation numeric values kept only for safe migration on load.</summary>
    public static bool IsRetiredDockLaunchAnimation(int rawValue) => rawValue is 1 or 3 or 5 or 7 or 8 or 9;

    /// <summary>Retired Dock visibility animation numeric values kept only for safe migration on load.</summary>
    public static bool IsRetiredDockVisibilityAnimation(int rawValue) => rawValue is 4 or 7 or 9 or 10 or 11;
    /// <summary>Installed font for game titles in both layouts; null keeps each layout's own font.</summary>
    public string? TitleFontFamily { get; init; }
    /// <summary>Game title size in both layouts, as percent of each layout's own size.</summary>
    public double TitleSizePercent { get; init; } = DefaultTitleSizePercent;
    public bool LaunchAtLogon { get; init; }
    /// <summary>Record play sessions on this PC. The history itself is stored apart from settings.</summary>
    public bool TrackPlaytime { get; init; } = true;
    /// <summary>Show the total and last played date that the local Steam client keeps for its games.</summary>
    public bool UseSteamPlaytime { get; init; } = true;
    public bool UsageSortingEnabled { get; init; } = true;
    /// <summary>Opt-in sounds for every layout.</summary>
    public bool SoundEffectsEnabled { get; init; }
    public double SoundEffectsVolumePercent { get; init; } = DefaultSoundEffectsVolumePercent;
    /// <summary>The built-in or saved pack that <see cref="Sounds"/> came from; only a label, since the pack may since have changed or gone.</summary>
    public string SoundPack { get; init; } = SoundSet.DefaultPack;
    /// <summary>The sounds that play. Kept here in full, so a missing pack file never silences or changes them.</summary>
    public SoundSet Sounds { get; init; } = new();
    // Each applies only while SoundEffectsEnabled is on.
    public bool HoverSoundEnabled { get; init; } = true;
    public bool LaunchSoundEnabled { get; init; } = true;
    public bool ErrorSoundEnabled { get; init; } = true;
    public bool MenuOpenSoundEnabled { get; init; } = true;
    public bool MenuCloseSoundEnabled { get; init; } = true;
    public bool DetailsOpenSoundEnabled { get; init; } = true;
    public bool DetailsCloseSoundEnabled { get; init; } = true;
    /// <summary>Off by default, because Smart Auto-Hide can move the Dock often.</summary>
    public bool DockShowSoundEnabled { get; init; }
    public bool DockHideSoundEnabled { get; init; }
    public UsageSortDirection UsageSortDirection { get; init; } = UsageSortDirection.CenterOut;
    public Dictionary<string, long> GameLaunchCounts { get; init; } = new(StringComparer.Ordinal);
    public string[] GameOrder { get; init; } = [];
    public string[] HiddenGames { get; init; } = [];
    public Dictionary<string, GameMetadata> Metadata { get; init; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> ExecutableOverrides { get; init; } = new(StringComparer.Ordinal);

    public void Validate()
    {
        if (!Enum.IsDefined(UsageSortDirection) || !Enum.IsDefined(DockStyle) || !Enum.IsDefined(DockAnchorMode)
            || Version != 1 || !Enum.IsDefined(Layout) || !Enum.IsDefined(BubbleAppearance)
            || !double.IsFinite(HorizontalPosition) || HorizontalPosition is < 0 or > 1
            || !double.IsFinite(BottomOffset) || BottomOffset is < 0 or > 200
            || !double.IsFinite(ShelfItemScale) || ShelfItemScale is < MinimumShelfItemScale or > MaximumShelfItemScale
            || !double.IsFinite(BubbleHorizontalPosition) || BubbleHorizontalPosition is < 0 or > 1
            || !double.IsFinite(BubbleVerticalPosition) || BubbleVerticalPosition is < 0 or > 1
            || !double.IsFinite(DockIconSize) || DockIconSize is < MinimumDockIconSize or > MaximumDockIconSize
            || !double.IsFinite(DockWidthPercent) || DockWidthPercent is < 25 or > 100
            || !double.IsFinite(DockCornerRadius) || DockCornerRadius is < 0 or > 60
            || !double.IsFinite(DockWidth) || DockWidth is < MinimumDockWidth or > MaximumDockWidth
            || !double.IsFinite(DockHeight) || DockHeight is < MinimumDockHeight or > MaximumDockHeight
            || !double.IsFinite(DockHorizontalPosition) || DockHorizontalPosition is < 0 or > 1
            || !double.IsFinite(DockBottomOffset) || DockBottomOffset is < 0 or > MaximumDockBottomOffset
            || !double.IsFinite(DockBottomSpace) || DockBottomSpace is < 0 or > MaximumDockBottomSpace
            || !double.IsFinite(DockShadowOpacity) || DockShadowOpacity is < MinimumDockShadowOpacity or > MaximumDockShadowOpacity
            || !Enum.IsDefined(DockLaunchAnimation)
            || !double.IsFinite(DockLaunchAnimationSpeed) || DockLaunchAnimationSpeed is < MinimumDockLaunchAnimationSpeed or > MaximumDockLaunchAnimationSpeed
            || !double.IsFinite(DockLaunchAnimationIntensity) || DockLaunchAnimationIntensity is < MinimumDockLaunchAnimationIntensity or > MaximumDockLaunchAnimationIntensity
            || !IsHexColor(DockLaunchAnimationColor)
            || !Enum.IsDefined(DockAuroraColorMode) || !Enum.IsDefined(DockAuroraColorMovement)
            || !double.IsFinite(DockAuroraBrightness) || DockAuroraBrightness is < MinimumDockAuroraBrightness or > MaximumDockAuroraBrightness
            || !double.IsFinite(DockAuroraGlowHeight) || DockAuroraGlowHeight is < MinimumDockAuroraGlowHeight or > MaximumDockAuroraGlowHeight
            || !double.IsFinite(DockAuroraMorphIntensity) || DockAuroraMorphIntensity is < MinimumDockAuroraMorphIntensity or > MaximumDockAuroraMorphIntensity
            || !IsHexColor(DockAuroraCustomColor1) || !IsHexColor(DockAuroraCustomColor2) || !IsHexColor(DockAuroraCustomColor3)
            || !Enum.IsDefined(DockAppearanceAnimation)
            || (DockDisappearanceAnimation is { } disappearance && !Enum.IsDefined(disappearance))
            || !Enum.IsDefined(DockIdleAnimation)
            || !Enum.IsDefined(DockHoverAnimation)
            || !double.IsFinite(DockHoverAnimationSpeedPercent) || DockHoverAnimationSpeedPercent is < MinimumDockHoverAnimationSpeedPercent or > MaximumDockHoverAnimationSpeedPercent
            || !double.IsFinite(DockHoverAnimationIntensityPercent) || DockHoverAnimationIntensityPercent is < MinimumDockHoverAnimationIntensityPercent or > MaximumDockHoverAnimationIntensityPercent
            || !double.IsFinite(DockVisibilityAnimationSpeedPercent) || DockVisibilityAnimationSpeedPercent is < MinimumDockVisibilityAnimationSpeedPercent or > MaximumDockVisibilityAnimationSpeedPercent
            || !double.IsFinite(DockVisibilityAnimationIntensityPercent) || DockVisibilityAnimationIntensityPercent is < MinimumDockVisibilityAnimationIntensityPercent or > MaximumDockVisibilityAnimationIntensityPercent
            || !double.IsFinite(SoundEffectsVolumePercent) || SoundEffectsVolumePercent is < 0 or > 100
            || !SoundSet.IsPackId(SoundPack) || Sounds is null || !Sounds.IsValid
            || !double.IsFinite(DynamicAmbientLightingIntensityPercent) || DynamicAmbientLightingIntensityPercent is < MinimumDynamicAmbientLightingIntensityPercent or > MaximumDynamicAmbientLightingIntensityPercent
            || !double.IsFinite(DynamicAmbientLightingRadiusDip) || DynamicAmbientLightingRadiusDip is < MinimumDynamicAmbientLightingRadiusDip or > MaximumDynamicAmbientLightingRadiusDip
            || !double.IsFinite(DynamicAmbientLightingTransitionSpeedPercent) || DynamicAmbientLightingTransitionSpeedPercent is < MinimumDynamicAmbientLightingTransitionSpeedPercent or > MaximumDynamicAmbientLightingTransitionSpeedPercent
            || (TitleFontFamily is not null && !IsFontFamilyName(TitleFontFamily))
            || !double.IsFinite(TitleSizePercent) || TitleSizePercent is < MinimumTitleSizePercent or > MaximumTitleSizePercent
            || MonitorDevice is { Length: > 128 } || MonitorDevice?.Any(char.IsControl) == true)
            throw new InvalidDataException("Unsupported settings values.");
        if (!Enum.IsDefined(DockBackground) || !IsHexColor(DockBackgroundCustomColor) || !IsHexColor(DockBackgroundCustomTintColor)
            || !double.IsFinite(DockBackgroundCustomOpacity) || DockBackgroundCustomOpacity is < 0 or > 1
            || !double.IsFinite(DockBackgroundCustomTintOpacity) || DockBackgroundCustomTintOpacity is < 0 or > 1
            || !double.IsFinite(DockBackgroundCustomLuminosity) || DockBackgroundCustomLuminosity is < 0 or > 1)
            throw new InvalidDataException("Unsupported dock background values.");
        if (!double.IsFinite(BoardHeight) || BoardHeight is < MinimumBoardHeight or > MaximumBoardHeight
            || !double.IsFinite(BoardWidth) || (BoardWidth != 0 && BoardWidth is < MinimumBoardWidth or > MaximumBoardWidth)
            || !IsHexColor(BoardColor) || !IsHexColor(BoardTextColor)
            || new[] { BoardRadiusTopLeft, BoardRadiusTopRight, BoardRadiusBottomRight, BoardRadiusBottomLeft }
                .Any(radius => !double.IsFinite(radius) || radius is < 0 or > MaximumBoardCornerRadius)
            || !double.IsFinite(DropdownFontSize) || DropdownFontSize is < MinimumDropdownFontSize or > MaximumDropdownFontSize
            || BoardText is null || BoardText.Length > MaximumBoardTextLength || BoardText.Any(char.IsControl)
            || BoardImagePath is not null && (BoardImagePath.Length is 0 or > MaximumBoardImagePathLength
                || BoardImagePath.Any(char.IsControl) || !Path.IsPathFullyQualified(BoardImagePath)))
            throw new InvalidDataException("Unsupported shelf board values.");
        if (GameLaunchCounts is null || GameLaunchCounts.Count > 10000
            || GameLaunchCounts.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Key.Length > 256
                || p.Key.Any(char.IsControl) || p.Value < 0))
            throw new InvalidDataException("Invalid game usage counts.");
        foreach (var ids in new[] { GameOrder, HiddenGames })
            if (ids is null || ids.Length > 10000 || ids.Any(id => string.IsNullOrWhiteSpace(id)
                || id.Length > 256 || id.Any(char.IsControl)) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                throw new InvalidDataException("Invalid game preferences.");
        if (ExecutableOverrides is null || ExecutableOverrides.Count > 10000
            || ExecutableOverrides.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 512
                || pair.Key.Any(char.IsControl) || string.IsNullOrWhiteSpace(pair.Value)
                || pair.Value.Any(char.IsControl) || !Path.IsPathFullyQualified(pair.Value)
                || !pair.Value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Invalid executable preferences.");
        if (Metadata is null || Metadata.Count > 10000)
            throw new InvalidDataException("Invalid metadata preferences.");
        foreach (var (id, metadata) in Metadata)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || id.Any(char.IsControl) || metadata is null)
                throw new InvalidDataException("Invalid metadata preferences.");
            metadata.Validate();
        }
        BoardWidgets?.Validate();
        if (BoardWidgets is null) throw new InvalidDataException("Invalid board widget preferences.");
    }

    public bool IsSoundEnabled(SoundCue cue) => cue switch
    {
        SoundCue.Hover => HoverSoundEnabled,
        SoundCue.Launch => LaunchSoundEnabled,
        SoundCue.Error => ErrorSoundEnabled,
        SoundCue.MenuOpen => MenuOpenSoundEnabled,
        SoundCue.MenuClose => MenuCloseSoundEnabled,
        SoundCue.DetailsOpen => DetailsOpenSoundEnabled,
        SoundCue.DetailsClose => DetailsCloseSoundEnabled,
        SoundCue.DockShow => DockShowSoundEnabled,
        SoundCue.DockHide => DockHideSoundEnabled,
        _ => throw new ArgumentOutOfRangeException(nameof(cue))
    };

    /// <summary>A plain family name; path and URI characters could make WPF load a font from elsewhere.</summary>
    public static bool IsFontFamilyName(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 128
        && !value.Any(char.IsControl) && value.AsSpan().IndexOfAny("/\\:#") < 0;

    /// <summary>#RRGGBB or #AARRGGBB.</summary>
    public static bool IsHexColor(string? value) => value is { Length: 7 or 9 } && value[0] == '#'
        && value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    public GameEntry ApplyMetadata(GameEntry game) => Metadata.TryGetValue(game.Id, out var metadata)
        ? game with { Title = metadata.Title } : game;

    public IReadOnlyList<GameEntry> Project(IReadOnlyList<GameEntry> games)
    {
        var positions = GameOrder.Select((id, index) => (id, index)).ToDictionary(item => item.id, item => item.index, StringComparer.Ordinal);
        var hidden = HiddenGames.ToHashSet(StringComparer.Ordinal);
        // Stable ordering preserves the catalog order for newly discovered entries.
        var ordered = games.Where(game => !hidden.Contains(game.Id))
            .OrderBy(game => positions.GetValueOrDefault(game.Id, int.MaxValue)).Select(ApplyMetadata).ToArray();
        if (!UsageSortingEnabled) return ordered;
        var ranked = ordered.OrderByDescending(game => GameLaunchCounts.GetValueOrDefault(game.Id)).ToArray();
        var result = new GameEntry[ranked.Length];
        for (var rank = 0; rank < ranked.Length; rank++)
        {
            var index = UsageSortDirection switch
            {
                UsageSortDirection.LeftToRight => rank,
                UsageSortDirection.RightToLeft => ranked.Length - 1 - rank,
                // For even counts the left middle slot wins; alternate right, left, right.
                _ => rank % 2 == 0 ? (ranked.Length - 1) / 2 - rank / 2
                    : (ranked.Length - 1) / 2 + (rank + 1) / 2
            };
            result[index] = ranked[rank];
        }
        return result;
    }
}
