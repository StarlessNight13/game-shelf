using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GameShelf.App.Playtime;
using GameShelf.App.Settings;
using GameShelf.Core.Catalog;
using GameShelf.Core.Playtime;
using GameShelf.Core.Settings;

/// <summary>The playtime service with a fake probe and clock, and its settings and history surfaces. No window is shown.</summary>
internal static class PlaytimeChecks
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026, 12, 24, 18, 0, 0, TimeSpan.Zero);
        internal TimeSpan Awake = TimeSpan.FromHours(1);
        public override DateTimeOffset GetUtcNow() => Now;
        internal void Pass(double seconds) { Now = Now.AddSeconds(seconds); Awake += TimeSpan.FromSeconds(seconds); }
    }

    private sealed class Probe : IPlaytimeProbe
    {
        internal IReadOnlyList<GameSighting>? Seen = [];
        internal int Calls;
        public IReadOnlyList<GameSighting>? Capture(PlaytimeTargets targets) { Calls++; return Seen; }
    }

    internal static async Task RunAsync(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "playtime")).FullName;
        GameEntry steam = new("steam:20", "Brass Tides", "STEAM", "#775533", Installation: new("steam", "20", folder, InstallationState.Installed));
        GameEntry epic = new("epic:E", "Ember Coast", "EPIC", "#775533", Installation: new("epic", "E", folder, InstallationState.Installed));
        IReadOnlyList<GameEntry>? games = null;
        var session = new SettingsSession(new JsonSettingsStore(Path.Combine(folder, "settings.json")), new IsolatedStartup());
        await session.LoadAsync();
        Check(session.Current.TrackPlaytime, "Playtime tracking must default to on.");
        var file = Path.Combine(folder, "playtime.json");
        var (clock, probe) = (new Clock(), new Probe());
        PlaytimeService Service() => new(new PlaytimeStore(file), probe, () => games, () => session.Saved, clock, () => clock.Awake);
        var service = Service();
        await service.LoadAsync();
        async Task PlayAsync(double seconds)
        {
            for (var passed = 0.0; passed < seconds; passed += 10) { clock.Pass(10); await service.PollAsync(); }
        }

        probe.Seen = [new("steam:20", null)];
        await service.PollAsync();
        Check(probe.Calls == 0, "Processes were read before the library was known.");
        games = [epic];
        await service.PollAsync();
        Check(probe.Calls == 0 && !service.CanObserve(epic) && service.CanObserve(steam), "An unobservable library must not be polled.");
        games = [steam, epic];
        await service.PollAsync();
        await PlayAsync(120);
        Check(service.Total("steam:20") is { ActiveSeconds: 120 } && File.ReadAllText(file).Contains("steam:20"), "A running session was not counted or saved.");

        // A failed look and an unsaved settings preview leave the session alone.
        probe.Seen = null;
        await PlayAsync(200);
        session.BeginPreview();
        session.Preview(session.Current with { TrackPlaytime = false });
        probe.Seen = [new("steam:20", null)];
        await PlayAsync(10);
        session.RollbackPreview();
        Check(service.Current("steam:20") is { ActiveSeconds: 330 } && service.Sessions("steam:20").Count == 0, "A failed look or a preview ended the session.");

        // Closing Game Shelf saves; starting again within minutes continues.
        clock.Pass(5);
        service.Dispose();
        service = Service();
        await service.LoadAsync();
        await PlayAsync(10);
        Check(service.Current("steam:20") is { ActiveSeconds: 345 }, "Restarting lost or split the session.");

        // Saved off: the session ends and nothing more is read.
        await session.SaveAsync(session.Current with { TrackPlaytime = false });
        Check((await new JsonSettingsStore(Path.Combine(folder, "settings.json")).LoadAsync()).Settings is { TrackPlaytime: false }, "The switch was not saved.");
        var calls = probe.Calls;
        await PlayAsync(100);
        Check(!service.IsTracking && probe.Calls == calls && service.Sessions("steam:20").Single().ActiveSeconds == 345, "Tracking went on after it was turned off.");
        await session.SaveAsync(session.Current with { TrackPlaytime = true });
        await PlayAsync(70);
        Check(service.Total("steam:20") is { Sessions: 2, ActiveSeconds: 405 }, "Tracking did not start again from now.");

        await SurfacesAsync(session, service, steam, epic);

        // A damaged file without a backup stops recording until it is cleared.
        service.Dispose();
        File.Delete(file + ".bak");
        await File.WriteAllTextAsync(file, "damaged");
        service = Service();
        await service.LoadAsync();
        await PlayAsync(100);
        Check(!service.IsTracking && service.Warning is not null && File.ReadAllText(file) == "damaged", "A damaged history was overwritten.");
        Check(await service.ClearAllAsync() && service.IsTracking && service.Warning is null, "Clearing did not restore tracking.");
        await PlayAsync(70);
        Check(service.Total("steam:20") is { ActiveSeconds: 60 }, "Recording did not restart after clearing.");
        service.Dispose();
    }

    private static async Task SurfacesAsync(SettingsSession session, PlaytimeService service, GameEntry steam, GameEntry epic)
    {
        static async Task SettleAsync() => await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        static T Find<T>(FrameworkElement owner, string name) => (T)owner.FindName(name);

        var history = new PlayHistoryWindow(service, steam) { ConfirmClear = _ => false };
        var list = Find<ListBox>(history, "SessionList");
        var status = Find<TextBlock>(history, "Status");
        Check(Find<TextBlock>(history, "TotalTime").Text == "6 m" && Find<TextBlock>(history, "SessionCount").Text == "2"
            && Find<TextBlock>(history, "LastPlayed").Text == "Now" && list.Items.Count == 2 && status.Visibility == Visibility.Collapsed,
            "The history window shows the wrong figures.");
        var rows = list.Items.Cast<PlaySessionRow>().ToArray();
        Check(rows[0].Session is null && rows[0].DeleteVisibility == Visibility.Collapsed && rows[1].Detail.StartsWith("5 m · ", StringComparison.Ordinal),
            "The running session must come first and cannot be deleted.");
        await history.DeleteAsync(rows[0]);
        await history.DeleteAsync(rows[1]);
        Check(list.Items.Count == 1 && service.Total("steam:20") is { Sessions: 1, ActiveSeconds: 60 }, "Deleting a session did not update the window.");
        await history.ClearAsync();
        Check(service.Total("steam:20") is not null, "Declining still cleared the history.");
        history.Close();
        var untracked = new PlayHistoryWindow(service, epic);
        Check(Find<TextBlock>(untracked, "Status").Text.Contains("launch executable") && !Find<Button>(untracked, "Clear").IsEnabled
            && Find<TextBlock>(untracked, "Empty").Visibility == Visibility.Visible, "An Epic game must say why it has no history.");
        untracked.Close();

        var dialog = new SettingsWindow(session, [steam, epic], [], () => Task.CompletedTask, playtime: service);
        var view = (LibrarySettingsView)dialog.FindName("LibraryView");
        var toggle = Find<CheckBox>(view, "TrackPlaytime");
        await SettleAsync();
        Check(toggle.IsChecked == true && !Find<Button>(dialog, "Save").IsEnabled && view.Rows.Single(row => row.Id == "steam:20").Detail == "Steam · 1 m"
            && view.Rows.Single(row => row.Id == "epic:E").Detail == "Epic Games", "The library page shows the wrong play time.");
        toggle.IsChecked = false;
        await SettleAsync();
        Check(Find<Button>(dialog, "Save").IsEnabled && !view.ApplyTo(session.Current).TrackPlaytime && session.Saved.TrackPlaytime,
            "The switch must wait in the draft.");
        view.ResetToDefaults();
        Check(toggle.IsChecked == false, "Resetting source options turned tracking on.");
        var steamToggle = Find<CheckBox>(view, "UseSteamPlaytime");
        Check(steamToggle.IsChecked == true, "Steam's figures must default to on.");
        steamToggle.IsChecked = false;
        Check(!view.ApplyTo(session.Current).UseSteamPlaytime && session.Saved.UseSteamPlaytime, "The Steam switch must wait in the draft.");
        string[] headers = [.. view.BuildMenu(view.Rows[0]).Items.OfType<MenuItem>().Where(item => item.IsEnabled).Select(item => (string)item.Header)];
        Check(headers.Contains("Play history…"), "The game menu lacks its history.");
        view.ConfirmClearHistory = _ => false;
        await view.ClearHistoryAsync();
        Check(service.Total("steam:20") is not null, "Declining still cleared all history.");
        view.ConfirmClearHistory = _ => true;
        await view.ClearHistoryAsync();
        Check(service.Total("steam:20") is null && view.Rows.All(row => row.Playtime is null), "Clearing all history left play time behind.");
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Closed += (_, _) => closed.TrySetResult();
        dialog.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(session.Current.TrackPlaytime && !session.IsPreviewing, "Cancel must keep the saved switch.");
    }

    private sealed class IsolatedStartup : GameShelf.App.Background.ILogonStartup
    {
        public bool IsEnabled => false;
        public void SetEnabled(bool enabled) { }
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
