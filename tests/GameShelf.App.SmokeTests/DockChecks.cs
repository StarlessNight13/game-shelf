using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
        var icon = Descendants<Button>(dock).First();
        var face = (Border)icon.Template.FindName("Face", icon)!;
        void CheckRestClip(double size, string stage)
        {
            var geometry = (RectangleGeometry)face.Clip;
            Require(geometry.Rect.Width == size && geometry.Rect.Height == size &&
                    geometry.RadiusX == size / 2 && geometry.RadiusY == size / 2,
                $"Dock rest clip must match {size} DIP {stage}: {geometry.Rect}, radius {geometry.RadiusX}.");
        }
        void ResizeAndCheck(double size)
        {
            dock.IconSize = size;
            CheckRestClip(size, "immediately after resize");
            dock.Measure(dock.PreferredWindowSize);
            dock.Arrange(new Rect(dock.PreferredWindowSize));
            dock.UpdateLayout();
            CheckRestClip(size, "after layout");
        }
        ResizeAndCheck(64);
        DockView.UpdateIconViewport(icon, 64, 2.25);
        Require(face.CornerRadius.TopLeft == ((RectangleGeometry)face.Clip).RadiusX &&
                ((Border)icon.Template.FindName("LaunchRing", icon)).CornerRadius.TopLeft < face.CornerRadius.TopLeft,
            "Face and launch ring chrome must follow the actual animated clip radius.");
        ResizeAndCheck(32);
        dock.IconSize = 40;
        Require(face.Clip is RectangleGeometry { Rect.Width: > 0, RadiusX: > 0 },
            $"Dock artwork clip was {face.Clip?.GetType().Name ?? "null"} rect={((face.Clip as RectangleGeometry)?.Rect.ToString() ?? "n/a")} radius={((face.Clip as RectangleGeometry)?.RadiusX.ToString() ?? "n/a")} size={face.ActualWidth}x{face.ActualHeight}.");
        var image = new Image { Source = CreateFixtureImage(80, 40), Stretch = Stretch.UniformToFill };
        var renderedFace = new Border { Width = 80, Height = 80, Clip = new RectangleGeometry(), Child = image };
        DockView.UpdateArtworkClip(renderedFace, 1);
        var clip = (RectangleGeometry)renderedFace.Clip;
        Require(Math.Abs(clip.RadiusX - 40) < 0.01,
            "The resting artwork clip must be circular at the base size.");
        DockView.UpdateArtworkClip(renderedFace, 1.625);
        var middleRadius = clip.RadiusX;
        DockView.UpdateArtworkClip(renderedFace, 2.25);
        Require(clip.RadiusX < middleRadius, "Spring growth must morph the circle toward a rounded square.");
        DockView.UpdateIconViewport(icon, 40, 2.25);
        var faceClip = face.Clip as RectangleGeometry
            ?? throw new InvalidOperationException("The production Dock template must have a geometry clip.");
        Require(face.CornerRadius.TopLeft == faceClip.RadiusX,
            "The face chrome must follow the actual animated clip radius.");
        Require(((Border)icon.Template.FindName("LaunchRing", icon)!).CornerRadius.TopLeft < faceClip.RadiusX,
            "The launch ring must follow the animated face radius.");
        renderedFace.Measure(new Size(80, 80));
        renderedFace.Arrange(new Rect(0, 0, 80, 80));
        renderedFace.UpdateLayout();
        var bitmap = new RenderTargetBitmap(80, 80, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(renderedFace);
        var pixels = new byte[80 * 80 * 4];
        bitmap.CopyPixels(pixels, 80 * 4, 0);
        Require(pixels[3] == 0 && pixels[(40 * 80 + 40) * 4 + 3] > 0,
            "The rendered icon must clip artwork corners while retaining its center.");
        DockView.UpdateArtworkClip(renderedFace, 1);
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

    private static WriteableBitmap CreateFixtureImage(int width, int height)
    {
        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var offset = (y * width + x) * 4;
            pixels[offset] = (byte)(x < width / 2 ? 20 : 240);
            pixels[offset + 1] = (byte)(y < height / 2 ? 50 : 210);
            pixels[offset + 2] = 100;
            pixels[offset + 3] = 255;
        }
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        return bitmap;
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
