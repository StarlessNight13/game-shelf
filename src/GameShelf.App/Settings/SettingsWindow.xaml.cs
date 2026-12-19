using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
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
using Microsoft.Win32;

namespace GameShelf.App.Settings;

public partial class SettingsWindow : Window
{
    private static readonly UserSettings Defaults = new();
    private static BoardAppearance DefaultAppearance => Defaults.BoardWidgets.Appearance;
    private readonly SettingsSession _session;
    private readonly ObservableCollection<GamePreference> _rows;
    private readonly ObservableCollection<WidgetPreference> _widgetRows = [];
    private readonly Func<Task> _applied;
    private readonly Action? _previewEnded;
    private readonly Func<UserSettings, Task>? _rollbackApplied;
    private readonly IReadOnlyList<GameEntry> _games;
    private readonly IReadOnlyList<DesktopMonitor> _monitors;
    private readonly BoardStyleLibrary? _styleLibrary;
    private bool _saving;
    private bool _committed;
    private bool _runtimeApplied;
    private bool _rollingBack;
    private bool _startupReadable;
    private readonly ArtworkConnection? _connection;
    private readonly AutomaticArtworkQueue? _artworkQueue;
    private string? _boardImagePath;
    private bool _updatingBoardControls;
    private Point? _widgetDragOrigin;
    // XAML selections (for example the artwork filter) raise Changed handlers while
    // InitializeComponent is still creating the remaining named controls.
    private bool _ready;
    private bool _systemParametersSubscribed;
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
        _styleLibrary = styleRoot is null ? null : new BoardStyleLibrary(styleRoot);
        if (!previewStarted) _session.BeginPreview();
        _rows = [];
        Games.ItemsSource = _rows;
        BoardWidgets.ItemsSource = _widgetRows;
        _widgetRows.CollectionChanged += (_, _) => UpdateBoardPreview();
        BoardFontWeightPicker.ItemsSource = Enum.GetValues<BoardFontWeight>();
        BoardImageCrop.ItemsSource = Enum.GetValues<ImageCropMode>();
        BoardImagePosition.ItemsSource = Enum.GetValues<ImagePosition>();
        _ready = true;
        Populate();
        if (_styleLibrary is null) { StyleLibraryControls.IsEnabled = false; Status.Text = "Custom styles are unavailable in this diagnostic editor."; }
        else RefreshStyles();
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
        Dragging.IsChecked = current.EnableShelfDragging;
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
        UpdateDockPreview();
        UpdateBoardControls(() =>
        {
            ItemSize.Value = current.ShelfItemScale * 100;
            SetBoardControls(current);
        });
        var choices = _monitors.Select(monitor => new MonitorChoice(monitor.DeviceName, monitor.ToString())).ToList();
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

    private BoardStyleEntry SelectedStyle() => SavedStyles.SelectedItem as BoardStyleEntry
        ?? throw new InvalidOperationException("Select a saved style first.");

    private void RefreshStyles(string? selectedId = null)
    {
        if (_styleLibrary is null) return;
        try
        {
            var entries = _styleLibrary.List();
            SavedStyles.ItemsSource = entries;
            SavedStyles.SelectedItem = entries.FirstOrDefault(entry => entry.Id == selectedId);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { Status.Text = "Could not read custom styles: " + error.Message; }
    }

    private void StyleAction(Action action)
    {
        if (_styleLibrary is null) return;
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or InvalidOperationException or NotSupportedException)
        { Status.Text = "Custom style: " + error.Message; }
    }

    private void StyleLoad_Click(object sender, RoutedEventArgs e) => StyleAction(() =>
    {
        var style = SelectedStyle();
        var draft = style.Preset.ApplyTo(BoardDraft(_session.Current));
        UpdateBoardControls(() => SetBoardControls(draft));
        StyleName.Text = style.Name;
        Status.Text = "Style loaded into the draft. Select Apply to preview it on the shelf.";
    });
    private void StyleSave_Click(object sender, RoutedEventArgs e) => StyleAction(() =>
    {
        if (!ValidateBoardColors()) return;
        var entry = _styleLibrary!.Save(BoardStylePreset.Capture(BoardDraft(_session.Current)) with { Name = StyleName.Text });
        RefreshStyles(entry.Id); Status.Text = "Custom style saved immediately.";
    });
    private void StyleDuplicate_Click(object sender, RoutedEventArgs e) => StyleAction(() =>
    {
        var entry = _styleLibrary!.Duplicate(SelectedStyle().Id, StyleName.Text);
        RefreshStyles(entry.Id); Status.Text = "Custom style duplicated immediately.";
    });
    private void StyleRename_Click(object sender, RoutedEventArgs e) => StyleAction(() =>
    {
        var entry = _styleLibrary!.Rename(SelectedStyle().Id, StyleName.Text);
        RefreshStyles(entry.Id); Status.Text = "Custom style renamed immediately.";
    });
    private void StyleDelete_Click(object sender, RoutedEventArgs e) => StyleAction(() =>
    {
        var entry = SelectedStyle();
        if (!FluentDialog.Show(this, $"Delete the saved style ‘{entry.Name}’?", "Delete custom style", "Delete", cancellable: true)) return;
        _styleLibrary!.Delete(entry.Id); RefreshStyles(); Status.Text = "Custom style deleted immediately.";
    });
    private void StyleImport_Click(object sender, RoutedEventArgs e) => StyleAction(() =>
    {
        var dialog = new OpenFileDialog { Title = "Import custom style", Filter = "Game Shelf style|*.gameshelfstyle", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        var entry = _styleLibrary!.Import(dialog.FileName); RefreshStyles(entry.Id); StyleName.Text = entry.Name;
        Status.Text = "Custom style imported immediately. Load it to edit the draft.";
    });
    private void StyleExport_Click(object sender, RoutedEventArgs e) => StyleAction(() =>
    {
        var entry = SelectedStyle();
        var dialog = new SaveFileDialog { Title = "Export custom style", Filter = "Game Shelf style|*.gameshelfstyle", DefaultExt = ".gameshelfstyle", AddExtension = true };
        if (dialog.ShowDialog(this) != true) return;
        var result = _styleLibrary!.Export(entry.Id, dialog.FileName, StyleIncludeImage.IsChecked == true);
        Status.Text = result.Notice ?? "Custom style exported.";
    });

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
    private void MoveWidget(int delta)
    {
        var index = BoardWidgets.SelectedIndex;
        if (index < 0 || index + delta < 0 || index + delta >= _widgetRows.Count) return;
        _widgetRows.Move(index, index + delta);
        BoardWidgets.SelectedIndex = index + delta;
    }
    private void WidgetUp_Click(object sender, RoutedEventArgs e) => MoveWidget(-1);
    private void WidgetDown_Click(object sender, RoutedEventArgs e) => MoveWidget(1);
    private void BoardWidgets_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _widgetDragOrigin = e.GetPosition(BoardWidgets);
        var item = ItemsControl.ContainerFromElement(BoardWidgets, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (item is not null) BoardWidgets.SelectedItem = item.Content;
    }
    private void BoardWidgets_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _widgetDragOrigin is not Point origin) return;
        var point = e.GetPosition(BoardWidgets);
        if (Math.Abs(point.X - origin.X) + Math.Abs(point.Y - origin.Y) < 8) return;
        _widgetDragOrigin = null;
        if (BoardWidgets.SelectedItem is WidgetPreference selected) DragDrop.DoDragDrop(BoardWidgets, selected, DragDropEffects.Move);
    }
    private void BoardWidgets_MouseUp(object sender, MouseButtonEventArgs e) => _widgetDragOrigin = null;
    private void BoardWidgets_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(WidgetPreference)) is not WidgetPreference source) return;
        var target = ItemsControl.ContainerFromElement(BoardWidgets, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (target?.Content is not WidgetPreference destination || ReferenceEquals(source, destination)) return;
        var from = _widgetRows.IndexOf(source); var to = _widgetRows.IndexOf(destination);
        if (from < 0 || to < 0) return;
        _widgetRows.Move(from, to); BoardWidgets.SelectedItem = source;
    }
    private void ResetItemSize_Click(object sender, RoutedEventArgs e) => ItemSize.Value = 100;

    private void Board_Changed(object sender, TextChangedEventArgs e) => UpdateBoardPreview();
    private void Board_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateBoardPreview();
    private void Board_Toggled(object sender, RoutedEventArgs e) => UpdateBoardPreview();
    private void Board_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateBoardPreview();
    private void Widget_Changed(object? sender, PropertyChangedEventArgs e) => UpdateBoardPreview();
    private void ShelfPreviewMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && ShelfPreviewMode.SelectedIndex >= 0)
            ShelfPreview.State = (BoardShelfPreviewState)ShelfPreviewMode.SelectedIndex;
    }

    private UserSettings BoardDraft(UserSettings source)
    {
        var text = CleanBoardText();
        var appearance = source.BoardWidgets.Appearance;
        return source with
        {
            ShelfItemScale = ItemSize.Value / 100,
            BoardHeight = BoardHeight.Value,
            BoardWidth = BoardFit.IsChecked == true ? 0 : BoardWidth.Value,
            BoardColor = ReadColor(BoardColor, source.BoardColor),
            BoardTextColor = ReadColor(BoardTextColor, source.BoardTextColor),
            BoardText = text,
            BoardImagePath = _boardImagePath,
            BoardRadiusTopLeft = BoardRadiusTopLeft.Value,
            BoardRadiusTopRight = BoardRadiusTopRight.Value,
            BoardRadiusBottomRight = BoardRadiusBottomRight.Value,
            BoardRadiusBottomLeft = BoardRadiusBottomLeft.Value,
            DropdownFontSize = DropdownFontSize.Value,
            BoardWidgets = source.BoardWidgets with
            {
                Widgets = _widgetRows.Select((row, order) => new BoardWidget(row.Kind, row.Enabled, row.Zone, order)).ToArray(),
                FavoriteIds = source.BoardWidgets.FavoriteIds.ToArray(),
                Appearance = appearance with
                {
                    Material = (BoardMaterial)Math.Max(0, BoardMaterial.SelectedIndex),
                    Opacity = SurfaceOpacity.Value,
                    BorderColor = ReadColor(BorderColor, appearance.BorderColor),
                    BorderThickness = BorderThicknessSlider.Value,
                    Shadow = BoardShadow.IsChecked == true,
                    Highlight = BoardHighlight.IsChecked == true,
                    FontFamily = (string?)BoardFontFamily.SelectedItem ?? appearance.FontFamily,
                    FontSize = BoardFontSize.Value,
                    FontWeight = BoardFontWeightPicker.SelectedItem is BoardFontWeight weight ? weight : appearance.FontWeight,
                    Spacing = WidgetSpacing.Value,
                    ImageCrop = BoardImageCrop.SelectedItem is ImageCropMode crop ? crop : appearance.ImageCrop,
                    ImagePosition = BoardImagePosition.SelectedItem is ImagePosition position ? position : appearance.ImagePosition,
                    LinkMenuColors = LinkMenuColors.IsChecked == true,
                    MenuBackground = ReadColor(MenuBackground, appearance.MenuBackground),
                    MenuTextColor = ReadColor(MenuTextColor, appearance.MenuTextColor),
                    MenuSpacing = MenuSpacing.Value,
                    Text = text,
                    // The legacy scalar follows the top-left corner, as in the storage migration.
                    CornerRadius = BoardRadiusTopLeft.Value
                }
            }
        };
    }

    private static string ReadColor(TextBox box, string fallback)
    {
        var text = box.Text.Trim();
        return UserSettings.IsHexColor(text) ? text : fallback;
    }

    private void SetBoardControls(UserSettings source)
    {
        SetWidgetControls(source.BoardWidgets.Widgets);
        SetBasicBoardControls(source);
        var appearance = source.BoardWidgets.Appearance;
        SetSurfaceControls(appearance);
        SetTypographyControls(appearance);
        SetImagePlacementControls(appearance);
        SetDropdownControls(appearance, source.DropdownFontSize);
    }

    private void SetWidgetControls(IEnumerable<BoardWidget> widgets)
    {
        foreach (var row in _widgetRows) row.PropertyChanged -= Widget_Changed;
        _widgetRows.Clear();
        foreach (var widget in widgets.OrderBy(widget => widget.Order))
        {
            var row = new WidgetPreference(widget.Kind, widget.Enabled, widget.Zone);
            row.PropertyChanged += Widget_Changed;
            _widgetRows.Add(row);
        }
    }

    private void SetBasicBoardControls(UserSettings source)
    {
        BoardText.Text = source.BoardText;
        BoardTextColor.Text = source.BoardTextColor;
        BoardColor.Text = source.BoardColor;
        BoardHeight.Value = source.BoardHeight;
        BoardFit.IsChecked = source.BoardWidth == 0;
        BoardWidth.Value = source.BoardWidth == 0 ? 1000 : source.BoardWidth;
        SetBoardImage(source.BoardImagePath);
        SetBoardRadii(source);
    }

    private void SetSurfaceControls(BoardAppearance appearance)
    {
        BoardMaterial.SelectedIndex = (int)appearance.Material;
        SurfaceOpacity.Value = appearance.Opacity;
        BorderColor.Text = appearance.BorderColor;
        BorderThicknessSlider.Value = appearance.BorderThickness;
        BoardShadow.IsChecked = appearance.Shadow;
        BoardHighlight.IsChecked = appearance.Highlight;
    }

    private void SetTypographyControls(BoardAppearance appearance)
    {
        // Keep a saved family selectable when the font is absent on this PC.
        BoardFontFamily.ItemsSource = Fonts.SystemFontFamilies.Select(font => font.Source)
            .Append(DefaultAppearance.FontFamily).Append(appearance.FontFamily)
            .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        BoardFontFamily.SelectedItem = appearance.FontFamily;
        BoardFontWeightPicker.SelectedItem = appearance.FontWeight;
        BoardFontSize.Value = appearance.FontSize;
        WidgetSpacing.Value = appearance.Spacing;
    }

    private void SetImagePlacementControls(BoardAppearance appearance)
    {
        BoardImageCrop.SelectedItem = appearance.ImageCrop;
        BoardImagePosition.SelectedItem = appearance.ImagePosition;
    }

    private void SetDropdownControls(BoardAppearance appearance, double fontSize)
    {
        DropdownFontSize.Value = fontSize;
        LinkMenuColors.IsChecked = appearance.LinkMenuColors;
        MenuBackground.Text = appearance.MenuBackground;
        MenuTextColor.Text = appearance.MenuTextColor;
        MenuSpacing.Value = appearance.MenuSpacing;
    }

    private void UpdateBoardControls(Action update)
    {
        _updatingBoardControls = true;
        try { update(); }
        finally { _updatingBoardControls = false; }
        UpdateBoardPreview();
    }

    private void SetBoardRadii(UserSettings source)
    {
        BoardRadiusTopLeft.Value = source.BoardRadiusTopLeft;
        BoardRadiusTopRight.Value = source.BoardRadiusTopRight;
        BoardRadiusBottomRight.Value = source.BoardRadiusBottomRight;
        BoardRadiusBottomLeft.Value = source.BoardRadiusBottomLeft;
    }

    /// <summary>Pasted tabs/newlines are not valid board text.</summary>
    private string CleanBoardText() => new(BoardText.Text.Where(c => !char.IsControl(c)).ToArray());

    private void UpdateBoardPreview()
    {
        // Text/value change handlers fire while InitializeComponent is still creating controls.
        if (!_ready || _updatingBoardControls) return;
        // The preview has fixture cases and receives only edited appearance and sizing.
        var draft = BoardDraft(Defaults);
        ShelfPreview.UpdatePreview(draft);
        BoardPreview.CornerRadius = new(draft.BoardRadiusTopLeft, draft.BoardRadiusTopRight,
            draft.BoardRadiusBottomRight, draft.BoardRadiusBottomLeft);
        BoardWidth.IsEnabled = BoardFit.IsChecked != true;
        IndependentMenuColors.IsEnabled = LinkMenuColors.IsChecked != true;
    }

    private void SetBoardImage(string? path, bool validate = true)
    {
        _boardImagePath = path;
        var unreadable = false;
        if (path is not null && validate)
        {
            try { _ = ShelfBoardAppearance.LoadImage(path); }
            catch (Exception exception) when (IsBoardImageError(exception)) { unreadable = true; }
        }
        BoardImageName.Text = path is null ? "None" : Path.GetFileName(path) + (unreadable ? " (unreadable)" : "");
        BoardImageName.ToolTip = path;
        RemoveBoardImage.IsEnabled = path is not null;
    }

    private static bool IsBoardImageError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    private void ChooseBoardImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose a shelf board image", Filter = "PNG or JPEG images|*.png;*.jpg;*.jpeg", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var path = Path.GetFullPath(dialog.FileName);
            if (path.Length > UserSettings.MaximumBoardImagePathLength || path.Any(char.IsControl))
                throw new ArgumentException("The image path cannot be saved.", nameof(path));
            _ = ShelfBoardAppearance.LoadImage(path);
            SetBoardImage(path, validate: false);
            Status.Text = "Shelf board image selected. Select Apply to see it on the shelf or Save to keep it.";
        }
        catch (Exception exception) when (IsBoardImageError(exception))
        { Status.Text = "That image cannot be used for the shelf board. Choose a static PNG or JPEG up to 8 MB and 4096 pixels."; }
        UpdateBoardPreview();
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
                    ? DockBackgroundSettingsHelper.NormalizePickerColor(picked)
                    : picked;
        }
    }

    private void RemoveBoardImage_Click(object sender, RoutedEventArgs e) => UpdateBoardControls(() => SetBoardImage(null));
    private void ResetBoard_Click(object sender, RoutedEventArgs e) => UpdateBoardControls(() => SetBasicBoardControls(Defaults));
    private void ResetWidgets_Click(object sender, RoutedEventArgs e) => UpdateBoardControls(() => SetWidgetControls(Defaults.BoardWidgets.Widgets));
    private void ResetSurface_Click(object sender, RoutedEventArgs e) => UpdateBoardControls(() => SetSurfaceControls(DefaultAppearance));
    private void ResetTypography_Click(object sender, RoutedEventArgs e) => UpdateBoardControls(() => SetTypographyControls(DefaultAppearance));
    private void ResetImagePlacement_Click(object sender, RoutedEventArgs e) => UpdateBoardControls(() => SetImagePlacementControls(DefaultAppearance));
    private void ResetDropdown_Click(object sender, RoutedEventArgs e) => UpdateBoardControls(() => SetDropdownControls(DefaultAppearance, Defaults.DropdownFontSize));
    private void ResetDock_Click(object sender, RoutedEventArgs e)
    {
        DockIconSizeSlider.Value = UserSettings.DefaultDockIconSize;
        DockHorizontalPositionSlider.Value = UserSettings.DefaultDockHorizontalPosition;
        DockBottomOffsetSlider.Value = UserSettings.DefaultDockBottomOffset;
        DockStyleSelector.SelectedIndex = 0;
        DockBackgroundCustomColor.Text = Defaults.DockBackgroundCustomColor;
        DockBackgroundCustomOpacitySlider.Value = Defaults.DockBackgroundCustomOpacity;
        DockBackgroundCustomTintColor.Text = Defaults.DockBackgroundCustomTintColor;
        DockBackgroundCustomTintOpacitySlider.Value = Defaults.DockBackgroundCustomTintOpacity;
        DockBackgroundCustomLuminositySlider.Value = Defaults.DockBackgroundCustomLuminosity;
        DockBackgroundSettingsHelper.TrySelectByTag(DockBackgroundSelector, Defaults.DockBackground);
        DockShadow.IsChecked = UserSettings.DefaultDockShadow;
        DockShadowSlider.Value = UserSettings.DefaultDockShadowOpacity;
        UpdateDockPreview();
        Status.Text = "Dock options reset to their defaults: Mica background, no tray shadow, 40 DIP icons, centered and 12 DIP above the work area.";
    }
    private void Dock_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateDockPreview();
    private void DockStyle_Changed(object sender, SelectionChangedEventArgs e) => UpdateDockPreview();
    private void DockBackground_Changed(object sender, SelectionChangedEventArgs e) => UpdateDockPreview();
    private void DockBackground_TextChanged(object sender, TextChangedEventArgs e) => UpdateDockPreview();
    private void DockShadow_Toggled(object sender, RoutedEventArgs e) => UpdateDockPreview();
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
            DockBackgroundSettingsHelper.NormalizeHexColor(DockBackgroundCustomColor.Text, current.DockBackgroundCustomColor),
            DockBackgroundCustomOpacitySlider.Value,
            DockBackgroundSettingsHelper.NormalizeHexColor(DockBackgroundCustomTintColor.Text, current.DockBackgroundCustomTintColor),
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

    private void UpdateDockPreview()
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
        DockPreview.Connected = connected;
        DockPreview.Update(DockIconSizeSlider.Value, DockHorizontalPositionSlider.Value,
            DockBottomOffsetSlider.Value, spec, shadow, DockShadowSlider.Value);
    }
    internal bool IsSystemParametersSubscribed => _systemParametersSubscribed;

    internal async void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        SubscribeToSystemParameters();
        await CheckSavedConnectionAsync();
    }

    internal void SettingsWindow_Unloaded(object sender, RoutedEventArgs e) =>
        UnsubscribeFromSystemParameters();

    // Mirrors the DockView pattern: refresh the illustrative Dock preview and
    // every swatch immediately when Windows high contrast toggles.
    internal void SystemParameters_StaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SystemParameters.HighContrast)) return;
        UpdateDockPreview();
        UpdateDockBackgroundSwatches(CurrentDockBackgroundSpec(), refreshAll: true);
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

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _rollingBack || !ValidateBoardColors() || !ValidateDockBackgroundColors()) return;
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
        return BoardDraft(current) with
        {
            InstalledLibrary = Installed.IsChecked == true,
            DesktopMode = Desktop.IsChecked == true,
            EnableShelfDragging = Dragging.IsChecked == true,
            AutomaticArtwork = AutomaticArtwork.IsChecked == true,
            Layout = LayoutDock.IsChecked == true ? LayoutMode.Dock : LayoutMode.Shelf,
            DockIconSize = DockIconSizeSlider.Value,
            DockHorizontalPosition = DockHorizontalPositionSlider.Value,
            DockBottomOffset = DockBottomOffsetSlider.Value,
            DockStyle = DockStyleSelector.SelectedIndex == 1 ? DockStyle.Connected : DockStyle.Separate,
            DockBackground = SelectedDockBackgroundKind(),
            DockBackgroundCustomColor = DockBackgroundSettingsHelper.NormalizeHexColor(DockBackgroundCustomColor.Text, current.DockBackgroundCustomColor),
            DockBackgroundCustomOpacity = DockBackgroundCustomOpacitySlider.Value,
            DockBackgroundCustomTintColor = DockBackgroundSettingsHelper.NormalizeHexColor(DockBackgroundCustomTintColor.Text, current.DockBackgroundCustomTintColor),
            DockBackgroundCustomTintOpacity = DockBackgroundCustomTintOpacitySlider.Value,
            DockBackgroundCustomLuminosity = DockBackgroundCustomLuminositySlider.Value,
            DockShadow = DockShadow.IsChecked == true,
            DockShadowOpacity = DockShadowSlider.Value,
            MonitorDevice = monitor,
            HorizontalPosition = Horizontal.Value,
            BottomOffset = Bottom.Value,
            LaunchAtLogon = _startupReadable ? Startup.IsChecked == true : current.LaunchAtLogon,
            GameOrder = _rows.Select(row => row.Id).ToArray(),
            HiddenGames = _rows.Where(row => !row.Visible).Select(row => row.Id).ToArray(),
            Metadata = new(current.Metadata, StringComparer.Ordinal)
        };
    }

    private bool ValidateBoardColors()
    {
        // Shelf board controls are hidden outside Shelf mode; their draft values fall back safely.
        if (LayoutDock?.IsChecked == true) return true;
        var colors = new (TextBox Input, Expander? Group)[]
        {
            (BoardColor, null), (BoardTextColor, null), (BorderColor, SurfaceGroup),
            (MenuBackground, DropdownGroup), (MenuTextColor, DropdownGroup)
        };
        foreach (var (input, group) in colors)
        {
            if (!input.IsEnabled || UserSettings.IsHexColor(input.Text.Trim())) continue;
            ShowCategory(SettingsCategory.ShelfOptions);
            if (group is not null) group.IsExpanded = true;
            input.BringIntoView();
            input.Focus();
            Status.Text = $"Enter a valid {AutomationProperties.GetName(input).ToLowerInvariant()} as #RRGGBB or #AARRGGBB.";
            return false;
        }
        return true;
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
        if (_saving || _rollingBack || !ValidateBoardColors() || !ValidateDockBackgroundColors()) return;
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
        try { await _session.ResetAsync(); _session.EndPreview(); Populate(); await _applied(); _committed = true; _saving = false; DialogResult = true; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = "Settings could not be reset. Check access to the settings folder; preserved files were not discarded."; }
        finally { _saving = false; Apply.IsEnabled = true; Save.IsEnabled = _session.Loaded.CanSave; Reset.IsEnabled = true; }
    }

    private sealed class GamePreference(string id, string label, bool visible)
    {
        public string Id { get; } = id;
        public string Label { get; } = label;
        public bool Visible { get; set; } = visible;
        public override string ToString() => Label;
    }
    private sealed class WidgetPreference(BoardWidgetKind kind, bool enabled, BoardWidgetZone zone) : INotifyPropertyChanged
    {
        private bool _enabled = enabled;
        private BoardWidgetZone _zone = zone;

        public BoardWidgetKind Kind { get; } = kind;
        public string Label { get; } = kind switch
        {
            BoardWidgetKind.GameCount => "Game count", BoardWidgetKind.LibraryLabel => "Library label",
            BoardWidgetKind.Search => "Search", BoardWidgetKind.Favorites => "Favorites",
            BoardWidgetKind.SourceFilter => "Source filter", BoardWidgetKind.Settings => "Settings", _ => "Menu"
        };
        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                PropertyChanged?.Invoke(this, new(nameof(Enabled)));
            }
        }
        public BoardWidgetZone Zone
        {
            get => _zone;
            set
            {
                if (_zone == value) return;
                _zone = value;
                PropertyChanged?.Invoke(this, new(nameof(Zone)));
            }
        }
        public BoardWidgetZone[] Zones { get; } = Enum.GetValues<BoardWidgetZone>();
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    private sealed record MonitorChoice(string DeviceName, string Label)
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
