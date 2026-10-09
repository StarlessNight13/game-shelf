using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Interop;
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

namespace GameShelf.App;

public partial class MainWindow : Window
{
    private IReadOnlyList<GameEntry> _games = [];
    private LibraryController? _library;
    private GameLibrarySnapshot? _displayedSnapshot;
    private WeakReference<ShelfView>? _desktopShelf;
    private IDesktopHost? _host;
    private bool _updatingMonitors;
    private bool _updatingLibrary;
    private readonly ArtworkCache _artworkCache = new((Application.Current as App)?.ArtworkCacheDirectory ?? ArtworkCache.DefaultRoot);
    private readonly WindowsArtworkKeyStore _artworkKeys = new();
    private readonly HttpClient _artworkHttp = SteamGridDbClient.CreateHttpClient();
    private IReadOnlyDictionary<string, CachedGameArtwork> _cachedArtwork = new Dictionary<string, CachedGameArtwork>();
    private CancellationTokenSource? _artworkLoad;
    private ArtworkWindow? _artworkWindow;
    private IGameLauncher? _launcher;
    private readonly CancellationTokenSource _launchLifetime = new();
    private bool _launching;
    private string? _launchStatus;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => { _launchLifetime.Cancel(); _artworkWindow?.Close(); _artworkLoad?.Cancel(); _artworkHttp.Dispose(); _library?.Dispose(); _host?.Dispose(); };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, workArea.Width);
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = Math.Max(workArea.Top, workArea.Bottom - Height - 12);

        try
        {
            var artworkDirectory = (Application.Current as App)?.SampleArtworkDirectory;
            var options = Application.Current as App;
            var manual = new ManualGameLibrarySource(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf", "manual-games.json"));
            _launcher = new GameLauncher((id, token) => WindowsLibrarySources.FindAsync(id, manual,
                options?.SteamRoots, options?.EpicManifestDirectories, token), new WindowsLaunchExecutor());
            _library = new LibraryController(WindowsLibrarySources.Create(manual, options?.SteamRoots, options?.EpicManifestDirectories), manual);
            _library.Changed += Library_StateChanged;
            await _library.RefreshAsync(options?.StartWithInstalledGames == true);
            if (!IsVisible) return;
            _host = new WindowsDesktopHost(() =>
            {
                var view = new ShelfView();
                view.SetGames(_games, artworkDirectory, _cachedArtwork);
                view.CaseInvoked += Shelf_CaseInvoked;
                _desktopShelf = new(view);
                return view;
            });
            _host.StateChanged += Host_StateChanged;
            Host_StateChanged(this, EventArgs.Empty);
            if (options is { MonitorIndex: > 0 })
            {
                if (options.MonitorIndex >= _host.Monitors.Count)
                {
                    HostStatus.Text = "Preview fallback: the requested monitor does not exist.";
                    ModeButton.IsEnabled = true;
                    return;
                }
                MonitorPicker.SelectedIndex = options.MonitorIndex;
            }
            if (options?.StartOnDesktop == true) await ChangeModeAsync(DesktopHostMode.Desktop);
            ModeButton.IsEnabled = true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Could not initialize Game Shelf",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Host_StateChanged(object? sender, EventArgs e)
    {
        if (_host is null) return;
        var desktop = _host.Mode == DesktopHostMode.Desktop;
        Shelf.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
        DesktopInfo.Visibility = desktop ? Visibility.Visible : Visibility.Collapsed;
        ShelfRow.Height = new GridLength(desktop ? 58 : 478);
        Height = desktop ? 124 : 544;
        Title = desktop ? "Game Shelf - Desktop controls" : "Game Shelf - Preview";
        ModeButton.Content = desktop ? "Use preview" : "Use desktop";
        UpdateStatus();
        UpdateEmptyState();
        _updatingMonitors = true;
        var selected = (MonitorPicker.SelectedItem as DesktopMonitor)?.DeviceName;
        MonitorPicker.ItemsSource = _host.Monitors;
        MonitorPicker.SelectedItem = _host.Monitors.FirstOrDefault(m => m.DeviceName == selected) ?? _host.Monitors.FirstOrDefault();
        _updatingMonitors = false;
        // Keep the independent controller reachable, including after monitor removal.
        var handle = new WindowInteropHelper(this).Handle;
        DesktopNative.GetWindowRect(handle, out var currentRect);
        var monitor = _host.Monitors.FirstOrDefault(m => m.WorkArea.Contains(new Point(currentRect.Left, currentRect.Top)))
            ?? _host.Monitors.FirstOrDefault();
        if (monitor is not null)
        {
            var scale = DesktopNative.GetDpiForWindow(handle) / 96.0;
            var width = (int)Math.Min(1040 * scale, monitor.WorkArea.Width);
            var height = (int)Math.Round(Height * scale);
            var x = (int)(monitor.WorkArea.Left + (monitor.WorkArea.Width - width) / 2);
            var y = desktop ? (int)(monitor.WorkArea.Top + 24 * scale) : (int)Math.Max(monitor.WorkArea.Top, monitor.WorkArea.Bottom - height - 12 * scale);
            DesktopNative.SetWindowPos(handle, 0, x, y, width, height, 0x0014); // NOACTIVATE | NOZORDER
        }
    }

    private async Task ChangeModeAsync(DesktopHostMode mode)
    {
        if (_host is null) return;
        ModeButton.IsEnabled = false;
        MonitorPicker.IsEnabled = false;
        try { await _host.SetModeAsync(mode, (MonitorPicker.SelectedItem as DesktopMonitor)?.DeviceName); }
        finally
        {
            ModeButton.IsEnabled = true;
            MonitorPicker.IsEnabled = true;
        }
    }

    private async void Mode_Click(object sender, RoutedEventArgs e)
        => await ChangeModeAsync(_host?.Mode == DesktopHostMode.Desktop ? DesktopHostMode.Preview : DesktopHostMode.Desktop);

    private async void Monitor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingMonitors && _host?.Mode == DesktopHostMode.Desktop) await ChangeModeAsync(DesktopHostMode.Desktop);
    }

    private void Library_StateChanged(object? sender, EventArgs e)
    {
        if (_library is null) return;
        if (_library.IsRefreshing) _launchStatus = null;
        if (!ReferenceEquals(_displayedSnapshot, _library.Snapshot))
        {
            _displayedSnapshot = _library.Snapshot;
            _games = _library.Snapshot.Games;
            var artwork = (Application.Current as App)?.SampleArtworkDirectory;
            Shelf.SetGames(_games, artwork, _cachedArtwork);
            if (_desktopShelf?.TryGetTarget(out var desktopShelf) == true && desktopShelf.IsLoaded)
                desktopShelf.SetGames(_games, artwork, _cachedArtwork);
            _ = ReloadArtworkAsync();
        }
        _updatingLibrary = true;
        LibraryPicker.SelectedIndex = _library.UsesInstalledLibrary ? 1 : 0;
        _updatingLibrary = false;
        LibraryPicker.IsEnabled = !_library.IsRefreshing;
        RefreshButton.IsEnabled = !_library.IsRefreshing;
        AddButton.IsEnabled = !_library.IsRefreshing;
        ArtworkButton.IsEnabled = !_library.IsRefreshing && _games.Count > 0;
        CancelButton.Visibility = _library.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
        WindowLabel.Text = _library.UsesInstalledLibrary ? "GAME SHELF" : "GAME SHELF · DEMO";
        UpdateStatus();
        UpdateEmptyState();
    }

    private void UpdateStatus()
    {
        HostStatus.Text = $"{_host?.Status ?? "Preview mode"} · {_launchStatus ?? _library?.Status ?? "Demo data"}";
        HostStatus.ToolTip = HostStatus.Text;
    }

    private void UpdateEmptyState()
        => EmptyLibrary.Visibility = _library is { IsRefreshing: false, UsesInstalledLibrary: true }
            && _games.Count == 0 && _host?.Mode != DesktopHostMode.Desktop ? Visibility.Visible : Visibility.Collapsed;

    private async void Library_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingLibrary && _library is not null)
            await _library.RefreshAsync(LibraryPicker.SelectedIndex == 1);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_library is not null) await _library.RefreshAsync(_library.UsesInstalledLibrary);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _library?.Cancel();

    private void Sources_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null) return;
        var descriptions = _library.Snapshot.Providers.Select(provider =>
            $"{provider.SourceId.ToUpperInvariant()}: {provider.GameCount} entries\n" +
            string.Join("\n", provider.Issues.GroupBy(i => i.Code).Select(group =>
                $"• {group.First().Message}" + (group.Count() > 1 ? $" ({group.Count()})" : ""))));
        MessageBox.Show(this, string.Join("\n\n", descriptions), "Library sources", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null) return;
        var picker = new OpenFileDialog { Title = "Choose a local game executable", Filter = "Windows executable (*.exe)|*.exe", CheckFileExists = true, Multiselect = false };
        if (picker.ShowDialog(this) != true) return;
        AddButton.IsEnabled = false;
        try { await _library.AddExecutableAsync(picker.FileName); }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            if (IsVisible) MessageBox.Show(this, "The executable or manual catalog could not be verified. Choose a local .exe and check that the manual catalog is readable. Existing data was preserved.",
                "Could not add game", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { if (IsVisible) AddButton.IsEnabled = true; }
    }

    private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed
            && (ReferenceEquals(e.OriginalSource, WindowLabel) || ReferenceEquals(e.OriginalSource, sender)))
        {
            DragMove();
        }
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
        UpdateStatus();
        try
        {
            var result = await _launcher.LaunchAsync(current, _launchLifetime.Token);
            if (_launchLifetime.IsCancellationRequested) return;
            _launchStatus = result.Message;
            UpdateStatus();
            if (result.IsError || result.Outcome == LaunchOutcome.PreviewOnly)
                MessageBox.Show(this, result.Message, result.IsError ? "Could not launch game" : "Game Shelf",
                    MessageBoxButton.OK, result.IsError ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }
        finally { _launching = false; }
    }

    private void Artwork_Click(object sender, RoutedEventArgs e)
    {
        if (_games.Count == 0) return;
        _artworkWindow = new ArtworkWindow(_games, _artworkCache,
            new SteamGridDbClient(_artworkHttp, _artworkKeys.Read), _artworkKeys) { Owner = this };
        _artworkWindow.ArtworkChanged += (_, _) => _ = ReloadArtworkAsync();
        try { _artworkWindow.ShowDialog(); }
        finally { _artworkWindow = null; }
    }

    private async Task ReloadArtworkAsync()
    {
        _artworkLoad?.Cancel();
        using var load = new CancellationTokenSource();
        _artworkLoad = load;
        var games = _games;
        try
        {
            var cached = new Dictionary<string, CachedGameArtwork>(StringComparer.Ordinal);
            foreach (var game in games) cached[game.Id] = await _artworkCache.LoadAsync(game.Id, load.Token);
            if (load.IsCancellationRequested || !IsVisible || !ReferenceEquals(_games, games)) return;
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
