using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.IO;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

internal static class DockChecks
{
    internal static void Run()
    {
        var dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
        var traySurface = (Border)dock.FindName("TraySurface");
        var trayOutline = (Border)dock.FindName("TrayOutline");
        Require(dock.FindName("TrayHighlight") is null
            && trayOutline.BorderBrush is SolidColorBrush outlineBrush
            && outlineBrush.Color == Color.FromRgb(0x25, 0x29, 0x2D),
            "The Dock tray outline must not draw a light highlight line along its top edge.");
        foreach (var token in new[] { "DockBaseBrush", "DockElevatedBrush", "DockMutedBrush", "DockBorderSolidBrush", "DockPrimaryBrush", "DockBrandBrush", "DockAccentBrush" })
            Require(dock.Resources.Contains(token), $"The Dock resource dictionary must expose the {token} palette token.");
        var frostedTray = dock.Resources["DockTrayBrush"];
        var frostedBrush = frostedTray as SolidColorBrush;
        Require(frostedBrush is not null && frostedBrush.Color == Color.FromArgb(0xB8, 0x09, 0x0A, 0x0B)
            && traySurface.Effect is null,
            "The Dock tray must default to the translucent obsidian tint without claiming desktop backdrop blur.");
        dock.FrostedGlass = false;
        var classicTray = dock.Resources["DockTrayBrush"];
        Require(classicTray is SolidColorBrush classicBrush && classicBrush.Color != frostedBrush!.Color
            && classicBrush.Color == Color.FromRgb(0x10, 0x12, 0x14)
            && !ReferenceEquals(frostedTray, classicTray) && traySurface.Effect is null,
            "The classic Dock tray must use the distinct opaque elevated obsidian finish.");
        dock.FrostedGlass = true;
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"], frostedTray) && traySurface.Effect is null,
            "Re-enabling the translucent Dock tray did not restore its finish.");
        var tray = (Grid)dock.FindName("Tray");
        Require(!dock.ShadowEnabled && Math.Abs(dock.ShadowOpacity - UserSettings.DefaultDockShadowOpacity) < 0.0001
            && tray.Effect is null,
            "The Dock tray must default to no shadow so the clipped edge is not drawn.");
        dock.ShadowOpacity = 0.4;
        dock.ShadowEnabled = true;
        Require(tray.Effect is DropShadowEffect shadow
            && shadow.BlurRadius + shadow.ShadowDepth <= 8
            && Math.Abs(shadow.Opacity - 0.4) < 0.0001,
            "Enabling the Dock tray shadow must keep the shadow within the bottom gutter at the configured opacity.");
        dock.TrayStyle = DockStyle.Connected;
        Require(tray.Effect is null, "The Connected Dock style must omit the tray shadow.");
        dock.TrayStyle = DockStyle.Separate;
        Require(tray.Effect is DropShadowEffect { Opacity: var restoredOpacity } && Math.Abs(restoredOpacity - 0.4) < 0.0001,
            "Returning to the Separate Dock style must restore the tray shadow.");
        dock.ShadowOpacity = 2;
        Require(dock.ShadowOpacity == 1 && tray.Effect is DropShadowEffect { Opacity: 1 },
            "Dock shadow opacity must clamp to the supported maximum.");
        dock.ShadowOpacity = double.NaN;
        Require(Math.Abs(dock.ShadowOpacity - UserSettings.DefaultDockShadowOpacity) < 0.0001,
            "Non-finite Dock shadow opacity must fall back to the default.");
        dock.ShadowEnabled = false;
        Require(tray.Effect is null, "Disabling the Dock tray shadow must remove its effect.");
        var games = Enumerable.Range(0, 400)
            .Select(i => new GameEntry(i == 0 ? "fixture-0" : $"fixture:{i}", $"Fixture {i}", "Fixture", "#384F63"))
            .ToArray();
        var artworkDirectory = Path.Combine(Path.GetTempPath(), $"GameShelf-Dock-Edges-{Guid.NewGuid():N}");
        Directory.CreateDirectory(artworkDirectory);
        SaveSolidCover(Path.Combine(artworkDirectory, "fixture-0.cover.png"), 120, 80);
        var launches = 0;
        dock.GameLaunchRequested += (_, _) => launches++;
        dock.SetGames(games, artworkDirectory);
        dock.Measure(dock.PreferredWindowSize);
        dock.Arrange(new Rect(dock.PreferredWindowSize));
        dock.UpdateLayout();

        Require(!dock.BackdropBounds.IsEmpty && dock.BackdropBounds.Width > 0 && dock.BackdropBounds.Height > 0,
            "A visible Dock tray must publish its material bounds.");

        Require(dock.RealizedGameCount < games.Length / 4,
            "A large Dock library must realize only the visible range plus overscan.");
        Require(dock.GetInteractiveBounds().Count > 0,
            "A populated Dock must expose a bounded interactive surface.");
        var icon = Descendants<Button>(dock).First();
        Require(icon.Template.FindName("StateRing", icon) is Border { IsHitTestVisible: false }
            && icon.Template.FindName("FocusRing", icon) is Border,
            "The production icon template must provide non-interactive hover/active and keyboard focus rings.");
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
        Require(Math.Abs(clip.RadiusX - middleRadius) < 0.01,
            "Dock artwork must remain circular through magnification.");
        DockView.UpdateIconViewport(icon, 40, 2.25);
        var faceClip = face.Clip as RectangleGeometry
            ?? throw new InvalidOperationException("The production Dock template must have a geometry clip.");
        Require(face.CornerRadius.TopLeft == faceClip.RadiusX,
            "The face chrome must follow the actual animated clip radius.");
        Require(((Border)icon.Template.FindName("LaunchRing", icon)!).CornerRadius.TopLeft < faceClip.RadiusX,
            "The launch ring must follow the animated face radius.");
        Require(face.BorderThickness == new Thickness(0), "The production Dock face must not inset artwork with a border.");
        CheckProductionArtworkEdges(icon, face, 40, 1);
        CheckProductionArtworkEdges(icon, face, 40, 2.25);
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
        Directory.Delete(artworkDirectory, recursive: true);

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

    private static void CheckProductionArtworkEdges(Button icon, Border face, double size, double scale)
    {
        DockView.UpdateIconViewport(icon, size, scale);
        face.Measure(new Size(size, size));
        face.Arrange(new Rect(0, 0, size, size));
        face.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)size, (int)size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(face);
        var pixels = new byte[(int)size * (int)size * 4];
        bitmap.CopyPixels(pixels, (int)size * 4, 0);
        var inset = 4;
        foreach (var (x, y) in new[] { ((int)size / 2, inset), ((int)size / 2, (int)size - 1 - inset),
                     (inset, (int)size / 2), ((int)size - 1 - inset, (int)size / 2) })
        {
            var offset = (y * (int)size + x) * 4;
            Require(pixels[offset + 3] > 245 && Math.Abs(pixels[offset] - 103) < 8
                && Math.Abs(pixels[offset + 1] - 69) < 8 && Math.Abs(pixels[offset + 2] - 35) < 8,
                $"Production Dock artwork must fill the {scale:0.##}x face near each mask edge; sample ({x},{y}) was BGRA {pixels[offset]},{pixels[offset + 1]},{pixels[offset + 2]},{pixels[offset + 3]}.");
        }
        var corner = 0;
        Require(pixels[corner + 3] == 0, "Production Dock artwork must remain clipped outside the rounded mask.");
    }

    private static void SaveSolidCover(string path, int width, int height)
    {
        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 103; pixels[i + 1] = 69; pixels[i + 2] = 35; pixels[i + 3] = 255;
        }
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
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
