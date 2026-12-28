using System.Text.Json;
using System.Windows.Controls.Primitives;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using GameShelf.App.Audio;
using GameShelf.App.Hosting;
using GameShelf.App.Playtime;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;
using GameShelf.App.Controls;
using GameShelf.App.Artwork;
using GameShelf.App.Discovery;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Presentation.LiquidDock;

namespace GameShelf.App.Settings;

public partial class SettingsWindow : Window
{
    private static readonly UserSettings Defaults = new();
    private readonly SettingsSession _session;
    private readonly Func<Task> _applied;
    private readonly Action? _previewEnded;
    private readonly Func<UserSettings, DockVisibilityDirection?, string>? _previewAnimation;
    private readonly Func<UserSettings, string>? _previewIdleAnimation;
    private readonly Func<UserSettings, bool, string>? _previewHoverAnimation;
    private readonly Action? _cancelAnimationPreview;
    private readonly Func<UserSettings, Task>? _rollbackApplied;
    private readonly IReadOnlyList<GameEntry> _games;
    private readonly IReadOnlyList<DesktopMonitor> _monitors;
    private string? _savedDraft;
    private string? _savingDraft;
    private bool _saveRefreshQueued;
    private bool _saving;
    private bool _committed;
    private bool _runtimeApplied;
    private bool _rollingBack;
    private bool _startupReadable;
    // XAML selections raise Changed handlers while
    // InitializeComponent is still creating the remaining named controls.
    private bool _ready;
    private bool _populating;
    private bool _systemParametersSubscribed;
    private bool? _dockLaunchAnimationReducedMotionOverride;
    public bool IsSaving => _saving || _rollingBack;

    public SettingsWindow(SettingsSession session, IReadOnlyList<GameEntry> games,
        IReadOnlyList<DesktopMonitor> monitors, Func<Task> applied, ArtworkConnection? connection = null,
        AutomaticArtworkQueue? artworkQueue = null, Action<string?>? editArtwork = null, string? sources = null, bool artworkPage = false,
        Action? previewEnded = null, bool previewStarted = false, string? styleDataDirectory = null,
        Func<UserSettings, Task>? rollbackApplied = null,
        Func<UserSettings, DockVisibilityDirection?, string>? previewAnimation = null, Action? cancelAnimationPreview = null,
        Func<UserSettings, string>? previewIdleAnimation = null, Func<UserSettings, bool, string>? previewHoverAnimation = null,
        LibraryController? library = null, Action<string, double>? previewSound = null,
        PlaytimeService? playtime = null)
    {
        InitializeComponent();
        WindowTitleBarChrome.Attach(this);
        _previewAnimation = previewAnimation;
        _previewIdleAnimation = previewIdleAnimation;
        _previewHoverAnimation = previewHoverAnimation;
        _cancelAnimationPreview = cancelAnimationPreview;
        _session = session; _applied = applied; _previewEnded = previewEnded; _rollbackApplied = rollbackApplied; _games = games; _monitors = monitors;
        var styleRoot = styleDataDirectory ?? (Application.Current as App)?.DataDirectory;
        if (!previewStarted) _session.BeginPreview();
        PopulateDockLaunchAnimationSelector();
        PopulateDockVisibilityAnimationSelectors();
        PopulateDockIdleAnimationSelector();
        DockHoverAnimationSettingsHelper.PopulateSelector(DockHoverAnimationSelector);
        _ready = true;
        LibraryView.Attach(library, editArtwork, playtime);
        LibraryView.MergeScope = MergeLibrary;
        SoundsView.Attach(styleRoot is null ? null : new SoundPackLibrary(styleRoot), previewSound);
        SoundsView.Changed += (_, _) => QueueSaveRefresh();
        SoundsView.StatusChanged += (_, message) => Status.Text = message;
        Populate();
        _savedDraft = DraftFingerprint();
        RefreshSaveState();
        AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => QueueSaveRefresh()), true);
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(DraftChanged), true);
        AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(DraftChanged), true);
        AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, e) =>
        {
            // ScrollBar and ProgressBar are also RangeBase; only sliders edit the draft.
            if (e.OriginalSource is not Slider) return;
            UpdateSliderResets();
            QueueSaveRefresh();
        }), true);
        AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => QueueSaveRefresh()), true);
        LibraryView.SetSourcesStatus(sources);
        LibraryView.Changed += (_, _) => QueueSaveRefresh();
        ArtworkView.Changed += (_, _) => QueueSaveRefresh();
        SoundsView.ResetRequested += (_, _) => ResetGroup("Sounds");
        LibraryView.ResetRequested += (_, _) => ResetGroup("Library");
        ArtworkView.ResetRequested += (_, _) => ResetGroup("Artwork");
        ArtworkView.Attach(session, games.Count, connection, artworkQueue, editArtwork);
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
            ArtworkView.Detach();
            LibraryView.Detach();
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

    /// <summary>Rows that follow a library change are not user edits: a clean draft stays clean.</summary>
    private void MergeLibrary(Action merge)
    {
        var before = DraftFingerprint();
        merge();
        var after = DraftFingerprint();
        if (_savedDraft == before) _savedDraft = after;
        if (_savingDraft == before) _savingDraft = after;
        QueueSaveRefresh();
    }

    private void DraftChanged(object sender, RoutedEventArgs e) => QueueSaveRefresh();

    private void QueueSaveRefresh()
    {
        if (_saveRefreshQueued) return;
        _saveRefreshQueued = true;
        // Checkbox bindings must update their source before reading the draft.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _saveRefreshQueued = false;
            ArtworkView.SetHiddenGames(LibraryView.HiddenGameIds);
            RefreshSaveState();
        }));
    }

    private void RefreshSaveState() => Save.IsEnabled = !_saving && !_rollingBack && !_committed
        && _session.Loaded.CanSave && _savedDraft != DraftFingerprint();

    private void Populate()
    {
        _populating = true;
        try
        {
            var current = _session.Current;
            Desktop.IsChecked = current.DesktopMode;
            SoundEffectsEnabled.IsChecked = current.SoundEffectsEnabled;
            SoundsView.Populate(current);
            ArtworkView.Populate(current);
            LayoutDock.IsChecked = current.Layout == LayoutMode.Dock;
            LayoutShelf.IsChecked = current.Layout != LayoutMode.Dock;
            UpdateLayoutCategoryVisibility();
            Horizontal.Value = current.HorizontalPosition;
            Bottom.Value = current.BottomOffset;
            DockWidthSlider.Value = current.DockWidthPercent;
            DockHeightSlider.Value = current.DockHeight;
            DockCornerRadiusSlider.Value = current.DockCornerRadius;
            DockHorizontalPositionSlider.Value = current.DockHorizontalPosition;
            DockBottomOffsetSlider.Value = current.DockBottomOffset;
            DockBottomSpaceSlider.Value = current.DockBottomSpace;
            DockStyleSelector.SelectedIndex = (int)current.DockStyle;
            SelectDockAnchorMode(current.DockAnchorMode);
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
            DockSmartAutoHide.IsChecked = current.DockSmartAutoHide;
            DockVisibilityAnimationSettingsHelper.TrySelectAppearance(DockAppearanceAnimationSelector, current.DockAppearanceAnimation);
            DockVisibilityAnimationSettingsHelper.TrySelectDisappearance(DockDisappearanceAnimationSelector, current.DockDisappearanceAnimation);
            DockIdleAnimationSettingsHelper.TrySelectByTag(DockIdleAnimationSelector, current.DockIdleAnimation);
            DockHoverAnimationSettingsHelper.TrySelectByTag(DockHoverAnimationSelector, current.DockHoverAnimation);
            DockHoverAnimationSpeedSlider.Value = current.DockHoverAnimationSpeedPercent;
            DockHoverAnimationIntensitySlider.Value = current.DockHoverAnimationIntensityPercent;
            var titleFonts = GameTitleFont.Choices(current.TitleFontFamily);
            TitleFontSelector.ItemsSource = titleFonts;
            TitleFontSelector.SelectedItem = GameTitleFont.Find(titleFonts, current.TitleFontFamily);
            TitleSizeSlider.Value = current.TitleSizePercent;
            var ambient = DynamicAmbientLightingValues.From(current);
            DynamicAmbientLightingEnabled.IsChecked = ambient.Enabled;
            DynamicAmbientLightingIntensitySlider.Value = ambient.IntensityPercent;
            DynamicAmbientLightingRadiusSlider.Value = ambient.RadiusDip;
            DynamicAmbientLightingTransitionSpeedSlider.Value = ambient.TransitionSpeedPercent;
            UpdateDynamicAmbientLightingOptions();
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
            UpdateSliderResets();
            var choices = new List<MonitorChoice> { new(null, "Follow primary display") };
            choices.AddRange(_monitors.Select(monitor => new MonitorChoice(monitor.DeviceName, monitor.ToString())));
            if (current.MonitorDevice is { } missing && !_monitors.Any(monitor => monitor.DeviceName == missing))
                choices.Add(new(missing, missing + " (unavailable; using primary)"));
            Monitors.ItemsSource = choices;
            DockMonitors.ItemsSource = choices;
            var selectedMonitor = choices.FirstOrDefault(monitor => monitor.DeviceName == current.MonitorDevice) ?? choices.FirstOrDefault();
            Monitors.SelectedItem = selectedMonitor;
            DockMonitors.SelectedItem = selectedMonitor;
            LibraryView.Populate(current, _games);
            ArtworkView.SetHiddenGames(LibraryView.HiddenGameIds);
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
        finally
        {
            _populating = false;
        }
    }

    private void ResetSlider_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _rollingBack || sender is not Button { Tag: Slider slider } reset) return;
        // Reset icons hide at the default; keep keyboard focus on the row.
        var focused = reset.IsKeyboardFocused;
        slider.Value = DefaultOf(slider);
        if (focused && reset.Visibility != Visibility.Visible) slider.Focus();
        QueueSaveRefresh();
    }

    /// <summary>Offers a slider's reset only while it differs from its default. Hidden keeps the row aligned.</summary>
    private void UpdateSliderResets()
    {
        foreach (var (reset, slider) in new[]
        {
            (ResetItemSize, ItemSize),
            (ResetHorizontal, Horizontal),
            (ResetBottom, Bottom),
            (ResetDockWidthSlider, DockWidthSlider),
            (ResetDockHeightSlider, DockHeightSlider),
            (ResetDockCornerRadiusSlider, DockCornerRadiusSlider),
            (ResetDockHorizontalPositionSlider, DockHorizontalPositionSlider),
            (ResetDockBottomSpaceSlider, DockBottomSpaceSlider),
            (ResetDockHoverAnimationSpeedSlider, DockHoverAnimationSpeedSlider),
            (ResetDockHoverAnimationIntensitySlider, DockHoverAnimationIntensitySlider),
            (ResetDockLaunchAnimationSpeedSlider, DockLaunchAnimationSpeedSlider),
            (ResetDockLaunchAnimationIntensitySlider, DockLaunchAnimationIntensitySlider),
            (ResetDockAuroraMorphIntensitySlider, DockAuroraMorphIntensitySlider),
            (ResetDockVisibilityAnimationSpeedSlider, DockVisibilityAnimationSpeedSlider),
            (ResetDockVisibilityAnimationIntensitySlider, DockVisibilityAnimationIntensitySlider),
            (ResetDockAuroraBrightnessSlider, DockAuroraBrightnessSlider),
            (ResetDockAuroraGlowHeightSlider, DockAuroraGlowHeightSlider),
            (ResetTitleSizeSlider, TitleSizeSlider),
            (ResetDynamicAmbientLightingIntensitySlider, DynamicAmbientLightingIntensitySlider),
            (ResetDynamicAmbientLightingRadiusSlider, DynamicAmbientLightingRadiusSlider),
            (ResetDynamicAmbientLightingTransitionSpeedSlider, DynamicAmbientLightingTransitionSpeedSlider)
        })
            reset.Visibility = Math.Abs(slider.Value - DefaultOf(slider)) > 1e-6 ? Visibility.Visible : Visibility.Hidden;
    }

    private static double DefaultOf(Slider slider) => slider.Name switch
    {
        "ItemSize" => Defaults.ShelfItemScale * 100,
        "Horizontal" => Defaults.HorizontalPosition,
        "Bottom" => Defaults.BottomOffset,
        "DockWidthSlider" => Defaults.DockWidthPercent,
        "DockHeightSlider" => Defaults.DockHeight,
        "DockCornerRadiusSlider" => Defaults.DockCornerRadius,
        "DockHorizontalPositionSlider" => Defaults.DockHorizontalPosition,
        "DockBottomOffsetSlider" => Defaults.DockBottomOffset,
        "DockBottomSpaceSlider" => Defaults.DockBottomSpace,
        "DockBackgroundCustomOpacitySlider" => Defaults.DockBackgroundCustomOpacity,
        "DockBackgroundCustomTintOpacitySlider" => Defaults.DockBackgroundCustomTintOpacity,
        "DockBackgroundCustomLuminositySlider" => Defaults.DockBackgroundCustomLuminosity,
        "DockShadowSlider" => Defaults.DockShadowOpacity,
        "DockHoverAnimationSpeedSlider" => Defaults.DockHoverAnimationSpeedPercent,
        "DockHoverAnimationIntensitySlider" => Defaults.DockHoverAnimationIntensityPercent,
        "DockLaunchAnimationSpeedSlider" => Defaults.DockLaunchAnimationSpeed,
        "DockLaunchAnimationIntensitySlider" => Defaults.DockLaunchAnimationIntensity,
        "DockVisibilityAnimationSpeedSlider" => Defaults.DockVisibilityAnimationSpeedPercent,
        "DockVisibilityAnimationIntensitySlider" => Defaults.DockVisibilityAnimationIntensityPercent,
        "DockAuroraBrightnessSlider" => Defaults.DockAuroraBrightness,
        "DockAuroraGlowHeightSlider" => Defaults.DockAuroraGlowHeight,
        "DockAuroraMorphIntensitySlider" => Defaults.DockAuroraMorphIntensity,
        "TitleSizeSlider" => Defaults.TitleSizePercent,
        "DynamicAmbientLightingIntensitySlider" => Defaults.DynamicAmbientLightingIntensityPercent,
        "DynamicAmbientLightingRadiusSlider" => Defaults.DynamicAmbientLightingRadiusDip,
        "DynamicAmbientLightingTransitionSpeedSlider" => Defaults.DynamicAmbientLightingTransitionSpeedPercent,
        _ => slider.Value
    };

    private void SoundEffects_Changed(object sender, RoutedEventArgs e) =>
        SoundsCategory.Visibility = SoundEffectsEnabled.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private void ResetOptions_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string group }) ResetGroup(group);
    }

    private void ResetGroup(string group)
    {
        if (_saving || _rollingBack) return;
        _populating = true;
        try
        {
            switch (group)
            {
                case "General":
                    Desktop.IsChecked = Defaults.DesktopMode;
                    SoundEffectsEnabled.IsChecked = Defaults.SoundEffectsEnabled;
                    if (Startup.IsEnabled) Startup.IsChecked = Defaults.LaunchAtLogon;
                    break;
                case "Shelf":
                    ItemSize.Value = Defaults.ShelfItemScale * 100;
                    Horizontal.Value = Defaults.HorizontalPosition;
                    Bottom.Value = Defaults.BottomOffset;
                    Monitors.SelectedIndex = 0;
                    break;
                case "Sounds": SoundsView.ResetToDefaults(); break;
                case "Library": LibraryView.ResetToDefaults(); break;
                case "Artwork": ArtworkView.ResetToDefaults(); break;
                case "Layout": LayoutShelf.IsChecked = true; break;
                case "TitleFont":
                    TitleFontSelector.SelectedIndex = 0;
                    TitleSizeSlider.Value = Defaults.TitleSizePercent;
                    break;
                case "AmbientLighting":
                    var ambientDefaults = DynamicAmbientLightingValues.Default;
                    DynamicAmbientLightingEnabled.IsChecked = ambientDefaults.Enabled;
                    DynamicAmbientLightingIntensitySlider.Value = ambientDefaults.IntensityPercent;
                    DynamicAmbientLightingRadiusSlider.Value = ambientDefaults.RadiusDip;
                    DynamicAmbientLightingTransitionSpeedSlider.Value = ambientDefaults.TransitionSpeedPercent;
                    UpdateDynamicAmbientLightingOptions();
                    break;
                case "DockPlacement":
                    SelectDockAnchorMode(Defaults.DockAnchorMode);
                    DockCornerRadiusSlider.Value = Defaults.DockCornerRadius;
                    DockWidthSlider.Value = Defaults.DockWidthPercent;
                    DockHeightSlider.Value = Defaults.DockHeight;
                    DockHorizontalPositionSlider.Value = Defaults.DockHorizontalPosition;
                    DockBottomSpaceSlider.Value = Defaults.DockBottomSpace;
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
                    DockSmartAutoHide.IsChecked = Defaults.DockSmartAutoHide;
                    break;
                case "HoverAnimation":
                    DockHoverAnimationSettingsHelper.TrySelectByTag(DockHoverAnimationSelector, Defaults.DockHoverAnimation);
                    DockHoverAnimationSpeedSlider.Value = Defaults.DockHoverAnimationSpeedPercent;
                    DockHoverAnimationIntensitySlider.Value = Defaults.DockHoverAnimationIntensityPercent;
                    break;
                case "IdleAnimation":
                    DockIdleAnimationSettingsHelper.TrySelectByTag(DockIdleAnimationSelector, Defaults.DockIdleAnimation);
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
            if (group == "HoverAnimation") PreviewHoverAnimation(play: false);
            QueueSaveRefresh();
            Status.Text = "Defaults restored in the draft. Preview to see them or Save to keep them.";
        }
        finally
        {
            _populating = false;
        }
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
        _populating = true;
        try
        {
            DockWidthSlider.Value = 100;
            DockHeightSlider.Value = UserSettings.DefaultDockHeight;
            DockCornerRadiusSlider.Value = Defaults.DockCornerRadius;
            DockHorizontalPositionSlider.Value = UserSettings.DefaultDockHorizontalPosition;
            DockBottomOffsetSlider.Value = UserSettings.DefaultDockBottomOffset;
            DockBottomSpaceSlider.Value = Defaults.DockBottomSpace;
            DockStyleSelector.SelectedIndex = 0;
            SelectDockAnchorMode(DockAnchorMode.EdgeConnected);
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
            DockSmartAutoHide.IsChecked = Defaults.DockSmartAutoHide;
            DockVisibilityAnimationSettingsHelper.TrySelectAppearance(DockAppearanceAnimationSelector, Defaults.DockAppearanceAnimation);
            DockVisibilityAnimationSettingsHelper.TrySelectDisappearance(DockDisappearanceAnimationSelector, Defaults.DockDisappearanceAnimation);
            DockIdleAnimationSettingsHelper.TrySelectByTag(DockIdleAnimationSelector, Defaults.DockIdleAnimation);
            DockHoverAnimationSettingsHelper.TrySelectByTag(DockHoverAnimationSelector, Defaults.DockHoverAnimation);
            DockHoverAnimationSpeedSlider.Value = Defaults.DockHoverAnimationSpeedPercent;
            DockHoverAnimationIntensitySlider.Value = Defaults.DockHoverAnimationIntensityPercent;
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
            PreviewHoverAnimation(play: false);
            Status.Text = $"Dock options reset to their defaults: Edge-Connected anchor, 40 DIP icons, centered position. Launch animation reset to {DockLaunchAnimationCatalog.Get(Defaults.DockLaunchAnimation).DisplayName}. Visibility animation reset to Unfold / Match Appearance. Hover animation reset to Liquid Swell. Idle animation reset to None.";
        }
        finally
        {
            _populating = false;
        }
    }

    private static DockAnchorMode NormalizeDockAnchorMode(DockAnchorMode mode) =>
        Enum.IsDefined(mode) ? mode : DockAnchorMode.EdgeConnected;

    private void SelectDockAnchorMode(DockAnchorMode mode)
    {
        mode = NormalizeDockAnchorMode(mode);
        DockAnchorModeFloating.IsChecked = mode == DockAnchorMode.Floating;
        DockAnchorModeEdgeConnected.IsChecked = mode == DockAnchorMode.EdgeConnected;
    }

    private DockAnchorMode SelectedDockAnchorMode() =>
        DockAnchorModeFloating?.IsChecked == true ? DockAnchorMode.Floating : DockAnchorMode.EdgeConnected;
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
    private void DockLaunchAnimation_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateDockOptions();
        if (_ready && !_populating && _previewAnimation is not null && LayoutDock?.IsChecked == true)
            ShowAnimationPreview(null);
    }

    private void DockLaunchAnimation_Committed(object sender, EventArgs e)
    {
        if (!_ready || _populating || _previewAnimation is null) return;
        if (sender is AnimationSelectorComboBox { LastCommitChangedSelection: true }) return;
        ShowAnimationPreview(null);
    }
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

    private void PopulateDockIdleAnimationSelector()
    {
        DockIdleAnimationSettingsHelper.PopulateSelector(DockIdleAnimationSelector);
        UpdateDockIdleAnimationDescription();
    }

    private DockIdleAnimationKind SelectedDockIdleAnimationKind() =>
        DockIdleAnimationSettingsHelper.SelectedKind(DockIdleAnimationSelector, Defaults.DockIdleAnimation);

    private void UpdateDockIdleAnimationDescription()
    {
        if (DockIdleAnimationDescription is null || DockIdleAnimationSelector is null) return;
        var kind = SelectedDockIdleAnimationKind();
        DockIdleAnimationDescription.Text = DockIdleAnimationSettingsHelper.DescriptionFor(kind);
        if (DockIdleAnimationReducedMotionNote is not null)
        {
            var showNote = kind != DockIdleAnimationKind.None && IsEffectiveReducedMotion;
            DockIdleAnimationReducedMotionNote.Visibility = showNote ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>Current draft Dynamic Ambient Lighting values (normalized); preview/rollback flow through <see cref="Draft"/>.</summary>
    internal DynamicAmbientLightingValues DraftDynamicAmbientLightingValues() => new(
        DynamicAmbientLightingEnabled?.IsChecked == true,
        DynamicAmbientLightingSettingsHelper.NormalizeIntensityPercent(DynamicAmbientLightingIntensitySlider?.Value ?? UserSettings.DefaultDynamicAmbientLightingIntensityPercent),
        DynamicAmbientLightingSettingsHelper.NormalizeRadiusDip(DynamicAmbientLightingRadiusSlider?.Value ?? UserSettings.DefaultDynamicAmbientLightingRadiusDip),
        DynamicAmbientLightingSettingsHelper.NormalizeTransitionSpeedPercent(DynamicAmbientLightingTransitionSpeedSlider?.Value ?? UserSettings.DefaultDynamicAmbientLightingTransitionSpeedPercent));

    private void UpdateDynamicAmbientLightingOptions()
    {
        if (DynamicAmbientLightingOptions is null || DynamicAmbientLightingEnabled is null) return;
        DynamicAmbientLightingOptions.IsEnabled = DynamicAmbientLightingEnabled.IsChecked == true;
    }

    private void DynamicAmbientLighting_Changed(object sender, RoutedEventArgs e)
    {
        UpdateDynamicAmbientLightingOptions();
        if (_ready) QueueSaveRefresh();
    }

    private void DockIdleAnimation_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        UpdateDockIdleAnimationDescription();
        if (!_populating && _previewIdleAnimation is not null && LayoutDock?.IsChecked == true)
            ShowIdleAnimationPreview();
    }

    private void DockIdleAnimation_Committed(object sender, EventArgs e)
    {
        if (!_ready || _populating || _previewIdleAnimation is null) return;
        if (sender is AnimationSelectorComboBox { LastCommitChangedSelection: true }) return;
        ShowIdleAnimationPreview();
    }

    private void ShowIdleAnimationPreview()
    {
        if (_saving || _rollingBack) return;
        try
        {
            Status.Text = _previewIdleAnimation?.Invoke(Draft())
                ?? "Idle animation preview is available when Settings is opened from a running Dock.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = "The live idle animation preview could not start. Try again when the Dock is visible and idle."; }
    }

    private DockHoverAnimationKind SelectedDockHoverAnimationKind() =>
        DockHoverAnimationSettingsHelper.SelectedKind(DockHoverAnimationSelector, Defaults.DockHoverAnimation);

    private void UpdateDockHoverAnimationOptions()
    {
        var kind = SelectedDockHoverAnimationKind();
        DockHoverAnimationDescription.Text = DockHoverAnimationSettingsHelper.DescriptionFor(kind);
        DockHoverAnimationSpeedOptions.Visibility = LiquidDockHoverStyle.SupportsSpeed(kind) ? Visibility.Visible : Visibility.Collapsed;
        DockHoverAnimationIntensityOptions.Visibility = LiquidDockHoverStyle.SupportsIntensity(kind) ? Visibility.Visible : Visibility.Collapsed;
        DockHoverAnimationReducedMotionNote.Visibility = kind != DockHoverAnimationKind.None && IsEffectiveReducedMotion
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DockHoverAnimation_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        UpdateDockHoverAnimationOptions();
        PreviewHoverAnimation(play: true);
    }

    private void DockHoverAnimation_Committed(object sender, EventArgs e)
    {
        if (!_ready || sender is AnimationSelectorComboBox { LastCommitChangedSelection: true }) return;
        PreviewHoverAnimation(play: true);
    }

    private void DockHoverAnimation_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_ready && !_populating) PreviewHoverAnimation(play: false);
    }

    private void PreviewHoverAnimation_Click(object sender, RoutedEventArgs e) => PreviewHoverAnimation(play: true);

    private void PreviewHoverAnimation(bool play)
    {
        // Populating and group resets only apply quietly; there is nothing to see until Dock is the layout.
        if (_saving || _rollingBack || (_populating && play) || LayoutDock.IsChecked != true) return;
        try
        {
            Status.Text = _previewHoverAnimation?.Invoke(Draft(), play)
                ?? "Hover animation preview is available when Settings is opened from a running Dock.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = "The live hover animation preview could not start. Try again when the Dock is visible and idle."; }
    }

    private DockVisibilityAnimationKind SelectedDockAppearanceAnimationKind() =>
        DockVisibilityAnimationSettingsHelper.SelectedAppearance(DockAppearanceAnimationSelector, Defaults.DockAppearanceAnimation);

    private DockVisibilityAnimationKind? SelectedDockDisappearanceAnimationKind() =>
        DockVisibilityAnimationSettingsHelper.SelectedDisappearance(DockDisappearanceAnimationSelector);

    private static bool VisibilityKindUsesAuroraPalette(DockVisibilityAnimationKind kind) =>
        kind == DockVisibilityAnimationKind.AuroraFormation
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
        if (_populating || _previewAnimation is null || LayoutDock?.IsChecked != true) return;
        var direction = ReferenceEquals(sender, DockDisappearanceAnimationSelector)
            ? DockVisibilityDirection.Disappear
            : DockVisibilityDirection.Appear;
        ShowAnimationPreview(direction);
    }

    private void DockVisibilityAnimation_Committed(object sender, EventArgs e)
    {
        if (!_ready || _populating || _previewAnimation is null) return;
        if (sender is AnimationSelectorComboBox { LastCommitChangedSelection: true }) return;
        var direction = ReferenceEquals(sender, DockDisappearanceAnimationSelector)
            ? DockVisibilityDirection.Disappear
            : DockVisibilityDirection.Appear;
        ShowAnimationPreview(direction);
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
        // Match Appearance resolves to the appearance kind; None on both means nothing animates.
        var animates = DockVisibilityAnimationSettingsHelper.Animates(appearance, disappearance);
        DockVisibilityAnimationSpeedOptions.Visibility = animates ? Visibility.Visible : Visibility.Collapsed;
        DockVisibilityAnimationIntensityOptions.Visibility = animates ? Visibility.Visible : Visibility.Collapsed;
        UpdateDockAuroraOptionVisibility();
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
        if (DockCornerRadiusOptions is not null)
            DockCornerRadiusOptions.Visibility = SelectedDockAnchorMode() == DockAnchorMode.Floating
                ? Visibility.Visible
                : Visibility.Collapsed;
        if (DockHorizontalPositionOptions is not null && DockWidthSlider is not null)
            DockHorizontalPositionOptions.Visibility = DockWidthSlider.Value < 100 - 1e-6
                ? Visibility.Visible
                : Visibility.Collapsed;
        var kind = SelectedDockLaunchAnimationKind();
        var metadata = DockLaunchAnimationCatalog.Get(kind);
        DockLaunchAnimationDescription.Text = metadata.Description;
        DockLaunchAnimationSpeedOptions.Visibility = metadata.SupportsSpeed ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationIntensityOptions.Visibility = metadata.SupportsIntensity ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationColorOptions.Visibility = metadata.SupportsColor ? Visibility.Visible : Visibility.Collapsed;
        DockLaunchAnimationReducedMotionNote.Visibility = IsDockLaunchAnimationReducedMotion ? Visibility.Visible : Visibility.Collapsed;
        UpdateDockAuroraOptionVisibility();
        UpdateDockVisibilityAnimationDescriptions();
        UpdateDockIdleAnimationDescription();
        UpdateDockHoverAnimationOptions();
    }

    internal bool IsSystemParametersSubscribed => _systemParametersSubscribed;

    internal async void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        SubscribeToSystemParameters();
        await ArtworkView.CheckSavedConnectionAsync();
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
        _savingDraft = DraftFingerprint();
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
            // Awaited: a launch being recorded may hold the save gate, and resumes on this thread.
            await _session.BeginPreviewAsync();
            _savedDraft = _savingDraft;
            _runtimeApplied = false;
            Status.Text = "Settings saved. Further edits can be previewed or saved; Cancel restores this save.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = exception is InvalidOperationException ? exception.Message : "Settings could not be saved. The preview remains active; Cancel restores the settings from before this dialog."; }
        finally { _savingDraft = null; _saving = false; Apply.IsEnabled = true; RefreshSaveState(); Reset.IsEnabled = true; }
    }

    private UserSettings Draft()
    {
        var monitorBox = LayoutDock.IsChecked == true ? DockMonitors : Monitors;
        var monitor = (monitorBox.SelectedItem as MonitorChoice)?.DeviceName;
        var current = _session.Current;
        var draft = current with
        {
            ShelfItemScale = ItemSize.Value / 100,
            DesktopMode = Desktop.IsChecked == true,
            SoundEffectsEnabled = SoundEffectsEnabled.IsChecked == true,
            Layout = LayoutDock.IsChecked == true ? LayoutMode.Dock : LayoutMode.Shelf,
            DockWidthPercent = DockWidthSlider.Value,
            DockHeight = DockHeightSlider.Value,
            DockCornerRadius = DockCornerRadiusSlider.Value,
            DockHorizontalPosition = DockHorizontalPositionSlider.Value,
            DockBottomOffset = DockBottomOffsetSlider.Value,
            DockBottomSpace = DockBottomSpaceSlider.Value,
            DockStyle = DockStyleSelector.SelectedIndex == 1 ? DockStyle.Connected : DockStyle.Separate,
            DockAnchorMode = SelectedDockAnchorMode(),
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
            DockSmartAutoHide = DockSmartAutoHide.IsChecked == true,
            DockIdleAnimation = SelectedDockIdleAnimationKind(),
            DockHoverAnimation = SelectedDockHoverAnimationKind(),
            DockHoverAnimationSpeedPercent = DockHoverAnimationSpeedSlider.Value,
            DockHoverAnimationIntensityPercent = DockHoverAnimationIntensitySlider.Value,
            TitleFontFamily = (TitleFontSelector.SelectedItem as GameTitleFontChoice)?.Name,
            TitleSizePercent = TitleSizeSlider.Value,
            MonitorDevice = monitor,
            HorizontalPosition = Horizontal.Value,
            BottomOffset = Bottom.Value,
            LaunchAtLogon = _startupReadable ? Startup.IsChecked == true : current.LaunchAtLogon,
            Metadata = new(current.Metadata, StringComparer.Ordinal)
        };
        return ArtworkView.ApplyTo(LibraryView.ApplyTo(SoundsView.ApplyTo(DraftDynamicAmbientLightingValues().ApplyTo(draft))));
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

    private sealed record MonitorChoice(string? DeviceName, string Label)
    { public override string ToString() => Label; }

    public void ShowCategory(SettingsCategory category)
    {
        UpdateLayoutCategoryVisibility();
        if ((category == SettingsCategory.ShelfOptions && LayoutDock.IsChecked == true)
            || (category == SettingsCategory.DockOptions && LayoutDock.IsChecked != true))
            category = SettingsCategory.Appearance;
        if (category == SettingsCategory.Sounds && SoundEffectsEnabled.IsChecked != true) category = SettingsCategory.General;
        var item = CategoryItem(category);
        if (!ReferenceEquals(Categories.SelectedItem, item)) Categories.SelectedItem = item;
        ApplyPageVisibility(category);
        if (IsLoaded) _ = ArtworkView.CheckSavedConnectionAsync();
    }
    private SettingsCategory? CategoryOf(object? item)
    {
        if (ReferenceEquals(item, GeneralCategory)) return SettingsCategory.General;
        if (ReferenceEquals(item, SoundsCategory)) return SettingsCategory.Sounds;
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
        SettingsCategory.Sounds => SoundsCategory,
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
        SoundsView.Visibility = category == SettingsCategory.Sounds ? Visibility.Visible : Visibility.Collapsed;
        ShelfOptionsPage.Visibility = category == SettingsCategory.ShelfOptions ? Visibility.Visible : Visibility.Collapsed;
        DockOptionsPage.Visibility = category == SettingsCategory.DockOptions ? Visibility.Visible : Visibility.Collapsed;
        LibraryView.Visibility = category == SettingsCategory.Library ? Visibility.Visible : Visibility.Collapsed;
        ArtworkView.Visibility = category == SettingsCategory.Artwork ? Visibility.Visible : Visibility.Collapsed;
        AppearancePage.Visibility = category == SettingsCategory.Appearance ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Category_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (GeneralPage is null || ArtworkView is null) return;
        var category = CategoryOf(Categories.SelectedItem) ?? SettingsCategory.General;
        if ((category == SettingsCategory.ShelfOptions && LayoutDock?.IsChecked == true)
            || (category == SettingsCategory.DockOptions && LayoutDock?.IsChecked != true))
        {
            var fallback = SettingsCategory.Appearance;
            if (AppearanceCategory is not null) Categories.SelectedItem = CategoryItem(fallback);
            return;
        }
        ApplyPageVisibility(category);
        if (IsLoaded) _ = ArtworkView.CheckSavedConnectionAsync();
    }
}
