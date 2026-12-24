using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using GameShelf.App.Controls;
using GameShelf.App.Discovery;
using GameShelf.App.Playtime;
using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;
using GameShelf.Core.Playtime;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>
/// Library and sources page. Order, visibility, sorting, the installed switch and game details stay here until the
/// dialog applies them to a settings draft; adding and removing manual games changes the catalog immediately.
/// </summary>
public partial class LibrarySettingsView : UserControl
{
    private static readonly UserSettings Defaults = new();
    private static readonly string[] KnownSources = ["steam", "epic", "xbox", "manual"];
    private readonly ObservableCollection<LibraryGameRow> _rows = [];
    private readonly ObservableCollection<LibrarySourceRow> _sources = [];
    private readonly ListCollectionView _view;
    private readonly Dictionary<string, (GameMetadata? Metadata, string? Executable)> _detailEdits = new(StringComparer.Ordinal);
    private readonly HashSet<string> _removed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _savedIds = new(StringComparer.Ordinal);
    private Dictionary<string, GameEntry> _games = new(StringComparer.Ordinal);
    private UserSettings _settings = Defaults;
    private UsageSortDirection _direction = Defaults.UsageSortDirection;
    private LibraryController? _library;
    private GameLibrarySnapshot? _snapshot;
    private Action<string?>? _editArtwork;
    private PlaytimeService? _playtime;
    private bool _reordered;
    private bool _partial; // The snapshot still lacks the sources a first load is reading.
    private bool _busy;
    private bool _detached;
    private bool _updating;

    /// <summary>Raised when a value that <see cref="ApplyTo"/> writes may have changed.</summary>
    public event EventHandler? Changed;
    /// <summary>The page's reset button was pressed; the dialog decides whether to call <see cref="ResetToDefaults"/>.</summary>
    public event EventHandler? ResetRequested;
    /// <summary>Wraps a library-driven row update so the dialog can tell it apart from a user edit.</summary>
    internal Action<Action>? MergeScope { get; set; }
    /// <summary>Replaces the removal confirmation dialog.</summary>
    internal Func<string, bool>? ConfirmRemoval { get; set; }
    /// <summary>Replaces the add and remove failure dialogs.</summary>
    internal Action<string, string>? ShowError { get; set; }

    internal IReadOnlyList<LibraryGameRow> Rows => _rows;
    internal IReadOnlyList<LibraryGameRow> ShownRows => _view.Cast<LibraryGameRow>().ToArray();
    internal IReadOnlyList<LibrarySourceRow> Sources => _sources;

    public LibrarySettingsView()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = Matches };
        Games.ItemsSource = _view;
        SourceList.ItemsSource = _sources;
        _rows.CollectionChanged += (_, _) => OnChanged();
    }

    /// <summary>Connects the running library. Without one the page still edits order and visibility.</summary>
    internal void Attach(LibraryController? library, Action<string?>? editArtwork, PlaytimeService? playtime = null)
    {
        _library = library;
        _editArtwork = editArtwork;
        _playtime = playtime;
        if (playtime is not null) playtime.Changed += Playtime_Changed;
        UpdatePlaytime();
        if (library is null) return;
        _snapshot = library.Snapshot;
        _partial = library.IsShowingPartial;
        library.Changed += Library_Changed;
    }

    internal void Detach()
    {
        _detached = true;
        if (_library is not null) _library.Changed -= Library_Changed;
        if (_playtime is not null) _playtime.Changed -= Playtime_Changed;
    }

    /// <summary>Text shown under the sources when no library is connected.</summary>
    public void SetSourcesStatus(string? sources)
    {
        SourcesNote.Text = _library is not null ? "" : sources ?? "Source details are not available here.";
        SourcesNote.Visibility = SourcesNote.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Populate(UserSettings settings, IReadOnlyList<GameEntry> games)
    {
        _settings = settings;
        _detailEdits.Clear();
        _removed.Clear();
        _reordered = false;
        _savedIds.Clear();
        _savedIds.UnionWith(settings.GameOrder);
        _savedIds.UnionWith(settings.HiddenGames);
        _updating = true;
        Installed.IsChecked = settings.InstalledLibrary;
        TrackPlaytime.IsChecked = settings.TrackPlaytime;
        UseSteamPlaytime.IsChecked = settings.UseSteamPlaytime;
        _direction = settings.UsageSortDirection;
        SortBy.SelectedIndex = SortIndex(settings.UsageSortingEnabled, settings.UsageSortDirection);
        _updating = false;
        // The controller has the entries as discovered; the passed list may already carry display titles.
        IndexGames(_snapshot?.Games ?? games);
        var hidden = settings.HiddenGames.ToHashSet(StringComparer.Ordinal);
        _rows.Clear();
        foreach (var id in settings.GameOrder.Concat((_snapshot?.Games ?? games).Select(game => game.Id))
                     .Concat(settings.HiddenGames).Distinct(StringComparer.Ordinal))
            _rows.Add(NewRow(id, !hidden.Contains(id)));
        RefreshPage();
    }

    /// <summary>The games the draft hides.</summary>
    public IEnumerable<string> HiddenGameIds => _rows.Where(row => !row.Visible).Select(row => row.Id);

    public UserSettings ApplyTo(UserSettings draft)
    {
        var metadata = draft.Metadata;
        var executables = draft.ExecutableOverrides;
        if (_detailEdits.Count > 0 || _removed.Count > 0)
        {
            metadata = new(metadata, StringComparer.Ordinal);
            executables = new(executables, StringComparer.Ordinal);
            foreach (var (id, edit) in _detailEdits)
            {
                if (edit.Metadata is null) metadata.Remove(id); else metadata[id] = edit.Metadata;
                if (edit.Executable is null) executables.Remove(id); else executables[id] = edit.Executable;
            }
            foreach (var id in _removed) { metadata.Remove(id); executables.Remove(id); }
        }
        var order = _rows.Select(row => row.Id).ToArray();
        // A partly read library says nothing about where the missing games belong: keep the saved order.
        if (_partial && !_reordered)
        {
            var shown = order.ToHashSet(StringComparer.Ordinal);
            order = draft.GameOrder.Where(shown.Contains).ToArray();
        }
        return draft with
        {
            InstalledLibrary = Installed.IsChecked == true,
            TrackPlaytime = TrackPlaytime.IsChecked == true,
            UseSteamPlaytime = UseSteamPlaytime.IsChecked == true,
            UsageSortingEnabled = SortBy.SelectedIndex != 0,
            UsageSortDirection = _direction,
            GameOrder = order,
            HiddenGames = HiddenGameIds.ToArray(),
            Metadata = metadata,
            ExecutableOverrides = executables
        };
    }

    /// <summary>Restores source and sorting options. Game order and visibility are kept.</summary>
    public void ResetToDefaults()
    {
        Installed.IsChecked = Defaults.InstalledLibrary;
        _direction = Defaults.UsageSortDirection;
        SortBy.SelectedIndex = SortIndex(Defaults.UsageSortingEnabled, Defaults.UsageSortDirection);
        OnChanged();
    }

    private static int SortIndex(bool sorting, UsageSortDirection direction) => !sorting ? 0 : direction switch
    {
        UsageSortDirection.CenterOut => 1,
        UsageSortDirection.LeftToRight => 2,
        _ => 3
    };

    // ---- rows ----

    private void IndexGames(IReadOnlyList<GameEntry> games) =>
        _games = games.GroupBy(game => game.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    private LibraryGameRow NewRow(string id, bool visible)
    {
        var row = new LibraryGameRow(id) { Visible = visible };
        Describe(row);
        row.PropertyChanged += Row_Changed;
        return row;
    }

    private void Row_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LibraryGameRow.Visible)) return;
        UpdateCount();
        if (HiddenOnly.IsChecked == true) ApplyFilter();
        OnChanged();
    }

    private GameMetadata? DraftMetadata(string id) =>
        _detailEdits.TryGetValue(id, out var edit) ? edit.Metadata : _settings.Metadata.GetValueOrDefault(id);

    private void Describe(LibraryGameRow row)
    {
        row.IsFound = _games.TryGetValue(row.Id, out var game);
        if (game is not null)
        {
            row.Source = LibraryGameRow.SourceOf(game);
            row.IsManual = LibraryGameRow.IsManualEntry(game);
            row.Title = DraftMetadata(row.Id)?.Title ?? game.Title;
        }
        row.Playtime = _playtime?.Total(row.Id) is { } total ? PlaytimeText.Duration(total.ActiveSeconds) : null;
    }

    // ---- playtime ----

    /// <summary>Replaces the confirmation for clearing every game's history.</summary>
    internal Func<string, bool>? ConfirmClearHistory { get; set; }

    private void Playtime_Changed(object? sender, EventArgs e)
    {
        if (_detached) return;
        foreach (var row in _rows) Describe(row);
        UpdatePlaytime();
    }

    private void UpdatePlaytime()
    {
        ClearHistory.IsEnabled = _playtime?.CanClear == true;
        PlaytimeWarning.Text = _playtime?.Warning ?? "";
        PlaytimeWarning.Visibility = PlaytimeWarning.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void TrackPlaytime_Changed(object sender, RoutedEventArgs e)
    {
        if (!_updating && _view is not null) OnChanged();
    }

    private async void ClearHistory_Click(object sender, RoutedEventArgs e) => await ClearHistoryAsync();

    internal async Task ClearHistoryAsync()
    {
        if (_playtime is null || _detached) return;
        const string message = "Delete the play time and session history of every game? Figures kept by Steam stay. This happens now, even if you cancel Settings, and cannot be undone.";
        var confirmed = ConfirmClearHistory?.Invoke(message)
            ?? FluentDialog.Show(Window.GetWindow(this), message, "Clear all history", "Clear", cancellable: true);
        if (!confirmed || _detached) return;
        var cleared = await _playtime.ClearAllAsync();
        if (!_detached) ShowNotice(cleared ? "All play history was cleared." : "The play history could not be cleared. Check access to the application data folder.");
    }

    private void ShowHistory(LibraryGameRow row)
    {
        if (_playtime is null || !_games.TryGetValue(row.Id, out var game)) return;
        new PlayHistoryWindow(_playtime, game with { Title = row.Title }) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    /// <summary>Folds a new library into the rows: existing rows keep their place, new games go to the end.</summary>
    /// <param name="arrange">Puts the rows where opening the page now would, for a first load that completes.</param>
    private void Merge(IReadOnlyList<GameEntry> games, bool arrange)
    {
        IndexGames(games);
        var selected = Games.SelectedItem;
        var listingChanged = false;
        for (var index = _rows.Count - 1; index >= 0; index--)
        {
            var row = _rows[index];
            // A vanished game keeps its unlisted row only when something about it was saved or edited here.
            var keep = !_removed.Contains(row.Id) && (_games.ContainsKey(row.Id)
                || _savedIds.Contains(row.Id) || _reordered || !row.Visible || _detailEdits.ContainsKey(row.Id));
            var found = row.IsFound;
            if (keep) Describe(row);
            else _rows.RemoveAt(index);
            listingChanged |= row.IsFound != found;
        }
        // The view does not watch the rows for a change that its filter depends on.
        if (listingChanged) ApplyFilter();
        var known = _rows.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var game in games)
            if (!_removed.Contains(game.Id) && known.Add(game.Id)) _rows.Add(NewRow(game.Id, true));
        if (arrange) Arrange(games);
        if (selected is not null && _view.Contains(selected)) Games.SelectedItem = selected;
    }

    /// <summary>The order <see cref="Populate"/> gives: saved games, then the rest as discovered.</summary>
    private void Arrange(IReadOnlyList<GameEntry> games)
    {
        var position = 0;
        foreach (var id in _settings.GameOrder.Concat(games.Select(game => game.Id))
                     .Concat(_settings.HiddenGames).Distinct(StringComparer.Ordinal))
        {
            var index = position;
            while (index < _rows.Count && _rows[index].Id != id) index++;
            if (index == _rows.Count) continue;
            if (index != position) _rows.Move(index, position);
            position++;
        }
    }

    private void Library_Changed(object? sender, EventArgs e)
    {
        if (_detached || _library is null) return;
        if (!ReferenceEquals(_snapshot, _library.Snapshot))
        {
            _snapshot = _library.Snapshot;
            var partial = _library.IsShowingPartial;
            (MergeScope ?? (merge => merge()))(() =>
            {
                // Slower sources take their natural places, unless the user has ordered the list.
                var arrange = !_reordered && (_partial || partial);
                _partial = partial; // Inside the scope: the dialog compares the draft before and after.
                Merge(_snapshot.Games, arrange);
            });
        }
        RefreshPage();
    }

    // ---- page state ----

    private bool Working => _busy || _library?.IsRefreshing == true;

    private void RefreshPage()
    {
        UpdateSources();
        UpdateActions();
        RefreshList();
    }

    private void UpdateActions()
    {
        var scanning = _library?.IsRefreshing == true;
        Busy.Visibility = CancelScan.Visibility = scanning ? Visibility.Visible : Visibility.Collapsed;
        BusyBar.IsIndeterminate = scanning;
        Refresh.Visibility = scanning ? Visibility.Collapsed : Visibility.Visible;
        var available = _library is not null && !Working;
        Refresh.IsEnabled = AddGameButton.IsEnabled = available;
        foreach (var source in _sources) source.CanAdd = available;
        if (EmptyAction.Tag is "Add") EmptyAction.IsEnabled = available;
    }

    private void UpdateSources()
    {
        var reports = _library?.Snapshot.Providers ?? [];
        var demo = _library is { UsesInstalledLibrary: false };
        var ids = KnownSources.Concat(reports.Select(report => report.SourceId))
            // Before the demo shelf is replaced it is a source like any other.
            .Distinct(StringComparer.Ordinal).ToArray();
        if (!ids.SequenceEqual(_sources.Select(source => source.Id)))
        {
            var old = _sources.ToDictionary(source => source.Id, StringComparer.Ordinal);
            _sources.Clear();
            foreach (var id in ids) _sources.Add(old.GetValueOrDefault(id) ?? new LibrarySourceRow(id));
        }
        var wanted = Installed.IsChecked == true;
        InstalledHint.Text = _library is not null && wanted != _library.UsesInstalledLibrary
            ? (wanted ? "Preview or Save to scan this PC." : "Preview or Save to show the demo shelf.")
            : "When off, the shelf shows demo cases.";
        foreach (var row in _sources)
        {
            var report = reports.FirstOrDefault(item => item.SourceId == row.Id);
            if (_library is null) row.ShowText("Not available here");
            else if (demo && row.Id != "demo")
                row.ShowText(wanted ? "Not scanned yet" : "Not scanned while installed games are off");
            else if (report is null) row.ShowText(_library.IsRefreshing ? "Scanning…" : "Not scanned yet");
            else row.ShowReport(report);
        }
    }

    // ---- list filtering and counts ----

    private bool Matches(object item)
    {
        var row = (LibraryGameRow)item;
        // Uninstalled games and unread sources: the row only carries the saved place and choices.
        if (!row.IsFound) return false;
        if (HiddenOnly.IsChecked == true && row.Visible) return false;
        var query = Search.Text.Trim();
        return query.Length == 0 || row.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || row.Source.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private bool Filtering => HiddenOnly.IsChecked == true || Search.Text.Trim().Length > 0;

    /// <summary>Updates counts and move state. The view is only rebuilt while a filter can change its contents.</summary>
    private void RefreshList()
    {
        if (Filtering) { ApplyFilter(); return; }
        UpdateMoveState();
        UpdateCount();
    }

    private void ApplyFilter()
    {
        var index = Games.SelectedIndex;
        var selected = Games.SelectedItem;
        var focused = Games.IsKeyboardFocusWithin;
        _view.Refresh();
        if (selected is not null && _view.Contains(selected)) Games.SelectedItem = selected;
        else if (selected is not null && _view.Count > 0)
        {
            // The selected row just left the filtered list: keep the keyboard where it was.
            Games.SelectedIndex = Math.Clamp(index, 0, _view.Count - 1);
            if (focused) FocusRow((LibraryGameRow)Games.SelectedItem);
        }
        UpdateMoveState();
        UpdateCount();
    }

    private void UpdateMoveState()
    {
        var blocked = SortBy.SelectedIndex != 0 ? "Choose Manual order under Sort by to move games."
            : Filtering ? "Clear the search and filter to move games." : null;
        foreach (var row in _rows) row.MoveBlocked = blocked;
    }

    private void UpdateCount()
    {
        var found = _rows.Count(row => row.IsFound);
        var hidden = _rows.Count(row => row.IsFound && !row.Visible);
        Count.Text = Search.Text.Trim().Length > 0 ? $"{_view.Count} of {found} match" : $"{found - hidden} shown · {hidden} hidden";
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var empty = _view.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (!empty) return;
        var query = Search.Text.Trim();
        if (found == 0)
            ShowEmpty("\uE7FC", "No games yet", "Add a game, or turn on installed games under Sources.", "Add game…", "Add");
        else if (query.Length > 0)
            ShowEmpty("\uE721", HiddenOnly.IsChecked == true ? "No hidden games match" : "No games match", "“" + query + "”", "Clear search", "Clear");
        else ShowEmpty("\uE7B3", "No hidden games", "Games you hide appear here.", "Show all games", "All");
    }

    private void ShowEmpty(string glyph, string title, string detail, string action, string tag)
    {
        EmptyGlyph.Text = glyph;
        EmptyTitle.Text = title;
        EmptyDetail.Text = detail;
        EmptyAction.Content = action;
        EmptyAction.Tag = tag;
        EmptyAction.IsEnabled = tag != "Add" || (_library is not null && !Working);
    }

    private void EmptyAction_Click(object sender, RoutedEventArgs e)
    {
        switch (EmptyAction.Tag)
        {
            case "Add": Add_Click(sender, e); break;
            case "Clear": Search.Clear(); Search.Focus(); break;
            case "All": HiddenOnly.IsChecked = false; break;
        }
    }

    // ---- row actions ----

    /// <param name="delta">Counts listed rows, so a move passes any unlisted ones in between.</param>
    internal bool CanMove(LibraryGameRow row, int delta)
    {
        var index = _view.IndexOf(row);
        return SortBy.SelectedIndex == 0 && !Filtering && index >= 0 && delta != 0
            && index + delta >= 0 && index + delta < _view.Count;
    }

    internal bool Move(LibraryGameRow row, int delta)
    {
        if (!CanMove(row, delta)) return false;
        var target = (LibraryGameRow)_view.GetItemAt(_view.IndexOf(row) + delta);
        _reordered = true;
        _rows.Move(_rows.IndexOf(row), _rows.IndexOf(target));
        Games.SelectedItem = row;
        Games.ScrollIntoView(row);
        // The moved row gets a new container, and a closing menu restores focus on its own: focus after both.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => FocusRow(row));
        return true;
    }

    private void FocusRow(LibraryGameRow row)
    {
        Games.ScrollIntoView(row);
        Games.UpdateLayout();
        (Games.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    internal ContextMenu BuildMenu(LibraryGameRow row)
    {
        var menu = new ContextMenu { FontFamily = SystemFonts.MenuFontFamily };
        MenuItem Item(string header, Action action, bool enabled = true, string? why = null, string? gesture = null)
        {
            var item = new MenuItem { Header = header, FontFamily = menu.FontFamily, IsEnabled = enabled, InputGestureText = gesture ?? "" };
            if (!enabled && why is not null)
            {
                item.ToolTip = why;
                ToolTipService.SetShowOnDisabled(item, true);
            }
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }

        Item("Edit details…", () => EditDetails(row));
        Item("Edit artwork…", () => _editArtwork?.Invoke(row.Id), _editArtwork is not null,
            "The artwork editor is not available here.");
        Item("Play history…", () => ShowHistory(row), _playtime is not null && _games.GetValueOrDefault(row.Id) is { } game && (!game.IsDemo || _playtime.IsSample),
            "There is no play history for this entry.");
        menu.Items.Add(new Separator());
        var index = _view.IndexOf(row);
        Item("Move to top", () => Move(row, -_view.IndexOf(row)), CanMove(row, -index), row.MoveBlocked);
        Item("Move up", () => Move(row, -1), CanMove(row, -1), row.MoveBlocked, "Alt+Up");
        Item("Move down", () => Move(row, 1), CanMove(row, 1), row.MoveBlocked, "Alt+Down");
        if (row.IsManual)
        {
            menu.Items.Add(new Separator());
            Item("Remove from library…", () => _ = RemoveAsync(row), _library is not null && !Working,
                _library is null ? "The library is not available here." : "Wait for the library scan to finish.");
        }
        return menu;
    }

    private void Row_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LibraryGameRow row, Tag: string action } button) return;
        Games.SelectedItem = row;
        switch (action)
        {
            case "Up": Move(row, -1); break;
            case "Down": Move(row, 1); break;
            case "Visibility": row.Visible = !row.Visible; break;
            case "More":
                var menu = BuildMenu(row);
                menu.PlacementTarget = button;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
                break;
        }
    }

    private void Games_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        while (source is not null and not ListBoxItem) source = VisualTreeHelper.GetParent(source);
        if (source is not ListBoxItem { DataContext: LibraryGameRow row } item) return;
        Games.SelectedItem = row;
        var menu = BuildMenu(row);
        e.Handled = true;
        // The context-menu key reports no pointer position.
        var keyboard = e.CursorLeft < 0 && e.CursorTop < 0;
        menu.PlacementTarget = item;
        menu.Placement = keyboard ? PlacementMode.Bottom : PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private void Games_KeyDown(object sender, KeyEventArgs e)
    {
        if (Games.SelectedItem is not LibraryGameRow row) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0 && key is Key.Up or Key.Down)
        {
            e.Handled = true;
            Move(row, key == Key.Up ? -1 : 1);
        }
        else if (key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && e.OriginalSource is ListBoxItem)
        {
            e.Handled = true;
            if (!e.IsRepeat) row.Visible = !row.Visible;
        }
    }

    // ---- details ----

    private void EditDetails(LibraryGameRow row)
    {
        if (CreateDetailsDialog(row) is not { } dialog) return;
        dialog.Owner = Window.GetWindow(this) is { IsVisible: true } owner ? owner : null;
        dialog.ShowDialog();
    }

    internal MetadataWindow? CreateDetailsDialog(LibraryGameRow row)
    {
        if (!_games.TryGetValue(row.Id, out var original)) return null;
        // Metadata may already be applied to entries passed without a controller.
        var draft = ApplyTo(_settings);
        return new MetadataWindow(draft, original, (metadata, executable) => SetDetails(row.Id, metadata, executable));
    }

    internal void SetDetails(string id, GameMetadata? metadata, string? executable)
    {
        _detailEdits[id] = (metadata, executable);
        if (_rows.FirstOrDefault(row => row.Id == id) is { } row) Describe(row);
        RefreshList();
        OnChanged();
    }

    // ---- sources ----

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshLibraryAsync();

    internal async Task RefreshLibraryAsync()
    {
        if (_library is null || Working) return;
        ShowNotice(null);
        try { await _library.RefreshAsync(_library.UsesInstalledLibrary); }
        catch (ObjectDisposedException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { ShowNotice("The libraries could not be read. The previous library was kept."); }
    }

    private void CancelScan_Click(object sender, RoutedEventArgs e) => _library?.Cancel();

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null || Working) return;
        if (ManualGamePicker.Pick(Window.GetWindow(this)) is { } path) await AddAsync(path);
    }

    /// <summary>Adds to the catalog now, without switching the running library mode.</summary>
    internal async Task AddAsync(string path)
    {
        if (_library is null || Working || _detached) return;
        _busy = true;
        ShowNotice(null);
        UpdateActions();
        try
        {
            var before = _games.Keys.ToHashSet(StringComparer.Ordinal);
            await _library.AddExecutableAsync(path, showInstalled: false);
            if (_detached) return;
            // A game removed earlier in this dialog can be added back.
            var id = ManualGameLibrarySource.Identity(Path.GetFullPath(path));
            var returned = _removed.RemoveWhere(removed => string.Equals(removed, id, StringComparison.Ordinal)) > 0;
            if (returned && _games.ContainsKey(id) && _rows.All(row => row.Id != id)) _rows.Add(NewRow(id, true));
            if (!_library.UsesInstalledLibrary) Installed.IsChecked = true;
            var added = _rows.FirstOrDefault(row => row.Id == id)
                ?? _rows.FirstOrDefault(row => !before.Contains(row.Id) && row.IsManual);
            ShowNotice(_library.UsesInstalledLibrary ? "Game added." : "Game added. Preview or Save to show your installed games.");
            if (added is not null && _view.Contains(added))
            {
                Games.SelectedItem = added;
                Games.ScrollIntoView(added);
            }
        }
        catch (ObjectDisposedException) { }
        catch (Exception exception) when (ManualGamePicker.IsAddFailure(exception))
        {
            if (!_detached) Fail(ManualGamePicker.FailureTitle, ManualGamePicker.FailureMessage);
        }
        finally
        {
            _busy = false;
            if (!_detached) RefreshPage();
        }
    }

    internal async Task RemoveAsync(LibraryGameRow row)
    {
        if (_library is null || Working || _detached || !row.IsManual) return;
        var message = $"Remove “{row.Title}” from your library? This happens now, even if you cancel Settings. The game's files stay on this PC.";
        var confirmed = ConfirmRemoval?.Invoke(message)
            ?? FluentDialog.Show(Window.GetWindow(this), message, "Remove from library", "Remove", cancellable: true);
        if (!confirmed || _detached) return;
        _busy = true;
        ShowNotice(null);
        UpdateActions();
        var index = _view.IndexOf(row);
        // Marked first so the refresh that follows the catalog change drops the row.
        _removed.Add(row.Id);
        try
        {
            var removed = await _library.RemoveManualAsync(row.Id);
            if (_detached) return;
            _detailEdits.Remove(row.Id);
            _savedIds.Remove(row.Id);
            _rows.Remove(row);
            if (_view.Count > 0) Games.SelectedIndex = Math.Clamp(index, 0, _view.Count - 1);
            ShowNotice(removed ? "Removed from your library." : "This game is already absent from the manual library.");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _removed.Remove(row.Id);
            if (!_detached && exception is not ObjectDisposedException)
                Fail("Could not finish removing game", "Refresh the library to check the current entry. Make sure the manual catalog is readable.");
        }
        finally
        {
            _busy = false;
            if (!_detached) RefreshPage();
        }
    }

    private void Fail(string title, string message)
    {
        ShowNotice(title + ". " + message);
        if (ShowError is not null) ShowError(title, message);
        else FluentDialog.Show(Window.GetWindow(this), message, title);
    }

    private void ShowNotice(string? text)
    {
        Notice.Text = text ?? "";
        Notice.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---- control events ----

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
    private void Reset_Click(object sender, RoutedEventArgs e) => ResetRequested?.Invoke(this, EventArgs.Empty);

    private void Installed_Changed(object sender, RoutedEventArgs e)
    {
        if (_updating || _view is null) return;
        UpdateSources();
        OnChanged();
    }

    private void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || _view is null) return;
        // Manual order keeps the direction for the next time usage sorting is chosen.
        _direction = SortBy.SelectedIndex switch
        {
            1 => UsageSortDirection.CenterOut,
            2 => UsageSortDirection.LeftToRight,
            3 => UsageSortDirection.RightToLeft,
            _ => _direction
        };
        UpdateMoveState();
        OnChanged();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (_view is not null) ApplyFilter();
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        // Escape clears the search before it can cancel the dialog.
        if (e.Key != Key.Escape || Search.Text.Length == 0) return;
        Search.Clear();
        e.Handled = true;
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (_view is not null) ApplyFilter();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (GamesPanel is null || SourcesPanel is null) return;
        var games = GamesTab.IsChecked == true;
        GamesPanel.Visibility = games ? Visibility.Visible : Visibility.Collapsed;
        SourcesPanel.Visibility = games ? Visibility.Collapsed : Visibility.Visible;
    }
}
