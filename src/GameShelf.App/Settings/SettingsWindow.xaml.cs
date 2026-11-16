using System.Collections.ObjectModel;
using System.Windows;
using GameShelf.App.Hosting;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;
using GameShelf.App.Controls;
using GameShelf.App.Artwork;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GameShelf.App.Settings;

public partial class SettingsWindow : Window
{
    private readonly SettingsSession _session;
    private readonly ObservableCollection<GamePreference> _rows;
    private readonly Func<Task> _applied;
    private readonly IReadOnlyList<GameEntry> _games;
    private readonly IReadOnlyList<DesktopMonitor> _monitors;
    private bool _saving;
    private bool _startupReadable;
    private readonly ArtworkConnection? _connection;
    private readonly AutomaticArtworkQueue? _artworkQueue;
    private double _bubbleH = 1;
    private double _bubbleV = 0;
    // XAML selections (for example the artwork filter) raise Changed handlers while
    // InitializeComponent is still creating the remaining named controls.
    private bool _ready;
    private readonly Action<string?>? _editArtwork;
    private CancellationTokenSource? _keyWork;
    public bool IsSaving => _saving;

    public SettingsWindow(SettingsSession session, IReadOnlyList<GameEntry> games,
        IReadOnlyList<DesktopMonitor> monitors, Func<Task> applied, ArtworkConnection? connection = null,
        AutomaticArtworkQueue? artworkQueue = null, Action<string?>? editArtwork = null, string? sources = null, bool artworkPage = false)
    {
        InitializeComponent();
        _session = session; _applied = applied; _games = games; _monitors = monitors;
        _connection = connection; _artworkQueue = artworkQueue; _editArtwork = editArtwork;
        _rows = [];
        _ready = true;
        Games.ItemsSource = _rows;
        Populate();
        SourcesStatus.Text = sources ?? "Source details become available after refreshing the library.";
        if (_connection is not null) _connection.Changed += ArtworkState_Changed;
        if (_artworkQueue is not null) _artworkQueue.Changed += ArtworkState_Changed;
        UpdateArtworkState();
        ShowCategory(artworkPage ? 3 : 0);
        Loaded += async (_, _) => await CheckSavedConnectionAsync();
        Closing += (_, e) => { if (_saving) e.Cancel = true; };
        Closed += (_, _) =>
        {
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
        BubbleCircle.IsChecked = current.BubbleAppearance == BubbleAppearance.Circle;
        BubbleHexagon.IsChecked = current.BubbleAppearance == BubbleAppearance.Hexagon;
        _bubbleH = current.BubbleHorizontalPosition;
        _bubbleV = current.BubbleVerticalPosition;
        var layout = current.Layout;
        var unsupportedSaved = layout is LayoutMode.Dock or LayoutMode.Carousel;
        if (unsupportedSaved) layout = LayoutMode.Shelf;
        LayoutShelf.IsChecked = layout == LayoutMode.Shelf;
        LayoutBubble.IsChecked = layout == LayoutMode.ActionBubble;
        BubbleOptions.Visibility = LayoutBubble.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (unsupportedSaved) Status.Text += " Saved layout is a planned mode currently shown as Shelf.";
        Horizontal.Value = current.HorizontalPosition;
        Bottom.Value = current.BottomOffset;
        ItemSize.Value = current.ShelfItemScale * 100;
        var choices = _monitors.Select(monitor => new MonitorChoice(monitor.DeviceName, monitor.ToString())).ToList();
        if (current.MonitorDevice is { } missing && !_monitors.Any(monitor => monitor.DeviceName == missing))
            choices.Add(new(missing, missing + " (unavailable; using primary)"));
        Monitors.ItemsSource = choices;
        Monitors.SelectedItem = choices.FirstOrDefault(monitor => monitor.DeviceName == current.MonitorDevice) ?? choices.FirstOrDefault();
        _rows.Clear();
        var byId = _games.ToDictionary(game => game.Id, StringComparer.Ordinal);
        var ids = current.GameOrder.Concat(_games.Select(game => game.Id)).Concat(current.HiddenGames).Distinct(StringComparer.Ordinal);
        foreach (var id in ids)
            _rows.Add(new(id, byId.TryGetValue(id, out var game) ? game.Title + " · " + game.Platform : id + " (currently absent)",
                !current.HiddenGames.Contains(id, StringComparer.Ordinal)));
        Status.Text = _session.Loaded.Warning ?? "Changes apply when saved. Artwork and manual executables keep their own saved choices.";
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
    private void ResetBubble_Click(object sender, RoutedEventArgs e) { _bubbleH = 1; _bubbleV = 0; Status.Text = "Bubble position reset to top-right. Select Save to keep the change."; }
    private void LayoutMode_Checked(object sender, RoutedEventArgs e)
    { if (_ready && BubbleOptions is not null) BubbleOptions.Visibility = LayoutBubble.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        _saving = true; Save.IsEnabled = Reset.IsEnabled = false;
        Status.Text = "Saving settings… Please wait before closing or exiting.";
        try
        {
            var monitor = (Monitors.SelectedItem as MonitorChoice)?.DeviceName;
            await _session.SaveAsync(_session.Current with
            {
                InstalledLibrary = Installed.IsChecked == true, DesktopMode = Desktop.IsChecked == true,
                EnableShelfDragging = Dragging.IsChecked == true,
                AutomaticArtwork = AutomaticArtwork.IsChecked == true,
                Layout = LayoutBubble.IsChecked == true ? LayoutMode.ActionBubble : LayoutMode.Shelf,
                BubbleAppearance = BubbleHexagon.IsChecked == true ? BubbleAppearance.Hexagon : BubbleAppearance.Circle,
                BubbleHorizontalPosition = _bubbleH,
                BubbleVerticalPosition = _bubbleV,
                MonitorDevice = monitor, HorizontalPosition = Horizontal.Value, BottomOffset = Bottom.Value,
                ShelfItemScale = ItemSize.Value / 100,
                LaunchAtLogon = _startupReadable ? Startup.IsChecked == true : _session.Current.LaunchAtLogon,
                GameOrder = _rows.Select(row => row.Id).ToArray(), HiddenGames = _rows.Where(row => !row.Visible).Select(row => row.Id).ToArray()
            }, updateStartup: _startupReadable);
            await _applied();
            _saving = false;
            DialogResult = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = exception is InvalidOperationException ? exception.Message : "Settings could not be saved. Previous choices were retained; check access to the settings folder."; }
        finally { _saving = false; Save.IsEnabled = _session.Loaded.CanSave; Reset.IsEnabled = true; }
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!FluentDialog.Show(this, "Reset order, visibility, metadata and shelf preferences? Existing settings files will be preserved. Artwork, manual entries and Windows startup registration are kept.",
            "Reset Game Shelf settings", "Reset", cancellable: true)) return;
        _saving = true; Save.IsEnabled = Reset.IsEnabled = false;
        try { await _session.ResetAsync(); Populate(); await _applied(); }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = "Settings could not be reset. Check access to the settings folder; preserved files were not discarded."; }
        finally { _saving = false; Save.IsEnabled = _session.Loaded.CanSave; Reset.IsEnabled = true; }
    }

    private sealed class GamePreference(string id, string label, bool visible)
    {
        public string Id { get; } = id;
        public string Label { get; } = label;
        public bool Visible { get; set; } = visible;
        public override string ToString() => Label;
    }
    private sealed record MonitorChoice(string DeviceName, string Label)
    { public override string ToString() => Label; }

    public void ShowCategory(int index)
    {
        Categories.SelectedIndex = index;
        var pages = new[] { GeneralPage, LayoutPage, LibraryPage, ArtworkPage, AppearancePage };
        for (var i = 0; i < pages.Length; i++) pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded) _ = CheckSavedConnectionAsync();
    }
    private Task CheckSavedConnectionAsync() => ArtworkPage.Visibility == Visibility.Visible && _connection?.State == ArtworkConnectionState.Saved
        ? KeyActionAsync(false) : Task.CompletedTask;
    private void Category_Changed(object sender, SelectionChangedEventArgs e)
    { if (GeneralPage is not null && ArtworkPage is not null) ShowCategory(Categories.SelectedIndex); }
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
