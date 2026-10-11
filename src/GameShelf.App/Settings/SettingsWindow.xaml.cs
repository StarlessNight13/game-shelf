using System.Collections.ObjectModel;
using System.Windows;
using GameShelf.App.Hosting;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;
using GameShelf.App.Controls;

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
    public bool IsSaving => _saving;

    public SettingsWindow(SettingsSession session, IReadOnlyList<GameEntry> games,
        IReadOnlyList<DesktopMonitor> monitors, Func<Task> applied)
    {
        InitializeComponent();
        _session = session; _applied = applied; _games = games; _monitors = monitors;
        _rows = [];
        Games.ItemsSource = _rows;
        Populate();
        Closing += (_, e) => { if (_saving) e.Cancel = true; };
    }

    private void Populate()
    {
        var current = _session.Current;
        Installed.IsChecked = current.InstalledLibrary;
        Desktop.IsChecked = current.DesktopMode;
        Dragging.IsChecked = current.EnableShelfDragging;
        Horizontal.Value = current.HorizontalPosition;
        Bottom.Value = current.BottomOffset;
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
                MonitorDevice = monitor, HorizontalPosition = Horizontal.Value, BottomOffset = Bottom.Value,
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
}
