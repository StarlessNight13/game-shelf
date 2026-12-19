using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using System.Net.Http;
using GameShelf.App.Artwork;
using Microsoft.Win32;
using GameShelf.App.Discovery;
using GameShelf.App.Hosting;
using GameShelf.App.Launching;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.LibraryFiltering;
using GameShelf.Core.Discovery;
using GameShelf.Core.Settings;
using GameShelf.App.Settings;
using GameShelf.App.Background;
using GameShelf.App.Presentation;
using GameShelf.App.Controls;

namespace GameShelf.App;

public partial class MainWindow : Window
{
    private IReadOnlyList<GameEntry> _games = [];
    private (Window Window, TextBox Query, ComboBox Provider)? _filterPanel;
    private bool ShelfFilterActive => _shelfTitleQuery is not null || _shelfProvider != LibraryProviderFilter.All || _shelfFavoritesOnly;
    private LibraryController? _library;
    private GameLibrarySnapshot? _displayedSnapshot;
    private GameLibrarySnapshot? _artworkSnapshot;
    private WeakReference<ShelfView>? _desktopShelf;
    private WeakReference<ActionBubbleView>? _desktopBubble;
    private ActionBubbleView? _previewBubble;
    private LayoutMode _layoutMode = LayoutMode.Shelf;
    private IDesktopHost? _host;
    private string? _monitorDevice;
    private readonly ArtworkConnection _artworkConnection;
    private readonly AutomaticArtworkQueue _automaticArtwork;
    private readonly ArtworkCache _artworkCache = new((Application.Current as App)?.ArtworkCacheDirectory ?? ArtworkCache.DefaultRoot);
    private readonly WindowsArtworkKeyStore _artworkKeys = new(WindowsArtworkKeyStore.TargetForDataDirectory((Application.Current as App)?.DataDirectory));
    private readonly HttpClient _artworkHttp = SteamGridDbClient.CreateHttpClient();
    private readonly ArtworkRefreshController _artworkRefresh;
    private IReadOnlyDictionary<string, CachedGameArtwork> _cachedArtwork => _artworkRefresh.Artwork;
    private ArtworkWindow? _artworkWindow;
    private IGameLauncher? _launcher;
    private readonly CancellationTokenSource _launchLifetime = new();
    private bool _launching;
    private string? _launchStatus;
    private readonly SettingsSession? _settings = (Application.Current as App)?.Settings;
    private TrayController? _tray;
    private SettingsWindow? _settingsWindow;
    private bool _openingSettings;
    private MetadataWindow? _metadataWindow;
    private bool _savingGame;
    internal bool CanExitForUpdate => !_closing && !_savingGame && _metadataWindow?.IsSaving != true;
    private HwndSource? _windowSource;
    private bool _initializing = true, _closing, _started;
    private string? _settingsStatus;
    private readonly ShelfDragController _drag;
    private bool _bubbleDragging;
    private double _bubbleDragStartH, _bubbleDragStartV;
    private IDesktopHost? _lastHost;
    private bool _hasLastHostDesktopMode;
    private bool _lastHostDesktopMode;
    private bool _previewBubbleDragging;
    private double _previewBubbleDragStartLeft, _previewBubbleDragStartTop;
    private string? _boardWarning;
    private string? _shelfTitleQuery;
    private LibraryProviderFilter _shelfProvider = LibraryProviderFilter.All;
    private bool _shelfFavoritesOnly;
    private UserSettings Preferences => _settings?.Current ?? new();

    /// <summary>Raised after Shelf filter state is applied, with visible and matching counts.</summary>
    public event Action<LibraryFilterResult>? ShelfFilterChanged;

    /// <summary>Sets transient Shelf-only title/provider/favorites filters.</summary>
    public void SetShelfFilter(string? titleQuery = null, LibraryProviderFilter provider = LibraryProviderFilter.All,
        bool favoritesOnly = false)
    {
        if (!Enum.IsDefined(provider)) throw new ArgumentOutOfRangeException(nameof(provider));
        _shelfTitleQuery = string.IsNullOrWhiteSpace(titleQuery) ? null : titleQuery.Trim();
        _shelfProvider = provider;
        _shelfFavoritesOnly = favoritesOnly;
        RefreshShelfFilter();
    }

    /// <summary>Clears all transient Shelf-only filters.</summary>
    public void ClearShelfFilters() => SetShelfFilter();

    public LibraryFilterResult GetShelfFilterCounts() => CalculateShelfFilter();

    private LibraryFilterResult CalculateShelfFilter() => LibraryFilter.Apply(_games,
        new HashSet<string>(StringComparer.Ordinal),
        Preferences.BoardWidgets.FavoriteIds.ToHashSet(StringComparer.Ordinal),
        _shelfTitleQuery, _shelfProvider, _shelfFavoritesOnly);

    private void RefreshShelfFilter()
    {
        var result = CalculateShelfFilter();
        Menu.UpdateGameCounts(result.VisibleCount, result.MatchingCount, ShelfFilterActive);
        var artworkDirectory = (Application.Current as App)?.SampleArtworkDirectory;
        ApplyShelfFilter(Shelf, result, artworkDirectory);
        if (_desktopShelf?.TryGetTarget(out var desktopShelf) == true)
            ApplyShelfFilter(desktopShelf, result, artworkDirectory);
        ShelfFilterChanged?.Invoke(result);
        UpdateEmptyState();
    }

    private void ApplyShelfFilter(ShelfView view, LibraryFilterResult result, string? artworkDirectory)
    {
        view.IsFilterActive = ShelfFilterActive;
        view.SetNoResults(view.IsFilterActive && result.MatchingCount == 0);
        view.SetUnfilteredVisibleCount(result.VisibleCount);
        view.SetGames(result.Games, artworkDirectory, _cachedArtwork);
    }

    public MainWindow()
    {
        InitializeComponent();
        _layoutMode = EffectiveLayout(Preferences.Layout, out var unsupportedLayout);
        if (unsupportedLayout) _settingsStatus = "Saved layout is planned and currently unavailable; showing Shelf.";
        if (_layoutMode == LayoutMode.Shelf)
        {
            Shelf.ItemScale = Preferences.ShelfItemScale;
            Width = Shelf.PreferredWidth;
            Height = Shelf.Height + 8;
        }
        else
        {
            _previewBubble = CreatePreviewBubble();
            Root.Children.Remove(Shelf);
            Root.Children.Add(_previewBubble);
            Width = _previewBubble.PreferredWindowSize.Width;
            Height = _previewBubble.PreferredWindowSize.Height;
        }
        _artworkConnection = new(_artworkKeys, new SteamGridDbClient(_artworkHttp, _artworkKeys.Read));
        _artworkRefresh = new(_artworkCache.LoadAsync, ApplyArtwork);
        _automaticArtwork = new(_artworkCache, _artworkConnection);
        _artworkConnection.Changed += (_, _) => UpdateAutomaticArtwork();
        _automaticArtwork.ArtworkChanged += Artwork_Changed;
        UpdateAutomaticArtwork();
        Root.Children.Remove(MenuContent);
        Root.Children.Remove(Menu);
        Menu.MenuContent = MenuContent;
        Menu.WidgetCommand += BoardWidgetCommand;
        Menu.UpdateGameCounts(_games.Count, CalculateShelfFilter().MatchingCount, false);
        ApplyBoardAppearance();
        Shelf.PopulateAppActions = PopulateAppActions;
        Shelf.ClearFiltersRequested += (_, _) => ClearShelfFilters();
        Shelf.PreferredSizeChanged += Shelf_PreferredSizeChanged;
        // Retain the legacy controller for settings compatibility; its board stays detached.
        _drag = new(Menu, () => _host?.Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice)?.WorkArea)
        { IsEnabled = Preferences.EnableShelfDragging };
        Closed += (_, _) => _drag.Dispose();
        Loaded += MainWindow_Loaded;
        Closing += (_, e) => { if (_settingsWindow?.IsSaving == true || _metadataWindow?.IsSaving == true || _savingGame) e.Cancel = true; };
        Closed += (_, _) => { _closing = true; CloseShelfFilterPanel(); _launchLifetime.Cancel(); _settingsWindow?.Close(); _metadataWindow?.Close(); _artworkWindow?.Close(); _artworkRefresh.Dispose(); _automaticArtwork.Dispose(); _artworkConnection.Dispose(); _artworkHttp.Dispose(); _library?.Dispose(); _host?.Dispose(); _tray?.Dispose(); _windowSource?.RemoveHook(WindowMessage); };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        => await InitializeAsync();

    internal async Task InitializeAsync()
    {
        if (_started) return;
        _started = true;
        Loaded -= MainWindow_Loaded;
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, workArea.Width);
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = Math.Max(workArea.Top, workArea.Bottom - Height - 12);

        try
        {
            var artworkDirectory = (Application.Current as App)?.SampleArtworkDirectory;
            var options = Application.Current as App;
            _settingsStatus = _settings?.Loaded.Warning;
            _windowSource = HwndSource.FromHwnd(new WindowInteropHelper(this).EnsureHandle());
            _windowSource?.AddHook(WindowMessage);
            _tray = new TrayController(ShowControls, OpenSettings, () => _ = RefreshLibraryAsync(),
                () => _ = ShowPreviewAsync(), HideDesktopControls, Close);
            _tray.AvailabilityChanged += (_, _) => { if (!_tray.IsAvailable && !_closing) ShowControls(); };
            var manual = new ManualGameLibrarySource(Path.Combine(
                options?.DataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf"), "manual-games.json"));
            _launcher = new GameLauncher((id, token) => WindowsLibrarySources.FindAsync(id, manual,
                options?.SteamRoots, options?.EpicManifestDirectories, token), new WindowsLaunchExecutor(),
                executableOverride: id => Preferences.ExecutableOverrides.GetValueOrDefault(id));
            _library = new LibraryController(WindowsLibrarySources.Create(manual, options?.SteamRoots, options?.EpicManifestDirectories), manual);
            _library.Changed += Library_StateChanged;
            await _library.RefreshAsync(options?.StartWithInstalledGames == true);
            if (_closing) return;
            _host = CreateDesktopHost(artworkDirectory);
            _host.StateChanged += Host_StateChanged;
            Host_StateChanged(this, EventArgs.Empty);
            var invalidMonitor = false;
            if (options is { MonitorWasSpecified: true })
            {
                if (options.MonitorIndex >= _host.Monitors.Count)
                {
                    _settingsStatus = "Preview fallback: the requested monitor does not exist";
                    invalidMonitor = true;
                }
                else _monitorDevice = _host.Monitors[options.MonitorIndex].DeviceName;
            }
            else if (Preferences.MonitorDevice is { } preferred)
            {
                _monitorDevice = _host.Monitors.FirstOrDefault(m => m.DeviceName == preferred)?.DeviceName ?? _host.Monitors.FirstOrDefault()?.DeviceName;
            }
            if (options?.StartOnDesktop == true && !invalidMonitor) await ChangeModeAsync(DesktopHostMode.Desktop);
            else Host_StateChanged(this, EventArgs.Empty);
            if (options?.LogonLaunch == true && _host.Mode == DesktopHostMode.Desktop && _settingsStatus is null) HideDesktopControls();
        }
        catch (Exception exception)
        {
            FluentDialog.Show(this, exception.Message, "Could not initialize Game Shelf");
        }
        finally
        {
            _initializing = false;
            if (!_closing)
            {
                if (_host is null) ShowControls();
                else Host_StateChanged(this, EventArgs.Empty);
            }
        }
    }

    private void Host_StateChanged(object? sender, EventArgs e)
    {
        if (_host is null) return;
        var desktop = _host.Mode == DesktopHostMode.Desktop;
        if (_layoutMode == LayoutMode.Shelf && !desktop) ConfigureShelfActions(Shelf);
        var waitingForDesktop = _host.IsAttaching || (_initializing && (Application.Current as App)?.StartOnDesktop == true);
        var hostChanged = !ReferenceEquals(_lastHost, _host);
        var modeChanged = _hasLastHostDesktopMode && _lastHostDesktopMode != desktop;
        _lastHost = _host;
        _hasLastHostDesktopMode = true;
        _lastHostDesktopMode = desktop;
        if (hostChanged || modeChanged || waitingForDesktop || _host.IsSuspended) CloseShelfFilterPanel();
        if (hostChanged || modeChanged || waitingForDesktop || _host.IsAttaching || _host.IsSuspended || (!desktop && (_previewBubble?.IsSuspended ?? false)))
        {
            _bubbleDragging = false;
            _previewBubbleDragging = false;
        }
        if (!desktop && !waitingForDesktop && !IsVisible && !_closing) ShowControls();
        if (_layoutMode == LayoutMode.Shelf)
        {
            Shelf.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
            // Only the live shelf owns interaction/feedback clocks. The menu has
            // already moved out of the preview before it is suspended here.
            Shelf.SetSuspended(desktop || waitingForDesktop || _host.IsSuspended);
            Shelf.ItemScale = Preferences.ShelfItemScale;
            Width = Shelf.PreferredWidth;
            Height = Shelf.Height + 8; // Preserve the case/menu shadow below the row.
        }
        else if (_previewBubble is not null)
        {
            _previewBubble.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
            _previewBubble.IsHitTestVisible = !desktop && !waitingForDesktop && !_host.IsSuspended;
            _previewBubble.SetSuspended(desktop || waitingForDesktop || _host.IsSuspended);
            Width = _previewBubble.PreferredWindowSize.Width;
            Height = _previewBubble.PreferredWindowSize.Height;
        }
        Title = desktop ? "Game Shelf - Desktop controls" : "Game Shelf - Preview";
        _automaticArtwork.SetSuspended(_host.IsSuspended || _host.IsAttaching || _initializing);
        _artworkRefresh.SetSuspended(_host.IsSuspended);
        UpdateStatus();
        UpdateEmptyState();
        _monitorDevice = _host.Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice)?.DeviceName ?? _host.Monitors.FirstOrDefault()?.DeviceName;
        if (desktop) { Hide(); return; }
        if (waitingForDesktop) return;
        if (_layoutMode == LayoutMode.Shelf) PlaceShelfPreviewWindow();
        else if (_previewBubble is not null && _host.Monitors.Any()) PlaceBubblePreviewWindow();
    }

    private void PlaceShelfPreviewWindow()
    {
        if (_host is null || _layoutMode != LayoutMode.Shelf) return;
        // Keep the independent controller reachable, including after monitor removal.
        var handle = new WindowInteropHelper(this).Handle;
        DesktopNative.GetWindowRect(handle, out var currentRect);
        var monitor = _host.Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice)
            ?? _host.Monitors.FirstOrDefault(m => m.WorkArea.Contains(new Point(currentRect.Left, currentRect.Top)))
            ?? _host.Monitors.FirstOrDefault();
        if (monitor is null) return;
        var scale = DesktopNative.GetDpiForWindow(handle) / 96.0;
        // Widen to fit an expanded cover so hover does not need the scrollbar when the work area allows it.
        var width = (int)Math.Min(Shelf.PreferredWidth * scale, monitor.WorkArea.Width);
        var height = (int)Math.Round(Height * scale);
        var placement = ShelfPlacement.Calculate(monitor.WorkArea, width, height, scale, Preferences.HorizontalPosition, Preferences.BottomOffset);
        var x = (int)Math.Round(placement.Left);
        var y = (int)Math.Round(placement.Top);
        DesktopNative.SetWindowPos(handle, 0, x, y, width, height, 0x0014); // NOACTIVATE | NOZORDER
    }

    private void Shelf_PreferredSizeChanged(object? sender, EventArgs e)
    {
        // Only the visible preview shelf owns this window's bounds; desktop mode resizes its own child.
        if (_closing || _initializing || _host is null || _layoutMode != LayoutMode.Shelf
            || _host.Mode == DesktopHostMode.Desktop || _host.IsAttaching || !IsVisible) return;
        Height = Shelf.Height + 8;
        PlaceShelfPreviewWindow();
    }

    /// <summary>Applies the saved board size, colors, image and text to the single shared shelf board.</summary>
    private void ApplyBoardAppearance()
    {
        Menu.Appearance = ShelfBoardAppearance.From(Preferences, out var warning);
        _boardWarning = warning;
    }

    private async Task ChangeModeAsync(DesktopHostMode mode)
    {
        if (_host is null) return;
        CloseShelfFilterPanel();
        await _host.SetModeAsync(mode, _monitorDevice);
    }

    private void ConfigureShelfActions(ShelfView destination)
    {
        // The board is no longer attached; both hosts share the same application commands.
        destination.PopulateAppActions = PopulateAppActions;
    }

    private void Library_StateChanged(object? sender, EventArgs e)
    {
        if (_library is null) return;
        Shelf.CanEditGames = _settings?.Loaded.CanSave == true && !_savingGame && !_library.IsRefreshing;
        if (_desktopShelf?.TryGetTarget(out var editableShelf) == true) editableShelf.CanEditGames = Shelf.CanEditGames;
        if (_previewBubble is not null) _previewBubble.CanEditGames = Shelf.CanEditGames;
        if (_desktopBubble?.TryGetTarget(out var editableBubble) == true) editableBubble.CanEditGames = Shelf.CanEditGames;
        if (_library.IsRefreshing) _launchStatus = null;
        if (!ReferenceEquals(_displayedSnapshot, _library.Snapshot))
        {
            _displayedSnapshot = _library.Snapshot;
            _games = Preferences.Project(_library.Snapshot.Games);
            RefreshShelfFilter();
            var artwork = (Application.Current as App)?.SampleArtworkDirectory;
            if (_previewBubble is not null)
                _previewBubble.SetGames(_games, artwork, _cachedArtwork);
            if (_desktopBubble?.TryGetTarget(out var desktopBubble) == true && desktopBubble.IsLoaded)
                desktopBubble.SetGames(_games, artwork, _cachedArtwork);
            _artworkRefresh.SetGames(_games);
        }
        if (!ReferenceEquals(_artworkSnapshot, _library.Snapshot))
        {
            _artworkSnapshot = _library.Snapshot;
            _automaticArtwork.SetLibrary(_library.Snapshot.Games);
        }
        RefreshButton.IsEnabled = !_library.IsRefreshing;
        AddButton.IsEnabled = !_library.IsRefreshing;
        AddButton.Visibility = _library.IsRefreshing ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.Visibility = _library.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
        WindowLabel.Text = _library.UsesInstalledLibrary ? "GAME SHELF" : "GAME SHELF · DEMO";
        UpdateStatus();
        UpdateEmptyState();
    }

    private void UpdateStatus()
    {
        HostStatus.Text = $"{_host?.Status ?? "Preview mode"} · {_launchStatus ?? _library?.Status ?? "Demo data"}";
        if (_settingsStatus is not null) HostStatus.Text += " · " + _settingsStatus;
        if (_boardWarning is not null) HostStatus.Text += " · " + _boardWarning;
        if (_cachedArtwork.Values.Any(value => value.HasError)) HostStatus.Text += " · Some cached artwork is unreadable; fallback shown";
        HostStatus.ToolTip = HostStatus.Text;
    }

    private void UpdateEmptyState()
    {
        EmptyLibrary.Text = _library?.Snapshot.Games.Count > 0 ? "All cases are hidden. Open Settings to show them."
            : "No games found. Add a local executable or open Settings.";
        EmptyLibrary.Visibility = _library is { IsRefreshing: false } && _games.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshLibraryAsync();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _library?.Cancel();

    private nint WindowMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if ((Application.Current as App)?.Instance?.ActivationMessage is uint activation && activation != 0 && message == activation)
        { ShowControls(); handled = true; }
        return 0;
    }

    public void ShowControls()
    {
        if (_closing || _host?.IsAttaching == true || _host?.IsSuspended == true) return;
        if (_host?.Mode == DesktopHostMode.Desktop)
        {
            if (_layoutMode == LayoutMode.ActionBubble)
            {
                if (_desktopBubble?.TryGetTarget(out var bubble) == true && !bubble.IsSuspended)
                    bubble.SetExpanded(true);
            }
            else
            {
                // Settings remains reachable through the tray and duplicate activation with no board.
                OpenSettings(artworkPage: false, showControls: false);
            }
            return;
        }
        else { Show(); WindowState = WindowState.Normal; Activate(); }
        if (_layoutMode == LayoutMode.Shelf && _games.Count == 0)
            OpenSettings(artworkPage: false, showControls: false);
        if (_settingsWindow is not null) _settingsWindow.Activate();
        if (_artworkWindow is not null) _artworkWindow.Activate();
        if (_metadataWindow is not null) _metadataWindow.Activate();
    }

    private void HideDesktopControls()
    {
        if (_host?.Mode == DesktopHostMode.Desktop && _tray?.IsAvailable == true
            && _settingsWindow is null && _artworkWindow is null && _metadataWindow is null && !_launching)
        {
            if (_layoutMode == LayoutMode.ActionBubble && _desktopBubble?.TryGetTarget(out var bubble) == true)
                bubble.SetExpanded(false);
            else Menu.Dismiss();
            Hide();
        }
    }

    private async Task RefreshLibraryAsync()
    {
        if (!_closing && _settingsWindow is null && _artworkWindow is null && _metadataWindow is null && !_savingGame && _library is { IsRefreshing: false })
            await _library.RefreshAsync(_library.UsesInstalledLibrary);
    }

    private async Task ShowPreviewAsync()
    {
        if (_closing || _initializing) return;
        if (_settingsWindow is not null) { _settingsWindow.Activate(); return; }
        if (_artworkWindow is not null) { _artworkWindow.Activate(); return; }
        if (_metadataWindow is not null) { _metadataWindow.Activate(); return; }
        if (_launching) return;
        await ChangeModeAsync(DesktopHostMode.Preview);
        await SaveRuntimePreferencesAsync(mode: true);
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();
    private void OpenSettings() => OpenSettings(false, showControls: _layoutMode != LayoutMode.Shelf);
    private async void OpenSettings(bool artworkPage, bool showControls = true)
    {
        CloseShelfFilterPanel();
        if (showControls) ShowControls();
        else Menu.Dismiss();
        if (_settings is null || _initializing || _openingSettings || _settingsWindow is not null || _artworkWindow is not null || _metadataWindow is not null || _launching) return;
        _openingSettings = true;
        var previewStarted = false;
        try
        if (!_closing && _host?.Mode != DesktopHostMode.Desktop)
        { Show(); WindowState = WindowState.Normal; Activate(); }
        {
            await _settings.BeginPreviewAsync();
            previewStarted = true;
            UpdateAutomaticArtwork();
            if (_closing) { _settings.EndPreview(); UpdateAutomaticArtwork(); return; }
            var rollbackRuntime = Preferences with
            {
                InstalledLibrary = _library?.UsesInstalledLibrary ?? Preferences.InstalledLibrary,
                DesktopMode = _host?.Mode == DesktopHostMode.Desktop,
                Layout = _layoutMode,
                MonitorDevice = _monitorDevice,
                HorizontalPosition = _host is WindowsDesktopHost placementHost ? placementHost.HorizontalPosition : Preferences.HorizontalPosition,
                BottomOffset = _host is WindowsDesktopHost offsetHost ? offsetHost.BottomOffset : Preferences.BottomOffset
            };
            async Task RestoreRuntimeAsync(UserSettings persisted)
            {
                _settings.Preview(rollbackRuntime);
                try { await ApplyPreferencesAsync(); }
                finally { _settings.Preview(persisted); }
            }
            _settingsWindow = new SettingsWindow(_settings, (_library?.Snapshot.Games ?? []).Select(Preferences.ApplyMetadata).ToArray(), _host?.Monitors ?? [], ApplyPreferencesAsync,
                _artworkConnection, _automaticArtwork, id => OpenArtwork(id), DescribeSources(), artworkPage, UpdateAutomaticArtwork, previewStarted: true,
                rollbackApplied: RestoreRuntimeAsync) { Owner = this };
            try { _settingsWindow.ShowDialog(); }
            finally { _settingsWindow = null; }
        }
        catch (InvalidOperationException exception)
        {
            if (previewStarted && _settingsWindow is null && _settings.IsPreviewing) { _settings.EndPreview(); UpdateAutomaticArtwork(); }
            _settingsStatus = exception.Message; UpdateStatus();
        }
        finally { _openingSettings = false; }
    }

    private async Task ApplyPreferencesAsync()
    {
        if (_closing || _settings is null || _host is null || _library is null) return;
        _settingsStatus = _settings.Loaded.Warning;
        var newLayout = EffectiveLayout(Preferences.Layout, out var unsupportedLayout);
        if (unsupportedLayout) _settingsStatus = (_settingsStatus is null ? "" : _settingsStatus + " · ") + "Saved layout is planned and currently unavailable; showing Shelf.";
        var layoutChanged = newLayout != _layoutMode;
        if (layoutChanged) CloseShelfFilterPanel();
        _layoutMode = newLayout;
        _drag.IsEnabled = Preferences.EnableShelfDragging;
        ApplyBoardAppearance();
        EnsurePreviewContent();
        if (_previewBubble is not null) _previewBubble.Appearance = Preferences.BubbleAppearance;
        if (_desktopBubble?.TryGetTarget(out var appearanceBubble) == true) appearanceBubble.Appearance = Preferences.BubbleAppearance;
        _monitorDevice = _host.Monitors.FirstOrDefault(m => m.DeviceName == Preferences.MonitorDevice)?.DeviceName ?? _host.Monitors.FirstOrDefault()?.DeviceName;
        UpdateAutomaticArtwork();
        _displayedSnapshot = null;

        if (layoutChanged)
        {
            _host.StateChanged -= Host_StateChanged;
            _host.Dispose();
            _host = null;
            _desktopShelf = null;
            _desktopBubble = null;
            _host = CreateDesktopHost((Application.Current as App)?.SampleArtworkDirectory);
            _host.StateChanged += Host_StateChanged;
        }
        if (_host is WindowsDesktopHost host)
        {
            host.HorizontalPosition = Preferences.HorizontalPosition;
            host.BottomOffset = Preferences.BottomOffset;
            host.BubbleHorizontalPosition = Preferences.BubbleHorizontalPosition;
            host.BubbleVerticalPosition = Preferences.BubbleVerticalPosition;
        }
        if (_library.UsesInstalledLibrary != Preferences.InstalledLibrary) await _library.RefreshAsync(Preferences.InstalledLibrary);
        else Library_StateChanged(this, EventArgs.Empty);
        Host_StateChanged(this, EventArgs.Empty);
        await ChangeModeAsync(Preferences.DesktopMode ? DesktopHostMode.Desktop : DesktopHostMode.Preview);
    }

    private async Task SaveRuntimePreferencesAsync(bool library = false, bool mode = false, bool monitor = false)
    {
        if (_initializing || _closing || _settings is null || _settings.IsPreviewing || !_settings.Loaded.CanSave) return;
        try
        {
            var installedLibrary = _library?.UsesInstalledLibrary == true;
            var desktopMode = _host?.Mode == DesktopHostMode.Desktop;
            var monitorDevice = _monitorDevice;
            await _settings.UpdateAsync(current => current with
            {
                InstalledLibrary = library ? installedLibrary : current.InstalledLibrary,
                DesktopMode = mode ? desktopMode : current.DesktopMode,
                MonitorDevice = monitor ? monitorDevice : current.MonitorDevice
            }, updateStartup: false);
            _settingsStatus = null;
        }
        catch (Exception exception) when (JsonSettingsStore.IsStorageError(exception) || exception is InvalidOperationException)
        { _settingsStatus = "Preferences could not be saved; previous settings retained"; }
        UpdateStatus();
    }

    private void UpdateAutomaticArtwork()
    {
        var previewing = _settings?.IsPreviewing == true;
        if (!previewing) _automaticArtwork.SetEnabled(Preferences.AutomaticArtwork && _artworkConnection.CanRequest);
        _automaticArtwork.SetPreviewPaused(previewing);
    }

    private string DescribeSources() => _library is null ? "Library not loaded." : string.Join("\n\n", _library.Snapshot.Providers.Select(provider =>
        $"{provider.SourceId.ToUpperInvariant()}: {provider.GameCount} entries\n" +
        string.Join("\n", provider.Issues.GroupBy(issue => issue.Code).Select(group => group.First().Message + (group.Count() > 1 ? $" ({group.Count()})" : "")))));

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null) return;
        var picker = new OpenFileDialog { Title = "Choose a local game executable", Filter = "Windows executable (*.exe)|*.exe", CheckFileExists = true, Multiselect = false };
        if (picker.ShowDialog(this) != true) return;
        AddButton.IsEnabled = false;
        try { await _library.AddExecutableAsync(picker.FileName); await SaveRuntimePreferencesAsync(library: true); }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            if (!_closing) FluentDialog.Show(this, "The executable or manual catalog could not be verified. Choose a local .exe and check that the manual catalog is readable. Existing data was preserved.",
                "Could not add game");
        }
        finally { if (!_closing) AddButton.IsEnabled = true; }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (_filterPanel is not null || e.IsRepeat))
        {
            e.Handled = true;
            CloseShelfFilterPanel();
            return;
        }
        if (_layoutMode == LayoutMode.ActionBubble)
        {
            var bubble = _host?.Mode == DesktopHostMode.Desktop
                ? (_desktopBubble?.TryGetTarget(out var db) == true ? db : null)
                : _previewBubble;
            if (e.Key == Key.Escape)
            {
                if (bubble is not null && bubble.IsExpanded)
                {
                    bubble.SetExpanded(false);
                    e.Handled = true;
                    return;
                }
                Close();
                e.Handled = true;
                return;
            }
        }
        if (e.Key == Key.Escape) Close();
    }

    private async void Shelf_CaseInvoked(object? sender, GameEntry game) => await LaunchGameAsync(game);

    private async void ActionBubble_GameLaunchRequested(object? sender, GameEntry game) => await LaunchGameAsync(game);

    private async Task LaunchGameAsync(GameEntry game)
    {
        if (_launcher is null || _launching || _library?.IsRefreshing == true) return;
        var current = _games.FirstOrDefault(entry => entry.Id == game.Id);
        if (current is null) return;
        _launching = true;
        _launchStatus = current.IsDemo ? "Visual demo" : "Checking local launch target…";
        ShowLaunchFeedback(current.Id, current.IsDemo ? CaseLaunchState.Demo : CaseLaunchState.Launching);
        UpdateStatus();
        var completed = false;
        try
        {
            // Paint the selected case before a fast validation/dispatch can finish.
            await Dispatcher.Yield(DispatcherPriority.Render);
            var result = await _launcher.LaunchAsync(current, _launchLifetime.Token);
            if (_launchLifetime.IsCancellationRequested) return;
            ShowLaunchFeedback(current.Id, result.Outcome switch
            {
                LaunchOutcome.Accepted => CaseLaunchState.Requested,
                LaunchOutcome.PreviewOnly => CaseLaunchState.Demo,
                LaunchOutcome.Cancelled => CaseLaunchState.Cancelled,
                LaunchOutcome.Suppressed => CaseLaunchState.Suppressed,
                _ => CaseLaunchState.Failed
            });
            completed = true;
            _launchStatus = result.Message;
            UpdateStatus();
            if (result.IsError || result.Outcome == LaunchOutcome.PreviewOnly)
                FluentDialog.Show(this, result.Message, result.IsError ? "Could not launch game" : "Game Shelf");
        }
        finally
        {
            if (!completed) ShowLaunchFeedback(current.Id, CaseLaunchState.None);
            _launching = false;
        }
    }

    private void ShowLaunchFeedback(string gameId, CaseLaunchState state)
    {
        if (_closing) return;
        Shelf.ShowLaunchFeedback(gameId, state);
        if (_previewBubble is not null) _previewBubble.ShowLaunchFeedback(gameId, state);
        if (_host?.Mode == DesktopHostMode.Desktop && _desktopShelf?.TryGetTarget(out var desktopShelf) == true && desktopShelf.IsLoaded)
            desktopShelf.ShowLaunchFeedback(gameId, state);
        if (_host?.Mode == DesktopHostMode.Desktop && _desktopBubble?.TryGetTarget(out var desktopBubble) == true && desktopBubble.IsLoaded)
            desktopBubble.ShowLaunchFeedback(gameId, state);
    }

    private void OpenArtwork(string? gameId = null)
    {
        var allGames = (_library?.Snapshot.Games ?? _games).Select(Preferences.ApplyMetadata).ToArray();
        if (allGames.Length == 0 || _artworkWindow is not null || _metadataWindow is not null) return;
        CloseShelfFilterPanel();
        _artworkWindow = new ArtworkWindow(allGames, _artworkCache, _artworkConnection, gameId) { Owner = (Window?)_settingsWindow ?? this };
        _artworkWindow.ArtworkChanged += Artwork_Changed;
        var settingsRequested = false;
        _artworkWindow.SettingsRequested += (_, _) => { settingsRequested = true; _artworkWindow.Close(); };
        try { _artworkWindow.ShowDialog(); }
        finally { _artworkWindow = null; }
        if (settingsRequested)
        {
            if (_settingsWindow is not null) _settingsWindow.ShowCategory(3);
            else OpenSettings(true);
        }
    }

    private async void Shelf_GameActionRequested(object? sender, GameActionRequest request)
    {
        if (_closing || _savingGame || _launching || _library is not { IsRefreshing: false }
            || _metadataWindow is not null || _settingsWindow is not null || _artworkWindow is not null) return;
        var original = _library.Snapshot.Games.FirstOrDefault(game => game.Id == request.Game.Id);
        if (original is null) return;
        if (request.Action == GameAction.Artwork) { OpenArtwork(original.Id); return; }
        if (_settings?.Loaded.CanSave != true) return;
        if (request.Action == GameAction.ToggleFavorite)
        {
            _savingGame = true;
            try
            {
                await _settings.UpdateAsync(current =>
                {
                    var ids = current.BoardWidgets.FavoriteIds.ToHashSet(StringComparer.Ordinal);
                    if (!ids.Add(original.Id)) ids.Remove(original.Id);
                    return current with { BoardWidgets = current.BoardWidgets with { FavoriteIds = ids.ToArray() } };
                }, updateStartup: false);
                RefreshShelfFilter();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            { FluentDialog.Show(this, "The favorite could not be saved. Previous choices were retained; check access to the settings folder.", "Could not update favorite"); }
            finally { _savingGame = false; Library_StateChanged(this, EventArgs.Empty); }
            return;
        }
        if (request.Action == GameAction.EditMetadata)
        {
            CloseShelfFilterPanel();
            _metadataWindow = new MetadataWindow(_settings, original, ReprojectGames) { Owner = this };
            try { _metadataWindow.ShowDialog(); }
            finally { _metadataWindow = null; }
            return;
        }
        string? neighborId = null;
        if (request.Action != GameAction.Remove)
        {
            if (_layoutMode == LayoutMode.Shelf && ShelfFilterActive) return;
            var visible = _games.Select(game => game.Id).ToList();
            var index = visible.IndexOf(original.Id);
            var neighbor = index + (request.Action == GameAction.MoveLeft ? -1 : 1);
            if (index < 0 || neighbor < 0 || neighbor >= visible.Count) return;
            neighborId = visible[neighbor];
        }
        var libraryIds = _library.Snapshot.Games.Select(game => game.Id).ToArray();
        _savingGame = true;
        try
        {
            await _settings.UpdateAsync(current =>
            {
                if (request.Action == GameAction.Remove)
                    return current with { HiddenGames = current.HiddenGames.Append(original.Id).Distinct(StringComparer.Ordinal).ToArray() };
                var order = current.GameOrder.Concat(libraryIds).Distinct(StringComparer.Ordinal).ToArray();
                var left = Array.IndexOf(order, original.Id);
                var right = Array.IndexOf(order, neighborId);
                (order[left], order[right]) = (order[right], order[left]);
                return current with { GameOrder = order };
            }, updateStartup: false);
            _launchStatus = request.Action == GameAction.Remove ? "Removed from shelf. Restore it in Settings." : "Case order saved";
            ReprojectGames();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { FluentDialog.Show(this, "The change could not be saved. Previous choices were retained; check access to the settings folder.", "Could not update game"); }
        finally { _savingGame = false; Library_StateChanged(this, EventArgs.Empty); }
    }

    private void BoardWidgetCommand(object? sender, BoardWidgetCommandEventArgs e)
    {
        switch (e.Kind)
        {
            case BoardWidgetKind.Settings: OpenSettings(artworkPage: false, showControls: false); break;
            case BoardWidgetKind.Menu: Menu.Open(); break;
            case BoardWidgetKind.Favorites:
                SetShelfFilter(_shelfTitleQuery, _shelfProvider, !_shelfFavoritesOnly);
                break;
            case BoardWidgetKind.GameCount:
            case BoardWidgetKind.Search:
            case BoardWidgetKind.SourceFilter:
                ShowShelfFilterPanel(e.Kind);
                break;
        }
    }

    private void ShowShelfFilterPanel(BoardWidgetKind focus)
    {
        if (_layoutMode != LayoutMode.Shelf || _closing || _initializing || _openingSettings || _launching
            || _host?.IsAttaching == true || _host?.IsSuspended == true
            || _settingsWindow is not null || _artworkWindow is not null || _metadataWindow is not null) return;
        Menu.Dismiss();
        var panel = _filterPanel ??= CreateShelfFilterPanel();
        Control target = focus == BoardWidgetKind.SourceFilter ? panel.Provider : panel.Query;
        FocusManager.SetFocusedElement(panel.Window, target);
        if (panel.Window.IsVisible) panel.Window.Activate();
        else panel.Window.Show();
        target.Focus();
    }

    private void CloseShelfFilterPanel() => _filterPanel?.Window.Close();

    private (Window Window, TextBox Query, ComboBox Provider) CreateShelfFilterPanel()
    {
        var panel = new Window { Owner = this, Title = "Filter games", Width = 340, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, WindowStyle = WindowStyle.ToolWindow,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
        var query = new TextBox { Text = _shelfTitleQuery ?? "", Margin = new Thickness(0, 0, 0, 8) };
        var source = new ComboBox { ItemsSource = Enum.GetValues<LibraryProviderFilter>(), SelectedItem = _shelfProvider, Margin = new Thickness(0, 0, 0, 8) };
        var favorite = new CheckBox { Content = "Favorites only", IsChecked = _shelfFavoritesOnly, Margin = new Thickness(0, 0, 0, 8) };
        var count = new TextBlock { Margin = new Thickness(0, 0, 0, 8) };
        var syncing = false;
        void Apply()
        {
            if (syncing) return;
            syncing = true;
            try { SetShelfFilter(query.Text, (LibraryProviderFilter)(source.SelectedItem ?? LibraryProviderFilter.All), favorite.IsChecked == true); }
            finally { syncing = false; }
        }
        query.TextChanged += (_, _) => Apply();
        source.SelectionChanged += (_, _) => Apply();
        favorite.Checked += (_, _) => Apply();
        favorite.Unchecked += (_, _) => Apply();
        var clear = new Button { Content = "Clear filters", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        clear.Click += (_, _) => ClearShelfFilters();
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new Label { Content = "Search title", Target = query });
        stack.Children.Add(query);
        stack.Children.Add(new Label { Content = "Provider", Target = source });
        stack.Children.Add(source);
        stack.Children.Add(favorite);
        stack.Children.Add(count);
        stack.Children.Add(clear);
        void Sync(LibraryFilterResult result)
        {
            count.Text = $"Showing {result.MatchingCount} of {result.VisibleCount} games";
            if (syncing) return;
            syncing = true;
            try
            {
                var title = _shelfTitleQuery ?? "";
                if (query.Text != title) query.Text = title;
                if (!Equals(source.SelectedItem, _shelfProvider)) source.SelectedItem = _shelfProvider;
                if (favorite.IsChecked != _shelfFavoritesOnly) favorite.IsChecked = _shelfFavoritesOnly;
            }
            finally { syncing = false; }
        }
        ShelfFilterChanged += Sync;
        panel.Closed += (_, _) => { ShelfFilterChanged -= Sync; _filterPanel = null; };
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || source.IsDropDownOpen) return;
            e.Handled = true;
            if (!e.IsRepeat) panel.Close();
        };
        panel.Content = stack;
        Sync(GetShelfFilterCounts());
        return (panel, query, source);
    }

    private void ReprojectGames()
    {
        _displayedSnapshot = null;
        Library_StateChanged(this, EventArgs.Empty);
    }

    private void Artwork_Changed(object? sender, ArtworkChangedEventArgs e)
    {
        if (!_closing) _artworkRefresh.Invalidate(e.GameId);
    }

    private void ApplyArtwork(IReadOnlyDictionary<string, CachedGameArtwork> changes)
    {
        if (_closing) return;
        Shelf.UpdateArtwork(changes);
        if (_desktopShelf?.TryGetTarget(out var desktopShelf) == true) desktopShelf.UpdateArtwork(changes);
        if (_previewBubble is not null) _previewBubble.UpdateArtwork(changes);
        if (_desktopBubble?.TryGetTarget(out var desktopBubble) == true) desktopBubble.UpdateArtwork(changes);
        UpdateStatus();
    }

    private ActionBubbleView CreatePreviewBubble()
    {
        var view = new ActionBubbleView { Appearance = Preferences.BubbleAppearance, CanEditGames = _settings?.Loaded.CanSave == true };
        view.PreferredSizeChanged += (_, _) =>
        {
            if (ReferenceEquals(view, _previewBubble))
            {
                Width = Math.Min(view.PreferredWindowSize.Width, SystemParameters.WorkArea.Width);
                Height = Math.Min(view.PreferredWindowSize.Height, SystemParameters.WorkArea.Height);
            }
        };
        view.GameLaunchRequested += ActionBubble_GameLaunchRequested;
        view.GameActionRequested += Shelf_GameActionRequested;
        view.MenuRequested += Bubble_MenuRequested;
        view.DragMoved += Bubble_DragMoved;
        view.DragCompleted += Bubble_DragCompleted;
        view.KeyDown += Window_KeyDown;
        return view;
    }

    private IDesktopHost CreateDesktopHost(string? artworkDirectory)
    {
        if (_layoutMode == LayoutMode.ActionBubble)
        {
            var host = new WindowsDesktopHost(() =>
            {
                var view = new ActionBubbleView { Appearance = Preferences.BubbleAppearance, CanEditGames = _settings?.Loaded.CanSave == true };
                view.SetGames(_games, artworkDirectory, _cachedArtwork);
                view.GameLaunchRequested += ActionBubble_GameLaunchRequested;
                view.GameActionRequested += Shelf_GameActionRequested;
                view.MenuRequested += Bubble_MenuRequested;
                view.DragMoved += Bubble_DragMoved;
                view.DragCompleted += Bubble_DragCompleted;
                view.KeyDown += Window_KeyDown;
                _desktopBubble = new(view);
                return view;
            })
            { BubbleHorizontalPosition = Preferences.BubbleHorizontalPosition, BubbleVerticalPosition = Preferences.BubbleVerticalPosition };
            return host;
        }

        var shelfHost = new WindowsDesktopHost(() =>
        {
            var view = new ShelfView { CanEditGames = _settings?.Loaded.CanSave == true, ItemScale = Preferences.ShelfItemScale };
            view.ClearFiltersRequested += (_, _) => ClearShelfFilters();
            ApplyShelfFilter(view, CalculateShelfFilter(), artworkDirectory);
            view.CaseInvoked += Shelf_CaseInvoked;
            view.GameActionRequested += Shelf_GameActionRequested;
            view.KeyDown += Window_KeyDown;
            ConfigureShelfActions(view);
            _desktopShelf = new(view);
            return view;
        }) { HorizontalPosition = Preferences.HorizontalPosition, BottomOffset = Preferences.BottomOffset };
        return shelfHost;
    }

    private void EnsurePreviewContent()
    {
        if (_layoutMode == LayoutMode.ActionBubble)
        {
            if (_previewBubble is null)
            {
                _previewBubble = CreatePreviewBubble();
                _previewBubble.SetGames(_games, (Application.Current as App)?.SampleArtworkDirectory, _cachedArtwork);
            }
            if (!Root.Children.Contains(_previewBubble)) Root.Children.Add(_previewBubble);
            if (Root.Children.Contains(Shelf)) Root.Children.Remove(Shelf);
        }
        else
        {
            if (_previewBubble is not null)
            {
                _previewBubble.SetExpanded(false);
                _previewBubbleDragging = false;
                if (Root.Children.Contains(_previewBubble)) Root.Children.Remove(_previewBubble);
            }
            if (!Root.Children.Contains(Shelf)) Root.Children.Add(Shelf);
        }
    }

    private static LayoutMode EffectiveLayout(LayoutMode requested, out bool unsupported)
    {
        unsupported = requested is not LayoutMode.Shelf and not LayoutMode.ActionBubble;
        return requested switch
        {
            LayoutMode.ActionBubble => LayoutMode.ActionBubble,
            _ => LayoutMode.Shelf
        };
    }

    private void Bubble_MenuRequested(object? sender, EventArgs e)
    {
        var target = sender as FrameworkElement;
        var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, StaysOpen = false };
        var status = $"{_host?.Status ?? "Preview mode"} · {_launchStatus ?? _library?.Status ?? "Demo data"}";
        if (_settingsStatus is not null) status += " · " + _settingsStatus;
        menu.Items.Add(new MenuItem { Header = status, IsEnabled = false });
        if (_library is { IsRefreshing: false } && _games.Count == 0)
            menu.Items.Add(new MenuItem { Header = "No games found. Add a local executable or open Settings.", IsEnabled = false });
        menu.Items.Add(new Separator());
        PopulateAppActions(menu);
        menu.IsOpen = true;
    }

    private void PopulateAppActions(ContextMenu menu)
    {
        var refreshHeader = _library?.IsRefreshing == true ? "Cancel refresh" : "Refresh library";
        var refreshItem = new MenuItem { Header = refreshHeader };
        refreshItem.Click += (_, _) =>
        {
            if (_library?.IsRefreshing == true) _library.Cancel();
            else _ = RefreshLibraryAsync();
        };
        menu.Items.Add(refreshItem);

        var addItem = new MenuItem { Header = "Add game (.exe)…" };
        addItem.Click += (_, _) => Add_Click(this, new RoutedEventArgs());
        menu.Items.Add(addItem);

        var settingsItem = new MenuItem { Header = "Settings" };
        settingsItem.Click += (_, _) => OpenSettings();
        menu.Items.Add(settingsItem);

        var previewItem = new MenuItem { Header = "Preview mode" };
        previewItem.Click += (_, _) => _ = ShowPreviewAsync();
        menu.Items.Add(previewItem);

        var exitItem = new MenuItem { Header = "Exit Game Shelf" };
        exitItem.Click += (_, _) => Close();
        menu.Items.Add(exitItem);
    }

    private void Bubble_DragMoved(object? sender, BubbleDragEventArgs e)
    {
        if (_host is WindowsDesktopHost whost && whost.Mode == DesktopHostMode.Desktop)
        {
            if (!_bubbleDragging)
            {
                _bubbleDragging = true;
                (_bubbleDragStartH, _bubbleDragStartV) = whost.GetCurrentBubbleAnchor();
            }
            var scale = whost.ActiveDpiScale;
            var workArea = whost.GetActiveWorkArea();
            if (workArea.Width > 0 && workArea.Height > 0)
            {
                var newH = _bubbleDragStartH + (e.Delta.X * scale) / workArea.Width;
                var newV = _bubbleDragStartV + (e.Delta.Y * scale) / workArea.Height;
                whost.MoveBubbleAnchor(newH, newV);
            }
        }
        else if (_previewBubble is not null)
        {
            if (!_previewBubbleDragging)
            {
                _previewBubbleDragging = true;
                _previewBubbleDragStartLeft = Left;
                _previewBubbleDragStartTop = Top;
            }
            var workArea = GetPreviewWorkArea();
            var newLeft = _previewBubbleDragStartLeft + e.Delta.X;
            var newTop = _previewBubbleDragStartTop + e.Delta.Y;
            newLeft = Math.Clamp(newLeft, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
            newTop = Math.Clamp(newTop, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - Height));
            Left = newLeft;
            Top = newTop;
        }
    }

    private void Bubble_DragCompleted(object? sender, EventArgs e)
    {
        if (_host is WindowsDesktopHost whost && whost.Mode == DesktopHostMode.Desktop)
        {
            _bubbleDragging = false;
            _ = PersistBubbleAnchorAsync(whost.BubbleHorizontalPosition, whost.BubbleVerticalPosition);
        }
        else if (_previewBubble is not null)
        {
            _previewBubbleDragging = false;
            var workArea = GetPreviewWorkArea();
            var anchor = _previewBubble.Anchor;
            var anchorX = Left + anchor.X;
            var anchorY = Top + anchor.Y;
            var h = workArea.Width > 0 ? (anchorX - workArea.Left) / workArea.Width : 0.5;
            var v = workArea.Height > 0 ? (anchorY - workArea.Top) / workArea.Height : 0.5;
            h = Math.Clamp(h, 0, 1);
            v = Math.Clamp(v, 0, 1);
            var size = _previewBubble.PreferredWindowSize;
            var left = Math.Clamp(workArea.Left + workArea.Width * h - anchor.X, workArea.Left, Math.Max(workArea.Left, workArea.Right - size.Width));
            var top = Math.Clamp(workArea.Top + workArea.Height * v - anchor.Y, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - size.Height));
            Left = left;
            Top = top;
            Width = size.Width;
            Height = size.Height;
            _ = PersistBubbleAnchorAsync(h, v);
        }
    }

    private async Task PersistBubbleAnchorAsync(double horizontal, double vertical)
    {
        if (_closing || _settings is null || _settings.IsPreviewing || !_settings.Loaded.CanSave) return;
        try
        {
            var layout = _layoutMode;
            await _settings.UpdateAsync(current => current with
            {
                BubbleHorizontalPosition = horizontal,
                BubbleVerticalPosition = vertical,
                Layout = layout
            }, updateStartup: false);
        }
        catch (Exception exception) when (JsonSettingsStore.IsStorageError(exception) || exception is InvalidOperationException)
        {
            _settingsStatus = "Preferences could not be saved; previous settings retained";
            UpdateStatus();
        }
    }

    private void PlaceBubblePreviewWindow()
    {
        if (_previewBubble is null) return;
        var workArea = GetPreviewWorkArea();
        var anchor = _previewBubble.Anchor;
        var size = _previewBubble.PreferredWindowSize;
        var desiredLeft = workArea.Left + workArea.Width * Math.Clamp(Preferences.BubbleHorizontalPosition, 0, 1) - anchor.X;
        var desiredTop = workArea.Top + workArea.Height * Math.Clamp(Preferences.BubbleVerticalPosition, 0, 1) - anchor.Y;
        var left = Math.Clamp(desiredLeft, workArea.Left, Math.Max(workArea.Left, workArea.Right - size.Width));
        var top = Math.Clamp(desiredTop, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - size.Height));
        Width = size.Width;
        Height = size.Height;
        Left = left;
        Top = top;
    }

    private Rect GetPreviewWorkArea()
    {
        if (_host is WindowsDesktopHost whost)
        {
            var physical = whost.GetActiveWorkArea();
            if (!physical.IsEmpty)
            {
                var handle = new WindowInteropHelper(this).Handle;
                var scale = handle != 0 ? DesktopNative.GetDpiForWindow(handle) / 96.0 : 1.0;
                if (scale <= 0) scale = 1.0;
                return new Rect(physical.Left / scale, physical.Top / scale, physical.Width / scale, physical.Height / scale);
            }
        }
        return SystemParameters.WorkArea;
    }

    private static double? GetDpiScale(DependencyObject? target)
    {
        if (target is not Visual visual) return null;
        var source = PresentationSource.FromVisual(visual) as HwndSource;
        if (source?.CompositionTarget is not null)
            return source.CompositionTarget.TransformToDevice.M11;
        return null;
    }
}
