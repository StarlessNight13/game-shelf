using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Interop;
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
    private LibraryController? _library;
    private GameLibrarySnapshot? _displayedSnapshot;
    private GameLibrarySnapshot? _artworkSnapshot;
    private WeakReference<ShelfView>? _desktopShelf;
    private IDesktopHost? _host;
    private string? _monitorDevice;
    private readonly ArtworkConnection _artworkConnection;
    private readonly AutomaticArtworkQueue _automaticArtwork;
    private readonly ArtworkCache _artworkCache = new((Application.Current as App)?.ArtworkCacheDirectory ?? ArtworkCache.DefaultRoot);
    private readonly WindowsArtworkKeyStore _artworkKeys = new(WindowsArtworkKeyStore.TargetForDataDirectory((Application.Current as App)?.DataDirectory));
    private readonly HttpClient _artworkHttp = SteamGridDbClient.CreateHttpClient();
    private IReadOnlyDictionary<string, CachedGameArtwork> _cachedArtwork = new Dictionary<string, CachedGameArtwork>();
    private CancellationTokenSource? _artworkLoad;
    private ArtworkWindow? _artworkWindow;
    private IGameLauncher? _launcher;
    private readonly CancellationTokenSource _launchLifetime = new();
    private bool _launching;
    private string? _launchStatus;
    private readonly SettingsSession? _settings = (Application.Current as App)?.Settings;
    private TrayController? _tray;
    private SettingsWindow? _settingsWindow;
    private MetadataWindow? _metadataWindow;
    private bool _savingGame;
    private HwndSource? _windowSource;
    private bool _initializing = true, _closing, _started;
    private string? _settingsStatus;
    private readonly ShelfDragController _drag;
    private UserSettings Preferences => _settings?.Current ?? new();

    public MainWindow()
    {
        InitializeComponent();
        Shelf.ItemScale = Preferences.ShelfItemScale;
        Width = 1040 * Shelf.ItemScale;
        Height = Shelf.Height + 8;
        _artworkConnection = new(_artworkKeys, new SteamGridDbClient(_artworkHttp, _artworkKeys.Read));
        _automaticArtwork = new(_artworkCache, _artworkConnection);
        _artworkConnection.Changed += (_, _) => _automaticArtwork.SetEnabled(Preferences.AutomaticArtwork && _artworkConnection.CanRequest);
        _automaticArtwork.ArtworkChanged += (_, _) => _ = ReloadArtworkAsync();
        _automaticArtwork.SetEnabled(Preferences.AutomaticArtwork && _artworkConnection.CanRequest);
        Root.Children.Remove(MenuContent);
        Root.Children.Remove(Menu);
        Menu.MenuContent = MenuContent;
        Shelf.Menu = Menu;
        _drag = new(WindowLabel, () => _host?.Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice)?.WorkArea)
        { IsEnabled = Preferences.EnableShelfDragging };
        Closed += (_, _) => _drag.Dispose();
        Loaded += MainWindow_Loaded;
        Closing += (_, e) => { if (_settingsWindow?.IsSaving == true || _metadataWindow?.IsSaving == true || _savingGame) e.Cancel = true; };
        Closed += (_, _) => { _closing = true; _launchLifetime.Cancel(); _settingsWindow?.Close(); _metadataWindow?.Close(); _artworkWindow?.Close(); _artworkLoad?.Cancel(); _automaticArtwork.Dispose(); _artworkConnection.Dispose(); _artworkHttp.Dispose(); _library?.Dispose(); _host?.Dispose(); _tray?.Dispose(); _windowSource?.RemoveHook(WindowMessage); };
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
                options?.SteamRoots, options?.EpicManifestDirectories, token), new WindowsLaunchExecutor());
            _library = new LibraryController(WindowsLibrarySources.Create(manual, options?.SteamRoots, options?.EpicManifestDirectories), manual);
            _library.Changed += Library_StateChanged;
            await _library.RefreshAsync(options?.StartWithInstalledGames == true);
            if (_closing) return;
            _host = new WindowsDesktopHost(() =>
            {
                var view = new ShelfView { CanEditGames = _settings?.Loaded.CanSave == true, ItemScale = Preferences.ShelfItemScale };
                view.SetGames(_games, artworkDirectory, _cachedArtwork);
                view.CaseInvoked += Shelf_CaseInvoked;
                view.GameActionRequested += Shelf_GameActionRequested;
                view.KeyDown += Window_KeyDown;
                MoveMenuTo(view);
                _desktopShelf = new(view);
                return view;
            }) { HorizontalPosition = Preferences.HorizontalPosition, BottomOffset = Preferences.BottomOffset };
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
        if (!desktop) MoveMenuTo(Shelf);
        var waitingForDesktop = _host.IsAttaching || (_initializing && (Application.Current as App)?.StartOnDesktop == true);
        if (!desktop && !waitingForDesktop && !IsVisible && !_closing) ShowControls();
        Shelf.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
        Shelf.ItemScale = Preferences.ShelfItemScale;
        Height = Shelf.Height + 8; // Preserve the case/menu shadow below the row.
        Title = desktop ? "Game Shelf - Desktop controls" : "Game Shelf - Preview";
        _automaticArtwork.SetSuspended(_host.IsSuspended || _host.IsAttaching || _initializing);
        UpdateStatus();
        UpdateEmptyState();
        _monitorDevice = _host.Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice)?.DeviceName ?? _host.Monitors.FirstOrDefault()?.DeviceName;
        if (desktop) { Hide(); return; }
        if (waitingForDesktop) return;
        // Keep the independent controller reachable, including after monitor removal.
        var handle = new WindowInteropHelper(this).Handle;
        DesktopNative.GetWindowRect(handle, out var currentRect);
        var monitor = _host.Monitors.FirstOrDefault(m => m.DeviceName == _monitorDevice)
            ?? _host.Monitors.FirstOrDefault(m => m.WorkArea.Contains(new Point(currentRect.Left, currentRect.Top)))
            ?? _host.Monitors.FirstOrDefault();
        if (monitor is not null)
        {
            var scale = DesktopNative.GetDpiForWindow(handle) / 96.0;
            var width = (int)Math.Min(1040 * Shelf.ItemScale * scale, monitor.WorkArea.Width);
            var height = (int)Math.Round(Height * scale);
            var placement = ShelfPlacement.Calculate(monitor.WorkArea, width, height, scale, Preferences.HorizontalPosition, Preferences.BottomOffset);
            var x = (int)Math.Round(placement.Left);
            var y = (int)Math.Round(placement.Top);
            DesktopNative.SetWindowPos(handle, 0, x, y, width, height, 0x0014); // NOACTIVATE | NOZORDER
        }
    }

    private async Task ChangeModeAsync(DesktopHostMode mode)
    {
        if (_host is null) return;
        await _host.SetModeAsync(mode, _monitorDevice);
    }

    private void MoveMenuTo(ShelfView destination)
    {
        if (ReferenceEquals(destination.Menu, Menu)) return;
        _drag.EndDrag();
        Menu.Dismiss();
        Menu.SetSuspended(false);
        Shelf.Menu = null;
        if (_desktopShelf?.TryGetTarget(out var previous) == true) previous.Menu = null;
        destination.Menu = Menu;
    }

    private void Library_StateChanged(object? sender, EventArgs e)
    {
        if (_library is null) return;
        Shelf.CanEditGames = _settings?.Loaded.CanSave == true && !_savingGame && !_library.IsRefreshing;
        if (_desktopShelf?.TryGetTarget(out var editableShelf) == true) editableShelf.CanEditGames = Shelf.CanEditGames;
        if (_library.IsRefreshing) _launchStatus = null;
        if (!ReferenceEquals(_displayedSnapshot, _library.Snapshot))
        {
            _displayedSnapshot = _library.Snapshot;
            _games = Preferences.Project(_library.Snapshot.Games);
            var artwork = (Application.Current as App)?.SampleArtworkDirectory;
            Shelf.SetGames(_games, artwork, _cachedArtwork);
            if (_desktopShelf?.TryGetTarget(out var desktopShelf) == true && desktopShelf.IsLoaded)
                desktopShelf.SetGames(_games, artwork, _cachedArtwork);
            _ = ReloadArtworkAsync();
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
            // Reveal only the Explorer child; do not activate/raise a normal owner or popup.
            Menu.SetHovered(true);
            return;
        }
        else { Show(); WindowState = WindowState.Normal; Activate(); }
        if (_settingsWindow is not null) _settingsWindow.Activate();
        if (_artworkWindow is not null) _artworkWindow.Activate();
        if (_metadataWindow is not null) _metadataWindow.Activate();
    }

    private void HideDesktopControls()
    {
        if (_host?.Mode == DesktopHostMode.Desktop && _tray?.IsAvailable == true
            && _settingsWindow is null && _artworkWindow is null && _metadataWindow is null && !_launching) { Menu.Dismiss(); Hide(); }
    }

    private async Task RefreshLibraryAsync()
    {
        if (!_closing && _settingsWindow is null && _artworkWindow is null && _metadataWindow is null && !_savingGame && _library is { IsRefreshing: false })
            await _library.RefreshAsync(_library.UsesInstalledLibrary);
    }

    private async Task ShowPreviewAsync()
    {
        if (_closing || _initializing) return;
        ShowControls();
        if (_settingsWindow is not null || _artworkWindow is not null || _metadataWindow is not null || _launching) return;
        await ChangeModeAsync(DesktopHostMode.Preview);
        await SaveRuntimePreferencesAsync(mode: true);
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();
    private void OpenSettings() => OpenSettings(false);
    private void OpenSettings(bool artworkPage)
    {
        ShowControls();
        if (_settings is null || _initializing || _settingsWindow is not null || _artworkWindow is not null || _metadataWindow is not null || _launching) return;
        _settingsWindow = new SettingsWindow(_settings, (_library?.Snapshot.Games ?? []).Select(Preferences.ApplyMetadata).ToArray(), _host?.Monitors ?? [], ApplyPreferencesAsync,
            _artworkConnection, _automaticArtwork, id => OpenArtwork(id), DescribeSources(), artworkPage) { Owner = this };
        try { _settingsWindow.ShowDialog(); }
        finally { _settingsWindow = null; }
    }

    private async Task ApplyPreferencesAsync()
    {
        if (_closing || _settings is null || _host is null || _library is null) return;
        _settingsStatus = _settings.Loaded.Warning;
        _drag.IsEnabled = Preferences.EnableShelfDragging;
        if (_host is WindowsDesktopHost host)
        { host.HorizontalPosition = Preferences.HorizontalPosition; host.BottomOffset = Preferences.BottomOffset; }
        _monitorDevice = _host.Monitors.FirstOrDefault(m => m.DeviceName == Preferences.MonitorDevice)?.DeviceName ?? _host.Monitors.FirstOrDefault()?.DeviceName;
        _automaticArtwork.SetEnabled(Preferences.AutomaticArtwork && _artworkConnection.CanRequest);
        _displayedSnapshot = null;
        if (_library.UsesInstalledLibrary != Preferences.InstalledLibrary) await _library.RefreshAsync(Preferences.InstalledLibrary);
        else Library_StateChanged(this, EventArgs.Empty);
        await ChangeModeAsync(Preferences.DesktopMode ? DesktopHostMode.Desktop : DesktopHostMode.Preview);
    }

    private async Task SaveRuntimePreferencesAsync(bool library = false, bool mode = false, bool monitor = false)
    {
        if (_initializing || _closing || _settings is null || !_settings.Loaded.CanSave) return;
        try
        {
            await _settings.SaveAsync(Preferences with
            {
                InstalledLibrary = library ? _library?.UsesInstalledLibrary == true : Preferences.InstalledLibrary,
                DesktopMode = mode ? _host?.Mode == DesktopHostMode.Desktop : Preferences.DesktopMode,
                MonitorDevice = monitor ? _monitorDevice : Preferences.MonitorDevice
            }, updateStartup: false);
            _settingsStatus = null;
        }
        catch (Exception exception) when (JsonSettingsStore.IsStorageError(exception) || exception is InvalidOperationException)
        { _settingsStatus = "Preferences could not be saved; previous settings retained"; }
        UpdateStatus();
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
        if (e.Key == Key.Escape) Close();
    }

    private async void Shelf_CaseInvoked(object? sender, GameEntry game)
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
        Shelf.ShowLaunchFeedback(gameId, state);
        if (_desktopShelf?.TryGetTarget(out var desktop) == true) desktop.ShowLaunchFeedback(gameId, state);
    }

    private void OpenArtwork(string? gameId = null)
    {
        var allGames = (_library?.Snapshot.Games ?? _games).Select(Preferences.ApplyMetadata).ToArray();
        if (allGames.Length == 0 || _artworkWindow is not null || _metadataWindow is not null) return;
        _artworkWindow = new ArtworkWindow(allGames, _artworkCache, _artworkConnection, gameId) { Owner = (Window?)_settingsWindow ?? this };
        _artworkWindow.ArtworkChanged += (_, _) => _ = ReloadArtworkAsync();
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
        if (request.Action == GameAction.EditMetadata)
        {
            _metadataWindow = new MetadataWindow(_settings, original, ReprojectGames) { Owner = this };
            try { _metadataWindow.ShowDialog(); }
            finally { _metadataWindow = null; }
            return;
        }
        var updated = Preferences;
        if (request.Action == GameAction.Remove)
            updated = updated with { HiddenGames = updated.HiddenGames.Append(original.Id).Distinct(StringComparer.Ordinal).ToArray() };
        else
        {
            var visible = _games.Select(game => game.Id).ToList();
            var index = visible.IndexOf(original.Id);
            var neighbor = index + (request.Action == GameAction.MoveLeft ? -1 : 1);
            if (index < 0 || neighbor < 0 || neighbor >= visible.Count) return;
            var order = updated.GameOrder.Concat(_library.Snapshot.Games.Select(game => game.Id)).Distinct(StringComparer.Ordinal).ToArray();
            var left = Array.IndexOf(order, original.Id);
            var right = Array.IndexOf(order, visible[neighbor]);
            (order[left], order[right]) = (order[right], order[left]);
            updated = updated with { GameOrder = order };
        }
        _savingGame = true;
        try
        {
            await _settings.SaveAsync(updated, updateStartup: false);
            _launchStatus = request.Action == GameAction.Remove ? "Removed from shelf. Restore it in Settings." : "Case order saved";
            ReprojectGames();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { FluentDialog.Show(this, "The change could not be saved. Previous choices were retained; check access to the settings folder.", "Could not update game"); }
        finally { _savingGame = false; Library_StateChanged(this, EventArgs.Empty); }
    }

    private void ReprojectGames()
    {
        _displayedSnapshot = null;
        Library_StateChanged(this, EventArgs.Empty);
    }

    private async Task ReloadArtworkAsync()
    {
        if (_closing) return;
        _artworkLoad?.Cancel();
        using var load = new CancellationTokenSource();
        _artworkLoad = load;
        var games = _games;
        try
        {
            var cached = new Dictionary<string, CachedGameArtwork>(StringComparer.Ordinal);
            foreach (var game in games) cached[game.Id] = await _artworkCache.LoadAsync(game.Id, load.Token);
            if (load.IsCancellationRequested || _closing || !ReferenceEquals(_games, games)) return;
            _cachedArtwork = cached;
            var samples = (Application.Current as App)?.SampleArtworkDirectory;
            Shelf.SetGames(games, samples, cached);
            if (_desktopShelf?.TryGetTarget(out var desktopShelf) == true && desktopShelf.IsLoaded)
                desktopShelf.SetGames(games, samples, cached);
            UpdateStatus();
            if (cached.Values.Any(value => value.HasError)) HostStatus.Text += " · Some cached artwork is unreadable; fallback shown";
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        finally { if (ReferenceEquals(_artworkLoad, load)) _artworkLoad = null; }
    }
}
