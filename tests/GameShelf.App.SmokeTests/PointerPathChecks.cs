using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    private static async Task CheckPointerPathAsync(ShelfView shelf, Window window, IReadOnlyList<GameEntry> games)
    {
        var seam = typeof(ShelfView).GetMethod("FindCaseNearSeam", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Point, GameCase?>>(shelf);
        var viewport = Descendants<ScrollViewer>(shelf).First();
        var overflow = Enumerable.Range(0, 50).Select(index => new GameEntry(
            $"pointer-demo-{index}", $"Pointer Demo {index}", "Synthetic fixture", "#314659", IsDemo: true)).ToArray();
        Keyboard.ClearFocus();
        foreach (var scale in new[] { 0.5, 0.75, 1.0, 1.5 })
        {
            shelf.ItemScale = scale;
            foreach (var catalog in new[] { games, games.Reverse().ToArray(), games.Take(2).ToArray(), overflow, games })
            {
                shelf.SetGames(catalog);
                await Task.Delay(50);
                window.UpdateLayout();
                CheckSeams(); // Warm the mapping before geometry/lifecycle changes.
                var cases = Descendants<GameCase>(shelf).ToArray();
                cases[0].SetExpanded(true);
                HoldPartialClock(cases[0], GameCase.ExpansionProperty);
                window.UpdateLayout();
                CheckSeams();
                cases[0].SetExpanded(false);
                HoldPartialClock(cases[0], GameCase.ExpansionProperty);
                window.UpdateLayout();
                CheckSeams();
                foreach (var gameCase in cases) gameCase.ResetExpansion();
                viewport.ScrollToRightEnd();
                window.UpdateLayout();
                CheckSeams();
                viewport.ScrollToLeftEnd();
                window.UpdateLayout();
                CheckSeams();
            }
        }
        // Template replacement regenerates the viewport and its descendant identities.
        var template = viewport.Template;
        viewport.Template = null;
        window.UpdateLayout();
        Require(seam(new Point(20, 2)) is null, "An absent viewport retained detached case identities.");
        viewport.Template = template;
        viewport.ApplyTemplate();
        window.UpdateLayout();
        CheckSeams();
        window.Content = null;
        window.UpdateLayout();
        await UntilAsync(() => !shelf.IsLoaded);
        Require(seam(new Point(20, 2)) is null, "An unloaded shelf retained detached case identities.");
        window.Content = shelf;
        window.UpdateLayout();
        await UntilAsync(() => shelf.IsLoaded);
        CheckSeams();
        Require(!shelf.IsPointerTracking, "Mapping invalidation started idle pointer polling.");
        shelf.ItemScale = 1;
        shelf.SetGames(games);
        await Task.Delay(50);
        window.UpdateLayout();

        void CheckSeams()
        {
            // Expansion changes panel z-order, so visual traversal is not catalog
            // order. Resolve overlapping inflated seams in the item's logical order.
            var items = ((ItemsControl)shelf.FindName("Cases")).Items.Cast<GameCasePresentation>().ToArray();
            var faces = Descendants<GameCase>(shelf).OrderBy(gameCase =>
                Array.IndexOf(items, (GameCasePresentation)gameCase.DataContext)).Select(gameCase =>
                (Case: gameCase, Bounds: gameCase.TransformToAncestor(shelf).TransformBounds(new Rect(gameCase.RenderSize)))).ToArray();
            foreach (var face in faces)
            {
                var y = face.Bounds.Top + face.Bounds.Height / 2;
                foreach (var x in new[] { face.Bounds.Left - 2.01, face.Bounds.Left - 1.99, face.Bounds.Left + 1,
                    face.Bounds.Right - 1, face.Bounds.Right + 1.99, face.Bounds.Right + 2.01 })
                {
                    var point = new Point(x, y);
                    var expected = faces.FirstOrDefault(candidate =>
                    {
                        var bounds = candidate.Bounds;
                        bounds.Inflate(2, 0);
                        return bounds.Contains(point);
                    }).Case;
                    var found = seam(point);
                    Require(ReferenceEquals(found, expected),
                        $"Seam lookup lost geometry/order at scale {shelf.ItemScale}, point {point}: expected {(expected?.DataContext as GameCasePresentation)?.Game.Id}, found {(found?.DataContext as GameCasePresentation)?.Game.Id}.");
                }
            }
            Require(seam(new Point(20, 2)) is null, "Empty shelf space belongs to a case.");
        }
    }
}
