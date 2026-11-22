using System.Windows;
using System.Windows.Controls;
using GameShelf.App.Controls;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    /// <summary>
    /// A shelf sized to <see cref="ShelfView.PreferredWidth"/> shows any one expanded cover without a
    /// horizontal scrollbar, keeps the original 1040-DIP floor and reports catalog, scale and board size changes.
    /// </summary>
    private static async Task CheckPreferredWidthAsync()
    {
        var games = Enumerable.Range(1, 30).Select(index => new GameEntry(
            $"width-{index:D2}", $"Width {index:D2}", "Width fixture", "#314659", IsDemo: true)).ToArray();
        var shelf = new ShelfView { IsHitTestVisible = false, Menu = new ShelfMenu { MenuContent = new Button { Content = "Width fixture" } } };
        var window = new Window
        {
            Title = "Game Shelf width checks", SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None, ShowActivated = false, Content = shelf
        };
        var changes = 0;
        shelf.PreferredSizeChanged += (_, _) => changes++;
        window.Show();
        try
        {
            shelf.SetGames(games.Take(4).ToArray());
            Require(Math.Abs(shelf.PreferredWidth - 1040) < 0.01, "Small shelves lost the 1040-DIP floor.");
            changes = 0;
            shelf.SetGames(games.Take(5).ToArray());
            Require(changes == 0, "A catalog change within the 1040-DIP floor reported a new preferred size.");
            shelf.SetGames(games);
            Require(changes == 1 && shelf.PreferredWidth > 1040, "A large catalog did not widen the shelf.");
            var wide = shelf.Menu!.Appearance with { Width = 3000 };
            shelf.Menu.Appearance = wide;
            Require(changes == 2 && Math.Abs(shelf.PreferredWidth - (3000 + 18)) < 0.01, "A wide fixed board did not widen the shelf.");
            shelf.Menu.Appearance = wide with { Width = 0 };
            foreach (var scale in new[] { 0.5, 0.75, 1.0, 1.5 })
            {
                shelf.ItemScale = scale;
                shelf.Width = shelf.PreferredWidth;
                window.UpdateLayout();
                await Task.Delay(50);
                var cases = Descendants<GameCase>(shelf).ToArray();
                var viewport = Descendants<ScrollViewer>(shelf).First();
                foreach (var gameCase in new[] { cases[0], cases[^1] })
                {
                    foreach (var other in cases) other.ResetExpansion();
                    gameCase.SetExpanded(true);
                    await UntilAsync(() => gameCase.Expansion == 1);
                    window.UpdateLayout();
                    Require(viewport.ExtentWidth <= viewport.ViewportWidth + 0.5
                            && viewport.ComputedHorizontalScrollBarVisibility != Visibility.Visible,
                        $"Expanded cover overflowed a preferred-width shelf at {scale:P0} ({viewport.ExtentWidth:F1} > {viewport.ViewportWidth:F1}).");
                }
                foreach (var other in cases) other.ResetExpansion();
            }
            Console.WriteLine("PASS: preferred shelf width fits an expanded cover without scrolling at 50/75/100/150%.");
        }
        finally { window.Close(); }
    }
}
