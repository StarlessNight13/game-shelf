using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Controls.Primitives;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using GameShelf.App.Hosting;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;
using GameShelf.App.Controls;
using GameShelf.App.Artwork;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Presentation.LaunchAnimations;

namespace GameShelf.App.Settings;

public partial class SettingsWindow : Window
{
    private static readonly UserSettings Defaults = new();
    private readonly SettingsSession _session;
    private readonly ObservableCollection<GamePreference> _rows;
    private readonly Func<Task> _applied;
    private readonly Action? _previewEnded;
    private readonly Func<UserSettings, DockVisibilityDirection?, string>? _previewAnimation;
    private readonly Action? _cancelAnimationPreview;
    private readonly Func<UserSettings, Task>? _rollbackApplied;
    private readonly IReadOnlyList<GameEntry> _games;
    private readonly IReadOnlyList<DesktopMonitor> _monitors;
    private string? _savedDraft;
    private bool _saveRefreshQueued;
    private bool _saving;
    private bool _committed;
    private bool _runtimeApplied;
    private bool _rollingBack;
    private bool _startupReadable;
    private readonly ArtworkConnection? _connection;
    private readonly AutomaticArtworkQueue? _artworkQueue;
    // XAML selections (for example the artwork filter) raise Changed handlers while
    // InitializeComponent is still creating the remaining named controls.
    private bool _ready;
    private bool _systemParametersSubscribed;
    private bool? _dockLaunchAnimationReducedMotionOverride;
    private readonly Action<string?>? _editArtwork;
    private CancellationTokenSource? _keyWork;
    public bool IsSaving => _saving || _rollingBack;

    public SettingsWindow(SettingsSession session, IReadOnlyList<GameEntry> games,
        IReadOnlyList<DesktopMonitor> monitors, Func<Task> applied, ArtworkConnection? connection = null,
        AutomaticArtworkQueue? artworkQueue = null, Action<string?>? editArtwork = null, string? sources = null, bool artworkPage = false,
        Action? previewEnded = null, bool previewStarted = false, string? styleDataDirectory = null,
        Func<UserSettings, Task>? rollbackApplied = null,
        Func<UserSettings, DockVisibilityDirection?, string>? previewAnimation = null, Action? cancelAnimationPreview = null)
    {
        InitializeComponent();
        _previewAnimation = previewAnimation;
        _cancelAnimationPreview = cancelAnimationPreview;
        _session = session; _applied = applied; _previewEnded = previewEnded; _rollbackApplied = rollbackApplied; _games = games; _monitors = monitors;
        _connection = connection; _artworkQueue = artworkQueue; _editArtwork = editArtwork;
        var styleRoot = styleDataDirectory ?? (Application.Current as App)?.DataDirectory;
        if (!previewStarted) _session.BeginPreview();
        _rows = [];
        Games.ItemsSource = _rows;
        PopulateDockLaunchAnimationSelector();
        PopulateDockVisibilityAnimationSelectors();
        _ready = true;
        Populate();
        _savedDraft = DraftFingerprint();
        RefreshSaveState();
        AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => QueueSaveRefresh()), true);
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(DraftChanged), true);
        AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(DraftChanged), true);
        AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, _) => QueueSaveRefresh()), true);
        AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => QueueSaveRefresh()), true);
        _rows.CollectionChanged += (_, _) => QueueSaveRefresh();
        SourcesStatus.Text = sources ?? "Source details become available after refreshing the library.";
        if (_connection is not null) _connection.Changed += ArtworkState_Changed;
        if (_artworkQueue is not null) _artworkQueue.Changed += ArtworkState_Changed;
        UpdateArtworkState();
        InitializeUpdates(styleRoot);
        ShowCategory(artworkPage ? SettingsCategory.Artwork : SettingsCategory.General);
        Loaded += SettingsWindow_Loaded;
        Unloaded += SettingsWindow_Unloaded;
        Closing += Closing_Rollback;
        Closed += (_, _) =>
        {
            _cancelAnimationPreview?.Invoke();
            UnsubscribeFromSystemParameters();
            CloseUpdates();
            _keyWork?.Cancel(); ApiKey.Clear();
            if (_connection is not null) _connection.Changed -= ArtworkState_Changed;
            if (_artworkQueue is not null) _artworkQueue.Changed -= ArtworkState_Changed;
        };
    }

    private string DraftFingerprint() => JsonSerializer.Serialize(new
    {
        Preferences = Draft(),
        // Keep invalid/unnormalized edits dirty so Save can validate them.
        Colors = new[] { DockBackgroundCustomColor.Text, DockBackgroundCustomTintColor.Text,
            DockLaunchAnimationColor.Text, DockAuroraCustomColor1.Text,
            DockAuroraCustomColor2.Text, DockAuroraCustomColor3.Text }
    });

    private void DraftChanged(object sender, RoutedEventArgs e) => QueueSaveRefresh();

    private void QueueSaveRefresh()
    {
        if (_saveRefreshQueued) return;
        _saveRefreshQueued = true;
        // Checkbox bindings must update their source before reading the draft.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _saveRefreshQueued = false;
            RefreshSaveState();
        }));
    }

    private void RefreshSaveState() => Save.IsEnabled = !_saving && !_rollingBack && !_committed
        && _session.Loaded.CanSave && _savedDraft != DraftFingerprint();

    private void Populate()
    {
        var current = _session.Current;
        Installed.IsChecked = current.InstalledLibrary;
        UsageSorting.IsChecked = current.UsageSortingEnabled;
        UsageDirection.SelectedIndex = (int)current.UsageSortDirection;
        Desktop.IsChecked = current.DesktopMode;
        AutomaticArtwork.IsChecked = current.AutomaticArtwork;
        var layout = current.Layout;
        var unsupportedSaved = layout == LayoutMode.Carousel;
        if (unsupportedSaved) layout = LayoutMode.Shelf;
        LayoutShelf.IsChecked = layout == LayoutMode.Shelf;
        LayoutDock.IsChecked = layout == LayoutMode.Dock;
        UpdateLayoutCategoryVisibility();
        if (unsupportedSaved) Status.Text += " Saved layout is a planned mode currently shown as Shelf.";
        Horizontal.Value = current.HorizontalPosition;
        Bottom.Value = current.BottomOffset;
        DockWidthSlider.Value = current.DockWidthPercent;
        DockHeightSlider.Value = current.DockHeight;
        DockCornerRadiusSlider.Value = current.DockCornerRadius;
        DockHorizontalPositionSlider.Value = current.DockHorizontalPosition;
        DockBottomOffsetSlider.Value = current.DockBottomOffset;
        DockStyleSelector.SelectedIndex = (int)current.DockStyle;
        SelectDockAnchorMode(current.DockAnchorMode);
        SelectDockCoverMode(current.DockCoverMode);
        DockBackgroundCustomColor.Text = current.DockBackgroundCustomColor;
        DockBackgroundCustomOpacitySlider.Value = current.DockBackgroundCustomOpacity;
        DockBackgroundCustomTintColor.Text = current.DockBackgroundCustomTintColor;
        DockBackgroundCustomTintOpacitySlider.Value = current.DockBackgroundCustomTintOpacity;
        DockBackgroundCustomLuminositySlider.Value = current.DockBackgroundCustomLuminosity;
        DockBackgroundSettingsHelper.TrySelectByTag(DockBackgroundSelector, current.DockBackground);
        DockShadow.IsChecked = current.DockShadow;
        DockShadowSlider.Value = current.DockShadowOpacity;
        DockVisibilityAnimationSpeedSlider.Value = current.DockVisibilityAnimationSpeedPercent;
        DockVisibilityAnimationIntensitySlider.Value = current.DockVisibilityAnimationIntensityPercent;
        DockRespectReducedMotion.IsChecked = current.DockRespectReducedMotion;
        DockVisibilityAnimationSettingsHelper.TrySelectAppearance(DockAppearanceAnimationSelector, current.DockAppearanceAnimation);
        DockVisibilityAnimationSettingsHelper.TrySelectDisappearance(DockDisappearanceAnimationSelector, current.DockDisappearanceAnimation);
        DockLaunchAnimationSpeedSlider.Value = current.DockLaunchAnimationSpeed;
        DockLaunchAnimationIntensitySlider.Value = current.DockLaunchAnimationIntensity;
        DockLaunchAnimationColor.Text = current.DockLaunchAnimationColor;
        DockLaunchAnimationSettingsHelper.TrySelectByTag(DockLaunchAnimationSelector, current.DockLaunchAnimation);
        DockAuroraBrightnessSlider.Value = current.DockAuroraBrightness;
        DockAuroraGlowHeightSlider.Value = current.DockAuroraGlowHeight;
        DockAuroraCustomColor1.Text = current.DockAuroraCustomColor1;
        DockAuroraCustomColor2.Text = current.DockAuroraCustomColor2;
        DockAuroraCustomColor3.Text = current.DockAuroraCustomColor3;
        DockAuroraMorphIntensitySlider.Value = current.DockAuroraMorphIntensity;
        DockLaunchAnimationSettingsHelper.TrySelectAuroraColorMode(DockAuroraColorModeSelector, current.DockAuroraColorMode);
        DockLaunchAnimationSettingsHelper.TrySelectAuroraColorMovement(DockAuroraColorMovementSelector, current.DockAuroraColorMovement);
        UpdateDockOptions();
        UpdateDockVisibilityAnimationDescriptions();
        ItemSize.Value = current.ShelfItemScale * 100;
        var choices = new List<MonitorChoice> { new(null, "Follow primary display") };
        choices.AddRange(_monitors.Select(monitor => new MonitorChoice(monitor.DeviceName, monitor.ToString())));
        if (current.MonitorDevice is { } missing && !_monitors.Any(monitor => monitor.DeviceName == missing))
            choices.Add(new(missing, missing + " (unavailable; using primary)"));
        Monitors.ItemsSource = choices;
        DockMonitors.ItemsSource = choices;
        var selectedMonitor = choices.FirstOrDefault(monitor => monitor.DeviceName == current.MonitorDevice) ?? choices.FirstOrDefault();
        Monitors.SelectedItem = selectedMonitor;
        DockMonitors.SelectedItem = selectedMonitor;
        _rows.Clear();
        var byId = _games.ToDictionary(game => game.Id, StringComparer.Ordinal);
        var ids = current.GameOrder.Concat(_games.Select(game => game.Id)).Concat(current.HiddenGames).Distinct(StringComparer.Ordinal);
        foreach (var id in ids)
            _rows.Add(new(id, byId.TryGetValue(id, out var game) ? game.Title + " · " + game.Platform : id + " (currently absent)",
                !current.HiddenGames.Contains(id, StringComparer.Ordinal)));
        Status.Text = _session.Loaded.Warning ?? "Preview shows unsaved preferences; Save keeps them. Artwork and manual executables keep their own saved choices.";
        try
        {
            Startup.IsChecked = _session.Startup.IsEnabled;
            Startup.IsEnabled = _session.Startup.CanConfigure;
            _startupReadable = _session.Startup.CanConfigure;
            if (!_startupReadable) Status.Text += " Logon startup is unavailable with an isolated data folder.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Startup.IsEnabled = false; _startupReadable = false; Status.Text += " Windows startup state is unavailable; other preferences can still be saved."; }
        RefreshSaveState();
    }

    private void UsageDirection_Changed(object sender, SelectionChangedEventArgs e) => QueueSaveRefresh();

    private void UsageSorting_Changed(object sender, RoutedEventArgs e)
    {
        if (ManualOrderButtons is not null) ManualOrderButtons.IsEnabled = UsageSorting.IsChecked != true;
    }

    private void Move(int delta)
    {
        if (UsageSorting.IsChecked == true) return;
        var index = Games.SelectedIndex;
        if (index < 0 || index + delta < 0 || index + delta >= _rows.Count) return;
        _rows.Move(index, index + delta);
        Games.SelectedIndex = index + delta;
        Games.ScrollIntoView(Games.SelectedItem);
    }
    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(1);


    private void ResetSlider_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _rollingBack || sender is not Button { Tag: Slider slider }) return;
        slider.Value = slider.Name switch
        {
            "ItemSize" => Defaults.ShelfItemScale * 100,
            "Horizontal" => Defaults.HorizontalPosition,
            "Bottom" => Defaults.BottomOffset,
            "DockWidthSlider" => Defaults.DockWidthPercent,
            "DockHeightSlider" => Defaults.DockHeight,
            "DockCornerRadiusSlider" => Defaults.DockCornerRadius,
            "DockHorizontalPositionSlider" => Defaults.DockHorizontalPosition,
            "DockBottomOffsetSlider" => Defaults.DockBottomOffset,
            "DockBackgroundCustomOpacitySlider" => Defaults.DockBackgroundCustomOpacity,
            "DockBackgroundCustomTintOpacitySlider" => Defaults.DockBackgroundCustomTintOpacity,
            "DockBackgroundCustomLuminositySlider" => Defaults.DockBackgroundCustomLuminosity,
            "DockShadowSlider" => Defaults.DockShadowOpacity,
            "DockLaunchAnimationSpeedSlider" => Defaults.DockLaunchAnimationSpeed,
            "DockLaunchAnimationIntensitySlider" => Defaults.DockLaunchAnimationIntensity,
            "DockVisibilityAnimationSpeedSlider" => Defaults.DockVisibilityAnimationSpeedPercent,
            "DockVisibilityAnimationIntensitySlider" => Defaults.DockVisibilityAnimationIntensityPercent,
            "DockAuroraBrightnessSlider" => Defaults.DockAuroraBrightness,
            "DockAuroraGlowHeightSlider" => Defaults.DockAuroraGlowHeight,
            "DockAuroraMorphIntensitySlider" => Defaults.DockAuroraMorphIntensity,
            _ => slider.Value
        };
        QueueSaveRefresh();
    }

    private void ResetOptions_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _rollingBack || sender is not Button { Tag: string group }) return;
        switch (group)
        {
            case "General":
                Desktop.IsChecked = Defaults.DesktopMode;
                if (Startup.IsEnabled) Startup.IsChecked = Defaults.LaunchAtLogon;
                break;
            case "Shelf":
                ItemSize.Value = Defaults.ShelfItemScale * 100;
                Horizontal.Value = Defaults.HorizontalPosition;
                Bottom.Value = Defaults.BottomOffset;
                Monitors.SelectedIndex = 0;
                break;
            case "Library":
                Installed.IsChecked = Defaults.InstalledLibrary;
                UsageSorting.IsChecked = Defaults.UsageSortingEnabled;
                UsageDirection.SelectedIndex = (int)Defaults.UsageSortDirection;
                break;
            case "Artwork": AutomaticArtwork.IsChecked = Defaults.AutomaticArtwork; break;
            case "Layout": LayoutShelf.IsChecked = true; break;
            case "DockAppearance":
                SelectDockCoverMode(Defaults.DockCoverMode);
                SelectDockAnchorMode(Defaults.DockAnchorMode);
                DockCornerRadiusSlider.Value = Defaults.DockCornerRadius;
                break;
            case "DockPlacement":
                DockWidthSlider.Value = Defaults.DockWidthPercent;
                DockHeightSlider.Value = Defaults.DockHeight;
                DockHorizontalPositionSlider.Value = Defaults.DockHorizontalPosition;
                DockMonitors.SelectedIndex = 0;
                break;
            case "LaunchAnimation":
                DockLaunchAnimationSettingsHelper.TrySelectByTag(DockLaunchAnimationSelector, Defaults.DockLaunchAnimation);
                DockLaunchAnimationSpeedSlider.Value = Defaults.DockLaunchAnimationSpeed;
                DockLaunchAnimationIntensitySlider.Value = Defaults.DockLaunchAnimationIntensity;
                DockLaunchAnimationColor.Text = Defaults.DockLaunchAnimationColor;
                DockAuroraMorphIntensitySlider.Value = Defaults.DockAuroraMorphIntensity;
                break;
            case "VisibilityAnimation":
                DockVisibilityAnimationSettingsHelper.TrySelectAppearance(DockAppearanceAnimationSelector, Defaults.DockAppearanceAnimation);
                DockVisibilityAnimationSettingsHelper.TrySelectDisappearance(DockDisappearanceAnimationSelector, Defaults.DockDisappearanceAnimation);
                DockVisibilityAnimationSpeedSlider.Value = Defaults.DockVisibilityAnimationSpeedPercent;
                DockVisibilityAnimationIntensitySlider.Value = Defaults.DockVisibilityAnimationIntensityPercent;
                DockRespectReducedMotion.IsChecked = Defaults.DockRespectReducedMotion;
                break;
            case "Aurora":
                DockLaunchAnimationSettingsHelper.TrySelectAuroraColorMode(DockAuroraColorModeSelector, Defaults.DockAuroraColorMode);
                DockLaunchAnimationSettingsHelper.TrySelectAuroraColorMovement(DockAuroraColorMovementSelector, Defaults.DockAuroraColorMovement);
                DockAuroraBrightnessSlider.Value = Defaults.DockAuroraBrightness;
                DockAuroraGlowHeightSlider.Value = Defaults.DockAuroraGlowHeight;
                DockAuroraCustomColor1.Text = Defaults.DockAuroraCustomColor1;
                DockAuroraCustomColor2.Text = Defaults.DockAuroraCustomColor2;
                DockAuroraCustomColor3.Text = Defaults.DockAuroraCustomColor3;
                break;
        }
        UpdateDockOptions();
        QueueSaveRefresh();
        Status.Text = "Defaults restored in the draft. Preview to see them or Save to keep them.";
    }

    private void ChooseColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TextBox target }) return;
        var color = ShelfBoardAppearance.ParseColor(target.Text.Trim()) ?? Colors.Black;
        var dialog = new BoardColorPicker(AutomationProperties.GetName(target), color) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            var picked = dialog.SelectedHexColor;
            // Dock custom colors/tints take transparency solely from their sliders.
            target.Text = ReferenceEquals(target, DockBackgroundCustomColor)
                || ReferenceEquals(target, DockBackgroundCustomTintColor)
                || ReferenceEquals(target, DockLaunchAnimationColor)
                || ReferenceEquals(target, DockAuroraCustomColor1)
                || ReferenceEquals(target, DockAuroraCustomColor2)
                || ReferenceEquals(target, DockAuroraCustomColor3)
                    ? DockBackgroundSettingsHelper.NormalizePickerColor(picked)
                    : picked;
        }
    }

    private void ResetDock_Click(object sender, RoutedEventArgs e)
    {
        DockWidthSlider.Value = 100;
        DockHeightSlider.Value = UserSettings.DefaultDockHeight;
        DockCornerRadiusSlider.Value = Defaults.DockCornerRadius;
        DockHorizontalPositionSlider.Value = UserSettings.DefaultDockHorizontalPosition;
        DockBottomOffsetSlider.Value = UserSettings.DefaultDockBottomOffset;
        DockStyleSelector.SelectedIndex = 0;
        SelectDockAnchorMode(DockAnchorMode.EdgeConnected);
        SelectDockCoverMode(DockCoverMode.LiquidBleed);
        DockBackgroundCustomColor.Text = Defaults.DockBackgroundCustomColor;
        DockBackgroundCustomOpacitySlider.Value = Defaults.DockBackgroundCustomOpacity;
        DockBackgroundCustomTintColor.Text = Defaults.DockBackgroundCustomTintColor;
        DockBackgroundCustomTintOpacitySlider.Value = Defaults.DockBackgroundCustomTintOpacity;
        DockBackgroundCustomLuminositySlider.Value = Defaults.DockBackgroundCustomLuminosity;
        DockBackgroundSettingsHelper.TrySelectByTag(DockBackgroundSelector, Defaults.DockBackground);
        DockShadow.IsChecked = UserSettings.DefaultDockShadow;
        DockShadowSlider.Value = UserSettings.DefaultDockShadowOpacity;
        DockVisibilityAnimationSpeedSlider.Value = UserSettings.DefaultDockVisibilityAnimationSpeedPercent;
        DockVisibilityAnimationIntensitySlider.Value = UserSettings.DefaultDockVisibilityAnimationIntensityPercent;
        DockRespectReducedMotion.IsChecked = Defaults.DockRespectReducedMotion;
        DockVisibilityAnimationSettingsHelper.TrySelectAppearance(DockAppearanceAnimationSelector, Defaults.DockAppearanceAnimation);
        DockVisibilityAnimationSettingsHelper.TrySelectDisappearance(DockDisappearanceAnimationSelector, Defaults.DockDisappearanceAnimation);
        UpdateDockVisibilityAnimationDescriptions();
        DockLaunchAnimationSpeedSlider.Value = UserSettings.DefaultDockLaunchAnimationSpeed;
        DockLaunchAnimationIntensitySlider.Value = UserSettings.DefaultDockLaunchAnimationIntensity;
        DockLaunchAnimationColor.Text = UserSettings.DefaultDockLaunchAnimationColor;
        DockLaunchAnimationSettingsHelper.TrySelectByTag(DockLaunchAnimationSelector, Defaults.DockLaunchAnimation);
        DockAuroraBrightnessSlider.Value = UserSettings.DefaultDockAuroraBrightness;
        DockAuroraGlowHeightSlider.Value = UserSettings.DefaultDockAuroraGlowHeight;
        DockAuroraCustomColor1.Text = UserSettings.DefaultDockAuroraCustomColor1;
        DockAuroraCustomColor2.Text = UserSettings.DefaultDockAuroraCustomColor2;
        DockAuroraCustomColor3.Text = UserSettings.DefaultDockAuroraCustomColor3;
        DockAuroraMorphIntensitySlider.Value = UserSettings.DefaultDockAuroraMorphIntensity;
        DockLaunchAnimationSettingsHelper.TrySelectAuroraColorMode(DockAuroraColorModeSelector, DockAuroraColorMode.Rgb);
        DockLaunchAnimationSettingsHelper.TrySelectAuroraColorMovement(DockAuroraColorMovementSelector, DockAuroraColorMovement.Flowing);
        UpdateDockOptions();
        Status.Text = $"Dock options reset to their defaults: Edge-Connected anchor, Liquid Bleed covers, 40 DIP icons, centered position. Launch animation reset to {DockLaunchAnimationCatalog.Get(Defaults.DockLaunchAnimation).DisplayName}. Visibility animation reset to Unfold / Reverse Appearance.";
    }

    private static DockAnchorMode NormalizeDockAnchorMode(DockAnchorMode mode) =>
        Enum.IsDefined(mode) ? mode : DockAnchorMode.EdgeConnected;

    private static DockCoverMode NormalizeDockCoverMode(DockCoverMode mode) =>
        Enum.IsDefined(mode) ? mode : DockCoverMode.LiquidBleed;

    private void SelectDockAnchorMode(DockAnchorMode mode)
    {
        mode = NormalizeDockAnchorMode(mode);
        DockAnchorModeFloating.IsChecked = mode == DockAnchorMode.Floating;
        DockAnchorModeEdgeConnected.IsChecked = mode == DockAnchorMode.EdgeConnected;
    }

    private void SelectDockCoverMode(DockCoverMode mode)
    {
        mode = NormalizeDockCoverMode(mode);
        DockCoverModeLiquidBleed.IsChecked = mode == DockCoverMode.LiquidBleed;
        DockCoverModeCircles.IsChecked = mode == DockCoverMode.Circles;
    }

    private DockAnchorMode SelectedDockAnchorMode() =>
        DockAnchorModeFloating?.IsChecked == true ? DockAnchorMode.Floating : DockAnchorMode.EdgeConnected;

    private DockCoverMode SelectedDockCoverMode() =>
        DockCoverModeCircles?.IsChecked == true ? DockCoverMode.Circles : DockCoverMode.LiquidBleed;
    private void DockLiquidMode_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        UpdateDockOptions();
    }

    private void Dock_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateDockOptions();
    private void DockStyle_Changed(object sender, SelectionChangedEventArgs e) => UpdateDockOptions();
    private void DockBackground_Changed(object sender, SelectionChangedEventArgs e) => UpdateDockOptions();
    private void DockBackground_TextChanged(object sender, TextChangedEventArgs e) => UpdateDockOptions();
    private void DockShadow_Toggled(object sender, RoutedEventArgs e) => UpdateDockOptions();
    private void DockLaunchAnimation_Changed(object sender, SelectionChangedEventArgs e) =>
        UpdateDockOptions();
    private void DockLaunchAnimation_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateDockOptions();
    private void DockLaunchAnimation_TextChanged(object sender, TextChangedEventArgs e) =>
        UpdateDockOptions();
    private void DockAurora_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateDockOptions();
    private void DockAurora_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateDockOptions();
    private void DockAurora_TextChanged(object sender, TextChangedEventArgs e) =>
        UpdateDockOptions();

    private void PopulateDockLaunchAnimationSelector()
    {
        DockLaunchAnimationSettingsHelper.PopulateSelector(DockLaunchAnimationSelector);
        DockLaunchAnimationSettingsHelper.PopulateAuroraColorModeSelector(DockAuroraColorModeSelector);
        DockLaunchAnimationSettingsHelper.PopulateAuroraColorMovementSelector(DockAuroraColorMovementSelector);
    }

    private void PopulateDockVisibilityAnimationSelectors()
    {
        DockVisibilityAnimationSettingsHelper.PopulateAppearanceSelector(DockAppearanceAnimationSelector);
        DockVisibilityAnimationSettingsHelper.PopulateDisappearanceSelector(DockDisappearanceAnimationSelector);
        UpdateDockVisibilityAnimationDescriptions();
    }

    private DockVisibilityAnimationKind SelectedDockAppearanceAnimationKind() =>
        DockVisibilityAnimationSettingsHelper.SelectedAppearance(DockAppearanceAnimationSelector, Defaults.DockAppearanceAnimation);

    private DockVisibilityAnimationKind? SelectedDockDisappearanceAnimationKind() =>
        DockVisibilityAnimationSettingsHelper.SelectedDisappearance(DockDisappearanceAnimationSelector);

    private static bool VisibilityKindUsesAuroraPalette(DockVisibilityAnimationKind kind) =>
        kind is DockVisibilityAnimationKind.AuroraFormation or DockVisibilityAnimationKind.LiquidFormation
        || (DockVisibilityAnimationCatalog.TryGet(kind, out var definition) && definition.UsesAmbientLayer);

    private bool VisibilitySelectionUsesAuroraPalette()
    {
        if (DockAppearanceAnimationSelector is null || DockDisappearanceAnimationSelector is null) return false;
        var appearance = SelectedDockAppearanceAnimationKind();
        var disappearance = SelectedDockDisappearanceAnimationKind();
        return VisibilityKindUsesAuroraPalette(appearance)
            || (disappearance is { } explicitDisappearance && VisibilityKindUsesAuroraPalette(explicitDisappearance));
    }

    private bool SelectedStylesUseAuroraPalette() =>
        DockLaunchAnimationCatalog.Get(SelectedDockLaunchAnimationKind()).SupportsAuroraLighting
        || VisibilitySelectionUsesAuroraPalette();

    /// <summary>Shares the existing Aurora controls between launch and visibility styles without duplication.</summary>
    private void UpdateDockAuroraOptionVisibility()
    {
        if (DockLaunchAnimationAuroraOptions is null || DockLaunchAnimationMorphOptions is null
            || DockAuroraCustomColorsOptions is null || DockAuroraColorModeSelector is null) return;
        var metadata = DockLaunchAnimationCatalog.Get(SelectedDockLaunchAnimationKind());
        var usesAurora = metadata.SupportsAuroraLighting || VisibilitySelectionUsesAuroraPalette();
        DockLaunchAnimationAuroraOptions.Visibility = usesAurora ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationMorphOptions.Visibility = metadata.SupportsMorphIntensity ? Visibility.Visible : Visibility.Collapsed;
        var customColors = usesAurora
            && DockLaunchAnimationSettingsHelper.SelectedAuroraColorMode(DockAuroraColorModeSelector, DockAuroraColorMode.Rgb) == DockAuroraColorMode.CustomColors;
        DockAuroraCustomColorsOptions.Visibility = customColors ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Effective reduced motion used by animation option descriptions.</summary>
    private bool IsEffectiveReducedMotion => _dockLaunchAnimationReducedMotionOverride ?? !SystemParameters.ClientAreaAnimation;

    /// <summary>Visibility animations are suppressed only when this setting respects reduced motion.</summary>
    private bool IsDockVisibilityReducedMotion =>
        DockRespectReducedMotion?.IsChecked == true && IsEffectiveReducedMotion;


    private void DockVisibilityAnimation_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        UpdateDockVisibilityAnimationDescriptions();
    }

    private void DockVisibilityAnimation_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        // Speed/intensity take effect on the next preview; only the labels refresh.
        UpdateDockVisibilityAnimationValueLabels();
    }

    private void DockVisibilityReducedMotion_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        UpdateDockVisibilityAnimationDescriptions();
    }

    private void UpdateDockVisibilityAnimationDescriptions()
    {
        if (DockAppearanceAnimationDescription is null || DockDisappearanceAnimationDescription is null) return;
        var appearance = SelectedDockAppearanceAnimationKind();
        var disappearance = SelectedDockDisappearanceAnimationKind();
        DockAppearanceAnimationDescription.Text = DockVisibilityAnimationSettingsHelper.DescriptionFor(appearance);
        DockDisappearanceAnimationDescription.Text = DockVisibilityAnimationSettingsHelper.EffectiveDescription(appearance, disappearance);
        var reduced = IsDockVisibilityReducedMotion;
        DockVisibilityReducedMotionNote.Visibility = reduced ? Visibility.Visible : Visibility.Collapsed;
        // Reverse Appearance resolves to the appearance kind; None on both means nothing animates.
        var animates = DockVisibilityAnimationSettingsHelper.Animates(appearance, disappearance);
        DockVisibilityAnimationSpeedOptions.Visibility = animates ? Visibility.Visible : Visibility.Collapsed;
        DockVisibilityAnimationIntensityOptions.Visibility = animates ? Visibility.Visible : Visibility.Collapsed;
        UpdateDockAuroraOptionVisibility();
        UpdateDockVisibilityAnimationValueLabels();
    }

    private void UpdateDockVisibilityAnimationValueLabels()
    {
        if (DockVisibilityAnimationSpeedValue is null || DockVisibilityAnimationIntensityValue is null) return;
        DockVisibilityAnimationSpeedValue.Text =
            DockVisibilityAnimationSettingsHelper.DescribeSpeed(DockVisibilityAnimationSpeedSlider.Value);
        DockVisibilityAnimationIntensityValue.Text =
            DockVisibilityAnimationSettingsHelper.DescribeIntensity(DockVisibilityAnimationIntensitySlider.Value);
    }

    private DockLaunchAnimationKind SelectedDockLaunchAnimationKind() =>
        DockLaunchAnimationSettingsHelper.SelectedKind(DockLaunchAnimationSelector, Defaults.DockLaunchAnimation);

    private bool IsDockLaunchAnimationReducedMotion => IsEffectiveReducedMotion;

    /// <summary>Test hook mirroring the system-parameters path for reduced-motion handling.</summary>
    internal void SetDockLaunchAnimationReducedMotionForTesting(bool? reduced)
    {
        _dockLaunchAnimationReducedMotionOverride = reduced;
        UpdateDockOptions();
        UpdateDockVisibilityAnimationDescriptions();
    }

    internal DockLaunchAnimationSpec CurrentDockLaunchAnimationSpec()
    {
        if (DockLaunchAnimationSelector is null || DockLaunchAnimationColor is null) return DockLaunchAnimationSpec.From(_session.Current);
        var current = _session.Current;
        return DockLaunchAnimationSpec.Normalize(new DockLaunchAnimationSpec
        {
            Kind = SelectedDockLaunchAnimationKind(),
            Speed = DockLaunchAnimationSpeedSlider.Value,
            Intensity = DockLaunchAnimationIntensitySlider.Value,
            ColorHex = ReadDockColor(DockLaunchAnimationColor, current.DockLaunchAnimationColor),
            AuroraColorMode = DockLaunchAnimationSettingsHelper.SelectedAuroraColorMode(
                DockAuroraColorModeSelector, current.DockAuroraColorMode),
            AuroraBrightness = DockAuroraBrightnessSlider.Value,
            AuroraGlowHeight = DockAuroraGlowHeightSlider.Value,
            AuroraColorMovement = DockLaunchAnimationSettingsHelper.SelectedAuroraColorMovement(
                DockAuroraColorMovementSelector, current.DockAuroraColorMovement),
            AuroraCustomColor1Hex = ReadDockColor(DockAuroraCustomColor1, current.DockAuroraCustomColor1),
            AuroraCustomColor2Hex = ReadDockColor(DockAuroraCustomColor2, current.DockAuroraCustomColor2),
            AuroraCustomColor3Hex = ReadDockColor(DockAuroraCustomColor3, current.DockAuroraCustomColor3),
            AuroraMorphIntensity = DockAuroraMorphIntensitySlider.Value
        });
    }

    private void PreviewLaunchAnimation_Click(object sender, RoutedEventArgs e) => ShowAnimationPreview(null);
    private void PreviewAppearanceAnimation_Click(object sender, RoutedEventArgs e) => ShowAnimationPreview(DockVisibilityDirection.Appear);
    private void PreviewDisappearanceAnimation_Click(object sender, RoutedEventArgs e) => ShowAnimationPreview(DockVisibilityDirection.Disappear);

    private void ShowAnimationPreview(DockVisibilityDirection? direction)
    {
        if (_saving || _rollingBack || !ValidateDockLaunchAnimationColor() || !ValidateDockAuroraColors()) return;
        try
        {
            Status.Text = _previewAnimation?.Invoke(Draft(), direction)
                ?? "Animation preview is available when Settings is opened from a running Dock.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = "The live animation preview could not start. Try again when the Dock is visible and idle."; }
    }

    private bool _syncingMonitors;
    private void Monitors_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncingMonitors || Monitors is null || DockMonitors is null) return;
        _syncingMonitors = true;
        try
        {
            if (ReferenceEquals(sender, Monitors)) DockMonitors.SelectedItem = Monitors.SelectedItem;
            else Monitors.SelectedItem = DockMonitors.SelectedItem;
        }
        finally { _syncingMonitors = false; }
    }
    private DockBackgroundKind SelectedDockBackgroundKind()
    {
        if (DockBackgroundSelector?.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<DockBackgroundKind>(tag, out var kind))
            return kind;
        var index = DockBackgroundSelector?.SelectedIndex ?? -1;
        return index >= 0 && Enum.IsDefined((DockBackgroundKind)index)
            ? (DockBackgroundKind)index : Defaults.DockBackground;
    }

    private DockBackgroundSpec CurrentDockBackgroundSpec(DockBackgroundKind? kind = null)
    {
        var current = _session.Current;
        return new DockBackgroundSpec(
            kind ?? SelectedDockBackgroundKind(),
            ReadDockColor(DockBackgroundCustomColor, current.DockBackgroundCustomColor),
            DockBackgroundCustomOpacitySlider.Value,
            ReadDockColor(DockBackgroundCustomTintColor, current.DockBackgroundCustomTintColor),
            DockBackgroundCustomTintOpacitySlider.Value,
            DockBackgroundCustomLuminositySlider.Value);
    }

    private void UpdateDockBackgroundSwatches(DockBackgroundSpec spec, bool refreshAll = false)
    {
        if (DockBackgroundSelector is null) return;
        foreach (var item in DockBackgroundSelector.Items.OfType<ComboBoxItem>())
        {
            if (item.Content is StackPanel { Children.Count: > 0 } panel
                && panel.Children[0] is DockBackgroundSwatch swatch
                // Only custom materials depend on the changing live spec; the
                // selected kind is also refreshed (ApplySpec no-ops unless the
                // rendered material or high-contrast state actually changed).
                // A high-contrast change refreshes every swatch via refreshAll.
                && (refreshAll
                    || swatch.Kind is DockBackgroundKind.CustomColor or DockBackgroundKind.CustomAcrylic
                    || swatch.Kind == spec.Kind))
                swatch.ApplySpec(spec);
        }
    }

    private void UpdateDockOptions()
    {
        if (!_ready) return;
        var kind = SelectedDockLaunchAnimationKind();
        var metadata = DockLaunchAnimationCatalog.Get(kind);
        DockLaunchAnimationDescription.Text = metadata.Description;
        DockLaunchAnimationSpeedOptions.Visibility = metadata.SupportsSpeed ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationIntensityOptions.Visibility = metadata.SupportsIntensity ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationColorOptions.Visibility = metadata.SupportsColor ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationReducedMotionNote.Visibility = IsDockLaunchAnimationReducedMotion ? Visibility.Visible : Visibility.Collapsed;
        UpdateDockAuroraOptionVisibility();
        UpdateDockVisibilityAnimationDescriptions();
    }

    internal bool IsSystemParametersSubscribed => _systemParametersSubscribed;

    internal async void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        SubscribeToSystemParameters();
        await CheckSavedConnectionAsync();
    }

    internal void SettingsWindow_Unloaded(object sender, RoutedEventArgs e)
    {
        UnsubscribeFromSystemParameters();
    }

    // Refresh option availability and system-color swatches when Windows preferences change.
    internal void SystemParameters_StaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
        {
            UpdateDockOptions();
            UpdateDockBackgroundSwatches(CurrentDockBackgroundSpec(), refreshAll: true);
            return;
        }
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
        {
            UpdateDockOptions();
            UpdateDockVisibilityAnimationDescriptions();
        }
    }

    private void SubscribeToSystemParameters()
    {
        if (_systemParametersSubscribed) return;
        _systemParametersSubscribed = true;
        SystemParameters.StaticPropertyChanged += SystemParameters_StaticPropertyChanged;
    }

    private void UnsubscribeFromSystemParameters()
    {
        if (!_systemParametersSubscribed) return;
        _systemParametersSubscribed = false;
        SystemParameters.StaticPropertyChanged -= SystemParameters_StaticPropertyChanged;
    }
    private void LayoutMode_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || ShelfOptionsCategory is null || DockOptionsCategory is null || Categories is null) return;
        UpdateLayoutCategoryVisibility();
        if (Categories.SelectedItem is ListBoxItem { Visibility: Visibility.Collapsed } && AppearanceCategory is not null)
            ShowCategory(SettingsCategory.Appearance);
    }
    private void UpdateLayoutCategoryVisibility()
    {
        if (ShelfOptionsCategory is null || DockOptionsCategory is null) return;
        var dock = LayoutDock?.IsChecked == true;
        ShelfOptionsCategory.Visibility = dock ? Visibility.Collapsed : Visibility.Visible;
        DockOptionsCategory.Visibility = dock ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool ValidateDockLaunchAnimationColor()
    {
        // Only validated when the selected kind actually uses the effect color;
        // every other kind falls back safely in Draft().
        if (LayoutDock?.IsChecked != true) return true;
        if (!DockLaunchAnimationCatalog.Get(SelectedDockLaunchAnimationKind()).SupportsColor) return true;
        if (UserSettings.IsHexColor(DockLaunchAnimationColor.Text.Trim())) return true;
        ShowCategory(SettingsCategory.DockOptions);
        DockLaunchAnimationColor.BringIntoView();
        DockLaunchAnimationColor.Focus();
        Status.Text = $"Enter a valid {AutomationProperties.GetName(DockLaunchAnimationColor).ToLowerInvariant()} as #RRGGBB or #AARRGGBB.";
        return false;
    }

    private bool ValidateDockAuroraColors()
    {
        if (LayoutDock?.IsChecked != true) return true;
        if (!SelectedStylesUseAuroraPalette()) return true;
        if (DockLaunchAnimationSettingsHelper.SelectedAuroraColorMode(DockAuroraColorModeSelector, DockAuroraColorMode.Rgb)
            != DockAuroraColorMode.CustomColors) return true;
        foreach (var field in new[] { DockAuroraCustomColor1, DockAuroraCustomColor2, DockAuroraCustomColor3 })
        {
            if (UserSettings.IsHexColor(field.Text.Trim())) continue;
            ShowCategory(SettingsCategory.DockOptions);
            field.BringIntoView();
            field.Focus();
            Status.Text = $"Enter a valid {AutomationProperties.GetName(field).ToLowerInvariant()} as #RRGGBB or #AARRGGBB.";
            return false;
        }
        return true;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_savedDraft == DraftFingerprint()) return;
        if (_saving || _rollingBack || !ValidateDockBackgroundColors()
            || !ValidateDockLaunchAnimationColor() || !ValidateDockAuroraColors()) return;
        _cancelAnimationPreview?.Invoke();
        _saving = true; Apply.IsEnabled = Save.IsEnabled = Reset.IsEnabled = false;
        var savedFingerprint = DraftFingerprint();
        Status.Text = "Saving settings… Please wait before closing or exiting.";
        try
        {
            _runtimeApplied = true;
            var draft = Draft();
            _session.Preview(draft);
            await _applied();
            await _session.SavePreviewAsync(draft,
                updateStartup: _startupReadable);
            // The new rollback baseline is the successful save; keep editing in this dialog.
            _session.BeginPreview();
            _savedDraft = savedFingerprint;
            _runtimeApplied = false;
            Status.Text = "Settings saved. Further edits can be previewed or saved; Cancel restores this save.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = exception is InvalidOperationException ? exception.Message : "Settings could not be saved. The preview remains active; Cancel restores the settings from before this dialog."; }
        finally { _saving = false; Apply.IsEnabled = true; RefreshSaveState(); Reset.IsEnabled = true; }
    }

    private UserSettings Draft()
    {
        var monitorBox = LayoutDock.IsChecked == true ? DockMonitors : Monitors;
        var monitor = (monitorBox.SelectedItem as MonitorChoice)?.DeviceName;
        var current = _session.Current;
        return current with
        {
            ShelfItemScale = ItemSize.Value / 100,
            InstalledLibrary = Installed.IsChecked == true,
            UsageSortingEnabled = UsageSorting.IsChecked == true,
            UsageSortDirection = (UsageSortDirection)Math.Max(0, UsageDirection.SelectedIndex),
            DesktopMode = Desktop.IsChecked == true,
            AutomaticArtwork = AutomaticArtwork.IsChecked == true,
            Layout = LayoutDock.IsChecked == true ? LayoutMode.Dock : LayoutMode.Shelf,
            DockWidthPercent = DockWidthSlider.Value,
            DockHeight = DockHeightSlider.Value,
            DockCornerRadius = DockCornerRadiusSlider.Value,
            DockHorizontalPosition = DockHorizontalPositionSlider.Value,
            DockBottomOffset = DockBottomOffsetSlider.Value,
            DockStyle = DockStyleSelector.SelectedIndex == 1 ? DockStyle.Connected : DockStyle.Separate,
            DockAnchorMode = SelectedDockAnchorMode(),
            DockCoverMode = SelectedDockCoverMode(),
            DockBackground = SelectedDockBackgroundKind(),
            DockBackgroundCustomColor = ReadDockColor(DockBackgroundCustomColor, current.DockBackgroundCustomColor),
            DockBackgroundCustomOpacity = DockBackgroundCustomOpacitySlider.Value,
            DockBackgroundCustomTintColor = ReadDockColor(DockBackgroundCustomTintColor, current.DockBackgroundCustomTintColor),
            DockBackgroundCustomTintOpacity = DockBackgroundCustomTintOpacitySlider.Value,
            DockBackgroundCustomLuminosity = DockBackgroundCustomLuminositySlider.Value,
            DockShadow = DockShadow.IsChecked == true,
            DockShadowOpacity = DockShadowSlider.Value,
            DockLaunchAnimation = SelectedDockLaunchAnimationKind(),
            DockLaunchAnimationSpeed = DockLaunchAnimationSpeedSlider.Value,
            DockLaunchAnimationIntensity = DockLaunchAnimationIntensitySlider.Value,
            DockLaunchAnimationColor = ReadDockColor(DockLaunchAnimationColor, current.DockLaunchAnimationColor),
            DockAuroraColorMode = DockLaunchAnimationSettingsHelper.SelectedAuroraColorMode(
                DockAuroraColorModeSelector, current.DockAuroraColorMode),
            DockAuroraBrightness = DockAuroraBrightnessSlider.Value,
            DockAuroraGlowHeight = DockAuroraGlowHeightSlider.Value,
            DockAuroraColorMovement = DockLaunchAnimationSettingsHelper.SelectedAuroraColorMovement(
                DockAuroraColorMovementSelector, current.DockAuroraColorMovement),
            DockAuroraCustomColor1 = ReadDockColor(DockAuroraCustomColor1, current.DockAuroraCustomColor1),
            DockAuroraCustomColor2 = ReadDockColor(DockAuroraCustomColor2, current.DockAuroraCustomColor2),
            DockAuroraCustomColor3 = ReadDockColor(DockAuroraCustomColor3, current.DockAuroraCustomColor3),
            DockAuroraMorphIntensity = DockAuroraMorphIntensitySlider.Value,
            DockAppearanceAnimation = SelectedDockAppearanceAnimationKind(),
            DockDisappearanceAnimation = SelectedDockDisappearanceAnimationKind(),
            DockVisibilityAnimationSpeedPercent = DockVisibilityAnimationSpeedSlider.Value,
            DockVisibilityAnimationIntensityPercent = DockVisibilityAnimationIntensitySlider.Value,
            DockRespectReducedMotion = DockRespectReducedMotion.IsChecked == true,
            MonitorDevice = monitor,
            HorizontalPosition = Horizontal.Value,
            BottomOffset = Bottom.Value,
            LaunchAtLogon = _startupReadable ? Startup.IsChecked == true : current.LaunchAtLogon,
            GameOrder = _rows.Select(row => row.Id).ToArray(),
            HiddenGames = _rows.Where(row => !row.Visible).Select(row => row.Id).ToArray(),
            Metadata = new(current.Metadata, StringComparer.Ordinal)
        };
    }

    private static string ReadDockColor(TextBox field, string current)
    {
        var text = field.Text.Trim();
        return text == current || !UserSettings.IsHexColor(text)
            ? current
            : DockBackgroundSettingsHelper.NormalizePickerColor(text);
    }

    private bool ValidateDockBackgroundColors()
    {
        // Only validate legacy customization fields when the legacy surface controls are enabled.
        if (LayoutDock?.IsChecked != true || LegacyDockSurfaceOptions?.IsEnabled != true) return true;
        var kind = SelectedDockBackgroundKind();
        var input = kind switch
        {
            DockBackgroundKind.CustomColor => DockBackgroundCustomColor,
            DockBackgroundKind.CustomAcrylic => DockBackgroundCustomTintColor,
            _ => null
        };
        if (input is null || UserSettings.IsHexColor(input.Text.Trim())) return true;
        ShowCategory(SettingsCategory.DockOptions);
        input.BringIntoView();
        input.Focus();
        Status.Text = $"Enter a valid {AutomationProperties.GetName(input).ToLowerInvariant()} as #RRGGBB or #AARRGGBB.";
        return false;
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _rollingBack || !ValidateDockBackgroundColors()
            || !ValidateDockLaunchAnimationColor() || !ValidateDockAuroraColors()) return;
        _cancelAnimationPreview?.Invoke();
        _saving = true; Apply.IsEnabled = Save.IsEnabled = Reset.IsEnabled = false;
        try
        {
            _runtimeApplied = true;
            _session.Preview(Draft());
            await _applied();
            Status.Text = "Preview applied. Keep editing, Save to keep these settings, or Cancel to restore the previous settings.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _session.RollbackPreview(keepPreview: true);
            try
            {
                if (_rollbackApplied is not null) await _rollbackApplied(_session.Current);
                else await _applied();
            }
            catch (Exception rollback) when (rollback is not OutOfMemoryException)
            { Status.Text = "Preview failed and the previous appearance could not be fully restored. Close Game Shelf and reopen it."; }
            if (Status.Text != "Preview failed and the previous appearance could not be fully restored. Close Game Shelf and reopen it.")
                Status.Text = exception is InvalidOperationException ? exception.Message : "Could not apply the preview. Previous settings were restored.";
        }
        finally { _saving = false; Apply.IsEnabled = true; RefreshSaveState(); Reset.IsEnabled = true; }
    }

    private async void Closing_Rollback(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_saving || _rollingBack) { e.Cancel = true; return; }
        if (_committed || !_session.IsPreviewing) return;
        e.Cancel = true;
        if (await RollbackAsync()) _ = Dispatcher.BeginInvoke(new Action(Close));
    }

    private async Task<bool> RollbackAsync(bool ending = true)
    {
        if (_committed || !_session.IsPreviewing) return true;
        _cancelAnimationPreview?.Invoke();
        _rollingBack = true; Apply.IsEnabled = Save.IsEnabled = Reset.IsEnabled = false;
        var restoredSettings = _session.RollbackPreview(keepPreview: true);
        var restored = false;
        try
        {
            if (_runtimeApplied)
            {
                if (_rollbackApplied is not null) await _rollbackApplied(restoredSettings);
                else await _applied();
            }
            restored = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = "Could not restore the previous display configuration. Settings remain open; try Cancel again or restart Game Shelf."; }
        finally
        {
            if (restored)
            {
                if (ending)
                {
                    _session.EndPreview(); _committed = true;
                    try { _previewEnded?.Invoke(); }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    { Status.Text = "Previous settings were restored, but automatic artwork could not resume."; }
                }
                _rollingBack = false;
                if (!ending) { Apply.IsEnabled = true; RefreshSaveState(); Reset.IsEnabled = true; }
            }
            else
            {
                _rollingBack = false; Apply.IsEnabled = true; RefreshSaveState(); Reset.IsEnabled = true;
            }
        }
        return restored;
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!FluentDialog.Show(this, "Reset order, visibility, metadata and shelf preferences? Existing settings files will be preserved. Artwork, manual entries and Windows startup registration are kept.",
            "Reset Game Shelf settings", "Reset", cancellable: true)) return;
        _cancelAnimationPreview?.Invoke();
        _saving = true; Apply.IsEnabled = Save.IsEnabled = Reset.IsEnabled = false;
        try
        {
            await _session.ResetAsync();
            _session.EndPreview();
            _committed = true;
            try { await _applied(); }
            finally { _previewEnded?.Invoke(); }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (_committed)
                FluentDialog.Show(this, "Defaults were saved. Restart Game Shelf to apply them to the running app.", "Settings reset");
            else
                Status.Text = "Settings could not be reset. Check access to the settings folder; preserved files were not discarded.";
        }
        finally
        {
            _saving = false;
            Apply.IsEnabled = Reset.IsEnabled = !_committed;
            Save.IsEnabled = !_committed && _session.Loaded.CanSave;
        }
        if (_committed) DialogResult = true;
    }

    private sealed class GamePreference(string id, string label, bool visible)
    {
        public string Id { get; } = id;
        public string Label { get; } = label;
        public bool Visible { get; set; } = visible;
        public override string ToString() => Label;
    }
    private sealed record MonitorChoice(string? DeviceName, string Label)
    { public override string ToString() => Label; }

    public void ShowCategory(SettingsCategory category)
    {
        UpdateLayoutCategoryVisibility();
        if ((category == SettingsCategory.ShelfOptions && LayoutDock.IsChecked == true)
            || (category == SettingsCategory.DockOptions && LayoutDock.IsChecked != true))
            category = SettingsCategory.Appearance;
        var item = CategoryItem(category);
        if (!ReferenceEquals(Categories.SelectedItem, item)) Categories.SelectedItem = item;
        ApplyPageVisibility(category);
        if (IsLoaded) _ = CheckSavedConnectionAsync();
    }
    private SettingsCategory? CategoryOf(object? item)
    {
        if (ReferenceEquals(item, GeneralCategory)) return SettingsCategory.General;
        if (ReferenceEquals(item, ShelfOptionsCategory)) return SettingsCategory.ShelfOptions;
        if (ReferenceEquals(item, DockOptionsCategory)) return SettingsCategory.DockOptions;
        if (ReferenceEquals(item, LibraryCategory)) return SettingsCategory.Library;
        if (ReferenceEquals(item, ArtworkCategory)) return SettingsCategory.Artwork;
        if (ReferenceEquals(item, AppearanceCategory)) return SettingsCategory.Appearance;
        return null;
    }
    private ListBoxItem CategoryItem(SettingsCategory category) => category switch
    {
        SettingsCategory.General => GeneralCategory,
        SettingsCategory.ShelfOptions => ShelfOptionsCategory,
        SettingsCategory.DockOptions => DockOptionsCategory,
        SettingsCategory.Library => LibraryCategory,
        SettingsCategory.Artwork => ArtworkCategory,
        SettingsCategory.Appearance => AppearanceCategory,
        _ => GeneralCategory
    };
    private void ApplyPageVisibility(SettingsCategory category)
    {
        GeneralPage.Visibility = category == SettingsCategory.General ? Visibility.Visible : Visibility.Collapsed;
        ShelfOptionsPane.Visibility = category == SettingsCategory.ShelfOptions ? Visibility.Visible : Visibility.Collapsed;
        DockOptionsPage.Visibility = category == SettingsCategory.DockOptions ? Visibility.Visible : Visibility.Collapsed;
        LibraryPage.Visibility = category == SettingsCategory.Library ? Visibility.Visible : Visibility.Collapsed;
        ArtworkPage.Visibility = category == SettingsCategory.Artwork ? Visibility.Visible : Visibility.Collapsed;
        AppearancePage.Visibility = category == SettingsCategory.Appearance ? Visibility.Visible : Visibility.Collapsed;
    }
    private Task CheckSavedConnectionAsync() => ArtworkPage.Visibility == Visibility.Visible && _connection?.State == ArtworkConnectionState.Saved
        ? KeyActionAsync(false) : Task.CompletedTask;
    private void Category_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (GeneralPage is null || ArtworkPage is null) return;
        var category = CategoryOf(Categories.SelectedItem) ?? SettingsCategory.General;
        if ((category == SettingsCategory.ShelfOptions && LayoutDock?.IsChecked == true)
            || (category == SettingsCategory.DockOptions && LayoutDock?.IsChecked != true))
        {
            var fallback = SettingsCategory.Appearance;
            if (AppearanceCategory is not null) Categories.SelectedItem = CategoryItem(fallback);
            return;
        }
        ApplyPageVisibility(category);
        if (IsLoaded) _ = CheckSavedConnectionAsync();
    }
    private void ArtworkState_Changed(object? sender, EventArgs e) => UpdateArtworkState();
    private void UpdateArtworkState()
    {
        if (!_ready) return;
        ConnectionStatus.Text = _connection?.State switch
        {
            ArtworkConnectionState.Connected => "Connected",
            ArtworkConnectionState.Failed => "Connection failed",
            ArtworkConnectionState.Checking => "Checking…",
            ArtworkConnectionState.Saved => "Saved",
            _ => "Not configured"
        };
        var color = _connection?.State switch
        {
            ArtworkConnectionState.Connected => (Brush)FindResource("ConnectionSuccessBrush"),
            ArtworkConnectionState.Failed => (Brush)FindResource("ConnectionFailureBrush"),
            _ => (Brush)FindResource("TextFillColorSecondaryBrush")
        };
        ConnectionStatus.Foreground = ConnectionDot.Fill = color;
        ConnectionDetail.Text = _connection?.Status ?? "Artwork connection unavailable in this diagnostic dialog.";
        var idle = _keyWork is null && _connection?.IsTesting != true;
        ApiKey.IsEnabled = idle && _connection is not null;
        UpdateKeyInput();
        TestKey.IsEnabled = RemoveKey.IsEnabled = idle && _connection?.HasKey == true;
        ArtworkProgress.Text = _artworkQueue?.Status ?? "No automatic artwork job.";
        var selected = (ArtworkResults.SelectedItem as ArtworkJobResult)?.GameId;
        var filtered = FilteredArtworkResults(_artworkQueue?.Results ?? []);
        ArtworkResults.ItemsSource = filtered;
        ArtworkResults.SelectedItem = filtered.FirstOrDefault(result => result.GameId == selected);
        RetryArtwork.IsEnabled = _connection?.CanRequest == true && _session.Current.AutomaticArtwork;
        CancelArtwork.IsEnabled = _artworkQueue?.IsRunning == true || _artworkQueue?.HasQueued == true;
        EditArtwork.IsEnabled = _games.Count > 0 && _editArtwork is not null;
    }
    private void ApiKey_Changed(object sender, RoutedEventArgs e)
    { if (SavedKeyMask is not null) UpdateKeyInput(); }
    private void UpdateKeyInput()
    {
        // A fixed mask indicates a stored key without reading it into the UI or submitting it again.
        SavedKeyMask.Visibility = _connection?.HasKey == true && ApiKey.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SaveKey.IsEnabled = ApiKey.IsEnabled && _connection is not null && ApiKey.Password.Length > 0;
    }
    private async Task KeyActionAsync(bool save)
    {
        if (_keyWork is not null || _connection is null) return;
        using var work = new CancellationTokenSource(); _keyWork = work;
        var key = save ? ApiKey.Password : null; ApiKey.Clear();
        string? failure = null;
        UpdateArtworkState();
        try
        {
            if (save) await _connection.SaveAsync(key!, work.Token);
            else await _connection.TestAsync(work.Token);
        }
        catch (ArtworkRequestException e) { failure = e.Message; }
        finally { _keyWork = null; if (IsLoaded) { UpdateArtworkState(); if (failure is not null) ConnectionDetail.Text = failure; } }
    }
    private async void SaveKey_Click(object sender, RoutedEventArgs e) => await KeyActionAsync(true);
    private async void TestKey_Click(object sender, RoutedEventArgs e) => await KeyActionAsync(false);
    private void RemoveKey_Click(object sender, RoutedEventArgs e)
    {
        try { _connection?.Remove(); ApiKey.Clear(); }
        catch (ArtworkRequestException exception) { ConnectionDetail.Text = exception.Message; }
    }
    private void RetryArtwork_Click(object sender, RoutedEventArgs e) => _artworkQueue?.Retry();
    private void CancelArtwork_Click(object sender, RoutedEventArgs e) => _artworkQueue?.Cancel();
    private IReadOnlyList<ArtworkJobResult> FilteredArtworkResults(IEnumerable<ArtworkJobResult> results)
    {
        var filter = (ArtworkFilter?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All";
        var sort = (ArtworkSort?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Title";
        var filtered = filter == "All" ? results : results.Where(result => result.State == filter);
        return (sort == "State"
            ? filtered.OrderBy(result => result.State, StringComparer.OrdinalIgnoreCase).ThenBy(result => result.Title, StringComparer.OrdinalIgnoreCase)
            : filtered.OrderBy(result => result.Title, StringComparer.OrdinalIgnoreCase)).ToArray();
    }
    private void ArtworkFilter_Changed(object sender, SelectionChangedEventArgs e) => UpdateArtworkState();
    private void ArtworkSort_Changed(object sender, SelectionChangedEventArgs e) => UpdateArtworkState();
    private void ArtworkResult_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        ArtworkDetail.Text = (ArtworkResults.SelectedItem as ArtworkJobResult)?.Detail ?? "Select a result to review or edit its artwork.";
    }
    private void EditArtwork_Click(object sender, RoutedEventArgs e)
        => _editArtwork?.Invoke((ArtworkResults.SelectedItem as ArtworkJobResult)?.GameId);
    private void ArtworkResult_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(ArtworkResults, source) is not ListBoxItem { Content: ArtworkJobResult result }
            || _editArtwork is null) return;
        e.Handled = true;
        _editArtwork(result.GameId);
    }
    private void ArtworkResult_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.IsRepeat || ArtworkResults.SelectedItem is not ArtworkJobResult result || _editArtwork is null) return;
        e.Handled = true;
        _editArtwork(result.GameId);
    }
}
