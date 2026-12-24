using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GameShelf.App.Artwork;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>Artwork page. Key actions apply immediately; only automatic fetching is part of the settings draft.</summary>
public partial class ArtworkSettingsView : UserControl
{
    private const string KeyPage = "https://www.steamgriddb.com/profile/preferences";
    private static readonly UserSettings Defaults = new();
    private static readonly string?[] FilterStates =
        [null, "Needs review", "Failed", "Missing", "Queued", "Fetching", "Completed", "Cached", "Cancelled"];
    private SettingsSession? _session;
    private int _gameCount;
    private ArtworkConnection? _connection;
    private AutomaticArtworkQueue? _artworkQueue;
    private Action<string?>? _editArtwork;
    private CancellationTokenSource? _keyWork;
    private ArtworkThumbnails? _thumbnails;
    private Window? _window;
    private bool _editingKey, _refreshQueued, _detached;
    private string? _keyFailure;
    private readonly Dictionary<string, ArtworkRow> _rows = new(StringComparer.Ordinal);
    private readonly RowCollection _shown = new();
    private HashSet<string> _hidden = new(StringComparer.Ordinal);
    private readonly FilterOption[] _filters = FilterStates.Select(state => new FilterOption(state)).ToArray();
    // XAML selections raise Changed handlers while InitializeComponent is still creating controls.
    private readonly bool _ready;

    /// <summary>Raised when a value that <see cref="ApplyTo"/> writes may have changed.</summary>
    public event EventHandler? Changed;
    /// <summary>The page's reset button was pressed; the dialog decides whether to call <see cref="ResetToDefaults"/>.</summary>
    public event EventHandler? ResetRequested;

    public ArtworkSettingsView()
    {
        InitializeComponent();
        ArtworkResults.ItemsSource = _shown;
        ArtworkFilter.ItemsSource = _filters;
        ArtworkFilter.SelectedIndex = 0;
        Loaded += (_, _) => FollowWindow(Window.GetWindow(this));
        Unloaded += (_, _) => FollowWindow(null);
        IsVisibleChanged += (_, _) => { if (!IsVisible) CloseKeyEditor(); };
        _ready = true;
    }

    /// <summary>Connects the page to its services and starts listening. Call once; pair with <see cref="Detach"/>.</summary>
    public void Attach(SettingsSession session, int gameCount, ArtworkConnection? connection,
        AutomaticArtworkQueue? artworkQueue, Action<string?>? editArtwork)
    {
        _session = session; _gameCount = gameCount; _connection = connection;
        _artworkQueue = artworkQueue; _editArtwork = editArtwork;
        _thumbnails = new((id, token) => artworkQueue?.LoadThumbnailAsync(id, 64, 96, token)
            ?? Task.FromResult<System.Windows.Media.Imaging.BitmapSource?>(null));
        _detached = false;
        if (_connection is not null) _connection.Changed += Connection_Changed;
        if (_artworkQueue is not null)
        {
            _artworkQueue.Changed += Queue_Changed;
            _artworkQueue.ArtworkChanged += Queue_ArtworkChanged;
        }
        UpdateConnection();
        UpdateGames();
    }

    /// <summary>Cancels key work, clears key entry and stops listening. Call when the dialog closes.</summary>
    public void Detach()
    {
        _detached = true;
        _keyWork?.Cancel(); ApiKey.Clear();
        FollowWindow(null);
        if (_connection is not null) _connection.Changed -= Connection_Changed;
        if (_artworkQueue is not null)
        {
            _artworkQueue.Changed -= Queue_Changed;
            _artworkQueue.ArtworkChanged -= Queue_ArtworkChanged;
        }
    }

    public void Populate(UserSettings settings)
    {
        AutomaticArtwork.IsChecked = settings.AutomaticArtwork;
        UpdateGames();
    }

    /// <summary>Leaves games out of the page that the settings draft hides. Their artwork is still fetched.</summary>
    public void SetHiddenGames(IEnumerable<string> ids)
    {
        var hidden = ids.ToHashSet(StringComparer.Ordinal);
        if (_hidden.SetEquals(hidden)) return;
        _hidden = hidden;
        UpdateGames();
    }

    public UserSettings ApplyTo(UserSettings draft) => draft with { AutomaticArtwork = AutomaticArtwork.IsChecked == true };

    public void ResetToDefaults()
    {
        AutomaticArtwork.IsChecked = Defaults.AutomaticArtwork;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Tests a stored, not yet verified key while this page is the visible one.</summary>
    public Task CheckSavedConnectionAsync() => Visibility == Visibility.Visible && _connection?.State == ArtworkConnectionState.Saved
        ? KeyActionAsync(false) : Task.CompletedTask;

    private void Reset_Click(object sender, RoutedEventArgs e) => ResetRequested?.Invoke(this, EventArgs.Empty);
    private void AutomaticArtwork_Changed(object sender, RoutedEventArgs e)
    {
        UpdateGames();
        Changed?.Invoke(this, EventArgs.Empty);
    }
    private void Connection_Changed(object? sender, EventArgs e)
    {
        if (_keyWork is null) _keyFailure = null;
        UpdateConnection();
        QueueRefresh();
    }
    private void Queue_Changed(object? sender, EventArgs e) => QueueRefresh();
    private void Queue_ArtworkChanged(object? sender, ArtworkChangedEventArgs e)
    {
        _thumbnails?.Remove(e.GameId);
        if (_rows.TryGetValue(e.GameId, out var row)) row.InvalidateThumbnail();
    }

    // The queue reports every job step; one refresh per dispatcher turn is enough.
    private void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _refreshQueued = false;
            if (!_detached) UpdateGames();
        });
    }

    // The artwork editor is another window, so covers may have changed when this one becomes active again.
    private void FollowWindow(Window? window)
    {
        if (ReferenceEquals(window, _window)) return;
        if (_window is not null) _window.Activated -= Window_Activated;
        _window = window;
        if (_window is not null) _window.Activated += Window_Activated;
    }
    private void Window_Activated(object? sender, EventArgs e)
    {
        foreach (var row in _rows.Values) row.InvalidateThumbnail();
    }

    private void UpdateConnection()
    {
        if (!_ready) return;
        var state = _connection?.State ?? ArtworkConnectionState.NotConfigured;
        var hasKey = _connection?.HasKey == true;
        ConnectionStatus.Text = state switch
        {
            ArtworkConnectionState.Connected => "Connected",
            ArtworkConnectionState.Failed => "Connection failed",
            ArtworkConnectionState.Checking => "Checking…",
            ArtworkConnectionState.Saved => "Saved",
            _ => "Not configured"
        };
        var brush = (Brush)FindResource(state switch
        {
            ArtworkConnectionState.Connected => "StatusSuccessBrush",
            ArtworkConnectionState.Failed => "StatusCriticalBrush",
            _ => "StatusNeutralBrush"
        });
        ConnectionStatus.Foreground = ConnectionDot.Fill = brush;

        // The connection's status reads "Word · explanation"; the word is already shown.
        var status = _connection?.Status ?? "Artwork connection unavailable in this diagnostic dialog.";
        var split = status.IndexOf(" · ", StringComparison.Ordinal);
        var detail = split >= 0 ? status[(split + 3)..] : status;
        if (_connection is not null && !hasKey && split < 0 && state == ArtworkConnectionState.NotConfigured)
            detail = "Add an API key to find covers. It is kept in Windows Credential Manager.";
        detail = ArtworkRow.OnThisPage(_keyFailure ?? detail);
        ConnectionDetail.Text = detail.Length > 0 ? char.ToUpperInvariant(detail[0]) + detail[1..] : detail;
        ConnectionDetail.ToolTip = ConnectionDetail.Text; // The line trims rather than wraps.

        var idle = _keyWork is null && _connection?.IsTesting != true;
        var expanded = _connection is not null && (!hasKey || _editingKey);
        KeyEditor.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        CancelKey.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;
        ChangeKey.Visibility = hasKey && !expanded ? Visibility.Visible : Visibility.Collapsed;
        ConnectionMenu.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;
        RetryConnection.Visibility = hasKey && !expanded && state == ArtworkConnectionState.Failed ? Visibility.Visible : Visibility.Collapsed;
        ApiKey.IsEnabled = idle && _connection is not null;
        TestKey.IsEnabled = RemoveKey.IsEnabled = RetryConnection.IsEnabled = ChangeKey.IsEnabled = idle && hasKey;
        UpdateKeyInput();
    }

    private void ApiKey_Changed(object sender, RoutedEventArgs e)
    { if (_ready) UpdateKeyInput(); }

    private void UpdateKeyInput()
    {
        // A fixed mask indicates a stored key without reading it into the UI or submitting it again.
        SavedKeyMask.Visibility = _connection?.HasKey == true ? Visibility.Visible : Visibility.Collapsed;
        SaveKey.IsEnabled = ApiKey.IsEnabled && _connection is not null && ApiKey.Password.Length > 0;
    }

    private void ChangeKey_Click(object sender, RoutedEventArgs e)
    {
        _editingKey = true; _keyFailure = null;
        UpdateConnection();
        ApiKey.Focus();
    }
    private void CancelKey_Click(object sender, RoutedEventArgs e)
    {
        CloseKeyEditor();
        ChangeKey.Focus();
    }
    private void CloseKeyEditor()
    {
        if (!_ready) return;
        ApiKey.Clear();
        if (!_editingKey) return;
        _editingKey = false;
        UpdateConnection();
    }
    // Enter and Escape belong to the key field here, not to the dialog's Save and Cancel buttons.
    private void ApiKey_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (SaveKey.IsEnabled && !e.IsRepeat) SaveKey_Click(sender, e);
        }
        else if (e.Key == Key.Escape && (_editingKey || ApiKey.Password.Length > 0))
        {
            e.Handled = true;
            CancelKey_Click(sender, e);
        }
    }
    private void GetKey_Click(object sender, RoutedEventArgs e)
    {
        try { using var browser = Process.Start(new ProcessStartInfo(KeyPage) { UseShellExecute = true }); }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            _keyFailure = "No browser could be opened. Visit steamgriddb.com/profile/preferences.";
            UpdateConnection();
        }
    }
    private void ConnectionMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = ConnectionMenu.ContextMenu;
        menu.PlacementTarget = ConnectionMenu;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private async Task KeyActionAsync(bool save)
    {
        if (_keyWork is not null || _connection is null) return;
        using var work = new CancellationTokenSource(); _keyWork = work;
        var key = save ? ApiKey.Password : null; ApiKey.Clear();
        _keyFailure = null;
        UpdateConnection();
        try
        {
            if (save)
            {
                var saving = _connection.SaveAsync(key!, work.Token);
                // The credential is persisted before the network check, so the editor can close at once.
                if (_connection.State == ArtworkConnectionState.Checking) _editingKey = false;
                UpdateConnection();
                await saving;
                if (_connection.HasKey) _editingKey = false;
            }
            else await _connection.TestAsync(work.Token);
        }
        catch (ArtworkRequestException e) { _keyFailure = e.Message; }
        finally { _keyWork = null; if (!_detached) { UpdateConnection(); UpdateGames(); } }
    }
    private async void SaveKey_Click(object sender, RoutedEventArgs e) => await KeyActionAsync(true);
    private async void TestKey_Click(object sender, RoutedEventArgs e) => await KeyActionAsync(false);
    private void RemoveKey_Click(object sender, RoutedEventArgs e)
    {
        _editingKey = false; _keyFailure = null; ApiKey.Clear();
        try { _connection?.Remove(); }
        catch (ArtworkRequestException exception) { _keyFailure = exception.Message; }
        UpdateConnection();
    }
    private void RetryArtwork_Click(object sender, RoutedEventArgs e) => _artworkQueue?.Retry();
    private void CancelArtwork_Click(object sender, RoutedEventArgs e) => _artworkQueue?.Cancel();

    /// <summary>Brings the games section up to date, changing existing rows rather than rebuilding the list.</summary>
    internal void UpdateGames()
    {
        if (!_ready || _session is null) return;
        var results = (_artworkQueue?.Results ?? []).Where(result => !_hidden.Contains(result.GameId)).ToArray();
        var saved = _session.Current.AutomaticArtwork;
        var draft = AutomaticArtwork.IsChecked == true;
        var fetchable = _connection?.CanRequest == true && saved;
        var canEdit = _editArtwork is not null;

        var ids = new HashSet<string>(results.Length, StringComparer.Ordinal);
        foreach (var result in results)
        {
            ids.Add(result.GameId);
            if (!_rows.TryGetValue(result.GameId, out var row)) _rows[result.GameId] = row = new(result.GameId, _thumbnails!);
            row.Update(result, fetchable, canEdit);
        }
        foreach (var id in _rows.Keys.Where(id => !ids.Contains(id)).ToArray()) _rows.Remove(id);

        foreach (var option in _filters)
        {
            var name = option.State switch { null => "All", "Queued" when !fetchable => "Not fetched", var state => state };
            var count = option.State is null ? results.Length : results.Count(result => result.State == option.State);
            option.Label = $"{name} ({count:N0})";
        }
        ApplyQuery();
        UpdateHeader(ArtworkQueueCounts.Of(results), fetchable, saved, draft);
    }

    private void UpdateHeader(ArtworkQueueCounts counts, bool fetchable, bool saved, bool draft)
    {
        var parts = new List<string>();
        void Add(int count, string text) { if (count > 0) parts.Add($"{count:N0} {text}"); }
        Add(counts.Ready, "ready");
        Add(counts.NeedsReview, counts.NeedsReview == 1 ? "needs review" : "need review");
        Add(counts.Failed, "failed");
        Add(counts.Fetching, "fetching");
        Add(counts.Queued, fetchable ? "queued" : "not fetched");
        Add(counts.Cancelled, "cancelled");
        Add(counts.Missing, "missing");
        SetLine(ArtworkSummary, string.Join(" · ", parts));

        // Work on hidden games alone is not shown.
        var working = counts.Queued + counts.Fetching > 0 && (_artworkQueue?.IsRunning == true || _artworkQueue?.HasQueued == true);
        var pause = counts.Total == 0 ? null : PauseReason(saved, draft, working);
        SetLine(ArtworkPause, pause);

        CancelArtwork.Visibility = fetchable && working ? Visibility.Visible : Visibility.Collapsed;
        // Failed, cancelled and reset games can be queued again even while other work waits.
        var retryable = counts.Failed + counts.Cancelled + counts.Missing > 0;
        RetryArtwork.Visibility = counts.Total == 0 || fetchable && working && !retryable ? Visibility.Collapsed : Visibility.Visible;
        RetryArtwork.IsEnabled = fetchable;

        var progressing = _artworkQueue is { IsRunning: true, IsPreviewPaused: false, IsSuspended: false } && working;
        ArtworkProgress.Visibility = progressing ? Visibility.Visible : Visibility.Collapsed;
        ArtworkProgress.Value = progressing ? (counts.Total - counts.Queued - counts.Fetching) / (double)counts.Total : 0;
        PageScroll.InvalidateMeasure();
    }

    private string? PauseReason(bool saved, bool draft, bool working)
    {
        if (_artworkQueue is null) return null;
        if (_connection?.HasKey != true) return "Add a SteamGridDB key above to fetch artwork. Edit still works for your own images.";
        if (_connection.State == ArtworkConnectionState.Checking) return "Checking the connection…";
        if (!_connection.CanRequest) return "Fix the connection above to fetch artwork.";
        if (draft && !saved) return "Save settings to start fetching.";
        if (!draft && !saved) return "Automatic fetching is off. Turn it on above, then save.";
        if (!draft) return "Automatic fetching turns off when you save.";
        switch (_artworkQueue.StopReason)
        {
            case ArtworkQueueStop.RateLimited: return "Stopped by the SteamGridDB rate limit. Try Fetch missing later.";
            case ArtworkQueueStop.Authentication: return "Stopped because the key was rejected. Fetch missing to try again.";
            case ArtworkQueueStop.Cancelled:
                return "Fetching was cancelled. Saved artwork is kept. Use Fetch missing to retry.";
        }
        if (!working) return null;
        if (_artworkQueue.IsSuspended) return "Paused while the desktop widget is suspended.";
        if (_artworkQueue.IsPreviewPaused) return "Paused while Settings is open. Queued games are fetched after you close it.";
        return null;
    }

    private static void SetLine(TextBlock block, string? text)
    {
        if (block.Text != (text ?? "")) block.Text = text ?? "";
        block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyQuery()
    {
        var search = ArtworkSearch.Text.Trim();
        SearchHint.Visibility = ArtworkSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var state = (ArtworkFilter.SelectedItem as FilterOption)?.State;
        var matches = _rows.Values.Where(row => (state is null || row.State == state)
            && (search.Length == 0 || row.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase)));
        var ordered = ArtworkSort.SelectedIndex switch
        {
            1 => matches.OrderBy(row => row.Title, StringComparer.OrdinalIgnoreCase),
            2 => matches.OrderBy(row => row.State, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Title, StringComparer.OrdinalIgnoreCase),
            // Only games waiting on the user move up, so rows do not jump around while others are fetched.
            _ => matches.OrderBy(Attention).ThenBy(row => row.Title, StringComparer.OrdinalIgnoreCase)
        };
        Reconcile(ordered.ThenBy(row => row.GameId, StringComparer.Ordinal).ToList());
        UpdateEmptyState();
    }

    private static int Attention(ArtworkRow row) => row.State switch { "Needs review" => 0, "Failed" => 1, "Cancelled" => 2, "Missing" => 3, _ => 4 };

    private void Reconcile(List<ArtworkRow> target)
    {
        if (_shown.SequenceEqual(target)) return;
        var selected = ArtworkResults.SelectedItem as ArtworkRow;
        var hadFocus = ArtworkResults.IsKeyboardFocusWithin;
        var keep = target.ToHashSet();
        for (var index = _shown.Count - 1; index >= 0; index--)
            if (!keep.Contains(_shown[index])) _shown.RemoveAt(index);
        var present = _shown.ToHashSet();
        var moves = 0;
        for (var index = 0; index < target.Count && moves <= 64; index++)
        {
            if (index < _shown.Count && ReferenceEquals(_shown[index], target[index])) continue;
            moves++;
            if (present.Contains(target[index])) _shown.Move(_shown.IndexOf(target[index]), index);
            else _shown.Insert(index, target[index]);
        }
        // Re-sorting or filtering a large library is one reset, not thousands of moves.
        if (moves > 64) _shown.Reset(target);
        if (selected is not null && keep.Contains(selected))
        {
            ArtworkResults.SelectedItem = selected;
            if (hadFocus && !ArtworkResults.IsKeyboardFocusWithin)
            {
                ArtworkResults.UpdateLayout();
                (ArtworkResults.ItemContainerGenerator.ContainerFromItem(selected) as UIElement ?? ArtworkResults).Focus();
            }
        }
    }

    private void UpdateEmptyState()
    {
        var empty = _shown.Count == 0;
        ArtworkEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        var none = _rows.Count == 0;
        ArtworkToolbar.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        if (!empty) return;
        EmptyGlyph.Text = none ? "\uE7FC" : "\uE721";
        EmptyTitle.Text = none ? "No games to fetch artwork for" : "No games match";
        EmptyText.Text = none ? "Choose installed games in Library & sources." : "Try another title or state.";
        ClearFilters.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        EditArtwork.Visibility = none && _gameCount > 0 && _editArtwork is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ArtworkQuery_Changed(object sender, RoutedEventArgs e) { if (_ready) ApplyQuery(); }
    // At the minimum dialog size the spacing and the choices tighten so that game rows stay in view.
    private void Toolbar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 480;
        ArtworkFilter.Width = narrow ? 144 : 164;
        ArtworkSort.Width = narrow ? 136 : 188;
        PageHeader.Margin = new Thickness(0, 0, 0, narrow ? 8 : 16);
        GamesHeader.Margin = new Thickness(0, narrow ? 8 : 24, 0, narrow ? 4 : 8);
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        ArtworkSearch.Clear();
        ArtworkFilter.SelectedIndex = 0;
    }
    private void ArtworkSearch_KeyDown(object sender, KeyEventArgs e)
    {
        // Enter must not save and close the dialog; Escape clears the search before it closes anything.
        if (e.Key == Key.Enter) e.Handled = true;
        else if (e.Key == Key.Escape && ArtworkSearch.Text.Length > 0) { e.Handled = true; ArtworkSearch.Clear(); }
    }

    private void EditArtwork_Click(object sender, RoutedEventArgs e) => _editArtwork?.Invoke(null);
    private void EditRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ArtworkRow row }) Edit(row);
    }
    private void Edit(ArtworkRow row)
    {
        ArtworkResults.SelectedItem = row;
        _editArtwork?.Invoke(row.GameId);
    }
    private void ArtworkResult_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source || IsInButton(source)
            || ItemsControl.ContainerFromElement(ArtworkResults, source) is not ListBoxItem { Content: ArtworkRow row }
            || _editArtwork is null) return;
        e.Handled = true;
        Edit(row);
    }
    private void ArtworkResult_KeyDown(object sender, KeyEventArgs e)
    {
        // A focused Edit button handles its own Enter.
        if (e.Key != Key.Enter || e.OriginalSource is ButtonBase) return;
        e.Handled = true;
        if (!e.IsRepeat) EditSelected();
    }
    /// <summary>The Enter action: opens the editor for exactly the selected game.</summary>
    internal void EditSelected()
    {
        if (ArtworkResults.SelectedItem is ArtworkRow row) Edit(row);
    }
    private static bool IsInButton(DependencyObject? source)
    {
        for (; source is Visual; source = VisualTreeHelper.GetParent(source))
            if (source is ButtonBase) return true;
        return false;
    }
    private void ArtworkResult_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (VisualTreeHelper.GetChildrenCount(ArtworkResults) > 0
            && VisualTreeHelper.GetChild(ArtworkResults, 0) is Border { Child: ScrollViewer inner })
            PageScroll.ForwardWheel(inner, e);
    }

    private sealed class RowCollection : ObservableCollection<ArtworkRow>
    {
        public void Reset(IEnumerable<ArtworkRow> rows)
        {
            Items.Clear();
            foreach (var row in rows) Items.Add(row);
            OnPropertyChanged(new("Count"));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(NotifyCollectionChangedAction.Reset));
        }
    }

    private sealed class FilterOption(string? state) : INotifyPropertyChanged
    {
        private string _label = "";
        public string? State { get; } = state;
        public string Label
        {
            get => _label;
            set { if (_label == value) return; _label = value; PropertyChanged?.Invoke(this, new(nameof(Label))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public override string ToString() => Label;
    }
}
