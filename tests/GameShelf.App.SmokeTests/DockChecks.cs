using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.App.SmokeTests;

internal static class DockChecks
{
    internal static void Run()
    {
        var dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
        var games = Enumerable.Range(0, 400)
            .Select(i => new GameEntry($"fixture:{i}", $"Fixture {i}", "Fixture", "#384F63"))
            .ToArray();
        var launches = 0;
        dock.GameLaunchRequested += (_, _) => launches++;
        dock.SetGames(games);
        dock.Measure(dock.PreferredWindowSize);
        dock.Arrange(new Rect(dock.PreferredWindowSize));
        dock.UpdateLayout();

        Require(dock.RealizedGameCount < games.Length / 4,
            "A large Dock library must realize only the visible range plus overscan.");
        Require(dock.GetInteractiveBounds().Count > 0,
            "A populated Dock must expose a bounded interactive surface.");
        Require(launches == 0, "Displaying inert fixtures must not request launch.");

        dock.SetSuspended(true);
        Require(dock.IsSuspended && dock.GetInteractiveBounds().Count == 0 && !dock.IsFrameSubscribed,
            "Suspension must clear interactive bounds and animation callbacks.");
        dock.SetSuspended(false);
        dock.SetGames([]);
        dock.Measure(dock.PreferredWindowSize);
        dock.Arrange(new Rect(dock.PreferredWindowSize));
        dock.UpdateLayout();
        Require(dock.RealizedGameCount == 0 && dock.GetInteractiveBounds().Count > 0,
            "An empty Dock must retire game controls while keeping its Settings affordance interactive.");
        var emptySettings = Descendants<Button>(dock).Single(button => button.Content?.ToString() == "Add games in Settings");
        var settingsRequests = 0;
        dock.SettingsRequested += (_, _) => settingsRequests++;
        emptySettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(settingsRequests == 1, "The empty-state Settings affordance must emit one request.");
        Require(launches == 0, "Dock state changes must not launch fixture games.");
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) yield return typed;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
