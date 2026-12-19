using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.IO;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.LaunchAnimations;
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
        // DockBackgroundSpec contract: defaults mirror UserSettings and From projects them.
        Require(DockBackgroundSpec.Default.Equals(new DockBackgroundSpec(
                DockBackgroundKind.Mica, "#101214", 0.72, "#101214", 0.72, 0.5)),
            "DockBackgroundSpec.Default must mirror the UserSettings dock background defaults.");
        var projected = DockBackgroundSpec.From(new UserSettings
        {
            DockBackground = DockBackgroundKind.CustomAcrylic, DockBackgroundCustomColor = "#A1B2C3",
            DockBackgroundCustomOpacity = 0.25, DockBackgroundCustomTintColor = "#FEDCBA",
            DockBackgroundCustomTintOpacity = 0.33, DockBackgroundCustomLuminosity = 0.9
        });
        Require(projected.Equals(new DockBackgroundSpec(
                DockBackgroundKind.CustomAcrylic, "#A1B2C3", 0.25, "#FEDCBA", 0.33, 0.9)),
            "DockBackgroundSpec.From must project every dock background setting.");

        DockBackgroundSpec Spec(DockBackgroundKind kind, string color = "#203040", double opacity = 0.5,
            string tint = "#203040", double tintOpacity = 0.5, double luminosity = 0.5) =>
            new(kind, color, opacity, tint, tintOpacity, luminosity);

        var transparent = DockAppearance.ResolveBackground(Spec(DockBackgroundKind.Transparent));
        Require(ReferenceEquals(transparent, Brushes.Transparent),
            "Transparent must resolve to no tray fill while outline and content remain.");
        var solid = ColorOf(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.Solid)));
        Require(solid == Color.FromArgb(0xFF, 0x10, 0x12, 0x14),
            "Solid must resolve to the fully opaque elevated obsidian tray.");
        var mica = ColorOf(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.Mica)));
        var micaAlt = ColorOf(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.MicaAlt)));
        Require(mica == Color.FromArgb(0xB8, 0x09, 0x0A, 0x0B)
            && micaAlt != mica && micaAlt.A > mica.A,
            "Mica Alt must be a distinguishable, stronger fallback than Mica.");
        var acrylic = ColorOf(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.Acrylic)));
        var acrylicThin = ColorOf(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.AcrylicThin)));
        Require(acrylic != mica && acrylicThin != acrylic
            && acrylicThin.A < acrylic.A && LuminanceSum(acrylicThin) > LuminanceSum(acrylic),
            "Acrylic Thin must be more transparent and lighter than Acrylic, and both distinct from Mica.");
        foreach (var kind in new[] { DockBackgroundKind.Solid, DockBackgroundKind.Mica, DockBackgroundKind.MicaAlt,
                     DockBackgroundKind.Acrylic, DockBackgroundKind.AcrylicThin, DockBackgroundKind.CustomColor,
                     DockBackgroundKind.CustomAcrylic })
            Require(DockAppearance.ResolveBackground(Spec(kind)).IsFrozen,
                $"The resolved {kind} brush must be frozen so it can be shared without per-frame allocation.");
        Require(ReferenceEquals(DockAppearance.ResolveBackground(DockBackgroundSpec.Default),
                DockAppearance.ResolveBackground(DockBackgroundSpec.Default))
            && ReferenceEquals(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "#FF0000", 0.25)),
                DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "#FF0000", 0.25))),
            "Repeated resolution of the same spec must reuse cached frozen brushes.");
        // Raw-spec cache: repeated custom resolution (including a distinct
        // string instance with equal content, a malformed color and a
        // non-finite opacity) must hit the cache and reuse the frozen brush
        // instead of reparsing/reallocating. A different opacity resolves
        // to a different cached brush, while inputs resolving to the same
        // ARGB value share one brush through the second-level cache.
        Require(ReferenceEquals(DockAppearance.ResolveBackground(
                    Spec(DockBackgroundKind.CustomAcrylic, tint: "#FF8000", tintOpacity: 0.5, luminosity: 0.25)),
                DockAppearance.ResolveBackground(
                    Spec(DockBackgroundKind.CustomAcrylic, tint: new string("#FF8000".ToCharArray()), tintOpacity: 0.5, luminosity: 0.25)))
            && ReferenceEquals(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "not-a-color", double.NaN)),
                DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "not-a-color", double.NaN)))
            && ReferenceEquals(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, null!, 0.5)),
                DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, null!, 0.5))),
            "Repeated custom/invalid resolution must reuse the raw-spec cached frozen brush.");
        Require(!ReferenceEquals(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "#FF0000", 0.25)),
                DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "#FF0000", 0.5)))
            && ReferenceEquals(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "#FF0000", 1)),
                DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "#FFFF0000", 1))),
            "Distinct opacities must not share a brush, but inputs resolving to the same ARGB color must.");

        var custom = ColorOf(DockAppearance.ResolveBackground(
            Spec(DockBackgroundKind.CustomColor, "#FF0000", 0.25)));
        Require(custom == Color.FromArgb(64, 0xFF, 0, 0),
            "CustomColor must parse the hex color and apply the custom opacity as alpha.");
        var tintMid = ColorOf(DockAppearance.ResolveBackground(
            Spec(DockBackgroundKind.CustomAcrylic, tint: "#FF8000", tintOpacity: 0.5, luminosity: 0.5)));
        Require(tintMid == Color.FromArgb(128, 0xFF, 0x80, 0),
            "CustomAcrylic at mid luminosity must keep the tint and apply tint opacity as alpha.");
        var tintDark = ColorOf(DockAppearance.ResolveBackground(
            Spec(DockBackgroundKind.CustomAcrylic, tint: "#FF8000", tintOpacity: 0.5, luminosity: 0)));
        var tintLight = ColorOf(DockAppearance.ResolveBackground(
            Spec(DockBackgroundKind.CustomAcrylic, tint: "#FF8000", tintOpacity: 0.5, luminosity: 1)));
        Require(LuminanceSum(tintDark) < LuminanceSum(tintMid) && LuminanceSum(tintLight) > LuminanceSum(tintMid)
            && tintDark.A == tintMid.A && tintLight.A == tintMid.A,
            "CustomAcrylic luminosity must visibly darken/lighten the tint without changing its alpha.");

        // Malformed render-time input falls back safely instead of throwing.
        var invalidColor = ColorOf(DockAppearance.ResolveBackground(
            Spec(DockBackgroundKind.CustomColor, "not-a-color", double.NaN)));
        Require(invalidColor == Color.FromArgb(184, 0x10, 0x12, 0x14),
            "An invalid custom color/non-finite opacity must fall back to the default tray color and opacity.");
        Require(ColorOf(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "#112233", 2))).A == 255
            && ColorOf(DockAppearance.ResolveBackground(Spec(DockBackgroundKind.CustomColor, "#112233", -1))).A == 0,
            "Out-of-range custom opacity must clamp to 0–1 at render time.");
        var invalidTint = ColorOf(DockAppearance.ResolveBackground(
            Spec(DockBackgroundKind.CustomAcrylic, tint: "#GGGGGG", tintOpacity: double.PositiveInfinity, luminosity: double.NaN)));
        Require(invalidTint == Color.FromArgb(184, 0x10, 0x12, 0x14),
            "An invalid custom tint/non-finite values must fall back to the default tray tint at mid luminosity.");
        Require(ReferenceEquals(DockAppearance.ResolveBackground(Spec((DockBackgroundKind)99)),
                DockAppearance.ResolveBackground(Spec(DockBackgroundKind.Mica))),
            "An undefined dock background kind must fall back to the Mica material.");
        foreach (var kind in Enum.GetValues<DockBackgroundKind>())
            Require(ReferenceEquals(DockAppearance.ResolveBackground(Spec(kind), highContrast: true),
                    SystemColors.WindowBrush),
                $"High contrast must override the {kind} material with the system window brush.");

        // Live BackgroundSpec changes on the view, with high contrast forced deterministically.
        var highContrastField = typeof(DockView).GetField("_highContrast", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("DockView must expose its high-contrast state to this fixture.");
        void SetHighContrast(bool value) => highContrastField.SetValue(dock, value);
        // Simulate the live transition UpdateSystemSettings performs when the
        // system high-contrast flag flips: set the state, then re-apply the
        // theme. This exercises ApplyTheme's override/restore branches
        // without depending on the host's actual high-contrast setting.
        var applyTheme = typeof(DockView).GetMethod("ApplyTheme", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("DockView must expose its theme application to this fixture.");
        void ApplyLiveTheme() => applyTheme.Invoke(dock, null);
        var radiusBefore = traySurface.CornerRadius;
        SetHighContrast(false);
        Require(dock.BackgroundSpec.Equals(DockBackgroundSpec.Default),
            "A new DockView must start from DockBackgroundSpec.Default.");
        dock.BackgroundSpec = DockBackgroundSpec.Default with { Kind = DockBackgroundKind.Solid };
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"],
                DockAppearance.ResolveBackground(dock.BackgroundSpec))
            && traySurface.Effect is null && traySurface.CornerRadius == radiusBefore,
            "Changing BackgroundSpec must immediately update the tray surface without shape changes.");
        dock.BackgroundSpec = DockBackgroundSpec.Default with { Kind = DockBackgroundKind.Transparent };
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"], Brushes.Transparent)
            && trayOutline.BorderBrush is SolidColorBrush liveOutline && liveOutline.Color == Color.FromRgb(0x25, 0x29, 0x2D)
            && traySurface.Effect is null && traySurface.CornerRadius == radiusBefore,
            "Transparent must clear only the tray fill, preserving outline, radius and effect-free surface.");
        dock.BackgroundSpec = DockBackgroundSpec.Default;
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"],
                DockAppearance.ResolveBackground(DockBackgroundSpec.Default)),
            "Restoring the default spec must restore the Mica fallback on the live view.");
        SetHighContrast(true);
        ApplyLiveTheme();
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"], SystemColors.WindowBrush)
                && ReferenceEquals(dock.Resources["DockTrayBorderBrush"], SystemColors.WindowTextBrush)
                && traySurface.Effect is null && traySurface.CornerRadius == radiusBefore,
            "Entering high contrast must immediately override tray fill and border with system brushes.");
        dock.BackgroundSpec = DockBackgroundSpec.Default with { Kind = DockBackgroundKind.Solid };
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"], SystemColors.WindowBrush),
            "Changing BackgroundSpec while high contrast is active must still use the system window brush.");
        dock.BackgroundSpec = DockBackgroundSpec.Default with { Kind = DockBackgroundKind.Acrylic };
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"], SystemColors.WindowBrush)
                && ReferenceEquals(dock.Resources["DockTrayBorderBrush"], SystemColors.WindowTextBrush),
            "High contrast must keep winning over later BackgroundSpec changes.");
        SetHighContrast(false);
        ApplyLiveTheme();
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"],
                    DockAppearance.ResolveBackground(DockBackgroundSpec.Default with { Kind = DockBackgroundKind.Acrylic }))
                && ReferenceEquals(dock.Resources["DockTrayBorderBrush"], DockAppearance.TrayBorderBrush()),
            "Leaving high contrast must immediately restore the selected material and normal tray border.");
        dock.BackgroundSpec = DockBackgroundSpec.Default with { Kind = DockBackgroundKind.Solid };
        Require(ColorOf((Brush)dock.Resources["DockTrayBrush"]) == Color.FromArgb(0xFF, 0x10, 0x12, 0x14),
            "Leaving the forced high-contrast state must restore the selected material on the next change.");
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

        // Connected and Separated share one background implementation; only geometry differs.
        var sharedSpec = new DockBackgroundSpec(DockBackgroundKind.CustomColor, "#FF0000", 0.25, "#101214", 0.72, 0.5);
        dock.BackgroundSpec = sharedSpec;
        var sharedBrush = DockAppearance.ResolveBackground(sharedSpec);
        dock.TrayStyle = DockStyle.Connected;
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"], sharedBrush)
            && traySurface.Effect is null
            && traySurface.CornerRadius.BottomLeft == 0 && traySurface.CornerRadius.BottomRight == 0
            && traySurface.CornerRadius.TopLeft > 0
            && trayOutline.BorderThickness == new Thickness(1, 1, 1, 0),
            "Connected style must reuse the shared spec brush while squaring its bottom corners.");
        dock.TrayStyle = DockStyle.Separate;
        Require(ReferenceEquals(dock.Resources["DockTrayBrush"], sharedBrush)
            && traySurface.Effect is null
            && traySurface.CornerRadius.BottomLeft == traySurface.CornerRadius.TopLeft
            && traySurface.CornerRadius.BottomLeft > 0
            && trayOutline.BorderThickness == new Thickness(1),
            "Separated style must reuse the same spec brush with fully rounded corners restored.");
        dock.BackgroundSpec = DockBackgroundSpec.Default;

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

        // Dock launch-animation integration: per-game feedback, host wiring, reduced motion,
        // spotlight dimming, suspension and unregister/rebuild (detached/offscreen contract).
        dock.ApplyLaunchReducedMotion(false); // Deterministic fixture state, independent of host animation preference.
        Require(dock.LaunchAnimation.Equals(DockLaunchAnimationSpec.Default)
                && dock.LaunchAnimationHost.DefaultSpec.Equals(DockLaunchAnimationSpec.Default),
            "A new DockView must default LaunchAnimation to the normalized default spec on its host.");
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.EnergyCharge, Speed = 99 };
        Require(dock.LaunchAnimation.Speed == DockLaunchAnimationSpec.ClampSpeed(99)
                && dock.LaunchAnimationHost.DefaultSpec.Kind == DockLaunchAnimationKind.EnergyCharge
                && dock.LaunchAnimationHost.DefaultSpec.Speed == dock.LaunchAnimation.Speed,
            "Setting LaunchAnimation must normalize and update the host default spec immediately.");
        dock.SetGames(games, artworkDirectory);
        dock.Measure(dock.PreferredWindowSize);
        dock.Arrange(new Rect(dock.PreferredWindowSize));
        dock.UpdateLayout();
        var launchIds = dock.RealizedGameIds.Take(3).ToArray();
        Require(launchIds.Length == 3, "Launch-animation checks need three realized icons.");
        Button IconFor(string id) => Descendants<Button>(dock)
            .First(button => button.DataContext is GameCasePresentation p && p.Game.Id == id);
        var firstIcon = IconFor(launchIds[0]);
        var launchContentHost = firstIcon.Template.FindName("LaunchContentHost", firstIcon) as FrameworkElement;
        var launchBackOverlay = firstIcon.Template.FindName("LaunchBackOverlay", firstIcon) as Canvas;
        var launchStage = launchContentHost?.Parent as Panel;
        Require(launchContentHost is not null
                && (launchContentHost.RenderTransform is null
                    || ReferenceEquals(launchContentHost.RenderTransform, Transform.Identity))
                && firstIcon.Template.FindName("LaunchOverlay", firstIcon) is Canvas { IsHitTestVisible: false, ClipToBounds: false }
                && launchBackOverlay is { IsHitTestVisible: false, ClipToBounds: false }
                && launchStage is not null
                && launchStage.Children.IndexOf(launchBackOverlay) >= 0
                && launchStage.Children.IndexOf(launchBackOverlay) < launchStage.Children.IndexOf(launchContentHost),
            "Each Dock icon must stage a behind-icon overlay before the engine-owned content (no prior transform), plus a front hit-test-invisible, non-clipping overlay.");
        Require(firstIcon.RenderTransform is TransformGroup { Children.Count: 2 },
            "Launch staging must not replace the Dock magnification transform on the button.");

        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(launchIds[1], CaseLaunchState.Launching);
        Require(dock.LaunchAnimationHost.IsActive(launchIds[0]) && dock.LaunchAnimationHost.IsActive(launchIds[1])
                && dock.LaunchStateFor(launchIds[0]) == CaseLaunchState.Launching
                && dock.LaunchStateFor(launchIds[1]) == CaseLaunchState.Launching
                && ((GameCasePresentation)IconFor(launchIds[0]).DataContext).LaunchState == CaseLaunchState.Launching
                && ((GameCasePresentation)IconFor(launchIds[1]).DataContext).LaunchState == CaseLaunchState.Launching,
            "Two different games must be able to launch concurrently with independent feedback.");
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.Failed);
        Require(!dock.LaunchAnimationHost.IsActive(launchIds[0]) && dock.LaunchAnimationHost.IsActive(launchIds[1])
                && dock.LaunchStateFor(launchIds[0]) == CaseLaunchState.Failed
                && dock.LaunchStateFor(launchIds[1]) == CaseLaunchState.Launching,
            "A terminal state for one game must stop only that game and preserve the other.");
        dock.ShowLaunchFeedback(launchIds[1], CaseLaunchState.None);
        Require(!dock.LaunchAnimationHost.IsActive(launchIds[1]) && dock.LaunchStateFor(launchIds[1]) == CaseLaunchState.None
                && dock.LaunchStateFor(launchIds[0]) == CaseLaunchState.Failed,
            "Clearing one game with None must leave the other's feedback intact.");
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.None);
        Require(dock.LaunchAnimationHost.ActiveCount == 0 && dock.LaunchStateFor(launchIds[0]) == CaseLaunchState.None,
            "None must produce no active animation or feedback for its game.");

        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.Launching);
        Require(dock.LaunchAnimationHost.IsActive(launchIds[0]), "Launching must start the loading animation.");
        dock.ApplyLaunchReducedMotion(true);
        Require(dock.LaunchReducedMotion && !dock.LaunchAnimationHost.IsActive(launchIds[0]),
            "Reduced motion must cancel active launch animations immediately.");
        dock.ShowLaunchFeedback(launchIds[1], CaseLaunchState.Launching);
        Require(!dock.LaunchAnimationHost.IsActive(launchIds[1])
                && dock.LaunchStateFor(launchIds[1]) == CaseLaunchState.Launching,
            "Reduced motion must suppress future playback while feedback state still records Launching.");
        dock.ApplyLaunchReducedMotion(false);
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.None);
        dock.ShowLaunchFeedback(launchIds[1], CaseLaunchState.None);

        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Spotlight };
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(launchIds[1], CaseLaunchState.Launching);
        Require(IconFor(launchIds[0]).Opacity == 1 && IconFor(launchIds[1]).Opacity < 0.9,
            "Spotlight must dim surrounding icons while leaving the highlighted icon undimmed.");
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.None);
        Require(IconFor(launchIds[1]).Opacity == 1 && IconFor(launchIds[0]).Opacity < 0.9,
            "Ending the highlighted Spotlight must switch the highlight and dim the former icon.");
        dock.ShowLaunchFeedback(launchIds[1], CaseLaunchState.None);
        Require(IconFor(launchIds[0]).Opacity == 1 && IconFor(launchIds[1]).Opacity == 1
                && dock.LaunchAnimationHost.ActiveCount == 0,
            "Completing overlapping Spotlights must restore every icon's exact prior opacity.");

        // Bulk cleanup while dimmed: suspension (bulk unregister) and game replacement
        // (per-icon unregister) must each restore every icon's exact prior opacity.
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.Launching);
        Require(IconFor(launchIds[1]).Opacity < 0.9,
            "Spotlight must be dimming surrounding icons before bulk cleanup.");
        dock.SetSuspended(true);
        Require(dock.LaunchAnimationHost.ActiveCount == 0
                && launchIds.All(id => IconFor(id).Opacity == 1),
            "Suspension during Spotlight must restore every icon's exact prior opacity.");
        dock.SetSuspended(false);
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.Launching);
        dock.SetGames([]);
        dock.SetGames(games, artworkDirectory);
        dock.Measure(dock.PreferredWindowSize);
        dock.Arrange(new Rect(dock.PreferredWindowSize));
        dock.UpdateLayout();
        Require(launchIds.All(id => IconFor(id).Opacity == 1),
            "Replacing games during Spotlight must leave rebuilt icons at exact prior opacity.");

        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.EnergyCharge };
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(launchIds[1], CaseLaunchState.Launching);
        dock.SetSuspended(true);
        Require(dock.LaunchAnimationHost.ActiveCount == 0
                && dock.LaunchStateFor(launchIds[0]) == CaseLaunchState.None
                && IconFor(launchIds[0]).Opacity == 1,
            "Suspension must cancel launch animations, clear feedback and restore dimming.");
        dock.SetSuspended(false);
        dock.ApplyLaunchReducedMotion(false);

        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.Launching);
        Require(dock.LaunchAnimationHost.IsActive(launchIds[0]), "Rebuilt icons must accept launch animations again.");
        dock.SetGames([]);
        Require(dock.LaunchAnimationHost.ActiveCount == 0 && !dock.LaunchAnimationHost.ActiveKeys.Contains(launchIds[0]),
            "Removing games must unregister their launch environments with no stale active key.");
        dock.SetGames(games, artworkDirectory);
        dock.Measure(dock.PreferredWindowSize);
        dock.Arrange(new Rect(dock.PreferredWindowSize));
        dock.UpdateLayout();
        Require(dock.RealizedGameIds.Contains(launchIds[0]), "Rebuilt Dock must realize the first fixture again.");
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.Launching);
        Require(dock.LaunchAnimationHost.IsActive(launchIds[0]),
            "Re-registering after a rebuild must restart launch playback.");
        dock.ShowLaunchFeedback(launchIds[0], CaseLaunchState.None);
        Require(dock.LaunchAnimationHost.ActiveCount == 0, "A cleared rebuilt icon must leave no active animation.");
        dock.LaunchAnimation = DockLaunchAnimationSpec.Default;
        dock.SetGames([]);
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

    private static Color ColorOf(Brush brush) =>
        (brush as SolidColorBrush)?.Color
        ?? throw new InvalidOperationException($"Expected a solid fallback brush, got {brush.GetType().Name}.");

    private static int LuminanceSum(Color color) => color.R + color.G + color.B;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
