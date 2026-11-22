using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using GameShelf.App.Controls;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    private static async Task CheckRegionInvalidationAsync(int queryBurst = 0)
    {
        var games = await new DemoGameLibrarySource().ScanAsync();
        foreach (var itemScale in new[] { 0.5, 0.75, 1.0, 1.5 })
        {
            var shelf = await CreateShelfAsync();
            shelf.ItemScale = itemScale;
            shelf.Menu = new ShelfMenu { MenuContent = new Button { Content = "Owned menu fixture" } };
            var child = new DesktopShelfWindow(shelf) { Left = 30, Top = 30 };
            child.CreateHandle();
            using var history = new NativeRegionHistory(child);
            var partialFrames = 0;
            string? coverageFailure = null;
            string? failureHistory = null;
            GameCase? target = null;
            EventHandler rendering = (_, _) =>
            {
                if (target is not { Expansion: > 0 and < 1 }) return;
                partialFrames++;
                if (coverageFailure is not null) return;
                // Rendering callbacks run outside the awaiting test's try/catch.
                // Retain the failing native assertion for the normal test report.
                try
                {
                    coverageFailure = FindCoverageFailure(child, shelf);
                    // Explicit diagnostic stress only; ordinary coverage checks
                    // retain their original observation frequency.
                    for (var query = 0; coverageFailure is null && query < queryBurst; query++)
                        _ = InRegion(child, new Point(1, 1));
                }
                catch (InvalidOperationException exception)
                {
                    coverageFailure = exception + "\nActive rendering callback stack:\n" + Environment.StackTrace;
                }
                if (coverageFailure is not null) failureHistory = history.Describe();
            };
            try
            {
                child.Show(); child.UpdateLayout(); await Task.Delay(100);
                target = Descendants<GameCase>(shelf).First();
                CompositionTarget.Rendering += rendering;
                target.SetExpanded(true); await Task.Delay(80);
                target.SetExpanded(false); await Task.Delay(80);
                target.SetExpanded(true); await Task.Delay(300);
                target.SetExpanded(false); await Task.Delay(300);
                Require(partialFrames >= 3 && coverageFailure is null,
                    $"Native hit coverage failed during reversal at item scale {itemScale}: {coverageFailure ?? "no intermediate frames"}.\n"
                    + failureHistory);
                CompositionTarget.Rendering -= rendering;

                shelf.SetGames(games.Reverse().Take(3).ToArray());
                child.UpdateLayout(); await Task.Delay(100);
                Require(shelf.GetInteractiveBounds().Count == 4, "Removed/reordered cases left stale interactive containers.");
                Require(FindCoverageFailure(child, shelf) is null, "Replacement cases escaped their native region.");
                shelf.SetGames([]); child.UpdateLayout(); await Task.Delay(100);
                Require(shelf.GetInteractiveBounds().Count == 1, "Empty catalog retained case bounds.");
                shelf.SetGames(games); child.UpdateLayout(); await Task.Delay(100);

                var oldMenu = shelf.Menu;
                shelf.Menu = new ShelfMenu { MenuContent = new Button { Content = "Replacement fixture" } };
                child.UpdateLayout(); await Task.Delay(100);
                // Detached visuals must not affect the current input region.
                oldMenu!.Appearance = oldMenu.Appearance with { Height = 90 };
                shelf.Menu.Appearance = shelf.Menu.Appearance with { Height = 44 };
                child.Height = shelf.Height + 8; child.UpdateLayout(); await Task.Delay(100); // Normally resized by the host.
                Require(FindCoverageFailure(child, shelf) is null, "Replacement menu escaped its native region.");
                shelf.Menu.Appearance = ShelfBoardAppearance.Default;
                child.Height = shelf.Height + 8; child.UpdateLayout(); await Task.Delay(100);

                var viewport = (ScrollViewer)shelf.FindName("Viewport");
                child.Width = 360 * itemScale; child.UpdateLayout(); await Task.Delay(100);
                viewport.ScrollToRightEnd(); child.UpdateLayout(); await Task.Delay(100);
                Require(FindCoverageFailure(child, shelf) is null, "Scroll/resize retained stale face positions.");
                Require(shelf.GetInteractiveBounds().Any(rect => rect.Height < 100), "Horizontal scrollbar was not retained.");
                viewport.ScrollToLeftEnd(); child.Width = 1040 * itemScale;
                var template = viewport.Template;
                viewport.Template = null; viewport.ApplyTemplate(); child.UpdateLayout(); await Task.Delay(50);
                viewport.Template = template; viewport.ApplyTemplate(); child.UpdateLayout(); await Task.Delay(100);
                Require(shelf.GetInteractiveBounds().Count >= 9 && FindCoverageFailure(child, shelf) is null,
                    "Viewport template reload retained detached visuals.");

                var first = shelf.GetInteractiveBounds()[1];
                child.Content = null; child.UpdateLayout(); await Task.Delay(100);
                Require(!InRegion(child, Center(first)), "Unloaded shelf retained a clickable native region.");
                child.Content = shelf; child.UpdateLayout(); await Task.Delay(100);
                Require(FindCoverageFailure(child, shelf) is null && InRegion(child, Center(shelf.GetInteractiveBounds()[1])),
                    "Reloaded shelf did not restore native input.");

                using var process = System.Diagnostics.Process.GetCurrentProcess();
                var gdiBefore = GetGuiResources(process.Handle, 0);
                for (var cycle = 0; cycle < 20; cycle++)
                {
                    child.SetIconBounds([new Rect(0, 0, 10 + cycle % 2, 10)]);
                    child.SetSuspended(true);
                    child.SetSuspended(false);
                    child.SetIconBounds([]);
                }
                await Task.Delay(100);
                var gdiAfter = GetGuiResources(process.Handle, 0);
                Require(gdiAfter <= gdiBefore + 2, "Region replacement/suspension leaked GDI objects.");
                Require(FindCoverageFailure(child, shelf) is null, "Repeated suspension left stale input.");
            }
            finally { CompositionTarget.Rendering -= rendering; child.Release(); }
        }
    }

    // Read actual current visuals independently of ShelfView's cached lookup.
    private static string? FindCoverageFailure(DesktopShelfWindow child, ShelfView shelf)
    {
        var viewport = Descendants<ScrollContentPresenter>(shelf).First();
        var clip = viewport.TransformToAncestor(shelf).TransformBounds(new Rect(viewport.RenderSize));
        var faces = Descendants<GameCase>(shelf).Cast<FrameworkElement>().Concat(shelf.Menu is null ? [] : new FrameworkElement[] { shelf.Menu });
        var occupied = Rect.Empty;
        foreach (var face in faces.Where(face => face.IsVisible))
        {
            var rect = face.TransformToAncestor(shelf).TransformBounds(new Rect(face.RenderSize));
            rect.Intersect(clip);
            if (rect.IsEmpty || rect.Width <= 2 || rect.Height <= 2) continue;
            foreach (var point in new[] { new Point(rect.Left + 1, rect.Top + 1), new Point(rect.Right - 1, rect.Top + 1),
                new Point(rect.Left + 1, rect.Bottom - 1), new Point(rect.Right - 1, rect.Bottom - 1) })
                if (!InRegion(child, point)) return $"Visible {face.GetType().Name} corner {point} is outside the native region";
            rect.Inflate(8, 8);
            occupied.Union(rect);
        }
        if (!occupied.IsEmpty)
        {
            var y = occupied.Top + occupied.Height / 2;
            foreach (var point in new[] { new Point(occupied.Left - 2, y), new Point(occupied.Right + 2, y) })
                if (InRegion(child, point)) return $"Empty space at {point} retains a stale clickable region";
        }
        return null;
    }
}
