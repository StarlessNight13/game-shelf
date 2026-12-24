using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GameShelf.App.Controls;
using GameShelf.Core.Catalog;
using GameShelf.Core.Playtime;

namespace GameShelf.App.Playtime;

/// <summary>A row of the list; the running session has no record yet and cannot be deleted.</summary>
internal sealed record PlaySessionRow(PlaySession? Session, string When, string Detail)
{
    public Visibility DeleteVisibility => Session is null ? Visibility.Collapsed : Visibility.Visible;
    public string AutomationName => When + ", " + Detail;

    internal static PlaySessionRow Of(PlaySession session)
    {
        var (start, end) = (session.StartedUtc.ToLocalTime(), session.EndedUtc.ToLocalTime());
        var when = start.Date == end.Date ? $"{start:d}, {start:t} – {end:t}" : $"{start:d}, {start:t} – {end:d}, {end:t}";
        return new(session, when, PlaytimeText.Duration(session.ActiveSeconds)
            + (session.End == PlaySessionEnd.Interrupted ? " · Tracking stopped before the game did" : ""));
    }

    internal static PlaySessionRow Of(OpenPlaySession session) =>
        new(null, $"{session.StartedUtc.ToLocalTime():d}, {session.StartedUtc.ToLocalTime():t} – now", PlaytimeText.Duration(session.ActiveSeconds) + " · Playing");
}

/// <summary>One game's totals and sessions. Deleting takes effect at once and is independent of settings drafts.</summary>
public partial class PlayHistoryWindow : Window
{
    private readonly PlaytimeService _playtime;
    private readonly GameEntry _game;
    /// <summary>Replaces the confirmation for clearing the game's history.</summary>
    internal Func<string, bool>? ConfirmClear { get; set; }

    public PlayHistoryWindow(PlaytimeService playtime, GameEntry game)
    {
        InitializeComponent();
        WindowTitleBarChrome.Attach(this);
        (_playtime, _game) = (playtime, game);
        GameTitle.Text = game.Title;
        GameTitle.ToolTip = game.Title;
        playtime.Changed += Playtime_Changed;
        Closed += (_, _) => playtime.Changed -= Playtime_Changed;
        Refresh();
    }

    private void Playtime_Changed(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        var total = _playtime.Total(_game.Id);
        TotalTime.Text = total is null ? "None" : PlaytimeText.Duration(total.ActiveSeconds);
        var current = _playtime.Current(_game.Id);
        LastPlayed.Text = current is not null ? "Now" : total is null ? "Never" : total.LastPlayedUtc == default ? "Unknown" : total.LastPlayedUtc.ToLocalTime().ToString("d");
        SessionCount.Text = (total?.Sessions ?? 0).ToString();
        var rows = _playtime.Sessions(_game.Id).Select(PlaySessionRow.Of);
        if (current is not null) rows = rows.Prepend(PlaySessionRow.Of(current));
        var index = SessionList.SelectedIndex;
        SessionList.ItemsSource = rows.ToArray();
        if (index >= 0 && SessionList.Items.Count > 0) SessionList.SelectedIndex = Math.Min(index, SessionList.Items.Count - 1);
        Empty.Visibility = SessionList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Clear.IsEnabled = _playtime.Recorded(_game.Id) is not null;
        ShowStatus(_playtime.Warning
            ?? (_playtime.IsSample ? "Sample data for development. Nothing here was played or is saved."
                : !_playtime.IsTracking ? "Playtime tracking is off. Turn it on under Settings → Library & sources."
                : !_playtime.CanObserve(_game) ? "This game cannot be tracked by itself. Choose its launch executable under Edit metadata to record it."
                : _playtime.Steam(_game.Id) is not null ? "Total time and last played include Steam's own figures. The sessions are what Game Shelf recorded."
                : null));
    }

    private void ShowStatus(string? text)
    {
        Status.Text = text ?? "";
        Status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PlaySessionRow row }) await DeleteAsync(row);
    }

    private async void SessionList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || e.IsRepeat || SessionList.SelectedItem is not PlaySessionRow row) return;
        e.Handled = true;
        await DeleteAsync(row);
    }

    internal async Task DeleteAsync(PlaySessionRow row)
    {
        if (row.Session is not null) await _playtime.DeleteAsync(row.Session);
    }

    private async void Clear_Click(object sender, RoutedEventArgs e) => await ClearAsync();

    internal async Task ClearAsync()
    {
        var message = $"Delete the play time and all sessions of “{_game.Title}”? This cannot be undone.";
        if (ConfirmClear?.Invoke(message) ?? FluentDialog.Show(this, message, "Clear history", "Clear", cancellable: true))
            await _playtime.ClearAsync(_game.Id);
    }
}
