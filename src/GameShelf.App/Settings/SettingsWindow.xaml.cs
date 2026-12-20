using System.Collections.ObjectModel;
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
    private readonly Func<UserSettings, Task>? _rollbackApplied;
    private readonly IReadOnlyList<GameEntry> _games;
    private readonly IReadOnlyList<DesktopMonitor> _monitors;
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
    private bool _loadingDockLaunchAnimation;
    private bool? _dockLaunchAnimationReducedMotionOverride;
    private DockLaunchAnimationSpec? _lastDockLaunchAnimationSpec;
    // Geometry signature last applied to the illustrative preview. A change to
    // any of these moves/scales the highlighted icon, so a running launch
    // animation (sized/positioned for the old stage) must be restarted.
    private (double IconSize, double HorizontalPosition, double BottomOffset, bool Connected)? _lastDockPreviewGeometry;
    private SettingsCategory? _currentCategory;
    // Set on the first auto-play for the current DockOptions entry (via
    // ApplyPageVisibility or Loaded); reset when leaving DockOptions so
    // re-entering replays exactly once and repeats never duplicate.
    private bool _dockOptionsAutoPlayed;
    private readonly System.Windows.Threading.DispatcherTimer _launchAnimationDebounce = new()
    {
        Interval = TimeSpan.FromMilliseconds(140)
    };
    private readonly Action<string?>? _editArtwork;
    private CancellationTokenSource? _keyWork;
    public bool IsSaving => _saving || _rollingBack;

    public SettingsWindow(SettingsSession session, IReadOnlyList<GameEntry> games,
        IReadOnlyList<DesktopMonitor> monitors, Func<Task> applied, ArtworkConnection? connection = null,
        AutomaticArtworkQueue? artworkQueue = null, Action<string?>? editArtwork = null, string? sources = null, bool artworkPage = false,
        Action? previewEnded = null, bool previewStarted = false, string? styleDataDirectory = null,
        Func<UserSettings, Task>? rollbackApplied = null)
    {
        InitializeComponent();
        _session = session; _applied = applied; _previewEnded = previewEnded; _rollbackApplied = rollbackApplied; _games = games; _monitors = monitors;
        _connection = connection; _artworkQueue = artworkQueue; _editArtwork = editArtwork;
        var styleRoot = styleDataDirectory ?? (Application.Current as App)?.DataDirectory;
        if (!previewStarted) _session.BeginPreview();
        _rows = [];
        Games.ItemsSource = _rows;
        _launchAnimationDebounce.Tick += LaunchAnimationDebounce_Tick;
        PopulateDockLaunchAnimationSelector();
        PopulateDockVisibilityAnimationSelectors();
        _ready = true;
        Populate();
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
            CancelDockLaunchAnimationPreview();
            CancelDockVisibilityPreview();
            UnsubscribeFromSystemParameters();
            CloseUpdates();
            _keyWork?.Cancel(); ApiKey.Clear();
            if (_connection is not null) _connection.Changed -= ArtworkState_Changed;
            if (_artworkQueue is not null) _artworkQueue.Changed -= ArtworkState_Changed;
        };
    }

    private void Populate()
    {
        var current = _session.Current;
        Installed.IsChecked = current.InstalledLibrary;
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
        DockIconSizeSlider.Value = current.DockIconSize;
        DockHorizontalPositionSlider.Value = current.DockHorizontalPosition;
        DockBottomOffsetSlider.Value = current.DockBottomOffset;
        DockStyleSelector.SelectedIndex = (int)current.DockStyle;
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
        _loadingDockLaunchAnimation = true;
        try
        {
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
            _lastDockLaunchAnimationSpec = CurrentDockLaunchAnimationSpec();
        }
        finally { _loadingDockLaunchAnimation = false; }
        UpdateDockPreview();
        UpdateDockVisibilityAnimationDescriptions();
        ItemSize.Value = current.ShelfItemScale * 100;
        UpdateShelfPreview();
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
        Status.Text = _session.Loaded.Warning ?? "Apply previews preferences; Save keeps them. Artwork and manual executables keep their own saved choices.";
        try
        {
            Startup.IsChecked = _session.Startup.IsEnabled;
            Startup.IsEnabled = _session.Startup.CanConfigure;
            _startupReadable = _session.Startup.CanConfigure;
            if (!_startupReadable) Status.Text += " Logon startup is unavailable with an isolated data folder.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Startup.IsEnabled = false; _startupReadable = false; Status.Text += " Windows startup state is unavailable; other preferences can still be saved."; }
        Save.IsEnabled = _session.Loaded.CanSave;
    }

    private void Move(int delta)
    {
        var index = Games.SelectedIndex;
        if (index < 0 || index + delta < 0 || index + delta >= _rows.Count) return;
        _rows.Move(index, index + delta);
        Games.SelectedIndex = index + delta;
        Games.ScrollIntoView(Games.SelectedItem);
    }
    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(1);
    private void ResetItemSize_Click(object sender, RoutedEventArgs e) => ItemSize.Value = 100;

    private void ItemSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateShelfPreview();

    private void UpdateShelfPreview()
    {
        if (_ready) ShelfPreview.UpdatePreview(Defaults with { ShelfItemScale = ItemSize.Value / 100 });
    }

    private void ShelfPreviewMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && ShelfPreviewMode.SelectedIndex >= 0)
            ShelfPreview.State = (BoardShelfPreviewState)ShelfPreviewMode.SelectedIndex;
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
        // A running visibility preview must stop before the illustration geometry resets.
        DockPreview?.CancelVisibilityAnimationPreview();
        DockIconSizeSlider.Value = UserSettings.DefaultDockIconSize;
        DockHorizontalPositionSlider.Value = UserSettings.DefaultDockHorizontalPosition;
        DockBottomOffsetSlider.Value = UserSettings.DefaultDockBottomOffset;
        DockStyleSelector.SelectedIndex = 0;
        DockBackgroundCustomColor.Text = Defaults.DockBackgroundCustomColor;
        // (geometry handlers above may schedule a debounced restart, but
        //  UpdateDockPreview(restartLaunchAnimation: true) below cancels any
        //  pending debounce and plays exactly once.)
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
        _loadingDockLaunchAnimation = true;
        try
        {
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
        }
        finally { _loadingDockLaunchAnimation = false; }
        _lastDockLaunchAnimationSpec = null;
        UpdateDockPreview(restartLaunchAnimation: true);
        Status.Text = $"Dock options reset to their defaults: Mica background, no tray shadow, 40 DIP icons, centered and 12 DIP above the work area. Launch animation reset to {DockLaunchAnimationCatalog.Get(Defaults.DockLaunchAnimation).DisplayName}. Visibility animation reset to Unfold / Reverse Appearance.";
    }
    private void Dock_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateDockPreview();
    private void DockStyle_Changed(object sender, SelectionChangedEventArgs e) => UpdateDockPreview();
    private void DockBackground_Changed(object sender, SelectionChangedEventArgs e) => UpdateDockPreview();
    private void DockBackground_TextChanged(object sender, TextChangedEventArgs e) => UpdateDockPreview();
    private void DockShadow_Toggled(object sender, RoutedEventArgs e) => UpdateDockPreview();
    private void DockLaunchAnimation_Changed(object sender, SelectionChangedEventArgs e) =>
        UpdateDockPreview(restartLaunchAnimation: true);
    private void DockLaunchAnimation_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateDockPreview(debounceLaunchAnimation: true);
    private void DockLaunchAnimation_TextChanged(object sender, TextChangedEventArgs e) =>
        UpdateDockPreview(debounceLaunchAnimation: true);
    private void DockAurora_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateDockPreview(restartLaunchAnimation:
            DockLaunchAnimationCatalog.Get(SelectedDockLaunchAnimationKind()).SupportsAuroraLighting);
    private void DockAurora_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateDockPreview(debounceLaunchAnimation: true);
    private void DockAurora_TextChanged(object sender, TextChangedEventArgs e) =>
        UpdateDockPreview(debounceLaunchAnimation: true);
    private void ReplayDockLaunchAnimation_Click(object sender, RoutedEventArgs e) => ReplayDockLaunchAnimationPreview();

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

    /// <summary>Effective reduced motion shared with the illustration and launch previews.</summary>
    private bool IsEffectiveReducedMotion => _dockLaunchAnimationReducedMotionOverride ?? !SystemParameters.ClientAreaAnimation;

    /// <summary>Visibility animations are suppressed only when this setting respects reduced motion.</summary>
    private bool IsDockVisibilityReducedMotion =>
        DockRespectReducedMotion?.IsChecked == true && IsEffectiveReducedMotion;

    private DockVisibilityAnimationSpec CurrentDockVisibilityAnimationSpec() => DockVisibilityAnimationSpec.Normalize(new()
    {
        AppearanceKind = SelectedDockAppearanceAnimationKind(),
        DisappearanceKind = SelectedDockDisappearanceAnimationKind(),
        SpeedPercent = DockVisibilityAnimationSpeedSlider.Value,
        IntensityPercent = DockVisibilityAnimationIntensitySlider.Value,
        RespectReducedMotion = DockRespectReducedMotion.IsChecked == true
    });

    private void DockVisibilityAnimation_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        UpdateDockVisibilityAnimationDescriptions();
        // Selection changes do not auto-play; preview is explicit via buttons.
        DockPreview?.CancelVisibilityAnimationPreview();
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
        var effectiveDisappearance = disappearance ?? appearance;
        DockAppearancePreviewButton.IsEnabled = !reduced && appearance != DockVisibilityAnimationKind.None;
        DockDisappearancePreviewButton.IsEnabled = !reduced && effectiveDisappearance != DockVisibilityAnimationKind.None;
        var animates = DockVisibilityAnimationSettingsHelper.Animates(appearance, disappearance);
        DockVisibilityAnimationSpeedOptions.Visibility = animates ? Visibility.Visible : Visibility.Collapsed;
        DockVisibilityAnimationIntensityOptions.Visibility = animates ? Visibility.Visible : Visibility.Collapsed;
        UpdateDockAuroraOptionVisibility();
        UpdateDockVisibilityAnimationValueLabels();
        if (reduced) DockPreview?.CancelVisibilityAnimationPreview();
    }

    private void UpdateDockVisibilityAnimationValueLabels()
    {
        if (DockVisibilityAnimationSpeedValue is null || DockVisibilityAnimationIntensityValue is null) return;
        DockVisibilityAnimationSpeedValue.Text =
            DockVisibilityAnimationSettingsHelper.DescribeSpeed(DockVisibilityAnimationSpeedSlider.Value);
        DockVisibilityAnimationIntensityValue.Text =
            DockVisibilityAnimationSettingsHelper.DescribeIntensity(DockVisibilityAnimationIntensitySlider.Value);
    }

    private void DockAppearancePreview_Click(object sender, RoutedEventArgs e)
    {
        var appearance = SelectedDockAppearanceAnimationKind();
        if (appearance == DockVisibilityAnimationKind.None)
        {
            Status.Text = "Appearance animation is set to None.";
            return;
        }
        if (DockPreview is null) return;
        var result = DockPreview.PlayVisibilityPreview(CurrentDockVisibilityAnimationSpec(), DockVisibilityDirection.Appear);
        var effective = result.Outcome == DockVisibilityPreviewOutcome.Unavailable ? appearance : result.Kind;
        Status.Text = DescribeVisibilityPreview(result, DockVisibilityAnimationCatalog.DisplayName(effective));
    }

    private void DockDisappearancePreview_Click(object sender, RoutedEventArgs e)
    {
        var appearance = SelectedDockAppearanceAnimationKind();
        var selected = SelectedDockDisappearanceAnimationKind();
        var effective = selected ?? appearance;
        if (effective == DockVisibilityAnimationKind.None)
        {
            Status.Text = "Disappearance animation is set to None.";
            return;
        }
        if (DockPreview is null) return;
        var result = DockPreview.PlayVisibilityPreview(CurrentDockVisibilityAnimationSpec(), DockVisibilityDirection.Disappear);
        var resolved = result.Outcome == DockVisibilityPreviewOutcome.Unavailable ? effective : result.Kind;
        var name = DockVisibilityAnimationCatalog.DisplayName(resolved);
        if (selected is null) name += " (Reverse Appearance)";
        Status.Text = DescribeVisibilityPreview(result, name);
    }

    private static string DescribeVisibilityPreview(DockVisibilityPreviewResult result, string name) =>
        result.Outcome switch
        {
            DockVisibilityPreviewOutcome.Played => $"Previewing {name} in the illustration.",
            DockVisibilityPreviewOutcome.Suppressed =>
                "Visibility previews are paused because Windows reduced motion is on and this setting is enabled.",
            DockVisibilityPreviewOutcome.Unavailable =>
                $"{name} is not available because its style is not registered; no fallback animation was played.",
            _ => $"{name} has no animation, so the illustration stays visible."
        };

    private DockLaunchAnimationKind SelectedDockLaunchAnimationKind() =>
        DockLaunchAnimationSettingsHelper.SelectedKind(DockLaunchAnimationSelector, Defaults.DockLaunchAnimation);

    private bool IsDockLaunchAnimationReducedMotion => IsEffectiveReducedMotion;

    /// <summary>Test hook mirroring the system-parameters path for reduced-motion handling.</summary>
    internal void SetDockLaunchAnimationReducedMotionForTesting(bool? reduced)
    {
        _dockLaunchAnimationReducedMotionOverride = reduced;
        UpdateDockPreview();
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

    /// <summary>Replays the in-dialog launch animation with the current spec (no-op when suppressed).</summary>
    internal bool ReplayDockLaunchAnimationPreview()
    {
        if (DockPreview is null || IsDockLaunchAnimationReducedMotion) return false;
        CancelDockLaunchAnimationDebounce();
        var spec = CurrentDockLaunchAnimationSpec();
        DockPreview.SetLaunchAnimationSpec(spec);
        _lastDockLaunchAnimationSpec = spec;
        return DockPreview.PlayLaunchAnimationPreview();
    }

    /// <summary>Runs a pending debounced preview restart now (tests/automation).</summary>
    internal bool FlushPendingDockLaunchAnimationPreview()
    {
        if (!_launchAnimationDebounce.IsEnabled) return false;
        CancelDockLaunchAnimationDebounce();
        return ReplayDockLaunchAnimationPreview();
    }

    private void ScheduleDockLaunchAnimationPreview()
    {
        if (IsDockLaunchAnimationReducedMotion || _loadingDockLaunchAnimation) return;
        _launchAnimationDebounce.Stop();
        _launchAnimationDebounce.Start();
    }

    private void LaunchAnimationDebounce_Tick(object? sender, EventArgs e)
    {
        _launchAnimationDebounce.Stop();
        ReplayDockLaunchAnimationPreview();
    }

    private void CancelDockLaunchAnimationDebounce() => _launchAnimationDebounce.Stop();

    private void CancelDockLaunchAnimationPreview()
    {
        CancelDockLaunchAnimationDebounce();
        DockPreview?.CancelLaunchAnimationPreview();
    }

    private void CancelDockVisibilityPreview()
    {
        DockPreview?.CancelVisibilityAnimationPreview();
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

    private void UpdateDockPreview(bool restartLaunchAnimation = false, bool debounceLaunchAnimation = false)
    {
        // Slider values change while InitializeComponent is still creating named controls.
        if (!_ready || DockPreview is null) return;
        var connected = DockStyleSelector.SelectedIndex == 1;
        var shadow = DockShadow.IsChecked == true;
        // The background applies in both styles; Connected only omits offset and shadow.
        DockBottomOffsetSlider.IsEnabled = DockShadow.IsEnabled = !connected;
        DockShadowSlider.IsEnabled = !connected && shadow;
        DockShadowOptions.Visibility = shadow ? Visibility.Visible : Visibility.Collapsed;
        var kind = SelectedDockBackgroundKind();
        DockCustomColorOptions.Visibility = kind == DockBackgroundKind.CustomColor ? Visibility.Visible : Visibility.Collapsed;
        DockCustomAcrylicOptions.Visibility = kind == DockBackgroundKind.CustomAcrylic ? Visibility.Visible : Visibility.Collapsed;
        var spec = CurrentDockBackgroundSpec(kind);
        UpdateDockBackgroundSwatches(spec);
        // Geometry edits (icon size, horizontal position, bottom offset,
        // Connected/Separated) move or scale the highlighted icon. When a
        // preview is active its overlays were laid out for the old stage, so
        // the funnel restarts it (debounced/coalesced). Background, shadow
        // and other non-geometry edits leave the geometry signature unchanged
        // and never restart a running preview.
        var geometry = (DockIconSizeSlider.Value, DockHorizontalPositionSlider.Value,
            DockBottomOffsetSlider.Value, connected);
        var geometryChanged = _lastDockPreviewGeometry is { } last && !last.Equals(geometry);
        _lastDockPreviewGeometry = geometry;
        DockPreview.Connected = connected;
        DockPreview.Update(DockIconSizeSlider.Value, DockHorizontalPositionSlider.Value,
            DockBottomOffsetSlider.Value, spec, shadow, DockShadowSlider.Value);
        UpdateDockLaunchAnimationPreview(restartLaunchAnimation, debounceLaunchAnimation, geometryChanged);
        // Reduced motion and effect availability also drive the visibility controls.
        UpdateDockVisibilityAnimationDescriptions();
    }

    private static DockLaunchAnimationSpec RelevantLaunchPreviewSpec(
        DockLaunchAnimationMetadata metadata, DockLaunchAnimationSpec spec) => spec with
    {
        Speed = metadata.SupportsSpeed ? spec.Speed : 0,
        Intensity = metadata.SupportsIntensity ? spec.Intensity : 0,
        ColorHex = metadata.SupportsColor ? spec.ColorHex : string.Empty,
        AuroraColorMode = metadata.SupportsAuroraLighting ? spec.AuroraColorMode : DockAuroraColorMode.Rgb,
        AuroraBrightness = metadata.SupportsAuroraLighting ? spec.AuroraBrightness : 1,
        AuroraGlowHeight = metadata.SupportsAuroraLighting ? spec.AuroraGlowHeight : 0,
        AuroraColorMovement = metadata.SupportsAuroraLighting ? spec.AuroraColorMovement : DockAuroraColorMovement.Flowing,
        AuroraCustomColor1Hex = metadata.SupportsAuroraLighting ? spec.AuroraCustomColor1Hex : string.Empty,
        AuroraCustomColor2Hex = metadata.SupportsAuroraLighting ? spec.AuroraCustomColor2Hex : string.Empty,
        AuroraCustomColor3Hex = metadata.SupportsAuroraLighting ? spec.AuroraCustomColor3Hex : string.Empty,
        AuroraMorphIntensity = metadata.SupportsMorphIntensity ? spec.AuroraMorphIntensity : 1
    };

    /// <summary>
    /// Single funnel for launch-animation visibility, description, reduced motion and
    /// in-dialog preview playback. Non-animation, non-geometry edits keep the current
    /// spec/stage, so an unrelated running preview is never restarted; a changed
    /// spec signature replays immediately, and a changed geometry signature while a
    /// preview is active restarts it once via the same debounce as speed/intensity
    /// edits (rapid slider ticks coalesce into a single trailing restart against
    /// the new stage size/position). Internal refreshes (high contrast, system
    /// parameters, swatches) change neither signature and never replay. Fields not used
    /// by the selected launch kind (for example shared Aurora palette edits while only
    /// a visibility style uses Aurora) do not replay or cancel an unrelated preview.
    /// </summary>
    private void UpdateDockLaunchAnimationPreview(bool restartLaunchAnimation, bool debounceLaunchAnimation,
        bool geometryChanged = false)
    {
        if (DockLaunchAnimationSelector is null || DockPreview is null) return;
        var kind = SelectedDockLaunchAnimationKind();
        var metadata = DockLaunchAnimationCatalog.Get(kind);
        DockLaunchAnimationDescription.Text = metadata.Description;
        DockLaunchAnimationSpeedOptions.Visibility = metadata.SupportsSpeed ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationIntensityOptions.Visibility = metadata.SupportsIntensity ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationColorOptions.Visibility = metadata.SupportsColor ? Visibility.Visible : Visibility.Collapsed;
        UpdateDockAuroraOptionVisibility();
        var reduced = IsDockLaunchAnimationReducedMotion;
        DockPreview.SetLaunchAnimationReducedMotion(reduced);
        DockLaunchAnimationReducedMotionNote.Visibility = reduced ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationReplay.IsEnabled = !reduced && kind != DockLaunchAnimationKind.None;
        if (reduced)
        {
            CancelDockLaunchAnimationDebounce();
            DockPreview.CancelLaunchAnimationPreview();
            _lastDockLaunchAnimationSpec = CurrentDockLaunchAnimationSpec();
            return;
        }
        var current = CurrentDockLaunchAnimationSpec();
        var changed = _lastDockLaunchAnimationSpec is not null
            && !RelevantLaunchPreviewSpec(metadata, _lastDockLaunchAnimationSpec)
                .Equals(RelevantLaunchPreviewSpec(metadata, current));
        DockPreview.SetLaunchAnimationSpec(current);
        if (_loadingDockLaunchAnimation)
        {
            _lastDockLaunchAnimationSpec = current;
            return;
        }
        if (debounceLaunchAnimation)
        {
            // Slider drags / color typing: coalesce restarts. Invalid color text
            // previews with the normalized fallback but never blocks here;
            // ValidateDockLaunchAnimationColor guards Apply/Save.
            if (changed || restartLaunchAnimation) ScheduleDockLaunchAnimationPreview();
            _lastDockLaunchAnimationSpec = current;
        }
        else if (restartLaunchAnimation || changed)
        {
            _lastDockLaunchAnimationSpec = current;
            CancelDockLaunchAnimationDebounce();
            DockPreview.PlayLaunchAnimationPreview();
        }
        else if (geometryChanged && DockPreview.IsLaunchAnimationActive)
        {
            // The highlighted icon moved/scaled mid-play: coalesce into one
            // debounced restart so the recreated animation lays out against
            // the new stage instead of the stale one. When no preview is
            // active a geometry edit alone must not start one.
            _lastDockLaunchAnimationSpec = current;
            ScheduleDockLaunchAnimationPreview();
        }
        else
        {
            _lastDockLaunchAnimationSpec = current;
        }
    }
    internal bool IsSystemParametersSubscribed => _systemParametersSubscribed;

    /// <summary>
    /// Plays the selected launch-animation preview once when the Dock options
    /// page becomes current (entry via <see cref="ShowCategory"/>/<see cref="Category_Changed"/>
    /// through <see cref="ApplyPageVisibility"/>, or already current on Loaded).
    /// Repeats while already on DockOptions — including the internal
    /// UpdateDockPreview refreshes — never trigger an extra play; leaving the
    /// page resets the flag (and cancels the preview). Suppressed (None or
    /// reduced motion) still counts as the entry attempt, so a later Loaded
    /// or internal refresh cannot replay it.
    /// </summary>
    private void TryAutoPlayDockLaunchAnimationPreviewOnEnter()
    {
        if (_dockOptionsAutoPlayed || !_ready || DockPreview is null) return;
        if (_currentCategory != SettingsCategory.DockOptions
            || DockOptionsPage?.Visibility != Visibility.Visible
            || LayoutDock?.IsChecked != true) return;
        _dockOptionsAutoPlayed = true;
        ReplayDockLaunchAnimationPreview();
    }

    internal async void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        SubscribeToSystemParameters();
        TryAutoPlayDockLaunchAnimationPreviewOnEnter();
        await CheckSavedConnectionAsync();
    }

    internal void SettingsWindow_Unloaded(object sender, RoutedEventArgs e)
    {
        CancelDockLaunchAnimationPreview();
        CancelDockVisibilityPreview();
        UnsubscribeFromSystemParameters();
    }

    // Mirrors the DockView pattern: refresh the illustrative Dock preview and
    // every swatch immediately when Windows high contrast toggles, and cancel /
    // re-enable launch-animation previews when Windows reduced motion toggles.
    internal void SystemParameters_StaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
        {
            UpdateDockPreview();
            UpdateDockBackgroundSwatches(CurrentDockBackgroundSpec(), refreshAll: true);
            return;
        }
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
        {
            // When reduced motion turned on, UpdateDockLaunchAnimationPreview
            // cancels the preview and disables Replay; when it turns off the
            // note hides and Replay re-enables (no automatic replay).
            UpdateDockPreview();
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
        if (_saving || _rollingBack || !ValidateDockBackgroundColors()
            || !ValidateDockLaunchAnimationColor() || !ValidateDockAuroraColors()) return;
        _saving = true; Apply.IsEnabled = Save.IsEnabled = Reset.IsEnabled = false;
        Status.Text = "Saving settings… Please wait before closing or exiting.";
        try
        {
            _runtimeApplied = true;
            var draft = Draft();
            _session.Preview(draft);
            await _applied();
            await _session.SavePreviewAsync(draft,
                updateStartup: _startupReadable);
            _committed = true;
            try { _previewEnded?.Invoke(); } catch (Exception exception) when (exception is not OutOfMemoryException)
            { Status.Text = "Settings were saved, but a runtime service did not refresh. Restart Game Shelf to apply all changes."; }
            _saving = false;
            DialogResult = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = exception is InvalidOperationException ? exception.Message : "Settings could not be saved. The preview remains active; Cancel restores the settings from before this dialog."; }
        finally { _saving = false; Apply.IsEnabled = true; Save.IsEnabled = _session.Loaded.CanSave; Reset.IsEnabled = true; }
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
            DesktopMode = Desktop.IsChecked == true,
            AutomaticArtwork = AutomaticArtwork.IsChecked == true,
            Layout = LayoutDock.IsChecked == true ? LayoutMode.Dock : LayoutMode.Shelf,
            DockIconSize = DockIconSizeSlider.Value,
            DockHorizontalPosition = DockHorizontalPositionSlider.Value,
            DockBottomOffset = DockBottomOffsetSlider.Value,
            DockStyle = DockStyleSelector.SelectedIndex == 1 ? DockStyle.Connected : DockStyle.Separate,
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
        // Only the customization relevant to the selected kind is validated; other
        // kinds fall back safely in Draft(), and invalid preview text never crashes
        // because the material resolver falls back too.
        if (LayoutDock?.IsChecked != true) return true;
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
        finally { _saving = false; Apply.IsEnabled = true; Save.IsEnabled = _session.Loaded.CanSave; Reset.IsEnabled = true; }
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
                if (!ending) { Apply.IsEnabled = true; Save.IsEnabled = _session.Loaded.CanSave; Reset.IsEnabled = true; }
            }
            else
            {
                _rollingBack = false; Apply.IsEnabled = true; Save.IsEnabled = _session.Loaded.CanSave; Reset.IsEnabled = true;
            }
        }
        return restored;
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!FluentDialog.Show(this, "Reset order, visibility, metadata and shelf preferences? Existing settings files will be preserved. Artwork, manual entries and Windows startup registration are kept.",
            "Reset Game Shelf settings", "Reset", cancellable: true)) return;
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
        var enteringDockOptions = category == SettingsCategory.DockOptions
            && _currentCategory != SettingsCategory.DockOptions;
        _currentCategory = category;
        GeneralPage.Visibility = category == SettingsCategory.General ? Visibility.Visible : Visibility.Collapsed;
        ShelfOptionsPane.Visibility = category == SettingsCategory.ShelfOptions ? Visibility.Visible : Visibility.Collapsed;
        DockOptionsPage.Visibility = category == SettingsCategory.DockOptions ? Visibility.Visible : Visibility.Collapsed;
        LibraryPage.Visibility = category == SettingsCategory.Library ? Visibility.Visible : Visibility.Collapsed;
        ArtworkPage.Visibility = category == SettingsCategory.Artwork ? Visibility.Visible : Visibility.Collapsed;
        AppearancePage.Visibility = category == SettingsCategory.Appearance ? Visibility.Visible : Visibility.Collapsed;
        if (category != SettingsCategory.DockOptions)
        {
            _dockOptionsAutoPlayed = false;
            CancelDockLaunchAnimationPreview();
            CancelDockVisibilityPreview();
        }
        else if (enteringDockOptions)
        {
            // ShowCategory also sets SelectedItem (Category_Changed reapplies
            // visibility) and then reapplies it here; the transition check plus
            // the auto-play flag guarantee exactly one play per entry.
            TryAutoPlayDockLaunchAnimationPreviewOnEnter();
        }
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
        CancelArtwork.IsEnabled = _artworkQueue?.IsRunning == true || _artworkQueue?.Results.Any(result => result.State == "Queued") == true;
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
