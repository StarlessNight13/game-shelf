using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using System.Net.Http;
using GameShelf.App.Artwork;
using GameShelf.App.Audio;
using GameShelf.App.Details;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Presentation.LiquidDock;
using Microsoft.Win32;
using GameShelf.App.Discovery;
using GameShelf.App.Hosting;
using GameShelf.App.Launching;
using GameShelf.App.Playtime;
using GameShelf.App.Views;
using GameShelf.Core.Artwork;
using GameShelf.Core.Catalog;
using GameShelf.Core.LibraryFiltering;
using GameShelf.Core.Discovery;
using GameShelf.Core.Playtime;
using GameShelf.Core.Settings;
using GameShelf.App.Settings;
using GameShelf.App.Background;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Controls;

namespace GameShelf.App;

public partial class MainWindow : Window
{
    private IReadOnlyList<GameEntry> _games = [];
    private (Window Window, TextBox Query, ComboBox Provider)? _filterPanel;
    private bool ShelfFilterActive => _shelfTitleQuery is not null || _shelfProvider != LibraryProviderFilter.All || _shelfFavoritesOnly;
    private LibraryController? _library;
    private GameLibrarySnapshot? _displayedSnapshot;
    private IReadOnlyList<string> _displayedFavorites = [];
    private GameLibrarySnapshot? _artworkSnapshot;
    private WeakReference<ShelfView>? _desktopShelf;
    private WeakReference<DockView>? _desktopDock;
    private DockView? _previewDock;
    private bool _placingDockPreview;
    private double _dockHorizontalPosition = UserSettings.DefaultDockHorizontalPosition;
    private double _dockBottomSpace;
    private LayoutMode _layoutMode = LayoutMode.Shelf;
    private IDesktopHost? _host;
    private string? _monitorDevice;
    private DesktopHostMode? _requestedHostMode;
    private readonly ArtworkConnection _artworkConnection;
    private readonly AutomaticArtworkQueue _automaticArtwork;
    private readonly ArtworkCache _artworkCache = new((Application.Current as App)?.ArtworkCacheDirectory ?? ArtworkCache.DefaultRoot);
    private readonly WindowsArtworkKeyStore _artworkKeys = new(WindowsArtworkKeyStore.TargetForDataDirectory((Application.Current as App)?.DataDirectory));
    private readonly HttpClient _artworkHttp = SteamGridDbClient.CreateHttpClient();
    private readonly ArtworkRefreshController _artworkRefresh;
    private IReadOnlyDictionary<string, CachedGameArtwork> _cachedArtwork => _artworkRefresh.Artwork;
    private ArtworkWindow? _artworkWindow;
    private IGameLauncher? _launcher;
    private GameRunningService? _runningService;
    private readonly CancellationTokenSource _launchLifetime = new();
    /// <summary>Per-attempt watchdog: a launch that has not dispatched within this is cancelled and reported Failed.</summary>
    private const int LaunchWatchdogSeconds = 15;
    private sealed class LaunchAttempt
    {
        public required CancellationTokenSource Cts { get; init; }
        public required DispatcherTimer Watchdog { get; init; }
        public bool TimedOut { get; set; }
    }
    private readonly Dictionary<string, LaunchAttempt> _inFlightLaunches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GameWindowWatcher> _auroraWatchers = new(StringComparer.Ordinal);
    private readonly Dictionary<DockView, AuroraOverlayPresenter> _auroraPresenters = [];
    private bool _launching => _inFlightLaunches.Count > 0;
    private string? _launchStatus;
    private readonly SettingsSession? _settings = (Application.Current as App)?.Settings;
    private readonly SoundEffects _sounds;
    private TrayController? _tray;
    private SettingsWindow? _settingsWindow;
    private bool _openingSettings;
    private MetadataWindow? _metadataWindow;
    private PlayHistoryWindow? _historyWindow;
    private PlaytimeService? _playtime;
    private bool _savingGame;
    internal bool CanExitForUpdate => !_closing && !_savingGame && _metadataWindow?.IsSaving != true;
    private HwndSource? _windowSource;
    private bool _initializing = true, _closing, _started;
    private string? _settingsStatus;
    private readonly ShelfDragController _drag;
    private IDesktopHost? _lastHost;
    private bool _hasLastHostDesktopMode;
    private bool _lastHostDesktopMode;
    private bool _previewShelfStale;
    private bool _usageReprojectionPending, _usageReprojectionQueued;
    private bool _openSettingsWhenEmpty;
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
        _displayedFavorites = Preferences.BoardWidgets.FavoriteIds;
        Menu.UpdateGameCounts(result.VisibleCount, result.MatchingCount, ShelfFilterActive);
        var artworkDirectory = (Application.Current as App)?.SampleArtworkDirectory;
        if (_host?.Mode == DesktopHostMode.Desktop || _layoutMode != LayoutMode.Shelf)
        {
            _previewShelfStale = true;
        }
        else
        {
            var stale = _previewShelfStale;
            _previewShelfStale = false;
            ApplyShelfFilter(Shelf, result, artworkDirectory, force: stale);
        }
        if (_desktopShelf?.TryGetTarget(out var desktopShelf) == true)
            ApplyShelfFilter(desktopShelf, result, artworkDirectory);
        ShelfFilterChanged?.Invoke(result);
        UpdateEmptyState();
    }

    private void ApplyShelfFilter(ShelfView view, LibraryFilterResult result, string? artworkDirectory, bool force = false)
    {
        view.IsFilterActive = ShelfFilterActive;
        view.SetNoResults(view.IsFilterActive && result.MatchingCount == 0);
        view.SetUnfilteredVisibleCount(result.VisibleCount);
        view.ShowGames(result.Games, artworkDirectory, _cachedArtwork, force);
    }

    public MainWindow()
    {
        InitializeComponent();
        Shelf.ApplyAmbientLightingSettings(Preferences);
        Shelf.SetTitleFont(Preferences.TitleFontFamily, Preferences.TitleSizePercent);
        _layoutMode = EffectiveLayout(Preferences.Layout, out var unsupportedLayout);
        _dockHorizontalPosition = Preferences.DockHorizontalPosition;
        _dockBottomSpace = Preferences.DockBottomSpace;
        if (unsupportedLayout) _settingsStatus = "Saved layout is planned and currently unavailable; showing Shelf.";
        if (_layoutMode == LayoutMode.Shelf)
        {
            Shelf.ItemScale = Preferences.ShelfItemScale;
            Width = Shelf.PreferredWidth;
            Height = Shelf.Height + 8;
        }

        else
        {
            _previewDock = CreatePreviewDock();
            Root.Children.Remove(Shelf);
            Root.Children.Add(_previewDock);
            PlaceDockPreviewWindow();
        }
        _artworkConnection = new(_artworkKeys, new SteamGridDbClient(_artworkHttp, _artworkKeys.Read));
        _artworkRefresh = ArtworkRefreshController.Sized(_artworkCache.LoadAsync, ApplyArtwork);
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
        _sounds = new(new WaveOutSoundOutput(), () => Preferences, () => _host?.IsSuspended == true,
            defer: action => Dispatcher.BeginInvoke(DispatcherPriority.Background, action));
        Shelf.GameHighlighted += View_GameHighlighted;
        Shelf.PopulateAppActions = PopulateAppActions;
        Shelf.ClearFiltersRequested += (_, _) => ClearShelfFilters();
        Shelf.PreferredSizeChanged += Shelf_PreferredSizeChanged;
        Shelf.LaunchFeedbackEnded += (_, _) => QueueUsageReprojection();
        Shelf.ActionsOpened += View_ActionsOpened;
        Shelf.ActionsClosed += View_ActionsClosed;
        // Retain the legacy controller for settings compatibility; its board stays detached.
        _drag = new(Menu, () => _host?.Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice)?.WorkArea)
        { IsEnabled = Preferences.EnableShelfDragging };
        Closed += (_, _) => _drag.Dispose();
        Loaded += MainWindow_Loaded;
        Closing += (_, e) => { if (_settingsWindow?.IsSaving == true || _metadataWindow?.IsSaving == true || _savingGame) e.Cancel = true; };
        Closed += (_, _) => { _closing = true; CloseShelfFilterPanel(); CloseGameDetails(animate: false); CancelAllAuroraWatchers(); CancelAllLaunchAttempts(); _launchLifetime.Cancel(); _runningService?.Dispose(); _playtime?.Dispose(); _settingsWindow?.Close(); _metadataWindow?.Close(); _historyWindow?.Close(); _artworkWindow?.Close(); _previewDock?.SetSuspended(true); if (_desktopDock?.TryGetTarget(out var closingDock) == true) closingDock.SetSuspended(true); DisposeAuroraPresenters(); _artworkRefresh.Dispose(); _automaticArtwork.Dispose(); _artworkConnection.Dispose(); _artworkHttp.Dispose(); _library?.Dispose(); _host?.Dispose(); _tray?.Dispose(); _sounds.Dispose(); _windowSource?.RemoveHook(WindowMessage); };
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
                () => _ = ShowPreviewAsync(), HideDesktopControls, Close,
                options?.Instance?.ControlWindowName,
                () => SetManualPause(!(_host is WindowsDesktopHost h && h.IsManuallyPaused)),
                () => _host is WindowsDesktopHost h && h.IsManuallyPaused);
            _tray.PauseMessage = options?.Instance?.PauseMessage ?? 0;
            _tray.SetPauseRequested = SetManualPause;
            _tray.AvailabilityChanged += (_, _) => { if (!_tray.IsAvailable && !_closing) ShowControls(); };
            var manual = new ManualGameLibrarySource(Path.Combine(
                options?.DataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf"), "manual-games.json"));
            _launcher = new GameLauncher((id, token) => WindowsLibrarySources.FindAsync(id, manual,
                options?.SteamRoots, options?.EpicManifestDirectories, token), new WindowsLaunchExecutor(),
                executableOverride: id => Preferences.ExecutableOverrides.GetValueOrDefault(id),
                elevationPrompting: id => Dispatcher.BeginInvoke(() => OnElevationPrompting(id)));
            _runningService = new GameRunningService(new WindowsRunningProcessProbe(), new WindowsRunningWindowActivator(), Dispatcher);
            _runningService.RunningChanged += (_, _) => ApplyRunningStateToDocks();
            _library = new LibraryController(WindowsLibrarySources.Create(manual, options?.SteamRoots, options?.EpicManifestDirectories), manual);
            _library.Changed += Library_StateChanged;
            _ = StartPlaytimeAsync();
            // A slow provider must not keep the desktop shelf away: continue once there is something to show.
            _ = ObserveLibraryLoadAsync(await _library.LoadFirstAsync(options?.StartWithInstalledGames == true));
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
            else _monitorDevice = Preferences.MonitorDevice;
            if (options?.StartOnDesktop == true && !invalidMonitor) await ChangeModeAsync(DesktopHostMode.Desktop);
            else await ChangeModeAsync(DesktopHostMode.Preview);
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

    /// <summary>
    /// Playtime has its own monitor: the Dock's running service stops in Shelf mode and while a fullscreen
    /// game suspends the desktop view, which is when sessions happen.
    /// </summary>
    private async Task StartPlaytimeAsync()
    {
        if (_settings is null || Application.Current is not App app) return;
        var playtime = new PlaytimeService(app.SamplePlaytime ? null : new PlaytimeStore(Path.Combine(app.DataDirectory, "playtime.json")), new WindowsPlaytimeProbe(),
            // Hidden games count too. Until the first load is complete, a missing game means nothing.
            () => _library is { IsShowingPartial: false, Snapshot: { Providers.Count: > 0 } snapshot } ? snapshot.Games : null,
            () => _settings.Saved, steam: new LocalSteamPlaytime(app.SteamRoots).ReadAsync);
        await playtime.LoadAsync();
        if (_closing) { playtime.Dispose(); return; }
        _playtime = playtime;
        playtime.Start(Dispatcher);
    }

    private async Task ObserveLibraryLoadAsync(Task load)
    {
        try { await load; }
        catch (Exception exception)
        {
            if (!_closing) FluentDialog.Show(this, exception.Message, "Could not load the game library");
        }
        if (!_openSettingsWhenEmpty || _closing) return;
        _openSettingsWhenEmpty = false;
        if (_games.Count == 0) ShowControls();
    }

    private void Host_StateChanged(object? sender, EventArgs e)
    {
        if (_host is null) return;
        var desktop = _host.Mode == DesktopHostMode.Desktop;
        _runningService?.SetActive(_layoutMode == LayoutMode.Dock && !_closing && !_host.IsSuspended);
        if (_layoutMode == LayoutMode.Shelf && !desktop) ConfigureShelfActions(Shelf);
        var waitingForDesktop = _host.IsAttaching || (_initializing && (Application.Current as App)?.StartOnDesktop == true);
        var hostChanged = !ReferenceEquals(_lastHost, _host);
        var modeChanged = _hasLastHostDesktopMode && _lastHostDesktopMode != desktop;
        _lastHost = _host;
        _hasLastHostDesktopMode = true;
        _lastHostDesktopMode = desktop;
        if (hostChanged || modeChanged || waitingForDesktop || _host.IsSuspended) { CloseShelfFilterPanel(); CloseGameDetails(); }
        // A fullscreen pause keeps an in-flight Aurora window watcher and launch alive: the
        // newly appeared fullscreen window is what completes it. Only a host/mode change cancels.
        if (hostChanged || modeChanged || waitingForDesktop) CancelAllAuroraWatchers();

        if (!desktop && !waitingForDesktop && !IsVisible && !_closing) ShowControls();
        if (_layoutMode == LayoutMode.Shelf)
        {
            if (!desktop && _previewShelfStale)
            {
                _previewShelfStale = false;
                ApplyShelfFilter(Shelf, CalculateShelfFilter(), (Application.Current as App)?.SampleArtworkDirectory, force: true);
            }
            Shelf.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
            // Only the live shelf owns interaction/feedback clocks. The menu has
            // already moved out of the preview before it is suspended here.
            Shelf.SetSuspended(desktop || waitingForDesktop || _host.IsSuspended);
            Shelf.ItemScale = Preferences.ShelfItemScale;
            Width = Shelf.PreferredWidth;
            Height = Shelf.Height + 8; // Preserve the case/menu shadow below the row.
        }

        else if (_layoutMode == LayoutMode.Dock && _previewDock is not null)
        {
            // Only the live preview Dock keeps its motion clocks; the desktop Dock lives in its host child.
            _previewDock.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
            _previewDock.IsHitTestVisible = !desktop && !waitingForDesktop && !_host.IsSuspended;
            _previewDock.SetSuspended(desktop || waitingForDesktop || _host.IsSuspended);
        }
        ApplySharedAppearanceToViews();
        Title = desktop ? "Game Shelf - Desktop controls" : "Game Shelf - Preview";
        _automaticArtwork.SetSuspended(_host.IsSuspended || _host.IsAttaching || _initializing);
        _artworkRefresh.SetSuspended(_host.IsSuspended);
        UpdateStatus();
        UpdateEmptyState();
        UpdateArtworkDecodeTarget();
        QueueUsageReprojection();
        if (desktop) { Hide(); return; }
        if (waitingForDesktop) return;
        if (_layoutMode == LayoutMode.Shelf) PlaceShelfPreviewWindow();
        else if (_layoutMode == LayoutMode.Dock) PlaceDockPreviewWindow();
    }

    private void PlaceShelfPreviewWindow()
    {
        if (_host is null || _layoutMode != LayoutMode.Shelf) return;
        var handle = new WindowInteropHelper(this).Handle;
        var monitor = _host.Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice)
            ?? _host.Monitors.FirstOrDefault(m => m.IsPrimary)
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

    /// <summary>
    /// Places the preview Dock at the same bottom-centre work-area position the desktop host uses.
    /// The work-area width is published before the preferred size is read so overflow is known first.
    /// </summary>
    private void PlaceDockPreviewWindow()
    {
        if (_closing || _previewDock is null || _layoutMode != LayoutMode.Dock || _placingDockPreview) return;
        _placingDockPreview = true;
        try
        {
            var workArea = GetPreviewWorkArea();
            _previewDock.AvailableWidth = workArea.Width;
            var size = _previewDock.PreferredWindowSize;
            var width = Math.Min(size.Width, workArea.Width);
            var height = Math.Min(size.Height, workArea.Height);
            var center = workArea.Left + workArea.Width * Math.Clamp(Preferences.DockHorizontalPosition, 0, 1);
            var left = Math.Clamp(center - width / 2, workArea.Left, Math.Max(workArea.Left, workArea.Right - width));
            // Both reference anchors share the stage bottom: Edge-Connected is flush and
            // Floating carries its own 26-DIP scaled clearance inside the stage height.
            var top = Math.Max(workArea.Top, ShelfPlacement.DockBottom(workArea, height, Preferences.DockBottomSpace, 1) - height);
            Width = width;
            Height = height;
            Left = left;
            Top = top;
        }
        finally { _placingDockPreview = false; }
    }

    /// <summary>Applies the saved board size, colors, image and text to the single shared shelf board.</summary>
    private void ApplyBoardAppearance()
    {
        Menu.Appearance = ShelfBoardAppearance.From(Preferences, out var warning);
        _boardWarning = warning;
    }

    /// <summary>
    /// Fans the current previewed or saved title font and Dynamic Ambient Lighting settings out to
    /// every live Shelf/Dock view. Appearance-only: callers do not rebuild views for these changes.
    /// </summary>
    private void ApplySharedAppearanceToViews()
    {
        var settings = Preferences;
        Shelf.ApplyAmbientLightingSettings(settings);
        Shelf.SetTitleFont(settings.TitleFontFamily, settings.TitleSizePercent);
        if (_previewDock is not null)
        {
            _previewDock.ApplyAmbientLightingSettings(settings);
            _previewDock.SetTitleFont(settings.TitleFontFamily, settings.TitleSizePercent);
        }
        if (_desktopShelf?.TryGetTarget(out var desktopShelf) == true)
        {
            desktopShelf.ApplyAmbientLightingSettings(settings);
            desktopShelf.SetTitleFont(settings.TitleFontFamily, settings.TitleSizePercent);
        }
        if (_desktopDock?.TryGetTarget(out var desktopDock) == true)
        {
            desktopDock.ApplyAmbientLightingSettings(settings);
            desktopDock.SetTitleFont(settings.TitleFontFamily, settings.TitleSizePercent);
        }
    }

    private async Task ChangeModeAsync(DesktopHostMode mode)
    {
        if (_host is null) return;
        CloseShelfFilterPanel();
        CloseGameDetails();
        _requestedHostMode = mode;
        await _host.SetModeAsync(mode, _monitorDevice);
    }

    private void ConfigureShelfActions(ShelfView destination)
    {
        // The board is no longer attached; both hosts share the same application commands.
        destination.PopulateAppActions = PopulateAppActions;
    }

    private void Library_StateChanged(object? sender, EventArgs e) => Library_StateChanged(null);

    private void Library_StateChanged(IReadOnlyList<GameEntry>? preprojected)
    {
        if (_library is null) return;
        Shelf.CanEditGames = _settings?.Loaded.CanSave == true && !_savingGame && !_library.IsRefreshing;
        if (_desktopShelf?.TryGetTarget(out var editableShelf) == true) editableShelf.CanEditGames = Shelf.CanEditGames;
        if (_previewDock is not null) _previewDock.CanEditGames = Shelf.CanEditGames;
        if (_desktopDock?.TryGetTarget(out var editableDock) == true) editableDock.CanEditGames = Shelf.CanEditGames;
        Shelf.CanReorderGames = !Preferences.UsageSortingEnabled;
        if (_desktopShelf?.TryGetTarget(out var sortingShelf) == true) sortingShelf.CanReorderGames = Shelf.CanReorderGames;
        if (_previewDock is not null) _previewDock.CanReorderGames = Shelf.CanReorderGames;
        if (_desktopDock?.TryGetTarget(out var sortingDock) == true) sortingDock.CanReorderGames = Shelf.CanReorderGames;
        if (_library is { IsRefreshing: true, IsShowingPartial: false }) _launchStatus = null;
        // Completing a partly shown first load must not disturb what is already on screen: an equal list
        // changes nothing, and a different one waits for launches and action menus like a usage resort.
        var games = ReferenceEquals(_displayedSnapshot, _library.Snapshot) ? null
            : preprojected ?? Preferences.Project(_library.Snapshot.Games);
        if (games is not null && _displayedSnapshot is not null && _library.SnapshotContinuesLoad)
        {
            var unchanged = _games.SequenceEqual(games);
            if (unchanged || IsViewBusy())
            {
                _displayedSnapshot = _library.Snapshot;
                if (!unchanged) RequestUsageReprojection();
                games = null;
            }
        }
        if (games is not null)
        {
            CloseGameDetails(); // Its game is about to be redrawn, moved or removed.
            _displayedSnapshot = _library.Snapshot;
            _usageReprojectionPending = false; // This projection supersedes a deferred one.
            _games = games;
            RefreshShelfFilter();
            var artwork = (Application.Current as App)?.SampleArtworkDirectory;
            _runningService?.SetLibrary(_games);
            if (_previewDock is not null)
                _previewDock.SetGames(_games, artwork, _cachedArtwork);
            // A Dock that attached auto-hidden has not loaded yet, but its bounds must follow the library.
            if (_desktopDock?.TryGetTarget(out var desktopDock) == true
                && (desktopDock.IsLoaded || _host is WindowsDesktopHost { IsAutoHidden: true }))
                desktopDock.SetGames(_games, artwork, _cachedArtwork);
            ApplyRunningStateToDocks();
            // SetGames above cancels active Aurora sessions; their watchers would otherwise
            // keep polling for up to the full window-wait timeout. Only this displayed-games
            // replacement cancels watchers, not artwork-only updates.
            CancelAllAuroraWatchers();
            UpdateArtworkDecodeTarget();
            _artworkRefresh.SetGames(_games, reloadExisting: false);
        }
        // Downloads wait for the whole library, so the completion does not queue the same games again.
        if (!ReferenceEquals(_artworkSnapshot, _library.Snapshot) && !_library.IsShowingPartial)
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
        QueueUsageReprojection();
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

    private bool SetManualPause(bool paused)
    {
        if (_host is not WindowsDesktopHost host) return false;
        var previous = host.IsManuallyPaused;
        host.SetManualPause(paused);
        return previous;
    }

    public void ShowControls()
    {
        if (_closing || _host?.IsAttaching == true || _host?.IsSuspended == true) return;
        if (_host?.Mode == DesktopHostMode.Desktop)
        {
            // Settings remains reachable through the tray and duplicate activation with no board.
            OpenSettings(artworkPage: false, showControls: false);
            return;
        }
        else { Show(); WindowState = WindowState.Normal; Activate(); }
        if (_layoutMode == LayoutMode.Shelf && _games.Count == 0)
        {
            // Still loading is not empty; the first load decides when it ends.
            if (_library?.IsShowingPartial == true) _openSettingsWhenEmpty = true;
            else OpenSettings(artworkPage: false, showControls: false);
        }
        if (_settingsWindow is not null) _settingsWindow.Activate();
        if (_artworkWindow is not null) _artworkWindow.Activate();
        if (_metadataWindow is not null) _metadataWindow.Activate();
        if (_historyWindow is not null) _historyWindow.Activate();
    }

    private void HideDesktopControls()
    {
        if (_host?.Mode == DesktopHostMode.Desktop && _tray?.IsAvailable == true
            && _settingsWindow is null && _artworkWindow is null && _metadataWindow is null && _historyWindow is null && !_launching)
        {
            {
                Menu.Dismiss();
                if (_desktopDock?.TryGetTarget(out var dock) == true) dock.TryDismiss();
            }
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
        if (_historyWindow is not null) { _historyWindow.Activate(); return; }
        if (_launching) return;
        await ChangeModeAsync(DesktopHostMode.Preview);
        await SaveRuntimePreferencesAsync(mode: true);
        if (!_closing && _host?.Mode != DesktopHostMode.Desktop)
        { Show(); WindowState = WindowState.Normal; Activate(); }
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();
    private void OpenSettings() => OpenSettings(false, showControls: false);

    private async void OpenSettings(bool artworkPage, bool showControls = true)
    {
        CloseShelfFilterPanel();
        CloseGameDetails();
        if (showControls) ShowControls();
        else Menu.Dismiss();
        if (_settings is null || _initializing || _openingSettings || _settingsWindow is not null || _artworkWindow is not null || _metadataWindow is not null || _historyWindow is not null || _launching) return;
        _openingSettings = true;
        var previewStarted = false;
        try
        {
            await _settings.BeginPreviewAsync();
            previewStarted = true;
            UpdateAutomaticArtwork();
            if (_closing) { _settings.EndPreview(); UpdateAutomaticArtwork(); return; }
            var openedWith = Preferences;
            var rollbackRuntime = Preferences with
            {
                InstalledLibrary = _library?.UsesInstalledLibrary ?? Preferences.InstalledLibrary,
                DesktopMode = _host?.Mode == DesktopHostMode.Desktop,
                Layout = _layoutMode,
                MonitorDevice = _monitorDevice,
                HorizontalPosition = _host is WindowsDesktopHost placementHost ? placementHost.HorizontalPosition : Preferences.HorizontalPosition,
                BottomOffset = _host is WindowsDesktopHost offsetHost ? offsetHost.BottomOffset : Preferences.BottomOffset,
                DockHorizontalPosition = _host is WindowsDesktopHost dockPlacementHost ? dockPlacementHost.DockHorizontalPosition : _dockHorizontalPosition,
                DockBottomSpace = _host is WindowsDesktopHost dockSpaceHost ? dockSpaceHost.DockBottomSpace : _dockBottomSpace
            };
            async Task RestoreRuntimeAsync(UserSettings persisted)
            {
                // After a Save inside the dialog the saved settings are the state to return to, not the opening one.
                if (!(persisted with { GameLaunchCounts = openedWith.GameLaunchCounts }).Equals(openedWith))
                {
                    await ApplyPreferencesAsync();
                    return;
                }
                _settings.Preview(rollbackRuntime);
                try { await ApplyPreferencesAsync(); }
                finally { _settings.Preview(persisted); }
            }
            _settingsWindow = new SettingsWindow(_settings, (_library?.Snapshot.Games ?? []).Select(Preferences.ApplyMetadata).ToArray(), _host?.Monitors ?? [], ApplyPreferencesAsync,
                _artworkConnection, _automaticArtwork, id => OpenArtwork(id), _library is null ? "Library not loaded." : null, artworkPage, UpdateAutomaticArtwork, previewStarted: true,
                rollbackApplied: RestoreRuntimeAsync,
                previewAnimation: (draft, direction) => _layoutMode != LayoutMode.Dock || _host?.IsSuspended == true
                    ? "The running Dock must be visible and unpaused to preview animations."
                    : _host is WindowsDesktopHost { IsAutoHidden: true } ? AutoHiddenPreviewMessage
                    : ActiveDockView()?.PreviewAnimation(draft, direction) ?? "No running Dock is available.",
                cancelAnimationPreview: () => ActiveDockView()?.CancelAnimationPreview(),
                previewIdleAnimation: draft => _layoutMode != LayoutMode.Dock || _host?.IsSuspended == true
                    ? "The running Dock must be visible and unpaused to preview idle animations."
                    : _host is WindowsDesktopHost { IsAutoHidden: true } ? AutoHiddenPreviewMessage
                    : ActiveDockView()?.PreviewIdleAnimation(draft) ?? "No running Dock is available.",
                previewHoverAnimation: (draft, play) => _layoutMode != LayoutMode.Dock || _host?.IsSuspended == true
                    ? "The running Dock must be visible and unpaused to preview hover animations."
                    : _host is WindowsDesktopHost { IsAutoHidden: true } ? AutoHiddenPreviewMessage
                    : ActiveDockView()?.PreviewHoverAnimation(draft, play) ?? "No running Dock is available.", library: _library,
                previewSound: _sounds.Preview, playtime: _playtime) { Owner = this };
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

    private const string AutoHiddenPreviewMessage =
        "Smart Auto-Hide is hiding the Dock behind an open window. Clear that space to preview animations.";

    private async Task ApplyPreferencesAsync()
    {
        if (_closing || _settings is null || _host is null || _library is null) return;
        _settingsStatus = _settings.Loaded.Warning;
        var newLayout = EffectiveLayout(Preferences.Layout, out var unsupportedLayout);
        if (unsupportedLayout) _settingsStatus = (_settingsStatus is null ? "" : _settingsStatus + " · ") + "Saved layout is unavailable. Showing Shelf.";
        var layoutChanged = newLayout != _layoutMode;
        if (layoutChanged) { CloseShelfFilterPanel(); CloseGameDetails(); }
        _layoutMode = newLayout;
        var settings = Preferences;
        var monitorChanged = _monitorDevice != settings.MonitorDevice;
        _monitorDevice = settings.MonitorDevice;
        var mode = settings.DesktopMode ? DesktopHostMode.Desktop : DesktopHostMode.Preview;
        var modeChanged = mode != _requestedHostMode;
        var shelfScaleChanged = newLayout == LayoutMode.Shelf && Shelf.ItemScale != settings.ShelfItemScale;

        EnsurePreviewContent();
        UpdateArtworkDecodeTarget();
        if (layoutChanged)
        {
            _host.StateChanged -= Host_StateChanged;
            _host.Dispose();
            _desktopShelf = null;
            if (_desktopDock?.TryGetTarget(out var retiringDock) == true)
                DisposeAuroraPresenter(retiringDock);
            _desktopDock = null;
            _host = CreateDesktopHost((Application.Current as App)?.SampleArtworkDirectory);
            _host.StateChanged += Host_StateChanged;
        }
        ApplySharedAppearanceToViews();

        var placementChanged = false;
        if (_host is WindowsDesktopHost host)
        {
            // Reference anchor modes include their own bottom clearance in the stage height
            // (Edge-Connected is flush; Floating carries the scaled 26-DIP gap). The legacy
            // saved bottom offset is preserved in preferences but not applied to placement.
            placementChanged = newLayout == LayoutMode.Dock
                ? host.DockHorizontalPosition != settings.DockHorizontalPosition || host.DockBottomSpace != settings.DockBottomSpace
                : host.HorizontalPosition != settings.HorizontalPosition || host.BottomOffset != settings.BottomOffset;
            host.HorizontalPosition = settings.HorizontalPosition;
            host.BottomOffset = settings.BottomOffset;
            host.DockHorizontalPosition = settings.DockHorizontalPosition;
            host.DockBottomSpace = settings.DockBottomSpace;
            host.SmartAutoHide = newLayout == LayoutMode.Dock && settings.DockSmartAutoHide;
        }
        else if (newLayout == LayoutMode.Dock)
        {
            placementChanged = Math.Abs(_dockHorizontalPosition - settings.DockHorizontalPosition) > 1e-9
                || Math.Abs(_dockBottomSpace - settings.DockBottomSpace) > 1e-9;
        }
        _dockHorizontalPosition = settings.DockHorizontalPosition;
        _dockBottomSpace = settings.DockBottomSpace;

        if (newLayout == LayoutMode.Dock)
        {
            if (_previewDock is not null)
                placementChanged |= _previewDock.DockWidthPercent != settings.DockWidthPercent || _previewDock.DockHeight != settings.DockHeight;
            if (_desktopDock?.TryGetTarget(out var sizedDock) == true)
                placementChanged |= sizedDock.DockWidthPercent != settings.DockWidthPercent || sizedDock.DockHeight != settings.DockHeight;
            if (_previewDock is not null) ApplyDockAppearance(_previewDock, settings);
            if (_desktopDock?.TryGetTarget(out var dock) == true) ApplyDockAppearance(dock, settings);
            _runningService?.SetLibrary(_games);
            ApplyRunningStateToDocks();
        }
        else
        {
            Shelf.ItemScale = settings.ShelfItemScale;
            if (_desktopShelf?.TryGetTarget(out var shelf) == true) shelf.ItemScale = settings.ShelfItemScale;
        }

        UpdateAutomaticArtwork();
        if (_library.UsesInstalledLibrary != settings.InstalledLibrary) await _library.RefreshAsync(settings.InstalledLibrary);
        else
        {
            var projected = settings.Project(_library.Snapshot.Games);
            if (!_games.SequenceEqual(projected)) ReprojectGames(projected);
            else
            {
                if (_shelfFavoritesOnly && !_displayedFavorites.SequenceEqual(settings.BoardWidgets.FavoriteIds))
                    RefreshShelfFilter();
                Library_StateChanged(this, EventArgs.Empty);
            }
        }

        // Retry when the actual host mode differs from the applied mode (e.g. Preview
        // after a failed attach), but not while an attach is already in flight. A
        // healthy host whose actual mode matches an appearance-only edit stays attached.
        var modeRetry = !_host.IsAttaching && _host.Mode != mode;
        if (layoutChanged || modeChanged || monitorChanged || modeRetry)
        {
            await ChangeModeAsync(mode);
        }
        else if (placementChanged || shelfScaleChanged)
        {
            if (_host is WindowsDesktopHost desktopHost && _host.Mode == DesktopHostMode.Desktop)
                desktopHost.Reposition();
            else if (newLayout == LayoutMode.Dock) PlaceDockPreviewWindow();
            else PlaceShelfPreviewWindow();
        }
        _runningService?.SetActive(_layoutMode == LayoutMode.Dock && !_closing && _host?.IsSuspended != true);
        QueueUsageReprojection();
    }

    private static void ApplyDockAppearance(DockView view, UserSettings settings)
    {
        // Reference modes drive the live Liquid Dock appearance. Persisted legacy style,
        // background, tray-shadow and bottom-offset values stay untouched in storage and
        // are still forwarded for compatibility, but no longer control the rendered dock.
        view.DockWidthPercent = settings.DockWidthPercent;
        view.DockHeight = settings.DockHeight;
        view.DockCornerRadius = settings.DockCornerRadius;
        view.AnchorMode = settings.DockAnchorMode;
        view.HorizontalPosition = settings.DockHorizontalPosition;
        view.TrayStyle = settings.DockStyle;
        view.BackgroundSpec = DockBackgroundSpec.From(settings);
        view.ShadowEnabled = settings.DockShadow;
        view.ShadowOpacity = settings.DockShadowOpacity;
        view.LaunchAnimation = DockLaunchAnimationSpec.From(settings);
        // Appearance/disappearance kind (null disappearance = Match Appearance), speed,
        // intensity, idle animation and reduced-motion policy apply to the live Dock immediately.
        view.VisibilityAnimation = DockVisibilityAnimationSpec.From(settings);
        view.IdleAnimation = settings.DockIdleAnimation;
        view.HoverStyle = LiquidDockHoverStyle.From(settings);
        view.CommitAnimationPreviewBaseline();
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

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null) return;
        if (ManualGamePicker.Pick(this) is not { } path) return;
        AddButton.IsEnabled = false;
        try { await _library.AddExecutableAsync(path); await SaveRuntimePreferencesAsync(library: true); }
        catch (Exception exception) when (ManualGamePicker.IsAddFailure(exception))
        {
            if (!_closing) ManualGamePicker.ShowFailure(this);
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
        if (_layoutMode == LayoutMode.Dock)
        {
            if (e.Key == Key.Escape)
            {
                // Escape dismisses the Dock's menu/transient presentation first; it never quits.
                e.Handled = true;
                if (!e.IsRepeat) ActiveDockView()?.TryDismiss();
                return;
            }
        }

        if (e.Key == Key.Escape) Close();
    }

    private DockView? ActiveDockView() => _host?.Mode == DesktopHostMode.Desktop
        ? (_desktopDock?.TryGetTarget(out var dock) == true ? dock : null)
        : _previewDock;

    private void View_GameHighlighted(object? sender, EventArgs e) => _sounds.Play(SoundCue.Hover);

    private void View_ActionsOpened(object? sender, EventArgs e) => _sounds.Play(SoundCue.MenuOpen);

    private void View_ActionsClosed(object? sender, EventArgs e)
    {
        if (!_closing) _sounds.Play(SoundCue.MenuClose);
        QueueUsageReprojection();
    }

    private async void Shelf_CaseInvoked(object? sender, GameEntry game) => await LaunchGameAsync(game);

    private async void Dock_GameLaunchRequested(object? sender, GameEntry game) => await LaunchGameAsync(game);

    private async Task LaunchGameAsync(GameEntry game)
    {
        // Shown games are launchable while the first load finishes; the launcher looks each one up afresh.
        if (_launcher is null || _library is { IsRefreshing: true, IsShowingPartial: false }) return;
        var current = _games.FirstOrDefault(entry => entry.Id == game.Id);
        if (current is null || _inFlightLaunches.ContainsKey(current.Id)) return;
        CloseGameDetails();
        // Confirmed running game: focus its validated window instead of dispatching again.
        if (!current.IsDemo && _runningService?.TryActivateConfirmed(current.Id) == true)
        {
            _launchStatus = $"{current.Title}: focused running window";
            UpdateStatus();
            return;
        }
        var attempt = new LaunchAttempt
        {
            Cts = CancellationTokenSource.CreateLinkedTokenSource(_launchLifetime.Token),
            Watchdog = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(LaunchWatchdogSeconds)
            }
        };
        attempt.Watchdog.Tick += (_, _) => OnLaunchWatchdog(current, attempt);
        _inFlightLaunches[current.Id] = attempt;
        var accepted = false;
        var completed = false;
        try
        {
            attempt.Watchdog.Start();
            _launchStatus = current.IsDemo ? "Visual demo"
                : _inFlightLaunches.Count > 1 ? $"{current.Title}: Checking local launch target…"
                : "Checking local launch target…";
            ShowLaunchFeedback(current.Id, current.IsDemo ? CaseLaunchState.Demo : CaseLaunchState.Launching);
            _sounds.Play(SoundCue.Launch);
            UpdateStatus();
            // Paint the selected case before a fast validation/dispatch can finish.
            await Dispatcher.Yield(DispatcherPriority.Render);
            // Snapshot the fullscreen baseline only now, immediately before dispatch, so the
            // enumeration cannot delay game launch. Windows already fullscreen here are
            // excluded; a windowed window that later goes fullscreen still counts as new.
            var windowBaseline = !current.IsDemo && ActiveDockView()?.LaunchAnimation.IsAurora == true
                ? GameWindowWatcher.CaptureWindowBaseline() : null;
            var result = await _launcher.LaunchAsync(current, attempt.Cts.Token);
            if (attempt.TimedOut)
            {
                // Stale: the watchdog already detached this attempt, reported Failed and
                // showed the timeout dialog. A late result (even Accepted, if the launcher
                // ignored cancellation) must not overwrite a newer attempt's state/feedback.
                completed = true;
                return;
            }
            if (_launchLifetime.IsCancellationRequested) return;
            if (result.Outcome == LaunchOutcome.Accepted)
            {
                _runningService?.ObserveLaunch(current, result.ProcessEvidence);
                _ = _runningService?.RefreshAsync();
            }
            ShowLaunchFeedback(current.Id, result.Outcome switch
            {
                LaunchOutcome.Accepted => CaseLaunchState.Requested,
                LaunchOutcome.PreviewOnly => CaseLaunchState.Demo,
                LaunchOutcome.Cancelled => CaseLaunchState.Cancelled,
                LaunchOutcome.Suppressed => CaseLaunchState.Suppressed,
                _ => CaseLaunchState.Failed
            });
            completed = true;
            accepted = result.Outcome == LaunchOutcome.Accepted;
            if (accepted && windowBaseline is not null && IsAuroraLaunchActiveInViews(current.Id))
                StartAuroraWindowWatcher(current.Id, windowBaseline);
            _launchStatus = _inFlightLaunches.Count > 1 ? $"{current.Title}: {result.Message}" : result.Message;
            UpdateStatus();
            if (accepted && !current.IsDemo && _settings is not null)
            {
                try
                {
                    await _settings.RecordLaunchAsync(current.Id);
                    if (Preferences.UsageSortingEnabled) RequestUsageReprojection();
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                { _launchStatus = result.Message + " Usage could not be saved."; }
            }
            if (result.IsError || result.Outcome == LaunchOutcome.PreviewOnly)
                FluentDialog.Show(this, result.Message, result.IsError ? "Could not launch game" : "Game Shelf");
        }
        catch (OperationCanceledException) when (attempt.Cts.IsCancellationRequested)
        {
            // Timed-out attempts were already reported by the watchdog; lifetime
            // cancellation (window close) needs no dialog either. Watchdog/finally own cleanup.
            completed = attempt.TimedOut;
        }
        finally
        {
            attempt.Watchdog.Stop();
            if (ReferenceEquals(_inFlightLaunches.GetValueOrDefault(current.Id), attempt))
                _inFlightLaunches.Remove(current.Id);
            try { attempt.Cts.Dispose(); } catch (ObjectDisposedException) { }
            if (!accepted && !attempt.TimedOut) CancelAuroraWatcher(current.Id);
            if (!completed && !attempt.TimedOut) ShowLaunchFeedback(current.Id, CaseLaunchState.None);
            QueueUsageReprojection();
        }
    }

    /// <summary>The Windows permission prompt waits for the user, so it must not count as a hung launch.</summary>
    private void OnElevationPrompting(string gameId)
    {
        if (_closing || !_inFlightLaunches.TryGetValue(gameId, out var attempt)) return;
        attempt.Watchdog.Stop();
        _launchStatus = "Waiting for the Windows permission prompt…";
        UpdateStatus();
    }

    private void OnLaunchWatchdog(GameEntry game, LaunchAttempt attempt)
    {
        attempt.Watchdog.Stop();
        if (!ReferenceEquals(_inFlightLaunches.GetValueOrDefault(game.Id), attempt)) return;
        attempt.TimedOut = true;
        // Detach immediately (still on the UI dispatcher) so the game can be relaunched and
        // global _launching guards unblock even if the launcher call hangs ignoring
        // cancellation. Its late completion is stale: LaunchGameAsync sees TimedOut, the
        // ReferenceEquals guard above protects any newer attempt, and finally disposes the CTS.
        _inFlightLaunches.Remove(game.Id);
        try { attempt.Cts.Cancel(); } catch (ObjectDisposedException) { }
        CancelAuroraWatcher(game.Id);
        QueueUsageReprojection();
        if (_closing) return;
        ShowLaunchFeedback(game.Id, CaseLaunchState.Failed);
        var message = $"Launch timed out after {LaunchWatchdogSeconds} seconds: {game.Title}. Try the platform launcher or selected executable directly.";
        _launchStatus = message;
        UpdateStatus();
        FluentDialog.Show(this, message, "Could not launch game");
    }

    private void CancelAllLaunchAttempts()
    {
        foreach (var attempt in _inFlightLaunches.Values)
        {
            attempt.Watchdog.Stop();
            try { attempt.Cts.Cancel(); } catch (ObjectDisposedException) { }
        }
        CancelAllAuroraWatchers();
    }

    private bool IsAuroraLaunchActiveInViews(string gameId) =>
        (_previewDock?.IsAuroraLaunchActive(gameId) ?? false)
        || (_desktopDock?.TryGetTarget(out var dock) == true && dock.IsAuroraLaunchActive(gameId));

    private bool CompleteAuroraInViews(string gameId)
    {
        var completed = false;
        if (_previewDock?.IsAuroraLaunchActive(gameId) == true)
            completed |= _previewDock.CompleteAuroraLaunch(gameId);
        if (_desktopDock?.TryGetTarget(out var dock) == true && dock.IsAuroraLaunchActive(gameId))
            completed |= dock.CompleteAuroraLaunch(gameId);
        return completed;
    }

    private void CancelAuroraInViews(string gameId)
    {
        if (_previewDock?.IsAuroraLaunchActive(gameId) == true) _previewDock.CancelAuroraLaunch(gameId);
        if (_desktopDock?.TryGetTarget(out var dock) == true && dock.IsAuroraLaunchActive(gameId))
            dock.CancelAuroraLaunch(gameId);
    }

    private void StartAuroraWindowWatcher(string gameId, IReadOnlyDictionary<nint, GameWindowFingerprint> baseline)
    {
        CancelAuroraWatcher(gameId);
        var watcher = new GameWindowWatcher(baseline, AuroraLaunchMath.MaximumWindowWait,
            () =>
            {
                CancelAuroraWatcher(gameId);
                CompleteAuroraInViews(gameId);
            },
            () =>
            {
                CancelAuroraWatcher(gameId);
                CancelAuroraInViews(gameId);
            });
        _auroraWatchers[gameId] = watcher;
        watcher.Start();
    }

    private void CancelAuroraWatcher(string gameId)
    {
        if (!_auroraWatchers.Remove(gameId, out var watcher)) return;
        watcher.Dispose();
        QueueUsageReprojection();
    }

    private void CancelAllAuroraWatchers()
    {
        foreach (var watcher in _auroraWatchers.Values) watcher.Dispose();
        _auroraWatchers.Clear();
        QueueUsageReprojection();
    }

    private AuroraOverlayPlacement ResolveAuroraPlacement(DockLaunchAnimationSpec spec)
    {
        var monitor = _host?.Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice)
            ?? _host?.Monitors.FirstOrDefault();
        var desktop = _host?.Mode == DesktopHostMode.Desktop;
        // Prefer the selected monitor's own DPI: the preview window may sit on a monitor with
        // a different scale. Fall back to the live desktop child, then the preview window.
        double? scale = monitor is not null ? DesktopNative.GetDpiScaleForPhysicalRect(monitor.Bounds) : null;
        if (scale is null && desktop && _host is WindowsDesktopHost desktopHost)
            scale = desktopHost.ActiveDpiScale;
        if (scale is null)
            scale = GetDpiScale(_previewDock ?? (DependencyObject)this)
                ?? (_host is WindowsDesktopHost previewHost ? previewHost.ActiveDpiScale : 1.0);
        var dpiScale = scale ?? 1;
        if (!double.IsFinite(dpiScale) || dpiScale <= 0) dpiScale = 1;
        Rect bounds, workArea;
        if (monitor is not null)
        {
            bounds = monitor.Bounds;
            workArea = monitor.WorkArea;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            bounds = workArea = new Rect(wa.Left * dpiScale, wa.Top * dpiScale, wa.Width * dpiScale, wa.Height * dpiScale);
        }
        var horizontal = _host is WindowsDesktopHost host ? host.DockHorizontalPosition : Preferences.DockHorizontalPosition;
        AuroraOverlayPlacement Place(double bottom) => AuroraGlowPlacement.Calculate(
            bounds.Left, bounds.Top, bounds.Right, bounds.Bottom,
            workArea.Left, workArea.Top, workArea.Right, bottom,
            dpiScale, spec.AuroraGlowHeight, horizontal);
        var placement = Place(workArea.Bottom);
        var space = _host is WindowsDesktopHost spaceHost ? spaceHost.DockBottomSpace : Preferences.DockBottomSpace;
        // A glow along the bottom rises with the Dock; one beside a side or top taskbar stays there.
        return space > 0 && placement.Edge == AuroraGlowEdge.Bottom
            ? Place(ShelfPlacement.DockBottom(workArea, spec.AuroraGlowHeight * dpiScale, space, dpiScale)) : placement;
    }

    private void AttachAuroraPresenter(DockView view)
    {
        // Re-attaching the same view replaces (and disposes) its previous presenter.
        DisposeAuroraPresenter(view);
        var presenter = new AuroraOverlayPresenter(ResolveAuroraPlacement);
        _auroraPresenters[view] = presenter;
        view.AuroraPresenter = presenter;
        // Unload owns disposal, not just cancellation, so rebuilt/retired views and their
        // presenters do not leak in the dictionary. Disposal cancels active sessions first.
        view.Unloaded += (_, _) => DisposeAuroraPresenter(view);
    }

    private void DisposeAuroraPresenter(DockView view)
    {
        if (_auroraPresenters.Remove(view, out var presenter)) presenter.Dispose();
    }

    private void DisposeAuroraPresenters()
    {
        foreach (var presenter in _auroraPresenters.Values) presenter.Dispose();
        _auroraPresenters.Clear();
    }

    private void ShowLaunchFeedback(string gameId, CaseLaunchState state)
    {
        if (_closing) return;
        if (state == CaseLaunchState.Failed) _sounds.Play(SoundCue.Error);
        Shelf.ShowLaunchFeedback(gameId, state);
        if (_host?.Mode == DesktopHostMode.Desktop && _desktopShelf?.TryGetTarget(out var desktopShelf) == true && desktopShelf.IsLoaded)
            desktopShelf.ShowLaunchFeedback(gameId, state);
        if (_previewDock is not null) _previewDock.ShowLaunchFeedback(gameId, state);
        if (_host?.Mode == DesktopHostMode.Desktop && _desktopDock?.TryGetTarget(out var desktopDock) == true && desktopDock.IsLoaded)
            desktopDock.ShowLaunchFeedback(gameId, state);
    }

    private void OpenArtwork(string? gameId = null, ArtworkFace face = ArtworkFace.Cover)
    {
        var allGames = (_library?.Snapshot.Games ?? _games).Select(Preferences.ApplyMetadata).ToArray();
        if (allGames.Length == 0 || _artworkWindow is not null || _metadataWindow is not null) return;
        CloseShelfFilterPanel();
        _artworkWindow = new ArtworkWindow(allGames, _artworkCache, _artworkConnection, gameId, face) { Owner = (Window?)_settingsWindow ?? this };
        _artworkWindow.SetTitleFont(Preferences.TitleFontFamily, Preferences.TitleSizePercent);
        _artworkWindow.ArtworkChanged += Artwork_Changed;
        var settingsRequested = false;
        _artworkWindow.SettingsRequested += (_, _) => { settingsRequested = true; _artworkWindow.Close(); };
        try { _artworkWindow.ShowDialog(); }
        finally { _artworkWindow = null; }
        if (settingsRequested)
        {
            if (_settingsWindow is not null) _settingsWindow.ShowCategory(SettingsCategory.Artwork);
            else OpenSettings(true);
        }
    }

    private async void Shelf_GameActionRequested(object? sender, GameActionRequest request)
    {
        if (_closing || _savingGame || _launching || _library is not { IsRefreshing: false }
            || _metadataWindow is not null || _historyWindow is not null || _settingsWindow is not null || _artworkWindow is not null) return;
        var original = _library.Snapshot.Games.FirstOrDefault(game => game.Id == request.Game.Id);
        if (original is null) return;
        if (request.Action == GameAction.Details)
        {
            if (sender is IGameDetailsSource source) ShowGameDetails(source, original);
            return;
        }
        CloseGameDetails();
        if (request.Action == GameAction.Artwork)
        {
            OpenArtwork(original.Id, _layoutMode == LayoutMode.Dock ? ArtworkFace.Hero : ArtworkFace.Cover);
            return;
        }
        if (request.Action == GameAction.History)
        {
            if (_playtime is null || original.IsDemo && !_playtime.IsSample) return;
            CloseShelfFilterPanel();
            _historyWindow = new PlayHistoryWindow(_playtime, Preferences.ApplyMetadata(original));
            if (IsVisible) _historyWindow.Owner = this;
            else _historyWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try { _historyWindow.ShowDialog(); }
            finally { _historyWindow = null; }
            return;
        }
        if (request.Action == GameAction.OpenFolder)
        {
            await OpenInstallFolderAsync(original);
            return;
        }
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
            if (Preferences.UsageSortingEnabled) return;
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
        var debounce = new DispatcherTimer(DispatcherPriority.Input, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(120)
        };
        void Apply()
        {
            debounce.Stop();
            if (syncing) return;
            syncing = true;
            try { SetShelfFilter(query.Text, (LibraryProviderFilter)(source.SelectedItem ?? LibraryProviderFilter.All), favorite.IsChecked == true); }
            finally { syncing = false; }
        }
        debounce.Tick += (_, _) => Apply();
        query.TextChanged += (_, _) =>
        {
            if (syncing) return;
            debounce.Stop();
            debounce.Start();
        };
        query.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Apply(); }
        };
        source.SelectionChanged += (_, _) => Apply();
        favorite.Checked += (_, _) => Apply();
        favorite.Unchecked += (_, _) => Apply();
        var clear = new Button { Content = "Clear filters", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        clear.Click += (_, _) => { debounce.Stop(); ClearShelfFilters(); };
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
        panel.Closed += (_, _) => { debounce.Stop(); ShelfFilterChanged -= Sync; _filterPanel = null; };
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

    private void ReprojectGames() => ReprojectGames(null);

    private void ReprojectGames(IReadOnlyList<GameEntry>? preprojected)
    {
        _displayedSnapshot = null;
        Library_StateChanged(preprojected);
    }

    /// <summary>
    /// A launch changes usage order, and a slow source can add games, but rebuilding the views would cut off a
    /// launch animation, its Aurora watcher or an open action menu. The rebuild waits until the views are idle;
    /// whatever ends that activity calls <see cref="QueueUsageReprojection"/>.
    /// </summary>
    private void RequestUsageReprojection()
    {
        _usageReprojectionPending = true;
        QueueUsageReprojection();
    }

    private void QueueUsageReprojection()
    {
        if (!_usageReprojectionPending || _usageReprojectionQueued || _closing) return;
        _usageReprojectionQueued = true;
        // Posted: callers are often still inside the view's own completion callback.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, RunPendingUsageReprojection);
    }

    private void RunPendingUsageReprojection()
    {
        _usageReprojectionQueued = false;
        if (!_usageReprojectionPending || _closing || _library is null
            || _library is { IsRefreshing: true, IsShowingPartial: false } || IsViewBusy()) return;
        _usageReprojectionPending = false;
        var projected = Preferences.Project(_library.Snapshot.Games);
        if (!_games.SequenceEqual(projected)) ReprojectGames(projected);
    }

    private bool IsViewBusy()
    {
        static bool Busy(DockView view) => view.IsActionsOpen || view.IsLaunchPresentationActive || view.FeedbackTimerCount > 0;
        return _launching || _spotlight is not null || _auroraWatchers.Count > 0 || Shelf.HasLaunchFeedback || Shelf.IsActionsOpen
            || (_desktopShelf?.TryGetTarget(out var shelf) == true && (shelf.HasLaunchFeedback || shelf.IsActionsOpen))
            || (_previewDock is not null && Busy(_previewDock))
            || (_desktopDock?.TryGetTarget(out var dock) == true && dock.IsLoaded && Busy(dock));
    }

    /// <summary>Decodes artwork no larger than the layout can draw it on the densest, widest monitor.</summary>
    private void UpdateArtworkDecodeTarget()
    {
        var monitors = _host?.Monitors is { Count: > 0 } known ? known : DesktopNative.GetMonitors();
        double dpi = 0, width = 0;
        foreach (var monitor in monitors)
        {
            // An unknown scale stays NaN through Math.Max, which means a full-size decode.
            var scale = DesktopNative.GetDpiScaleForPhysicalRect(monitor.Bounds) ?? double.NaN;
            dpi = Math.Max(dpi, scale);
            width = Math.Max(width, monitor.WorkArea.Width / scale);
        }
        _artworkRefresh.SetDecodeTarget(ArtworkDecodeSizing.For(_layoutMode, Preferences, dpi, width, _games.Count));
    }

    private void Artwork_Changed(object? sender, ArtworkChangedEventArgs e)
    {
        if (_closing) return;
        _artworkRefresh.Invalidate(e.GameId);
        // The queue reports its own saves; only a change made elsewhere leaves its result out of date.
        if (!ReferenceEquals(sender, _automaticArtwork)) _ = _automaticArtwork.RefreshAsync(e.GameId);
    }

    private void ApplyArtwork(IReadOnlyDictionary<string, CachedGameArtwork> changes)
    {
        if (_closing) return;
        if (!_previewShelfStale && _layoutMode == LayoutMode.Shelf) Shelf.UpdateArtwork(changes);
        if (_desktopShelf?.TryGetTarget(out var desktopShelf) == true) desktopShelf.UpdateArtwork(changes);
        if (_previewDock is not null) _previewDock.UpdateArtwork(changes);
        if (_desktopDock?.TryGetTarget(out var desktopDock) == true) desktopDock.UpdateArtwork(changes);
        UpdateStatus();
    }

    private DockView CreatePreviewDock()
    {
        var workArea = GetPreviewWorkArea();
        var view = new DockView
        {
            CanEditGames = _settings?.Loaded.CanSave == true,
            CanReorderGames = !Preferences.UsageSortingEnabled,
            DockWidthPercent = Preferences.DockWidthPercent,
            DockHeight = Preferences.DockHeight,
            DockCornerRadius = Preferences.DockCornerRadius,
            AnchorMode = Preferences.DockAnchorMode,
            HorizontalPosition = Preferences.DockHorizontalPosition,
            TrayStyle = Preferences.DockStyle,
            BackgroundSpec = DockBackgroundSpec.From(Preferences),
            ShadowEnabled = Preferences.DockShadow,
            ShadowOpacity = Preferences.DockShadowOpacity,
            LaunchAnimation = GameShelf.App.Presentation.LaunchAnimations.DockLaunchAnimationSpec.From(Preferences),
            VisibilityAnimation = DockVisibilityAnimationSpec.From(Preferences),
            IdleAnimation = Preferences.DockIdleAnimation,
            HoverStyle = LiquidDockHoverStyle.From(Preferences),
            AvailableWidth = workArea.Width
        };
        ConfigureDockView(view);
        view.ApplyAmbientLightingSettings(Preferences);
        view.SetTitleFont(Preferences.TitleFontFamily, Preferences.TitleSizePercent);
        view.SetRunningGames(_runningService?.RunningIds);
        AttachAuroraPresenter(view);
        view.PreferredSizeChanged += (_, _) =>
        {
            if (ReferenceEquals(view, _previewDock) && !_closing) PlaceDockPreviewWindow();
        };
        return view;
    }

    private void ApplyRunningStateToDocks()
    {
        var running = _runningService?.RunningIds;
        _previewDock?.SetRunningGames(running);
        if (_desktopDock?.TryGetTarget(out var desktopDock) == true)
            desktopDock.SetRunningGames(running);
    }

    private void ConfigureDockView(DockView view)
    {
        view.PopulateAppActions = PopulateAppActions;
        view.GameLaunchRequested += Dock_GameLaunchRequested;
        view.GameHighlighted += View_GameHighlighted;
        view.GameActionRequested += Shelf_GameActionRequested;
        view.MenuRequested += Dock_MenuRequested;
        view.SettingsRequested += Dock_SettingsRequested;
        view.KeyDown += Window_KeyDown;
        // Raised when feedback expires and when launch animations or Aurora end.
        view.InteractiveBoundsInvalidated += (_, _) => QueueUsageReprojection();
        view.ActionsOpened += View_ActionsOpened;
        view.ActionsClosed += View_ActionsClosed;
    }

    private IDesktopHost CreateDesktopHost(string? artworkDirectory)
    {
        if (_layoutMode == LayoutMode.Dock)
        {
            var host = new WindowsDesktopHost(() =>
            {
                var view = new DockView
                {
                    CanEditGames = _settings?.Loaded.CanSave == true,
            CanReorderGames = !Preferences.UsageSortingEnabled,
                    DockWidthPercent = Preferences.DockWidthPercent,
                    DockHeight = Preferences.DockHeight,
                    DockCornerRadius = Preferences.DockCornerRadius,
                    AnchorMode = Preferences.DockAnchorMode,
                    HorizontalPosition = Preferences.DockHorizontalPosition,
                    TrayStyle = Preferences.DockStyle,
                    BackgroundSpec = DockBackgroundSpec.From(Preferences),
                    ShadowEnabled = Preferences.DockShadow,
                    ShadowOpacity = Preferences.DockShadowOpacity,
                    LaunchAnimation = GameShelf.App.Presentation.LaunchAnimations.DockLaunchAnimationSpec.From(Preferences),
                    VisibilityAnimation = DockVisibilityAnimationSpec.From(Preferences),
                    IdleAnimation = Preferences.DockIdleAnimation,
                    HoverStyle = LiquidDockHoverStyle.From(Preferences)
                };
                var built = _games;
                view.SetGames(built, artworkDirectory, _cachedArtwork);
                // Library changes only reach a loaded desktop Dock, so catch up on one made before that.
                view.Loaded += (_, _) =>
                {
                    if (ReferenceEquals(built, _games)) return;
                    built = _games;
                    view.SetGames(built, artworkDirectory, _cachedArtwork);
                    view.SetRunningGames(_runningService?.RunningIds);
                };
                ConfigureDockView(view);
                view.ApplyAmbientLightingSettings(Preferences);
                view.SetTitleFont(Preferences.TitleFontFamily, Preferences.TitleSizePercent);
                view.SetRunningGames(_runningService?.RunningIds);
                AttachAuroraPresenter(view);
                if (_desktopDock?.TryGetTarget(out var previousDock) == true && !ReferenceEquals(previousDock, view))
                    DisposeAuroraPresenter(previousDock);
                _desktopDock = new(view);
                return view;
            })
            {
                DockHorizontalPosition = Preferences.DockHorizontalPosition, DockBottomSpace = Preferences.DockBottomSpace,
                SmartAutoHide = Preferences.DockSmartAutoHide
            };
            host.AutoHiddenChanged += (_, _) => _sounds.Play(host.IsAutoHidden ? SoundCue.DockHide : SoundCue.DockShow);
            return host;
        }

        var shelfHost = new WindowsDesktopHost(() =>
        {
            var view = new ShelfView { CanReorderGames = !Preferences.UsageSortingEnabled, CanEditGames = _settings?.Loaded.CanSave == true, ItemScale = Preferences.ShelfItemScale };
            view.ApplyAmbientLightingSettings(Preferences);
            view.SetTitleFont(Preferences.TitleFontFamily, Preferences.TitleSizePercent);
            view.ClearFiltersRequested += (_, _) => ClearShelfFilters();
            view.LaunchFeedbackEnded += (_, _) => QueueUsageReprojection();
            view.ActionsOpened += View_ActionsOpened;
            view.ActionsClosed += View_ActionsClosed;
            ApplyShelfFilter(view, CalculateShelfFilter(), artworkDirectory);
            view.CaseInvoked += Shelf_CaseInvoked;
            view.GameHighlighted += View_GameHighlighted;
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
        if (_layoutMode == LayoutMode.Dock)
        {
            if (_previewDock is null)
            {
                _previewDock = CreatePreviewDock();
                _previewDock.SetGames(_games, (Application.Current as App)?.SampleArtworkDirectory, _cachedArtwork);
            }
            if (!Root.Children.Contains(_previewDock)) Root.Children.Add(_previewDock);
            if (Root.Children.Contains(Shelf))
            {
                Root.Children.Remove(Shelf);
                // A detached Shelf would keep its covers alive and miss artwork changes.
                Shelf.ReleaseGames();
                _previewShelfStale = true;
            }
        }

        else
        {
            RetirePreviewDock();
            if (!Root.Children.Contains(Shelf)) Root.Children.Add(Shelf);
        }
    }

    private void RetirePreviewDock()
    {
        if (_previewDock is null) return;
        DisposeAuroraPresenter(_previewDock);
        _previewDock.SetSuspended(true);
        if (Root.Children.Contains(_previewDock)) Root.Children.Remove(_previewDock);
        _previewDock = null;
    }

    private static LayoutMode EffectiveLayout(LayoutMode requested, out bool unsupported)
    {
        unsupported = requested is not LayoutMode.Shelf and not LayoutMode.Dock;
        return requested switch
        {
            LayoutMode.Dock => LayoutMode.Dock,
            _ => LayoutMode.Shelf
        };
    }

    private void Dock_MenuRequested(object? sender, EventArgs e) => ShowAppMenu(sender as FrameworkElement);

    private void Dock_SettingsRequested(object? sender, EventArgs e) => OpenSettings(artworkPage: false, showControls: false);

    private void ShowAppMenu(FrameworkElement? target)
    {
        if (_closing || target is null) return;
        var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, StaysOpen = false };
        var status = $"{_host?.Status ?? "Preview mode"} · {_launchStatus ?? _library?.Status ?? "Demo data"}";
        if (_settingsStatus is not null) status += " · " + _settingsStatus;
        menu.Items.Add(new MenuItem { Header = status, IsEnabled = false });
        if (_library is { IsRefreshing: false } && _games.Count == 0)
            menu.Items.Add(new MenuItem { Header = "No games found. Add a local executable or open Settings.", IsEnabled = false });
        menu.Items.Add(new Separator());
        PopulateAppActions(menu);
        menu.Opened += (_, _) => _sounds.Play(SoundCue.MenuOpen);
        menu.Closed += (_, _) => { if (!_closing) _sounds.Play(SoundCue.MenuClose); };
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
