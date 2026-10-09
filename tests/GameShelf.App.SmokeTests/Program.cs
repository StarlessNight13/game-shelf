using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Artwork;
using GameShelf.App.Controls;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.App.SmokeTests;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // These checks drive animation/focus explicitly. A runner's stationary pointer
        // must not open cases as layout moves underneath it; physical input is checked
        // separately by the actual desktop capture helpers.
        var shelf = new ShelfView { IsHitTestVisible = false };
        var window = new Window
        {
            Title = "Game Shelf visual checks", Width = 1040, Height = 544,
            Background = new SolidColorBrush(Color.FromRgb(32, 37, 44)), Content = shelf
        };
        window.Loaded += async (_, _) =>
        {
            try
            {
                CheckArtwork();
                var games = await new DemoGameLibrarySource().ScanAsync();
                shelf.SetGames(games);
                await Task.Delay(100);
                var cases = Descendants<GameCase>(shelf).ToArray();
                Require(cases.Length == games.Count, "Shelf dropped demo entries.");

                var first = cases[0];
                var restWidth = first.ActualWidth;
                var restHeight = first.ActualHeight;
                first.SetExpanded(true);
                await Task.Delay(70);
                var beforeReverse = first.Expansion;
                Require(beforeReverse is > 0 and < 1, "Opening never rendered an intermediate state.");
                first.SetExpanded(false);
                Require(Math.Abs(first.Expansion - beforeReverse) < 0.02, $"Reversal snapped from {beforeReverse:F4} to {first.Expansion:F4}.");
                await UntilAsync(() => Math.Abs(first.ActualWidth - restWidth) < 0.01 && Math.Abs(first.ActualHeight - restHeight) < 0.01);
                Require(Math.Abs(first.ActualWidth - restWidth) < 0.01 && Math.Abs(first.ActualHeight - restHeight) < 0.01,
                    "Reversal failed to restore packed-spine geometry.");

                // Repeated replacement must not accumulate clocks or leave a partially open face.
                for (var i = 0; i < 10; i++)
                {
                    first.SetExpanded(i % 2 == 0);
                    await Task.Delay(15);
                }
                await UntilAsync(() => first.Expansion == 0);
                Require(first.Expansion == 0, "Rapid reversal left a stale animation active.");

                window.Activate();
                Require(first.Focus(), "The case is not keyboard focusable.");
                await UntilAsync(() => first.Expansion == 1);
                window.UpdateLayout();
                Require(first.Expansion == 1, "Keyboard focus did not reveal the cover.");
                var followingX = cases[1].TransformToAncestor(shelf).Transform(new Point()).X;
                var expandedRight = first.TransformToAncestor(shelf).Transform(new Point(first.ActualWidth, 0)).X;
                Require(followingX >= expandedRight, "Expanded case overlaps the following spine.");
                Require(cases.Skip(1).All(c => c.Expansion == 0), "Focus expanded multiple cases.");
                Require(Panel.GetZIndex((UIElement)VisualTreeHelper.GetParent(first)) >
                    Panel.GetZIndex((UIElement)VisualTreeHelper.GetParent(cases[1])),
                    "Expanded face is not layered above adjacent item containers.");

                window.Width = 360;
                cases[^1].Focus();
                await Task.Delay(700);
                var viewport = Descendants<ScrollContentPresenter>(shelf).First();
                var visible = cases[^1].TransformToAncestor(viewport).TransformBounds(new Rect(cases[^1].RenderSize));
                Require(visible.Left >= -1 && visible.Right <= viewport.ActualWidth + 1,
                    "Keyboard focus failed to scroll the last expanded cover into view.");
                Require(visible.Top >= -1 && visible.Bottom <= viewport.ActualHeight + 1,
                    "Overflow viewport clips the lifted cover.");

                var invoked = false;
                shelf.CaseInvoked += (_, game) => invoked = game.IsDemo && game.LaunchTarget is null;
                cases[^1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(invoked, "Preview invocation bypassed the inert demo entry.");
                Console.WriteLine("PASS: WPF animation reversal, focus, adjacency, overflow and offline artwork.");
                result = 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
            }
            finally
            {
                window.Close();
                app.Shutdown(result);
            }
        };
        app.Run(window);
        return result;
    }

    private static void CheckArtwork()
    {
        var directory = Path.Combine(Path.GetTempPath(), "GameShelf-artwork-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            Require(PreviewArtwork.Load(directory, "demo-01", "cover") is null, "Missing art must fall back.");
            var path = Path.Combine(directory, "demo-01.cover.png");
            File.WriteAllText(path, "not an image");
            Require(PreviewArtwork.Load(directory, "demo-01", "cover") is null, "Corrupt art must fall back.");
            Require(PreviewArtwork.Load(directory, "../escape", "cover") is null, "Artwork IDs must not escape the sample folder.");
            Require(PreviewArtwork.Load(directory, "demo-01", "other") is null, "Unknown artwork faces must be rejected.");

            var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr32, null, new byte[16], 8);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
            var loaded = PreviewArtwork.Load(directory, "demo-01", "cover");
            Require(loaded is { IsFrozen: true }, "Local art did not fully load.");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            File.Delete(path);
            Require(loaded!.PixelWidth == 2 && loaded.PixelHeight == 2, "Small samples should not be enlarged during decode.");
            var pixels = new byte[loaded.PixelWidth * loaded.PixelHeight * 4];
            loaded.CopyPixels(pixels, loaded.PixelWidth * 4, 0);

            var wide = BitmapSource.Create(1200, 600, 96, 96, PixelFormats.Bgr32, null, new byte[1200 * 600 * 4], 1200 * 4);
            var wideEncoder = new PngBitmapEncoder();
            wideEncoder.Frames.Add(BitmapFrame.Create(wide));
            using (var stream = File.Create(path)) wideEncoder.Save(stream);
            var reduced = PreviewArtwork.Load(directory, "demo-01", "cover");
            Require(reduced is { PixelWidth: <= 588, PixelHeight: <= 884 }
                && Math.Abs((double)reduced.PixelWidth / reduced.PixelHeight - 2) < 0.01,
                "Decode bounds distorted the sample aspect ratio.");
            File.Delete(path);
            using (var stream = File.Create(path)) stream.SetLength(8 * 1024 * 1024 + 1);
            Require(PreviewArtwork.Load(directory, "demo-01", "cover") is null, "Oversized samples must fall back.");

        }
        finally
        {
            Directory.Delete(directory, true);
        }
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

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var elapsed = 0; elapsed < 3000; elapsed += 50)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        throw new InvalidOperationException("WPF did not settle within three seconds.");
    }
}
