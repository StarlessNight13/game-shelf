using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.LiquidDock;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

internal static class DockChecks
{
    internal static void Run()
    {
        CheckTitleAndCursorContracts();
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
        Require(tray.Effect is null && Math.Abs(dock.ShadowOpacity - 0.4) < 0.0001,
            "Enabling the legacy Dock shadow flags must retain the configured opacity without applying a legacy WPF effect.");
        dock.TrayStyle = DockStyle.Connected;
        Require(tray.Effect is null && Math.Abs(dock.ShadowOpacity - 0.4) < 0.0001,
            "The Connected Dock style must leave the legacy effect unset while retaining shadow properties.");
        dock.TrayStyle = DockStyle.Separate;
        Require(tray.Effect is null && Math.Abs(dock.ShadowOpacity - 0.4) < 0.0001,
            "Returning to Separate with shadow enabled must still leave the legacy effect unset.");
        dock.ShadowOpacity = 2;
        Require(dock.ShadowOpacity == 1 && tray.Effect is null,
            "Dock shadow opacity must clamp to the supported maximum without applying a legacy effect.");
        dock.ShadowOpacity = double.NaN;
        Require(Math.Abs(dock.ShadowOpacity - UserSettings.DefaultDockShadowOpacity) < 0.0001 && tray.Effect is null,
            "Non-finite Dock shadow opacity must fall back to the default without applying a legacy effect.");
        dock.ShadowEnabled = false;
        Require(tray.Effect is null, "Disabling the Dock tray shadow must leave the legacy effect unset.");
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

        // Legacy shadow flags and tray style must not alter the rendered Liquid surface.
        dock.TrayStyle = DockStyle.Separate;
        dock.ShadowEnabled = false;
        var baselineSurface = CaptureDockPixels(dock);
        dock.ShadowOpacity = 0.6;
        dock.ShadowEnabled = true;
        Require(tray.Effect is null && Math.Abs(dock.ShadowOpacity - 0.6) < 0.0001,
            "Legacy shadow flags must stay effect-free after the Liquid surface is populated.");
        var separateShadowSurface = CaptureDockPixels(dock);
        Require(baselineSurface.AsSpan().SequenceEqual(separateShadowSurface),
            "Enabling legacy shadow flags on a Separate tray must not change rendered Liquid surface pixels.");
        dock.TrayStyle = DockStyle.Connected;
        Require(tray.Effect is null && Math.Abs(dock.ShadowOpacity - 0.6) < 0.0001,
            "Connected tray style must keep legacy shadow properties retained without applying an effect.");
        var connectedShadowSurface = CaptureDockPixels(dock);
        Require(baselineSurface.AsSpan().SequenceEqual(connectedShadowSurface),
            "Enabling legacy shadow flags on a Connected tray must not change rendered Liquid surface pixels.");
        dock.TrayStyle = DockStyle.Separate;
        dock.ShadowEnabled = false;
        dock.ShadowOpacity = UserSettings.DefaultDockShadowOpacity;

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
        void CheckRestClip(string stage)
        {
            var expected = dock.LiquidMetrics.IconSize;
            var geometry = (RectangleGeometry)face.Clip;
            Require(geometry.Rect.Width == expected && geometry.Rect.Height == expected &&
                    geometry.RadiusX == expected / 2 && geometry.RadiusY == expected / 2,
                $"Dock rest clip must match the effective {expected} DIP icon {stage}: {geometry.Rect}, radius {geometry.RadiusX}.");
        }
        void ResizeAndCheck(double size)
        {
            dock.IconSize = size;
            CheckRestClip("immediately after resize");
            dock.Measure(dock.PreferredWindowSize);
            dock.Arrange(new Rect(dock.PreferredWindowSize));
            dock.UpdateLayout();
            CheckRestClip("after layout");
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

        // Liquid Dock live surface: renderer-backed snapshot, reference modes, bounded
        // simulation window, stable hit targets, running tracking, ripple and scroll.
        LayoutDock(dock);
        var renderer = dock.FindName("LiquidRenderer") as GameShelf.App.Presentation.LiquidDock.LiquidDockRenderer
            ?? throw new InvalidOperationException("The production Dock must host a LiquidDockRenderer.");
        Require(ReferenceEquals(renderer.Parent, dock.FindName("TrayVisibilityHost"))
                && renderer.IsHitTestVisible == false,
            "The Liquid Dock renderer must sit in the tray visibility layer as a non-hit-test visual.");
        Require(dock.AnchorMode == DockAnchorMode.EdgeConnected,
            "The live Dock must default to Edge-Connected anchor mode.");
        var liquid = dock.CurrentNumericSnapshot
            ?? throw new InvalidOperationException("The live Dock must publish a numeric snapshot.");
        Require(dock.CurrentRenderSnapshot is { Items.Count: > 0 } render
                && ReferenceEquals(renderer.Snapshot, render)
                && render.EdgeMix > 0.99
                && Math.Abs(render.Contour.BottomY - render.Contour.StageHeight) < 0.01
                && liquid.Count == dock.LiquidWindowCount && dock.LiquidWindowCount < games.Length
                && dock.LiquidWindowCount <= 40 && dock.LiquidSimulation.Count == dock.LiquidWindowCount
                && dock.MaximumScroll > 0,
            "A large Dock library must bound the numeric simulation to a finite viewport window.");
        var firstItem = dock.CurrentRenderSnapshot!.Items[0];
        var hitX = firstItem.CenterX;
        var hitPoint = new Point(hitX, dock.ActualHeight - 10);
        Require(firstItem.Id == games[0].Id
            && renderer.GetSilhouette(dock.CurrentRenderSnapshot.Contour)?.FillContains(hitPoint) == true,
            "The first-item hit-test point must be on the rendered cover within the arranged Dock.");
        var liquidHit = (int)InvokeDock(dock, "LiquidHitTest", hitPoint)!;
        Require(liquidHit == 0,
            $"Stable Liquid Dock hit testing must map the first visible rendered item back to its global index, got {liquidHit}.");
        Require((int)InvokeDock(dock, "LiquidHitTest", new Point(hitX, dock.ActualHeight + 10))! == -1,
            "The same X coordinate below the arranged Dock must miss the first item.");
        var beforeScroll = dock.ScrollOffset;
        ((Button)dock.FindName("NextButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(dock.ScrollOffset > beforeScroll && dock.RealizedGameCount < 100
                && dock.CurrentRenderSnapshot is { Items.Count: > 0 }
                && dock.CurrentNumericSnapshot!.Items.All(item => double.IsFinite(item.CenterX)),
            "Scrolling a large Liquid Dock must move the viewport, rebind a bounded window and stay finite.");

        var runningGameId = dock.CurrentRenderSnapshot!.Items[0].Id;
        dock.SetRunningGames([runningGameId]);
        Require(dock.CurrentRenderSnapshot!.Items.Any(item => item.Id == runningGameId && item.IsRunning)
                && dock.RunningGameIds.Contains(runningGameId),
            "Confirmed running state from the running service must mark the matching Liquid Dock pill.");
        dock.SetRunningGames([runningGameId, "demo-never-running"]);
        Require(dock.RunningGameIds.SetEquals([runningGameId]),
            "Running state must ignore ids that are not in the library.");
        dock.SetRunningGames([]);
        Require(!dock.CurrentRenderSnapshot!.Items.Any(item => item.Id == runningGameId && item.IsRunning)
                && dock.RunningGameIds.Count == 0,
            "Clearing confirmed running state must retract the Liquid Dock pill.");
        var demoDock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
        var demoEntry = new GameEntry("demo-01", "Demo", "Fixture", "#384F63", IsDemo: true);
        demoDock.SetGames([demoEntry]);
        demoDock.SetRunningGames(["demo-01"]);
        Require(demoDock.RunningGameIds.Count == 0,
            "Demo entries must never accept running indicators.");
        dock.SetRunningGames([runningGameId]);
        dock.SetGames(games, artworkDirectory);
        Require(dock.RunningGameIds.Count == 0,
            "Rebuilding the library must clear running indicators until the running service republishes.");
        dock.Measure(dock.PreferredWindowSize);
        dock.Arrange(new Rect(dock.PreferredWindowSize));
        dock.UpdateLayout();
        var restoredSnapshot = dock.CurrentRenderSnapshot!;
        var visibleRunningGameId = restoredSnapshot.Items[0].Id;
        dock.SetRunningGames([visibleRunningGameId]);
        typeof(DockView).GetMethod("InjectLiquidRipple", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(dock, [dock.LiquidWindowStart]);
        Require(!dock.LiquidSimulation.IsSettled, "Ripple injection must wake the numeric Liquid Dock simulation.");
        dock.SetRunningGames([]);

        dock.AnchorMode = DockAnchorMode.Floating;
        dock.SettleLiquidForTesting();
        var floatingBleed = dock.CurrentRenderSnapshot!;
        Require(floatingBleed.EdgeMix < 0.01
                && floatingBleed.Contour.BottomY < floatingBleed.Contour.StageHeight - 1,
            "Floating anchor must morph off the bottom edge with clearance.");
        dock.AnchorMode = DockAnchorMode.EdgeConnected;
        dock.SettleLiquidForTesting();
        var bleedEdge = dock.CurrentRenderSnapshot!;
        Require(bleedEdge.EdgeMix > 0.99
                && Math.Abs(bleedEdge.Contour.BottomY - bleedEdge.Contour.StageHeight) < 0.01,
            "Edge-Connected must return flush to the work-area stage bottom.");

        dock.SetLiquidReducedMotionForTesting(true);
        var reducedBefore = dock.LiquidSimulation.IsSettled && dock.LiquidSimulation.IsSuspended;
        Require(reducedBefore && dock.CurrentRenderSnapshot!.ReducedMotion && !dock.IsFrameLoopActive
                && renderer.ReducedMotionOverride == true,
            "Reduced motion must snapshot a settled, suspended, frame-free endpoint.");
        dock.SetLiquidReducedMotionForTesting(false);
        dock.ApplyLaunchReducedMotion(false);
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
        Require(dock.IsSuspended && dock.GetInteractiveBounds().Count == 0 && !dock.IsFrameLoopActive,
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

        CheckLiquidViewportRegressions();
        CheckResponsiveLiquidMetrics();
        CheckFloatingBleedBidirectionalBulge();
        CheckRestingDockBounds();
    }

    private static void CheckRestingDockBounds()
    {
        static GameEntry[] Games(int count) => Enumerable.Range(0, count)
            .Select(i => new GameEntry($"rest-{i}", $"Resting {i}", "Fixture", "#384F63")).ToArray();
        static bool Near(Rect a, Rect b) => Math.Abs(a.Left - b.Left) < 0.5 && Math.Abs(a.Top - b.Top) < 0.5
            && Math.Abs(a.Right - b.Right) < 0.5 && Math.Abs(a.Bottom - b.Bottom) < 0.5;
        foreach (var anchor in new[] { DockAnchorMode.EdgeConnected, DockAnchorMode.Floating })
        {
            var dock = new DockView { AvailableWidth = 1040, DockWidthPercent = 60, AnchorMode = anchor, IsHitTestVisible = false };
            var changes = 0;
            dock.RestingDockBoundsChanged += (_, _) => changes++;
            Require(dock.RestingDockBounds is null, "An empty Dock reported resting bounds.");
            dock.SetGames(Games(8));
            LayoutDock(dock);
            dock.SettleLiquidForTesting();
            Rect Resting() => dock.RestingDockBounds ?? throw new InvalidOperationException($"Missing {anchor} resting bounds.");
            var rest = Resting();
            Require(changes == 1 && Near(rest, (Rect)InvokeDock(dock, "GetLiquidDockBounds")!),
                $"{anchor} resting bounds {rest} differ from the settled Dock, or were reported {changes} times.");
            Require(rest.Top > 0 && rest.Width <= dock.LiquidMetrics.StageWidth
                && (anchor == DockAnchorMode.EdgeConnected
                    ? Math.Abs(rest.Bottom - dock.LiquidMetrics.StageHeight) < 0.5
                    : rest.Bottom < dock.LiquidMetrics.StageHeight - 1),
                $"{anchor} resting bounds {rest} include the motion envelope or miss the anchor.");

            InvokeDock(dock, "FocusIndex", 4);
            dock.SettleLiquidForTesting();
            Require(((Rect)InvokeDock(dock, "GetLiquidDockBounds")!).Top < rest.Top - 1
                && Resting() == rest && changes == 1, $"{anchor} resting bounds followed hover.");
            dock.ForceHideDockImmediate();
            Require(Resting() == rest && changes == 1, $"{anchor} resting bounds were lost while hidden.");

            var previous = rest;
            void Changed(string what, Action change)
            {
                var before = changes;
                change();
                Require(changes > before && Resting() != previous, $"{anchor} resting bounds ignored a {what} change.");
                previous = Resting();
            }
            Changed("width", () => dock.DockWidthPercent = 40);
            Changed("height", () => dock.DockHeight = 320);
            Changed("anchor", () => dock.AnchorMode = anchor == DockAnchorMode.Floating
                ? DockAnchorMode.EdgeConnected : DockAnchorMode.Floating);
            Changed("work area", () => dock.AvailableWidth = 900);
            // Liquid Bleed fills its width, so a new library keeps the same resting rectangle.
            dock.SetGames(Games(400));
            previous = Resting();
            Require(dock.MaximumScroll > 0 && previous.Left == 0
                && Math.Abs(previous.Right - dock.LiquidMetrics.StageWidth) < 0.5,
                $"A scrolling library did not fill the stage at rest ({previous}).");
            var settled = changes;
            InvokeDock(dock, "LiquidScrollBy", dock.MaximumScroll * 0.5);
            Require(changes == settled && Resting() == previous, "Scrolling changed the resting bounds.");
            dock.SetGames([]);
            Require(dock.RestingDockBounds is null && changes == settled + 1, "Emptying the library kept resting bounds.");
        }
    }

    private static void CheckFloatingBleedBidirectionalBulge()
    {
        var games = Enumerable.Range(0, 8)
            .Select(i => new GameEntry($"fb-{i}", $"Floating {i}", "Fixture", "#384F63"))
            .ToArray();
        var dock = new DockView
        {
            AvailableWidth = 1040,
            AnchorMode = DockAnchorMode.Floating,
            IsHitTestVisible = false
        };
        dock.SetGames(games);
        LayoutDock(dock);
        dock.SettleLiquidForTesting();

        var restSnap = dock.CurrentRenderSnapshot
            ?? throw new InvalidOperationException("Missing rest render snapshot for Floating Liquid Bleed check.");
        var restMinTop = restSnap.Contour.TopContour.Min(p => p.Y);
        var restMaxBottom = restSnap.Contour.BottomContour.Max(p => p.Y);
        var restBounds = (Rect?)InvokeDock(dock, "GetLiquidDockBounds")
            ?? throw new InvalidOperationException("Missing rest interactive bounds for Floating Liquid Bleed check.");

        InvokeDock(dock, "FocusIndex", 4);
        InvokeDock(dock, "ApplyLiquidSnapshot");
        dock.SettleLiquidForTesting();
        LayoutDock(dock);

        var hoverSnap = dock.CurrentRenderSnapshot
            ?? throw new InvalidOperationException("Missing hover render snapshot for Floating Liquid Bleed check.");
        var hoverMinTop = hoverSnap.Contour.TopContour.Min(p => p.Y);
        var hoverMaxBottom = hoverSnap.Contour.BottomContour.Max(p => p.Y);
        var hoverBounds = (Rect?)InvokeDock(dock, "GetLiquidDockBounds")
            ?? throw new InvalidOperationException("Missing hover interactive bounds for Floating Liquid Bleed check.");

        Require(hoverMinTop < restMinTop - 5.0
            && hoverMaxBottom > restMaxBottom + 5.0
            && hoverMaxBottom < hoverSnap.Contour.StageHeight - 1.0,
            $"Floating Liquid Bleed hover must bulge both up and down inside the stage (top {restMinTop:F1}->{hoverMinTop:F1}, bottom {restMaxBottom:F1}->{hoverMaxBottom:F1}, stage {hoverSnap.Contour.StageHeight:F1}).");
        Require(hoverBounds.Bottom > restBounds.Bottom + 5.0
            && hoverBounds.Bottom >= hoverMaxBottom - 0.01
            && hoverBounds.Top <= hoverMinTop + 0.01,
            $"Floating Liquid Bleed interactive bounds ({hoverBounds}) must expand around both the upper ({hoverMinTop:F1}) and lower ({hoverMaxBottom:F1}) wave bulges.");
    }

    private static void CheckResponsiveLiquidMetrics()
    {
        const double minimumScale = 0.75;
        var reference = new DockView { AvailableWidth = 1040, IsHitTestVisible = false };
        Require(reference.LiquidMetrics.Scale == 1.0
            && reference.LiquidMetrics.StageWidth == 1040
            && reference.LiquidMetrics.StageHeight == 280
            && reference.LiquidMetrics.IconSize == 40,
            "The default 1040/40 Dock reference stage must remain exact.");
        reference.AvailableWidth = 1600;
        Require(reference.LiquidMetrics.StageWidth == 1600 && reference.LiquidMetrics.Scale == 1.0,
            "At 100 percent the Dock must track the display width.");
        reference.DockHeight = 224;
        Require(reference.LiquidMetrics.Scale == 0.8
            && reference.LiquidMetrics.StageWidth == 1600
            && reference.LiquidMetrics.StageHeight == 224,
            "Changing height must scale icons without changing the viewport width.");
        reference.DockWidthPercent = 100;
        reference.AvailableWidth = 1664;
        reference.DockHeight = 448;
        Require(reference.LiquidMetrics.Scale == 1.6
            && reference.LiquidMetrics.StageWidth == 1664
            && reference.LiquidMetrics.StageHeight == 448,
            "Explicit width and height must independently size the Dock.");
        reference.AvailableWidth = 1040;
        Require(reference.LiquidMetrics.Scale == 1.6
            && reference.LiquidMetrics.StageWidth == 1040
            && reference.LiquidMetrics.StageHeight == 448,
            "The monitor width cap must preserve height and icon proportions.");

        var smallLibrary = Enumerable.Range(0, 8)
            .Select(i => new GameEntry($"resp-small-{i}", $"Small {i}", "Fixture", "#384F63"))
            .ToArray();
        var largeLibrary = Enumerable.Range(0, 1050)
            .Select(i => new GameEntry($"resp-large-{i:0000}", $"Large {i}", "Fixture", "#5A3A2A"))
            .ToArray();
        var anchors = new[] { DockAnchorMode.EdgeConnected, DockAnchorMode.Floating };
        foreach (var width in new[] { 400.0, 480.0, 640.0 })
        foreach (var library in new[] { smallLibrary, largeLibrary })
        {
            var dock = new DockView { AvailableWidth = width, IsHitTestVisible = false };
            dock.SetGames(library);
            LayoutDock(dock);
            foreach (var anchor in anchors)
            {
                dock.AnchorMode = anchor;
                InvokeDock(dock, "ApplyLiquidSnapshot");
                dock.SettleLiquidForTesting();
                LayoutDock(dock);
                var metrics = dock.LiquidMetrics;
                var context = $"{width}x{library.Length} {anchor}";
                Require(metrics.Scale >= minimumScale - 1e-6
                    && metrics.IconSize >= LiquidDockMetrics.ReferenceIconSize * minimumScale - 0.01,
                    $"{context}: responsive scale must not fall below the readable floor (scale {metrics.Scale:F3}, icon {metrics.IconSize:F2}).");
                Require(metrics.StageWidth <= width + 0.01 && metrics.StageWidth > width - 0.01,
                    $"{context}: stage width must fit the viewport ({metrics.StageWidth:F2} vs {width}).");
                Require(Math.Abs(metrics.StageHeight - LiquidDockMetrics.ReferenceStageHeight * metrics.Scale) < 0.01,
                    $"{context}: stage height must follow the effective scale.");
                Require(Math.Abs(dock.PreferredWindowSize.Width - metrics.StageWidth) < 0.01
                    && Math.Abs(dock.PreferredWindowSize.Height - metrics.StageHeight) < 0.01,
                    $"{context}: preferred window size must match the effective stage.");
                Require(dock.LiquidWindowCount <= 45 && dock.RealizedGameCount <= 45,
                    $"{context}: large-library virtualization must stay bounded ({dock.LiquidWindowCount}/{dock.RealizedGameCount}).");

                var snapshot = dock.CurrentRenderSnapshot
                    ?? throw new InvalidOperationException($"{context}: missing initial render snapshot.");
                Require(snapshot.Items.Count > 0
                    && snapshot.Items.All(item => double.IsFinite(item.CenterX) && double.IsFinite(item.SlotLeft) && double.IsFinite(item.SlotRight))
                    && snapshot.Contour.TopContour.Count > 0
                    && snapshot.Contour.TopContour.Max(point => point.X) > 0
                    && snapshot.Contour.TopContour.Min(point => point.X) < metrics.StageWidth,
                    $"{context}: initial dock must render a finite non-offscreen slice.");
                var pixels = CaptureDockPixels(dock);
                var pixelWidth = Math.Max(1, (int)Math.Ceiling(metrics.StageWidth));
                var pixelHeight = Math.Max(1, (int)Math.Ceiling(metrics.StageHeight));
                Require(CountOpaquePixelsNearColumn(pixels, pixelWidth, pixelHeight, pixelWidth / 2, Math.Max(10, pixelWidth / 6)) > 50,
                    $"{context}: initial dock must render nonblank pixels within the narrow viewport.");
                if (dock.MaximumScroll > 0.5)
                    RequireNavClear(dock, context);
                else
                    Require(((Button)dock.FindName("PreviousButton")!).Visibility != Visibility.Visible
                        && ((Button)dock.FindName("NextButton")!).Visibility != Visibility.Visible
                        && dock.ScrollOffset == 0,
                        $"{context}: a fully visible small dock must not show overflow navigation.");

                var centerIndex = library.Length == smallLibrary.Length
                    ? 3
                    : dock.LiquidWindowStart + dock.LiquidWindowCount / 2;
                InvokeDock(dock, "FocusIndex", centerIndex);
                InvokeDock(dock, "ApplyLiquidSnapshot");
                dock.SettleLiquidForTesting();
                LayoutDock(dock);
                var checkedSnapshot = dock.CurrentRenderSnapshot
                    ?? throw new InvalidOperationException($"{context}: missing focused render snapshot.");
                var checkedFocus = checkedSnapshot.Items.FirstOrDefault(item => item.Id == library[centerIndex].Id)
                    ?? throw new InvalidOperationException($"{context}: focused central item is not rendered.");
                Require(dock.LiquidWindowStart + dock.LiquidSimulation.PrimaryIndex == centerIndex
                    && checkedFocus.CenterX >= -0.5 && checkedFocus.CenterX <= metrics.StageWidth + 0.5,
                    $"{context}: central keyboard focus must remain visible and mapped.");
                CheckBleedTitleZone(checkedSnapshot, metrics, context);

                foreach (var target in new[] { 0, library.Length - 1 })
                {
                    InvokeDock(dock, "FocusIndex", target);
                    InvokeDock(dock, "ApplyLiquidSnapshot");
                    dock.SettleLiquidForTesting();
                    LayoutDock(dock);
                    Require(dock.LiquidWindowStart + dock.LiquidSimulation.PrimaryIndex == target,
                        $"{context}: FocusIndex({target}) must map to the requested global game.");
                    var edgeItem = FindRenderItem(dock, library[target].Id)
                        ?? throw new InvalidOperationException($"{context}: FocusIndex({target}) target is not rendered.");
                    Require(edgeItem.CenterX >= -0.5 && edgeItem.CenterX <= metrics.StageWidth + 0.5
                        && edgeItem.SlotLeft < metrics.StageWidth && edgeItem.SlotRight > 0
                        && dock.ScrollOffset >= -0.01 && dock.ScrollOffset <= dock.MaximumScroll + 0.01,
                        $"{context}: FocusIndex({target}) must keep its target onscreen with clamped scroll.");
                }

                if (library.Length == largeLibrary.Length && anchor == DockAnchorMode.EdgeConnected)
                {
                    InvokeDock(dock, "LiquidScrollBy", -dock.ScrollOffset);
                    InvokeDock(dock, "ApplyLiquidSnapshot");
                    dock.SettleLiquidForTesting();
                    var next = (Button)dock.FindName("NextButton")!;
                    var previous = (Button)dock.FindName("PreviousButton")!;
                    Require(next.IsEnabled && !previous.IsEnabled,
                        $"{context}: overflow navigation must enable Next and disable Previous at the start.");
                    next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(dock.ScrollOffset > 0 && dock.ScrollOffset <= dock.MaximumScroll + 0.01,
                        $"{context}: Next navigation must advance bounded scroll.");
                    var afterNext = dock.ScrollOffset;
                    previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(dock.ScrollOffset < afterNext && dock.ScrollOffset >= -0.01,
                        $"{context}: Previous navigation must move scroll back.");
                }
            }
        }
    }

    private static void CheckBleedTitleZone(LiquidDockRenderSnapshot snapshot, LiquidDockMetrics metrics, string context)
    {
        var fontSize = Math.Max(LiquidDockRenderMetrics.MinimumReadableTitleFontSize,
            LiquidDockRenderMetrics.TitleFontSize * metrics.Scale);
        var bottomY = snapshot.Contour.BottomY;
        var scrimTop = bottomY - snapshot.BleedScrimTopOffset;
        var titleTop = bottomY - snapshot.TitleBaselineOffset - fontSize * 0.8;
        Require(snapshot.BleedScrimHeight >= fontSize * 3
            && snapshot.BleedScrimHeight >= snapshot.TitleBaselineOffset + fontSize * 0.8
            && titleTop >= scrimTop,
            $"{context}: Liquid Bleed title zone must provide readable scrim clearance (scrim {snapshot.BleedScrimHeight:F1}, font {fontSize:F1}).");
    }

    private static void CheckLiquidViewportRegressions()
    {
        var sized = new DockView { AvailableWidth = 1920, DockWidthPercent = 75, DockHeight = 350 };
        Require(sized.LiquidMetrics.StageWidth == 1440 && sized.LiquidMetrics.StageHeight == 350
            && sized.LiquidMetrics.IconSize == 50, "Dock height must scale icons while width sets the viewport.");
        sized.DockWidthPercent = 100;
        Require(sized.LiquidMetrics.StageWidth == 1920 && sized.LiquidMetrics.IconSize == 50,
            "Widening the Dock must show more space without resizing icons.");
        sized.AvailableWidth = 800;
        Require(sized.LiquidMetrics.StageWidth == 800 && sized.LiquidMetrics.IconSize == 50,
            "The monitor must bound width without changing the configured height/icon scale.");
        const int count = 1050;
        var games = Enumerable.Range(0, count)
            .Select(i => new GameEntry($"lib-{i:0000}", $"Library {i}", "Fixture",
                i % 2 == 0 ? "#384F63" : "#5A3A2A"))
            .ToArray();
        var dock = new DockView { AvailableWidth = 1040, IsHitTestVisible = false };
        dock.SetGames(games);
        LayoutDock(dock);
        Require(dock.MaximumScroll > 1000, "The 1050-game regression fixture must overflow the stage.");

        void ScrollTo(double target)
        {
            InvokeDock(dock, "LiquidScrollBy", target - dock.ScrollOffset);
            InvokeDock(dock, "ApplyLiquidSnapshot");
            dock.SettleLiquidForTesting();
        }

        void FocusGlobal(int index)
        {
            SetDockField(dock, "_focusId", games[index].Id);
            dock.LiquidSimulation.SetFocus(index - dock.LiquidWindowStart);
            InvokeDock(dock, "ApplyLiquidSnapshot");
            dock.SettleLiquidForTesting();
        }

        ScrollTo(dock.MaximumScroll * 0.5);
        var midGlobal = dock.LiquidWindowStart + dock.LiquidWindowCount / 2;
        FocusGlobal(midGlobal);
        var focusId = games[midGlobal].Id;
        var referenceFocus = FindRenderItem(dock, focusId)
            ?? throw new InvalidOperationException("Middle scroll must render the focused reference game.");
        var referenceFocusX = referenceFocus.CenterX;
        var referenceFocusGlobal = _GameIndexes(dock)[focusId];

        var anchors = new[] { DockAnchorMode.EdgeConnected, DockAnchorMode.Floating };
        foreach (var anchor in anchors)
        {
            dock.AnchorMode = anchor;
            InvokeDock(dock, "ApplyLiquidSnapshot");
            dock.SettleLiquidForTesting();
            LayoutDock(dock);
            var snapshot = dock.CurrentRenderSnapshot
                ?? throw new InvalidOperationException($"No render snapshot for {anchor}.");
            var focus = snapshot.Items.FirstOrDefault(item => item.Id == focusId)
                ?? throw new InvalidOperationException($"Focused game disappeared after switching to {anchor}.");
            var stageWidth = snapshot.Contour.StageWidth;
            var stageHeight = snapshot.Contour.StageHeight;
            Require(double.IsFinite(focus.CenterX) && focus.CenterX >= -0.5 && focus.CenterX <= stageWidth + 0.5
                && focus.SlotLeft < stageWidth && focus.SlotRight > 0,
                $"{anchor}: focused target must remain inside the viewport, got center {focus.CenterX:F1}, slot {focus.SlotLeft:F1}..{focus.SlotRight:F1}.");
            Require(Math.Abs(focus.CenterX - referenceFocusX) < 2.0,
                $"{anchor}: anchor switch must preserve the focused viewport anchor ({referenceFocusX:F1} -> {focus.CenterX:F1}).");
            Require(!snapshot.ExtendOuterCoversToStageEdges,
                $"{anchor}: an interior middle slice must not extend cover clips to the stage edges.");
            Require(snapshot.Contour.TopContour.Count > 0
                && snapshot.Contour.TopContour.Min(point => point.X) < stageWidth
                && snapshot.Contour.TopContour.Max(point => point.X) > 0
                && snapshot.Contour.BottomContour.Count > 0,
                $"{anchor}: scrolled contour must overlap the viewport instead of sitting offscreen.");
            Require(dock.ScrollOffset >= -0.01 && dock.ScrollOffset <= dock.MaximumScroll + 0.01,
                $"{anchor}: scroll offset {dock.ScrollOffset:F1} must stay clamped to 0..{dock.MaximumScroll:F1}.");
            RequireNavClear(dock, $"{anchor}");
            var pixels = CaptureDockPixels(dock);
            var pixelWidth = Math.Max(1, (int)Math.Ceiling(dock.PreferredWindowSize.Width));
            var pixelHeight = Math.Max(1, (int)Math.Ceiling(dock.PreferredWindowSize.Height));
            Require(CountOpaquePixelsNearColumn(pixels, pixelWidth, pixelHeight,
                    (int)Math.Round(focus.CenterX), Math.Max(8, (int)Math.Round(12 * dock.LiquidMetrics.Scale))) > 20,
                $"{anchor}: focused target region must render nonblank pixels.");
            Require(dock.LiquidWindowStart + dock.LiquidSimulation.PrimaryIndex == referenceFocusGlobal,
                $"{anchor}: focused global id must map back to index {referenceFocusGlobal}, got {dock.LiquidWindowStart + dock.LiquidSimulation.PrimaryIndex}.");
        }

        // Size changes preserve the focused viewport anchor when possible and keep focus reachable when clamped.
        dock.AnchorMode = DockAnchorMode.EdgeConnected;
        InvokeDock(dock, "ApplyLiquidSnapshot");
        dock.SettleLiquidForTesting();
        var focusBeforeSize = FindRenderItem(dock, focusId)?.CenterX
            ?? throw new InvalidOperationException("Focused target missing before resize.");
        dock.AvailableWidth = 800;
        InvokeDock(dock, "ApplyLiquidSnapshot");
        dock.SettleLiquidForTesting();
        LayoutDock(dock);
        var focusAfterSize = FindRenderItem(dock, focusId)
            ?? throw new InvalidOperationException("Focused target missing after width resize.");
        Require(Math.Abs(focusAfterSize.CenterX - focusBeforeSize) < 2.0,
            $"Width resize must preserve the focused viewport anchor ({focusBeforeSize:F1} -> {focusAfterSize.CenterX:F1}).");
        dock.AvailableWidth = 480;
        InvokeDock(dock, "ApplyLiquidSnapshot");
        dock.SettleLiquidForTesting();
        LayoutDock(dock);
        var narrowFocus = FindRenderItem(dock, focusId)
            ?? throw new InvalidOperationException("Focused target missing after narrow resize.");
        Require(narrowFocus.CenterX >= -0.5 && narrowFocus.CenterX <= 480.5
            && narrowFocus.SlotLeft < 480 && narrowFocus.SlotRight > 0,
            "A clamped narrow viewport must still include the focused target.");
        RequireNavClear(dock, "narrow-size");
        dock.AvailableWidth = 1040;
        InvokeDock(dock, "ApplyLiquidSnapshot");
        dock.SettleLiquidForTesting();
        LayoutDock(dock);

        // Focus jump and global hit-test mapping stay bounded and visible.
        InvokeDock(dock, "FocusIndex", 800);
        InvokeDock(dock, "ApplyLiquidSnapshot");
        dock.SettleLiquidForTesting();
        LayoutDock(dock);
        var jumpFocus = FindRenderItem(dock, games[800].Id)
            ?? throw new InvalidOperationException("FocusIndex(800) must render the requested target.");
        Require(jumpFocus.CenterX >= -0.5 && jumpFocus.CenterX <= dock.LiquidMetrics.StageWidth + 0.5,
            "FocusIndex(800) must keep its target inside the viewport.");
        Require(dock.ScrollOffset >= -0.01 && dock.ScrollOffset <= dock.MaximumScroll + 0.01,
            "FocusIndex(800) must clamp the scroll offset.");
        RequireNavClear(dock, "focus-jump");

        // Global viewport anchor (no focus) survives all mode changes without drift or clamping loss.
        SetDockField(dock, "_focusId", null);
        dock.LiquidSimulation.ClearFocus();
        InvokeDock(dock, "ApplyLiquidSnapshot");
        dock.SettleLiquidForTesting();
        double AnchorIndex()
        {
            var column = GetDockField<double>(dock, "_columnWidth");
            var flank = GetDockField<double>(dock, "_flankWidth");
            return (dock.ScrollOffset + dock.LiquidMetrics.StageWidth * 0.5 - flank) / column;
        }
        var anchorIndex = AnchorIndex();
        foreach (var anchor in anchors)
        {
            dock.AnchorMode = anchor;
            InvokeDock(dock, "ApplyLiquidSnapshot");
            dock.SettleLiquidForTesting();
            var nextAnchor = AnchorIndex();
            Require(Math.Abs(nextAnchor - anchorIndex) < 0.08,
                $"{anchor}: global viewport centre anchor drifted from {anchorIndex:F3} to {nextAnchor:F3}.");
            Require(dock.ScrollOffset >= -0.01 && dock.ScrollOffset <= dock.MaximumScroll + 0.01,
                $"{anchor}: global anchor scroll must remain clamped.");
        }
        dock.AnchorMode = DockAnchorMode.EdgeConnected;
        InvokeDock(dock, "ApplyLiquidSnapshot");
        dock.SettleLiquidForTesting();
        LayoutDock(dock);

        // Scroll continuity: preserve simulation state inside one window, and rebase cleanly
        // across a window crossing with the focused global id still mapped.
        ScrollTo(dock.MaximumScroll * 0.5);
        var midWindowGlobal = dock.LiquidWindowStart + dock.LiquidWindowCount / 2;
        FocusGlobal(midWindowGlobal);
        var simulationBeforeScroll = dock.LiquidSimulation;
        InvokeDock(dock, "InjectLiquidRipple", midWindowGlobal);
        Require(!dock.LiquidSimulation.IsSettled, "Ripple injection must keep the simulation active before scrolling.");
        InvokeDock(dock, "LiquidScrollBy", 40.0);
        InvokeDock(dock, "ApplyLiquidSnapshot");
        Require(ReferenceEquals(dock.LiquidSimulation, simulationBeforeScroll),
            "A scroll tick inside the active window must preserve the simulation instance, wave and spring momentum.");
        Require(!dock.LiquidSimulation.IsSettled,
            "A scroll tick inside the active window must not reset the active wave/ripple state.");
        Require(dock.LiquidWindowStart + dock.LiquidSimulation.PrimaryIndex == midWindowGlobal,
            "Scroll inside the active window must preserve the focused global index.");
        Require(FindRenderItem(dock, games[midWindowGlobal].Id) is not null,
            "Scroll inside the active window must keep the focused game rendered.");
        InvokeDock(dock, "LiquidScrollBy", 440.0);
        InvokeDock(dock, "ApplyLiquidSnapshot");
        dock.SettleLiquidForTesting();
        var crossSnapshot = dock.CurrentRenderSnapshot
            ?? throw new InvalidOperationException("Window crossing scroll must publish a render snapshot.");
        Require(crossSnapshot.Items.Count > 0,
            "Window crossing scroll must render a nonempty visible slice.");
        Require(!crossSnapshot.ExtendOuterCoversToStageEdges,
            "Window crossing scroll in the middle of a library must not extend outer covers.");
        Require(crossSnapshot.Contour.TopContour.Max(point => point.X) > 0
            && crossSnapshot.Contour.TopContour.Min(point => point.X) < crossSnapshot.Contour.StageWidth,
            "Window crossing scroll must keep the contour overlapping the viewport.");
        Require(dock.LiquidWindowStart + dock.LiquidSimulation.PrimaryIndex == midWindowGlobal,
            "Window crossing rebase must preserve the focused global index.");
        var crossedFocus = FindRenderItem(dock, games[midWindowGlobal].Id)
            ?? throw new InvalidOperationException("Window crossing rebase must keep the focused game rendered while visible.");
        Require(crossedFocus.CenterX >= -0.5 && crossedFocus.CenterX <= crossSnapshot.Contour.StageWidth + 0.5,
            "Window crossing rebase must keep the focused target inside the viewport.");
        Require(dock.ScrollOffset >= -0.01 && dock.ScrollOffset <= dock.MaximumScroll + 0.01,
            "Window crossing scroll must remain clamped.");

        // Global hit-testing maps visible rendered items back to their library indices.
        SetDockField(dock, "_focusId", null);
        dock.LiquidSimulation.ClearFocus();
        ScrollTo(dock.MaximumScroll * 0.5);
        LayoutDock(dock);
        var hitSnapshot = dock.CurrentRenderSnapshot
            ?? throw new InvalidOperationException("Middle scroll hit-test fixture has no snapshot.");
        var indexes = _GameIndexes(dock);
        var hitChecked = 0;
        foreach (var item in hitSnapshot.Items)
        {
            if (item.CenterX < 80 || item.CenterX > hitSnapshot.Contour.StageWidth - 80) continue;
            var expected = indexes[item.Id];
            var hit = (int?)typeof(DockView)
                .GetMethod("LiquidHitTest", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(dock, [new Point(item.CenterX, hitSnapshot.Contour.StageHeight - 10)]);
            Require(hit == expected,
                $"Scrolled hit testing must map rendered {item.Id} to global index {expected}, got {hit}.");
            if (++hitChecked >= 3) break;
        }
        Require(hitChecked > 0, "Middle scroll hit-test fixture must expose visible interior items.");

        // Outer library endpoints still extend to the stage edges at start and end.
        ScrollTo(0);
        var startSnapshot = dock.CurrentRenderSnapshot
            ?? throw new InvalidOperationException("Start scroll has no render snapshot.");
        Require(startSnapshot.ExtendOuterCoversToStageEdges && startSnapshot.Items.Count > 0
            && startSnapshot.Items[0].Id == games[0].Id,
            "The start of the library must extend the actual first cover across the left flank.");
        RequireNavClear(dock, "start");
        ScrollTo(dock.MaximumScroll);
        var endSnapshot = dock.CurrentRenderSnapshot
            ?? throw new InvalidOperationException("End scroll has no render snapshot.");
        Require(endSnapshot.ExtendOuterCoversToStageEdges && endSnapshot.Items.Count > 0
            && endSnapshot.Items[^1].Id == games[^1].Id,
            "The end of the library must extend the actual last cover across the right flank.");
        RequireNavClear(dock, "end");

        // Narrow stages scale the actual icon hit target geometry and keep accessibility hosts stable.
        var narrow = new DockView { AvailableWidth = 640, IconSize = 40, IsHitTestVisible = false };
        var eight = Enumerable.Range(0, 8)
            .Select(i => new GameEntry($"narrow-{i}", $"Narrow {i}", "Fixture", "#384F63"))
            .ToArray();
        narrow.SetGames(eight);
        LayoutDock(narrow);
        Button? firstButton = null;
        string? firstAutomationName = null;
        foreach (var (available, iconSize) in new[] { (640.0, 40.0), (480.0, 40.0), (400.0, 64.0) })
        {
            narrow.AvailableWidth = available;
            narrow.IconSize = iconSize;
            InvokeDock(narrow, "ApplyLiquidSnapshot");
            narrow.SettleLiquidForTesting();
            LayoutDock(narrow);
            var metrics = narrow.LiquidMetrics;
            var effectiveIcon = metrics.IconSize;
            Require(effectiveIcon > 0 && effectiveIcon <= iconSize
                && Math.Abs(effectiveIcon - LiquidDockMetrics.ReferenceIconSize * metrics.Scale) < 0.01,
                $"Narrow {available}/{iconSize}: effective icon metrics must scale uniformly, got {effectiveIcon:F2}.");
            var buttons = GetDockField<Dictionary<string, Button>>(narrow, "_buttons");
            Require(buttons.Count == eight.Length,
                $"Narrow {available}/{iconSize}: small library must realize all buttons.");
            var renderSnapshot = narrow.CurrentRenderSnapshot
                ?? throw new InvalidOperationException("Narrow fixture has no render snapshot.");
            foreach (var (id, button) in buttons)
            {
                Require(Math.Abs(button.Width - effectiveIcon) < 0.05
                    && Math.Abs(button.Height - effectiveIcon) < 0.05,
                    $"Narrow {available}/{iconSize}: button {id} hitbox {button.Width:F2}x{button.Height:F2} must match effective icon {effectiveIcon:F2}.");
                Require(button.Template.FindName("Face", button) is Border face
                    && Math.Abs(face.Width - effectiveIcon) < 0.05
                    && Math.Abs(face.Height - effectiveIcon) < 0.05,
                    $"Narrow {available}/{iconSize}: button {id} artwork face must match the effective icon geometry.");
                var renderItem = renderSnapshot.Items.FirstOrDefault(item => item.Id == id)
                    ?? throw new InvalidOperationException($"Narrow {available}/{iconSize}: missing rendered item {id}.");
                Require(Math.Abs(Canvas.GetLeft(button) + button.Width * 0.5 - renderItem.CenterX) < 0.05,
                    $"Narrow {available}/{iconSize}: button {id} must stay centred on its rendered slot.");
                var automationName = AutomationProperties.GetName(button);
                Require(!string.IsNullOrWhiteSpace(automationName),
                    $"Narrow {available}/{iconSize}: button {id} must retain its accessible name.");
                if (id == "narrow-0")
                {
                    firstButton ??= button;
                    firstAutomationName ??= automationName;
                    Require(ReferenceEquals(firstButton, button) && firstAutomationName == automationName,
                        "Resizing narrow stages must keep the same accessible button host and name.");
                }
            }
        }
        Require(firstButton is not null && !string.IsNullOrWhiteSpace(firstAutomationName),
            "Narrow stage regression must inspect the first accessible icon host.");
    }

    private static void CheckTitleAndCursorContracts()
    {
        var games = Enumerable.Range(0, 6)
            .Select(i => new GameEntry($"title-{i}", $"Title {i}", "Fixture", "#384F63"))
            .ToArray();
        var dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
        SetDockField(dock, "_highContrast", false);
        dock.SetGames(games);
        LayoutDock(dock);
        var cover = new Point(dock.CurrentRenderSnapshot!.Items[2].CenterX, dock.ActualHeight - 10);
        InvokeDock(dock, "LiquidUpdatePointer", cover);
        dock.SettleLiquidForTesting();
        InvokeDock(dock, "ApplyLiquidSnapshot");
        var plain = CaptureDockPixels(dock);
        Require(FindRenderItem(dock, games[2].Id) is { TitleVisibility: > 0.9, IsFocused: false },
            "The title fixture must show the hovered game's title.");

        // Clicking a game to launch it also focuses it.
        SetDockField(dock, "_focusId", games[2].Id);
        InvokeDock(dock, "ApplyLiquidSnapshot");
        Require(FindRenderItem(dock, games[2].Id) is { IsFocused: true } && plain.SequenceEqual(CaptureDockPixels(dock)),
            "Focusing a clicked game must not draw an outline around its title.");

        dock.SetTitleFont("Courier New", 100);
        Require(!plain.SequenceEqual(CaptureDockPixels(dock)), "A chosen title font must change the drawn title.");
        foreach (var size in new[] { 75.0, 200.0 })
        {
            dock.SetTitleFont(null, size);
            Require(!plain.SequenceEqual(CaptureDockPixels(dock)), $"A {size}% title size must change the drawn title.");
        }
        dock.SetTitleFont(null, 100);
        Require(plain.SequenceEqual(CaptureDockPixels(dock)), "Clearing the title font must restore the Dock's own font and size.");

        // A saved logo replaces the title text; High Contrast keeps the text.
        var logoBits = new RenderTargetBitmap(300, 100, 96, 96, PixelFormats.Pbgra32);
        var logoVisual = new DrawingVisual();
        using (var context = logoVisual.RenderOpen()) context.DrawRectangle(Brushes.Lime, null, new Rect(0, 0, 300, 100));
        logoBits.Render(logoVisual);
        logoBits.Freeze();
        int LimePixels()
        {
            var pixels = CaptureDockPixels(dock);
            var count = 0;
            for (var i = 0; i + 3 < pixels.Length; i += 4)
                if (pixels[i] < 20 && pixels[i + 1] > 200 && pixels[i + 2] < 20) count++;
            return count;
        }
        void ShowLogo(BitmapSource? image) => dock.UpdateArtwork(new Dictionary<string, Artwork.CachedGameArtwork>
        {
            [games[2].Id] = new(null, null, Logo: image is null ? null
                : new(image, new(new string('a', 64) + ".image", GameShelf.Core.Artwork.ArtworkFit.Fit, "Local image")))
        });
        Require(LimePixels() == 0, "The logo fixture color must be unique.");
        ShowLogo(logoBits);
        var logoArea = LimePixels();
        Require(logoArea > 0, "A saved logo must be drawn for the hovered game.");
        dock.SetTitleFont("Courier New", 100);
        Require(LimePixels() == logoArea, "The title font must not affect a logo.");
        dock.SetTitleFont(null, 75);
        Require(LimePixels() is > 0 and var smaller && smaller < logoArea, "The title size must scale the logo.");
        dock.SetTitleFont(null, 100);
        var logoRect = LiquidDockRenderer.ComputeLogoRect(logoBits, 5, 100, 60, 640, 4, 1, 2);
        Require(logoRect.Left == 4 && logoRect.Bottom == 100 && Math.Abs(logoRect.Width - 3 * logoRect.Height) < 1e-9
            && logoRect.Height <= 80 && logoRect.Width <= 240, "A logo must keep its shape inside the Dock.");
        logoRect = LiquidDockRenderer.ComputeLogoRect(logoBits, 200, 300, 395, 1280, 4, 1.6, 2);
        Require(logoRect.Left > 2.5 && logoRect.Right < 397.5 && Math.Abs(logoRect.Left + logoRect.Width / 2 - 200) < 1e-9,
            "A larger title size must keep the logo centered inside its own cover.");
        var logoRenderer = (LiquidDockRenderer)dock.FindName("LiquidRenderer")!;
        logoRenderer.HighContrastOverride = true;
        Require(LimePixels() == 0, "High Contrast must show the title text instead of a logo.");
        logoRenderer.HighContrastOverride = false;
        ShowLogo(null);
        Require(plain.SequenceEqual(CaptureDockPixels(dock)), "Removing a logo must restore the title text.");

        InvokeDock(dock, "UpdateGameCursor", cover);
        Require(dock.Cursor == System.Windows.Input.Cursors.Hand, "The whole cover must show the hand cursor.");
        InvokeDock(dock, "UpdateGameCursor", new Point(cover.X, 0));
        Require(dock.Cursor is null, "Empty space above the covers must keep the normal cursor.");
    }

    internal static void CheckHoverAnimationContracts()
    {
        var games = Enumerable.Range(0, 8).Select(i => new GameEntry($"hover-{i}", $"Hover {i}", "Fixture", "#384F63")).ToArray();
        var dock = new DockView { AvailableWidth = 900, IsHitTestVisible = false };
        using var source = new HwndSource(new HwndSourceParameters("Game Shelf smoke hover animation")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP without WS_VISIBLE.
            ExtendedWindowStyle = 0x08000000, // WS_EX_NOACTIVATE.
            Width = 0, Height = 0, PositionX = -32000, PositionY = -32000
        });
        source.RootVisual = dock;
        SetDockField(dock, "_loaded", true);
        dock.ApplyLaunchReducedMotion(false);
        dock.SetGames(games);
        LayoutDock(dock);
        dock.SettleLiquidForTesting();
        Require(dock.HoverStyle == LiquidDockHoverStyle.Default && dock.LiquidSimulation.HoverStyle == dock.HoverStyle,
            "The Dock must start with the reference hover motion.");

        // The light band and extra dimming reach the renderer, and the band is actually drawn.
        dock.HoverStyle = LiquidDockHoverStyle.Create(DockHoverAnimationKind.SpotlightSweep);
        dock.LiquidSimulation.SetFocus(3);
        for (var i = 0; i < 21; i++) dock.LiquidSimulation.Step(TimeSpan.FromSeconds(1 / 60.0));
        InvokeDock(dock, "ApplyLiquidSnapshot");
        var lit = FindRenderItem(dock, "hover-3")!;
        Require(lit is { SweepOpacity: > 0, SweepProgress: > 0 and < 1 } && FindRenderItem(dock, "hover-6")!.ExtraDim > 0,
            "Spotlight Sweep must reach the rendered items.");
        var renderer = (LiquidDockRenderer)dock.FindName("LiquidRenderer")!;
        var withBand = CaptureDockPixels(dock);
        renderer.Update(dock.CurrentRenderSnapshot! with
        { Items = dock.CurrentRenderSnapshot.Items.Select(item => item with { SweepOpacity = 0 }).ToArray() });
        Require(!withBand.SequenceEqual(CaptureDockPixels(dock)), "The hover light band must be visible.");

        // A rebuilt simulation (resize, scroll, library change) keeps the chosen style.
        dock.AvailableWidth = 1000;
        Require(dock.LiquidSimulation.HoverStyle.Kind == DockHoverAnimationKind.SpotlightSweep, "Resizing the Dock lost its hover style.");
        dock.HoverStyle = LiquidDockHoverStyle.Default;
        dock.SettleLiquidForTesting();

        var draft = new UserSettings { DockHoverAnimation = DockHoverAnimationKind.Jelly, DockHoverAnimationSpeedPercent = 200 };
        Require(dock.PreviewHoverAnimation(draft, play: false).Contains("Jelly") && dock.HoverStyle.Kind == DockHoverAnimationKind.Jelly
            && dock.LiquidSimulation.PrimaryIndex == -1 && !dock.IsAnimationPreviewPlaying,
            "Applying a draft without playing must not open a cover.");
        dock.CancelAnimationPreview();
        Require(dock.HoverStyle == LiquidDockHoverStyle.Default, "Cancelling must restore the saved hover animation.");

        dock.PreviewHoverAnimation(draft, play: true);
        Require(dock.IsAnimationPreviewPlaying && dock.LiquidSimulation.PrimaryIndex >= 0, "Preview must open a cover by itself.");
        var opened = new HashSet<int>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (dock.IsAnimationPreviewPlaying && clock.Elapsed < TimeSpan.FromSeconds(10))
        {
            opened.Add(dock.LiquidSimulation.PrimaryIndex);
            var frame = new DispatcherFrame();
            var tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(20) };
            tick.Tick += (_, _) => { tick.Stop(); frame.Continue = false; };
            tick.Start();
            Dispatcher.PushFrame(frame);
        }
        Require(!dock.IsAnimationPreviewPlaying && opened.Count == 4 && dock.LiquidSimulation.PrimaryIndex == -1,
            $"Preview must open four covers in turn and close the last (opened {opened.Count}).");
        dock.CancelAnimationPreview();
        Require(dock.HoverStyle == LiquidDockHoverStyle.Default, "Cancelling after a preview must restore the saved hover animation.");

        dock.PreviewHoverAnimation(draft, play: true);
        dock.CancelAnimationPreview();
        Require(!dock.IsAnimationPreviewPlaying && dock.LiquidSimulation.PrimaryIndex == -1 && dock.HoverStyle == LiquidDockHoverStyle.Default,
            "Cancelling mid-preview must close the cover and restore the saved hover animation.");

        // Reduced motion shows the final pose at once for every style.
        foreach (var kind in Enum.GetValues<DockHoverAnimationKind>())
        {
            dock.HoverStyle = LiquidDockHoverStyle.Create(kind);
            dock.SetLiquidReducedMotionForTesting(true);
            dock.LiquidSimulation.SetFocus(2);
            InvokeDock(dock, "RetargetLiquidMotion", false);
            Require(FindRenderItem(dock, "hover-2") is { HoverProgress: 1, SweepOpacity: 0 } && !dock.IsFrameLoopActive,
                $"{kind} must open instantly with reduced motion.");
            dock.LiquidSimulation.ClearFocus();
            dock.SetLiquidReducedMotionForTesting(false);
            dock.SettleLiquidForTesting();
        }
    }

    internal static void CheckIdleAnimationContracts()
    {
        var games = Enumerable.Range(0, 6)
            .Select(i => new GameEntry($"idle-{i}", $"Idle {i}", "Fixture", "#384F63"))
            .ToArray();
        var dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
        // An unattached visual is never IsVisible. The source stays hidden and never activates.
        using var source = new HwndSource(new HwndSourceParameters("Game Shelf smoke idle animation")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP without WS_VISIBLE.
            ExtendedWindowStyle = 0x08000000, // WS_EX_NOACTIVATE.
            Width = 0, Height = 0, PositionX = -32000, PositionY = -32000
        });
        source.RootVisual = dock;
        SetDockField(dock, "_loaded", true);
        dock.ApplyLaunchReducedMotion(false);
        dock.SetGames(games);
        LayoutDock(dock);
        dock.SettleLiquidForTesting();

        // None keeps the frame loop idle at rest.
        dock.IdleAnimation = DockIdleAnimationKind.None;
        Require(!dock.IsFrameLoopActive, "IdleAnimation.None at rest must not subscribe frames or run a timer.");

        var restSnap = dock.CurrentRenderSnapshot
            ?? throw new InvalidOperationException("Missing rest render snapshot for idle check.");
        var restNumeric = dock.CurrentNumericSnapshot;
        var restTop = restSnap.Contour.TopContour.ToArray();
        var restSlots = restSnap.Items.Select(item => (item.Id, item.SlotLeft, item.SlotRight, item.CenterX)).ToArray();

        // Liquid subscribes frames, subtly deforms the contour, and leaves item geometry stable.
        dock.IdleAnimation = DockIdleAnimationKind.Liquid;
        Require(dock.IsIdleFrameTimerRunning && !dock.IsFrameSubscribed,
            "Pure IdleAnimation.Liquid must tick from the timer without holding the Rendering subscription.");
        InvokeDock(dock, "AdvanceIdleState", 0.9);
        InvokeDock(dock, "ApplyLiquidAnimationFrame");
        var movedSnap = dock.CurrentRenderSnapshot
            ?? throw new InvalidOperationException("Missing active idle render snapshot.");
        var maxDelta = movedSnap.Contour.TopContour
            .Zip(restTop, (a, b) => Math.Abs(a.Y - b.Y) + Math.Abs(a.X - b.X))
            .Max();
        Require(maxDelta > 0.05, $"IdleAnimation.Liquid must subtly deform the outer contour (maxDelta={maxDelta:F4}).");
        var movedSlots = movedSnap.Items.Select(item => (item.Id, item.SlotLeft, item.SlotRight, item.CenterX)).ToArray();
        Require(movedSlots.SequenceEqual(restSlots),
            "IdleAnimation.Liquid must leave item slots and centers untouched.");

        Require(ReferenceEquals(restNumeric, dock.CurrentNumericSnapshot) && ReferenceEquals(restSnap.Items, movedSnap.Items),
            "Idle frames must reuse the settled simulation snapshot and render items.");

        var renderer = (LiquidDockRenderer)dock.FindName("LiquidRenderer")!;
        CaptureDockPixels(dock); // Populate retained drawings before exercising a second idle frame.
        InvokeDock(dock, "AdvanceIdleState", 0.1);
        InvokeDock(dock, "ApplyLiquidAnimationFrame");
        var retainedPixels = CaptureDockPixels(dock);
        Require(retainedPixels.Any(value => value != 0), "The idle rendering fixture must draw visible pixels.");
        renderer.Update(dock.CurrentRenderSnapshot);
        renderer.InvalidateVisual();
        Require(retainedPixels.SequenceEqual(CaptureDockPixels(dock)),
            "A retained idle frame must render the same pixels as direct drawing of the same snapshot.");

        // Turning off resets deformation back to rest.
        dock.IdleAnimation = DockIdleAnimationKind.None;
        InvokeDock(dock, "AdvanceIdleState", 0.1);
        InvokeDock(dock, "AdvanceIdleState", 0.1);
        InvokeDock(dock, "ApplyLiquidAnimationFrame");
        var resetSnap = dock.CurrentRenderSnapshot!;
        var resetDelta = resetSnap.Contour.TopContour
            .Zip(restTop, (a, b) => Math.Abs(a.Y - b.Y) + Math.Abs(a.X - b.X))
            .Max();
        Require(resetDelta < 1e-6, "Switching IdleAnimation to None must restore the rest contour.");

        dock.IdleAnimation = DockIdleAnimationKind.SurfaceSheen;
        CaptureDockPixels(dock);
        Require(renderer.IsIdleSheenAnimating && !dock.IsFrameLoopActive
            && ReferenceEquals(resetSnap, dock.CurrentRenderSnapshot),
            "Surface Sheen must animate independently of the Dock frame loop and contour.");
        renderer.HighContrastOverride = true;
        CaptureDockPixels(dock);
        Require(!renderer.IsIdleSheenAnimating, "High contrast must stop the sheen clock.");
        renderer.HighContrastOverride = false;
        CaptureDockPixels(dock);
        Require(renderer.IsIdleSheenAnimating, "Sheen must resume after high contrast clears.");

        dock.IdleAnimation = DockIdleAnimationKind.BreathingTide;
        for (var i = 0; i < 50; i++) InvokeDock(dock, "AdvanceIdleState", 0.1);
        InvokeDock(dock, "ApplyLiquidAnimationFrame");
        Require(!renderer.IsIdleSheenAnimating && dock.IsIdleFrameTimerRunning && !dock.IsFrameSubscribed
            && !dock.CurrentRenderSnapshot!.Contour.TopContour.SequenceEqual(restTop)
            && ReferenceEquals(resetSnap.Items, dock.CurrentRenderSnapshot.Items),
            "Breathing Tide must replace sheen with top contour motion and leave item geometry stable.");

        dock.IdleAnimation = DockIdleAnimationKind.Ripples;
        for (var i = 0; i < 6; i++) InvokeDock(dock, "AdvanceIdleState", 0.1);
        InvokeDock(dock, "ApplyLiquidAnimationFrame");
        Require(!dock.CurrentRenderSnapshot!.Contour.TopContour.SequenceEqual(restTop),
            "Selecting Ripples must start a visible burst.");
        for (var i = 0; i < 22; i++) InvokeDock(dock, "AdvanceIdleState", 0.1);
        InvokeDock(dock, "CompositionTarget_Rendering", dock, EventArgs.Empty);
        var rippleTimer = GetDockField<DispatcherTimer>(dock, "_idleRippleTimer");
        Require(rippleTimer.IsEnabled && !dock.IsFrameLoopActive
            && dock.CurrentRenderSnapshot!.Contour.TopContour.SequenceEqual(restTop),
            "Ripples must restore the contour and unsubscribe during their timer-only rest.");
        dock.IdleAnimation = DockIdleAnimationKind.None;
        Require(!rippleTimer.IsEnabled, "Switching idle modes must cancel a pending ripple.");

        // Suspension, ForceHideDockImmediate, reduced motion and unload pause idle frames cleanly.
        dock.IdleAnimation = DockIdleAnimationKind.Liquid;
        Require(dock.IsIdleFrameTimerRunning, "IdleAnimation.Liquid must restart before suspension check.");
        dock.SetSuspended(true);
        Require(!dock.IsFrameLoopActive, "SetSuspended(true) must pause idle frames.");
        dock.SetSuspended(false);
        LayoutDock(dock);
        Require(dock.IsFrameLoopActive, "Resuming a visible dock with Liquid idle must restart frames.");

        dock.SettleLiquidForTesting();
        dock.ForceHideDockImmediate();
        Require(!dock.IsFrameLoopActive, "ForceHideDockImmediate must pause idle frames.");

        dock.ApplyLaunchReducedMotion(true);
        dock.SetVisibilityReducedMotion(true);
        dock.CompleteVisibilityToVisible();
        Require(!dock.IsFrameLoopActive, "Reduced motion must pause idle frames.");

        dock.ApplyLaunchReducedMotion(false);
        dock.SetVisibilityReducedMotion(false);
        CheckIdleDriverAndPauseContracts(dock, renderer, restTop);
        typeof(DockView).GetMethod("DockView_Unloaded", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(dock, [dock, new RoutedEventArgs()]);
        Require(!dock.IsFrameLoopActive, "Unloading DockView must stop idle frames.");
    }

    private static void CheckIdleDriverAndPauseContracts(DockView dock, LiquidDockRenderer renderer, Point[] restTop)
    {
        void Frame() => InvokeDock(dock, "CompositionTarget_Rendering", dock, EventArgs.Empty);
        Point[] Top() => dock.CurrentRenderSnapshot!.Contour.TopContour.ToArray();

        dock.IdleAnimation = DockIdleAnimationKind.None;
        dock.IdleAnimation = DockIdleAnimationKind.Liquid;
        dock.SettleLiquidForTesting();
        Require(dock.IsIdleFrameTimerRunning && !dock.IsFrameSubscribed, "Settled Liquid idle must be timer-driven.");

        // Interaction hands over to Rendering, and settling hands back.
        dock.LiquidSimulation.InjectLaunchRipple(0);
        InvokeDock(dock, "IdleFrameTimer_Tick", dock, EventArgs.Empty);
        Require(dock.IsFrameSubscribed && !dock.IsIdleFrameTimerRunning,
            "Motion during idle must move the frame loop to Rendering.");
        // Settle the simulation alone so the Rendering handler itself has to hand back.
        for (var i = 0; i < 600 && !dock.LiquidSimulation.IsSettled; i++)
            dock.LiquidSimulation.Step(TimeSpan.FromMilliseconds(32));
        Require(dock.LiquidSimulation.IsSettled && dock.IsFrameSubscribed, "The handback fixture must still be on Rendering.");
        Thread.Sleep(2);
        Frame();
        Require(dock.IsIdleFrameTimerRunning && !dock.IsFrameSubscribed,
            "Settling must move the frame loop back to the idle timer.");
        dock.SettleLiquidForTesting();

        // Pause freezes the phase without a jump, idempotently; resume continues from it.
        InvokeDock(dock, "AdvanceIdleState", 0.1);
        for (var i = 0; i < 4; i++) InvokeDock(dock, "AdvanceIdleState", 0.1);
        InvokeDock(dock, "ApplyLiquidAnimationFrame");
        var frozen = Top();
        var time = GetDockField<double>(dock, "_idleTimeSeconds");
        Require(!frozen.SequenceEqual(restTop), "The pause fixture must start from a deformed contour.");
        dock.SetIdleMotionPaused(true);
        dock.SetIdleMotionPaused(true);
        InvokeDock(dock, "AdvanceIdleState", 0.1);
        InvokeDock(dock, "ApplyLiquidAnimationFrame");
        Require(!dock.IsFrameLoopActive && Top().SequenceEqual(frozen)
            && GetDockField<double>(dock, "_idleTimeSeconds") == time,
            "Paused idle motion must stop both frame drivers and hold the contour.");

        // The paused Dock stays interactive and returns to a frame-free rest.
        dock.LiquidSimulation.InjectLaunchRipple(0);
        InvokeDock(dock, "StartLiquidFrames");
        Require(dock.IsFrameSubscribed, "A paused Dock must still animate interaction.");
        dock.SettleLiquidForTesting();
        Thread.Sleep(2);
        Frame();
        Require(!dock.IsFrameLoopActive, "A paused, settled Dock must release the frame loop again.");

        dock.SetIdleMotionPaused(false);
        dock.SetIdleMotionPaused(false);
        Require(dock.IsIdleFrameTimerRunning && !dock.IsFrameSubscribed
            && GetDockField<double>(dock, "_idleTimeSeconds") == time && Top().SequenceEqual(frozen),
            "Resuming must restart the idle timer from the held phase.");

        dock.SetIdleMotionPaused(true);
        dock.IdleAnimation = DockIdleAnimationKind.SurfaceSheen;
        CaptureDockPixels(dock);
        Require(!renderer.IsIdleSheenAnimating && !dock.IsFrameLoopActive, "A paused Dock must not start the sheen clock.");
        dock.SetIdleMotionPaused(false);
        CaptureDockPixels(dock);
        Require(renderer.IsIdleSheenAnimating, "Resuming must restart the sheen.");
        dock.SetIdleMotionPaused(true);
        CaptureDockPixels(dock);
        Require(!renderer.IsIdleSheenAnimating, "Pausing must stop the sheen clock.");
        dock.SetIdleMotionPaused(false);

        dock.IdleAnimation = DockIdleAnimationKind.Ripples;
        for (var i = 0; i < 28; i++) InvokeDock(dock, "AdvanceIdleState", 0.1);
        Frame();
        var rippleTimer = GetDockField<DispatcherTimer>(dock, "_idleRippleTimer");
        Require(rippleTimer.IsEnabled, "The Ripples pause fixture must reach its timer rest.");
        dock.SetIdleMotionPaused(true);
        Require(!rippleTimer.IsEnabled && !dock.IsFrameLoopActive, "Pausing must cancel the pending ripple.");
        dock.SetIdleMotionPaused(false);
        Require(rippleTimer.IsEnabled && !dock.IsFrameLoopActive, "Resuming during a ripple rest must re-arm it.");

        // Cleanup paths stop a running idle timer immediately.
        dock.IdleAnimation = DockIdleAnimationKind.BreathingTide;
        Require(dock.IsIdleFrameTimerRunning, "Breathing Tide must be timer-driven.");
        dock.ApplyLaunchReducedMotion(true);
        Require(!dock.IsFrameLoopActive, "Reduced motion must stop a running idle timer.");
        dock.ApplyLaunchReducedMotion(false);
        dock.IdleAnimation = DockIdleAnimationKind.Liquid;
        dock.SettleLiquidForTesting();
        Require(dock.IsIdleFrameTimerRunning, "The unload fixture must have a running idle timer.");
    }

    private static void LayoutDock(DockView dock)
    {
        dock.Measure(dock.PreferredWindowSize);
        dock.Arrange(new Rect(dock.PreferredWindowSize));
        dock.UpdateLayout();
    }

    private static object? InvokeDock(DockView dock, string method, params object[] arguments) =>
        typeof(DockView).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(dock, arguments);

    private static T GetDockField<T>(DockView dock, string name) =>
        (T)typeof(DockView).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dock)!;

    private static void SetDockField(DockView dock, string name, object? value) =>
        typeof(DockView).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(dock, value);

    private static IReadOnlyDictionary<string, int> _GameIndexes(DockView dock) =>
        (IReadOnlyDictionary<string, int>)GetDockField<Dictionary<string, int>>(dock, "_gameIndexes");

    private static GameShelf.App.Presentation.LiquidDock.LiquidDockItemRenderState? FindRenderItem(DockView dock, string id) =>
        dock.CurrentRenderSnapshot?.Items.FirstOrDefault(item => item.Id == id);

    private static void RequireNavClear(DockView dock, string context)
    {
        var previous = (Button)dock.FindName("PreviousButton")!;
        var next = (Button)dock.FindName("NextButton")!;
        Require(previous.Visibility == Visibility.Visible && next.Visibility == Visibility.Visible,
            $"{context}: overflow navigation buttons must be visible.");
        var bounds = (Rect?)typeof(DockView)
            .GetMethod("GetLiquidDockBounds", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(dock, null);
        Require(bounds is { Width: > 1, Height: > 1 },
            $"{context}: overflow dock must publish a dock silhouette for navigation clearance checks.");
        var stage = dock.PreferredWindowSize;
        foreach (var button in new[] { previous, next })
        {
            var rect = new Rect(Canvas.GetLeft(button), Canvas.GetTop(button), button.Width, button.Height);
            Require(double.IsFinite(rect.X) && double.IsFinite(rect.Y)
                && rect.Left >= -0.01 && rect.Top >= -0.01
                && rect.Right <= stage.Width + 0.01 && rect.Bottom <= stage.Height + 0.01,
                $"{context}: navigation button {rect} must remain reachable inside the stage {stage}.");
            Require(!rect.IntersectsWith(bounds!.Value),
                $"{context}: navigation button {rect} must not overlap the Liquid dock silhouette {bounds.Value}.");
        }
    }

    internal static byte[] CaptureDockPixels(DockView dock)
    {
        LayoutDock(dock);
        var width = Math.Max(1, (int)Math.Ceiling(dock.PreferredWindowSize.Width));
        var height = Math.Max(1, (int)Math.Ceiling(dock.PreferredWindowSize.Height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(dock);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    private static int CountOpaquePixelsNearColumn(byte[] pixels, int width, int height, int centerX, int band)
    {
        if (pixels.Length < width * height * 4) return 0;
        var left = Math.Clamp(centerX - band, 0, width - 1);
        var right = Math.Clamp(centerX + band, 0, width - 1);
        var opaque = 0;
        for (var y = 0; y < height; y++)
            for (var x = left; x <= right; x++)
                if (pixels[(y * width + x) * 4 + 3] > 0) opaque++;
        return opaque;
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
