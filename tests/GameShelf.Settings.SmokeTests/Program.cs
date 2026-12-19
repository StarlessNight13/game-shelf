using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GameShelf.App.Background;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation;
using GameShelf.App.Settings;
using GameShelf.App.Updates;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;
using Microsoft.Win32;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var background = args.Contains("--background", StringComparer.Ordinal);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        var result = 1;
        app.Startup += async (_, _) =>
        {
            var root = Path.Combine(Path.GetTempPath(), "GameShelf-settings-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                await StorageAsync(root);
                ProjectionAndPlacement();
                DockPreviewLayoutContracts();
                DockBackgroundSwatchContracts();
                await CoordinatorAsync(root);
                await DockSettingsAsync(root);
                await BoardPreviewRoundTripAsync(root);
                NativeStartup(root);
                Instance(root);
                await TrayAsync(!background && args.Contains("--desktop"));
                if (background)
                    Console.WriteLine("PASS: background settings storage, board preview rollback/save, projection, startup, instance and tray callbacks. SKIP: settings and metadata dialogs.");
                else
                {
                    await DialogAsync(root);
                    await MetadataDialogAsync(root);
                    Console.WriteLine("Settings persistence, recovery, projection, placement, startup, instance and tray checks passed.");
                }
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); }
            finally { Directory.Delete(root, true); app.Shutdown(result); }
        };
        app.Run();
        return result;
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static async Task FailsAsync<T>(Func<Task> action) where T : Exception
    { try { await action(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name); }

    private static async Task StorageAsync(string root)
    {
        var path = Path.Combine(root, "storage", "settings.json");
        var store = new JsonSettingsStore(path);
        var initial = await store.LoadAsync();
        Check(initial.CanSave && !initial.Settings.LaunchAtLogon && initial.Settings.DesktopMode
            && !initial.Settings.EnableShelfDragging, "Fresh settings must use the desktop widget with startup and dragging disabled.");
        var legacyPath = Path.Combine(root, "legacy-movement.json");
        await File.WriteAllTextAsync(legacyPath, "{\"version\":1,\"bottomOffset\":35}");
        var legacy = (await new JsonSettingsStore(legacyPath).LoadAsync()).Settings;
        Check(!legacy.EnableShelfDragging && legacy.DesktopMode && legacy.ShelfItemScale == 1,
            "Omitted preferences must use the locked desktop default.");
        await File.WriteAllTextAsync(legacyPath, "{\"version\":1,\"desktopMode\":false}");
        Check(!(await new JsonSettingsStore(legacyPath).LoadAsync()).Settings.DesktopMode,
            "An explicitly saved preview preference must remain in preview.");
        var first = new UserSettings { InstalledLibrary = true, DesktopMode = true, MonitorDevice = "fixture-monitor", HorizontalPosition = 0.2,
            BottomOffset = 40, ShelfItemScale = 0.75, EnableShelfDragging = true, GameOrder = ["steam:20", "steam:10"], HiddenGames = ["steam:10"],
            ExecutableOverrides = new() { ["steam:20"] = Path.Combine(root, "Chosen game.exe") },
            Metadata = new() { ["steam:20"] = new("Local title", "Offline notes\nSecond line") } };
        await store.SaveAsync(first);
        await store.SaveAsync(first with { BottomOffset = 60 });
        var restarted = await new JsonSettingsStore(path).LoadAsync();
        Check(restarted.CanSave && restarted.Settings.BottomOffset == 60 && restarted.Settings.GameOrder.SequenceEqual(first.GameOrder)
            && restarted.Settings.HiddenGames.SequenceEqual(first.HiddenGames) && restarted.Settings.MonitorDevice == "fixture-monitor", "Restart lost settings.");
        Check(restarted.Settings.ExecutableOverrides["steam:20"] == first.ExecutableOverrides["steam:20"], "Restart lost executable choice.");
        Check(restarted.Settings.Metadata["steam:20"] == first.Metadata["steam:20"], "Restart lost display metadata.");
        Check(restarted.Settings.EnableShelfDragging, "Restart lost explicitly enabled shelf movement.");
        Check(restarted.Settings.ShelfItemScale == 0.75, "Restart lost the saved shelf item size.");
        foreach (var scale in new[] { double.NaN, double.PositiveInfinity, 0.49, 1.51 })
            await FailsAsync<InvalidDataException>(() => store.SaveAsync(first with { ShelfItemScale = scale }));
        Check((await new JsonSettingsStore(store.BackupPath).LoadAsync()).Settings.BottomOffset == 40, "Backup must contain the last good version.");
        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            await FailsAsync<OperationCanceledException>(() => store.SaveAsync(first, cancellation.Token));
        }
        Check((await new JsonSettingsStore(path).LoadAsync()).Settings.BottomOffset == 60, "Cancelled write replaced current data.");
        Check(!Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp-*").Any(), "Temporary files leaked.");
        await File.WriteAllTextAsync(path, "corrupt fixture");
        var recovered = await store.LoadAsync();
        Check(!recovered.CanSave && recovered.Settings.BottomOffset == 40, "Corrupt data must recover read-only from validated backup.");
        await FailsAsync<InvalidDataException>(() => store.SaveAsync(first));
        Check(await File.ReadAllTextAsync(path) == "corrupt fixture", "Invalid original was overwritten.");
        await store.ResetAsync();
        Check((await store.LoadAsync()).CanSave && Directory.GetFiles(Path.GetDirectoryName(path)!, "*.preserved-*").Length == 2, "Reset must preserve both originals.");

        foreach (var content in new[] { "[]", "null", "{}", "{\"version\":\"1\"}", "{\"version\":2}", "{\"version\":1,\"gameOrder\":null}",
            "{\"version\":1,\"horizontalPosition\":2}", "{\"version\":1,\"shelfItemScale\":0}", "{\"version\":1,\"shelfItemScale\":2}", "{\"version\":1,\"gameOrder\":[\"a\",\"a\"]}",
            "{\"version\":1,\"metadata\":null}", "{\"version\":1,\"metadata\":{\"steam:20\":null}}",
            "{\"version\":1,\"metadata\":{\"steam:20\":{\"title\":\"\"}}}", new string('x', JsonSettingsStore.MaximumBytes + 1) })
        {
            var invalidPath = Path.Combine(root, "invalid-" + Guid.NewGuid().ToString("N") + ".json");
            await File.WriteAllTextAsync(invalidPath, content);
            var invalidStore = new JsonSettingsStore(invalidPath);
            var invalid = await invalidStore.LoadAsync();
            Check(!invalid.CanSave && !invalid.Settings.LaunchAtLogon, "Invalid/newer settings became writable or enabled startup.");
            await FailsAsync<InvalidDataException>(() => invalidStore.SaveAsync(first));
            Check(await File.ReadAllTextAsync(invalidPath) == content, "Unsupported schema was not preserved.");
        }
        var migrationPath = Path.Combine(root, "migration.json");
        await File.WriteAllTextAsync(migrationPath, "{\"version\":0,\"bottomOffset\":30}");
        var migrationStore = new JsonSettingsStore(migrationPath);
        var migrated = await migrationStore.LoadAsync();
        Check(migrated.Settings.Version == 1 && migrated.Settings.BottomOffset == 30, "Version 0 upgrade lost values.");
        await migrationStore.SaveAsync(migrated.Settings);
        Check((await File.ReadAllTextAsync(migrationStore.BackupPath)).Contains("\"version\":0"), "Migration must preserve the old file as backup.");
        await File.WriteAllTextAsync(migrationPath, "{\"version\":99}");
        await FailsAsync<InvalidDataException>(() => migrationStore.SaveAsync(first));
        Check((await File.ReadAllTextAsync(migrationPath)).Contains("99"), "External future-version update was overwritten.");

        var directoryPath = Path.Combine(root, "not-a-file"); Directory.CreateDirectory(directoryPath);
        var failedStore = new JsonSettingsStore(directoryPath);
        await failedStore.LoadAsync();
        await FailsAsync<IOException>(() => failedStore.SaveAsync(first));
        Check(Directory.Exists(directoryPath), "Failed replacement damaged existing data.");

        var backupOnlyPath = Path.Combine(root, "invalid-backup.json");
        var backupOnlyStore = new JsonSettingsStore(backupOnlyPath);
        await backupOnlyStore.LoadAsync();
        await backupOnlyStore.SaveAsync(first);
        await File.WriteAllTextAsync(backupOnlyStore.BackupPath, "{\"version\":99}");
        await FailsAsync<InvalidDataException>(() => backupOnlyStore.SaveAsync(first with { BottomOffset = 70 }));
        var backupOnlyLoaded = await backupOnlyStore.LoadAsync();
        Check(!backupOnlyLoaded.CanSave && backupOnlyLoaded.Settings.BottomOffset == 40, "Invalid backup must preserve usable primary preferences read-only.");
        Check((await File.ReadAllTextAsync(backupOnlyStore.BackupPath)).Contains("99"), "Future backup was silently overwritten.");
    }

    private static void ProjectionAndPlacement()
    {
        GameEntry Entry(string id) => new(id, id, "fixture", "#000000");
        var settings = new UserSettings { GameOrder = ["absent", "b", "a"], HiddenGames = ["a"] };
        Check(settings.Project([Entry("a"), Entry("c"), Entry("b"), Entry("d")]).Select(game => game.Id).SequenceEqual(["b", "c", "d"]), "Projection reordered new IDs or exposed hidden games.");
        Check(settings.Project([Entry("absent"), Entry("b")]).First().Id == "absent", "Returning IDs lost their order.");
        var original = Entry("b") with { LaunchTarget = "ignored legacy fixture", Installation = new("steam", "20", "fixture", InstallationState.Installed) };
        var edited = (settings with { Metadata = new() { ["b"] = new("Display name", "Notes") } }).Project([original]).Single();
        Check(edited.Title == "Display name" && edited == (original with { Title = "Display name" }), "Display metadata changed the installation or launch identity.");
        foreach (var invalid in new[] { new GameMetadata(""), new GameMetadata(new string('x', 201)), new GameMetadata("Title\nInjected"), new GameMetadata("Title", new string('x', 2001)) })
        {
            try { invalid.Validate(); throw new Exception("Invalid metadata accepted."); }
            catch (InvalidDataException) { }
        }
        var work = new Rect(-1920, -200, 1920, 1080);
        var left = ShelfPlacement.Calculate(work, 1040, 478, 1, 0, 12);
        var right = ShelfPlacement.Calculate(work, 1040, 478, 1.5, 1, 40);
        Check(left.Left == -1920 && right.Right == 0 && right.Bottom == work.Bottom - 60, "Physical placement ignores origin/DPI.");
        Check(work.Contains(ShelfPlacement.Calculate(work, 4000, 2000, 1.5, 1, 200)), "Oversized placement escapes work area.");
    }

    private static void DockPreviewLayoutContracts()
    {
        var centered = DockPreviewLayout.Calculate(UserSettings.DefaultDockIconSize, 0.5, UserSettings.DefaultDockBottomOffset);
        Check(centered.Items.Count == 5
            && centered.Items.Select(item => item.Index).SequenceEqual([0, 1, 2, 3, 4]),
            "The Dock illustration must show five ordered placeholder icons.");
        var highlighted = centered.Items[DockPreviewLayout.HighlightedIndex];
        Check(highlighted.Highlighted && highlighted.Scale == DockPreviewLayout.PeakScale,
            "The Dock illustration must show the reference peak magnification.");
        for (var i = 1; i < centered.Items.Count; i++)
            Check(centered.Items[i].Bounds.Left > centered.Items[i - 1].Bounds.Left
                && centered.Items[i].Bounds.Left >= centered.Items[i - 1].Bounds.Right - 0.001,
                "Dock illustration icons must stay ordered without overlap.");
        Check(centered.Items.All(item =>
                Math.Abs(item.Bounds.Bottom - (centered.Tray.Bottom - DockPreviewLayout.TrayPadding)) < 0.001),
            "Dock illustration icons must rise from the tray's bottom edge.");

        var left = DockPreviewLayout.Calculate(40, 0, 12);
        var right = DockPreviewLayout.Calculate(40, 1, 12);
        Check(left.Items[0].Bounds.Left >= -0.001
            && right.Items[^1].Bounds.Right <= DockPreviewLayout.ViewportWidth + 0.001,
            "Dock illustration icons must stay inside the illustrative work area at both horizontal extremes.");
        Check(left.Tray.Left < centered.Tray.Left && centered.Tray.Left < right.Tray.Left,
            "Dock horizontal position must move the illustrated tray.");

        var small = DockPreviewLayout.Calculate(32, 0.5, 12);
        var large = DockPreviewLayout.Calculate(64, 0.5, 12);
        Check(large.Tray.Width > small.Tray.Width && large.Tray.Height > small.Tray.Height
            && large.Items[0].Bounds.Width > small.Items[0].Bounds.Width,
            "Dock icon size must scale the illustrated tray and icons.");
        var low = DockPreviewLayout.Calculate(40, 0.5, 0);
        var high = DockPreviewLayout.Calculate(40, 0.5, UserSettings.MaximumDockBottomOffset);
        Check(high.Tray.Bottom < low.Tray.Bottom && high.Tray.Bottom > 0,
            "Dock bottom offset must raise the illustrated tray without leaving the work area.");

        var bounds = centered.Items.Select(item => item.Bounds).Append(centered.Tray).ToArray();
        Check(bounds.All(rect => double.IsFinite(rect.X) && double.IsFinite(rect.Y)
            && double.IsFinite(rect.Width) && double.IsFinite(rect.Height)),
            "Dock illustration geometry must stay finite.");
        var clamped = DockPreviewLayout.Calculate(999, 2, -5);
        Check(clamped.Tray.Width == DockPreviewLayout.Calculate(64, 1, 0).Tray.Width,
            "Dock illustration must clamp out-of-range values to the supported settings bounds.");
    }

    private static void DockBackgroundSwatchContracts()
    {
        // Tag-based selection must not depend on item order matching the enum.
        var shuffled = new ComboBox();
        foreach (var tag in new[] { "CustomAcrylic", "Solid", "Transparent" })
            shuffled.Items.Add(new ComboBoxItem { Tag = tag });
        Check(DockBackgroundSettingsHelper.TrySelectByTag(shuffled, DockBackgroundKind.Transparent)
            && shuffled.SelectedIndex == 2
            && ((ComboBoxItem)shuffled.SelectedItem!).Tag as string == "Transparent",
            "Dock Background selection did not match the item Tag in a shuffled selector.");
        var unmatched = new ComboBox();
        foreach (var tag in new[] { "Solid", "Transparent" })
            unmatched.Items.Add(new ComboBoxItem { Tag = tag });
        Check(!DockBackgroundSettingsHelper.TrySelectByTag(unmatched, DockBackgroundKind.CustomColor)
            && unmatched.SelectedIndex == 0,
            "Dock Background selection without a matching Tag must fall back safely.");
        Check(!DockBackgroundSettingsHelper.TrySelectByTag(new ComboBox(), DockBackgroundKind.Mica),
            "Dock Background selection on an empty selector must not throw.");

        // Picker output is normalized to #RRGGBB; typed #AARRGGBB stays accepted downstream.
        Check(DockBackgroundSettingsHelper.NormalizePickerColor("#80112233") == "#112233"
            && DockBackgroundSettingsHelper.NormalizePickerColor("#112233") == "#112233"
            && DockBackgroundSettingsHelper.NormalizePickerColor("  #aabbcc ") == "#AABBCC"
            && DockBackgroundSettingsHelper.NormalizePickerColor("not-a-color") == "not-a-color",
            "Color-picker output was not normalized to #RRGGBB (alpha dropped).");
        Check(UserSettings.IsHexColor("#80112233")
            && DockAppearance.ResolveBackground(new DockBackgroundSpec(
                DockBackgroundKind.CustomAcrylic, "#101214", 0.72, "#80112233", 0.5, 0.5)) is not null,
            "Core validation and the resolver must keep accepting #AARRGGBB from external/legacy JSON.");
        // The Settings read path drops typed alpha so the sliders are the sole
        // transparency control; invalid text still falls back for validation.
        Check(DockBackgroundSettingsHelper.NormalizeHexColor("#80112233", "#101214") == "#112233"
            && DockBackgroundSettingsHelper.NormalizeHexColor("  #aabbcc ", "#101214") == "#AABBCC"
            && DockBackgroundSettingsHelper.NormalizeHexColor("not-a-color", "#80112233") == "#112233"
            && DockBackgroundSettingsHelper.NormalizeHexColor("not-a-color", "garbage") == "garbage"
            && DockBackgroundSettingsHelper.NormalizeHexColor(null, "#101214") == "#101214",
            "Typed dock colors must normalize to #RRGGBB in the Settings read path.");

        // Unset CustomSpec renders defaults for the kind; DP-set values and Kind changes react.
        var swatch = new DockBackgroundSwatch();
        Check(swatch.CustomSpec is null && swatch.EffectiveSpec == DockBackgroundSpec.Default,
            "An unset swatch spec must render the default spec for its kind.");
        swatch.Kind = DockBackgroundKind.CustomColor;
        Check(swatch.EffectiveSpec == (DockBackgroundSpec.Default with { Kind = DockBackgroundKind.CustomColor }),
            "Kind alone must render the defaults for the new kind.");
        var supplied = new DockBackgroundSpec(DockBackgroundKind.Mica, "#112233", 0.4, "#445566", 0.3, 0.2);
        swatch.SetValue(DockBackgroundSwatch.CustomSpecProperty, supplied);
        Check(swatch.EffectiveSpec.Kind == DockBackgroundKind.CustomColor
            && swatch.EffectiveSpec.CustomColor == "#112233"
            && swatch.EffectiveSpec.CustomTintColor == "#445566",
            "A DP-set custom spec must keep the swatch kind and its custom values.");
        swatch.Kind = DockBackgroundKind.CustomAcrylic;
        Check(swatch.EffectiveSpec.Kind == DockBackgroundKind.CustomAcrylic
            && swatch.EffectiveSpec.CustomTintColor == "#445566"
            && Math.Abs(swatch.EffectiveSpec.CustomTintOpacity - 0.3) < 0.0001,
            "Changing Kind must re-render for the new kind while keeping supplied values.");
        swatch.SetValue(DockBackgroundSwatch.CustomSpecProperty, null);
        Check(swatch.CustomSpec is null
            && swatch.EffectiveSpec == (DockBackgroundSpec.Default with { Kind = DockBackgroundKind.CustomAcrylic }),
            "Clearing the custom spec must fall back to the kind defaults.");

        // ApplySpec early-outs on unchanged/irrelevant inputs and applies relevant changes once.
        var applied = new DockBackgroundSwatch { Kind = DockBackgroundKind.CustomAcrylic };
        applied.ApplySpec(supplied);
        Check(applied.AppliedSpecCount == 1 && applied.EffectiveSpec.CustomTintColor == "#445566",
            "The first ApplySpec must apply the live spec.");
        applied.ApplySpec(supplied);
        applied.ApplySpec(supplied with { CustomColor = "#999999", CustomOpacity = 0.9 });
        Check(applied.AppliedSpecCount == 1,
            "ApplySpec must early-out for unchanged or kind-irrelevant field changes.");
        applied.ApplySpec(supplied with { CustomTintOpacity = 0.31 });
        Check(applied.AppliedSpecCount == 2,
            "ApplySpec must apply a relevant custom-field change.");

        // Clip geometry is cached per size and frozen.
        var first = DockBackgroundSwatch.GetClipGeometry(36, 18);
        var second = DockBackgroundSwatch.GetClipGeometry(36, 18);
        var other = DockBackgroundSwatch.GetClipGeometry(52, 28);
        Check(ReferenceEquals(first, second) && first.IsFrozen && !ReferenceEquals(first, other)
            && first.Bounds == new Rect(0, 0, 36, 18)
            && DockBackgroundSwatch.CachedClipGeometryCount >= 2,
            "Swatch clip geometry must be cached frozen per size.");

        // High-contrast branch (explicit flag; no real high-contrast desktop needed).
        Check(ReferenceEquals(DockAppearance.ResolveBackground(supplied, highContrast: true), SystemColors.WindowBrush),
            "High contrast must override the selected Dock Background material.");
        Check(ReferenceEquals(DockSettingsPreview.ResolveTrayBorderBrush(false), DockAppearance.TrayBorderBrush())
            && ReferenceEquals(DockSettingsPreview.ResolveTrayBorderBrush(true), SystemColors.WindowTextBrush),
            "The illustrative tray border must match the real tray border, including high contrast.");
        Check(ReferenceEquals(DockBackgroundSwatch.ResolveBorderPen(true).Brush, SystemColors.WindowTextBrush)
            && !ReferenceEquals(DockBackgroundSwatch.ResolveBorderPen(false).Brush, SystemColors.WindowTextBrush),
            "The swatch border must use the system text brush under high contrast and stay visible.");
    }

    private static async Task DockSettingsAsync(string root)
    {
        var path = Path.Combine(root, "dock-settings.json");
        var startup = new FixtureStartup();
        var session = new SettingsSession(new JsonSettingsStore(path), startup);
        await session.LoadAsync();
        var original = session.Current with
        {
            Layout = LayoutMode.Dock,
            BubbleAppearance = BubbleAppearance.Hexagon,
            BubbleHorizontalPosition = 0.2,
            BubbleVerticalPosition = 0.8,
            HorizontalPosition = 0.3,
            BottomOffset = 40,
            DockIconSize = 48,
            DockHorizontalPosition = 0.25,
            DockBottomOffset = 90,
            DockBackground = DockBackgroundKind.CustomAcrylic,
            DockBackgroundCustomColor = "#203040",
            DockBackgroundCustomOpacity = 0.66,
            DockBackgroundCustomTintColor = "#A0B0C0",
            DockBackgroundCustomTintOpacity = 0.44,
            DockBackgroundCustomLuminosity = 0.37,
            DockShadow = true,
            DockShadowOpacity = 0.35
        };
        await session.SaveAsync(original, updateStartup: false);
        var reloaded = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        Check(reloaded.DockIconSize == 48 && reloaded.DockHorizontalPosition == 0.25
            && reloaded.DockBottomOffset == 90 && reloaded.DockBackground == DockBackgroundKind.CustomAcrylic
            && reloaded.DockBackgroundCustomColor == "#203040" && Math.Abs(reloaded.DockBackgroundCustomOpacity - 0.66) < 0.0001
            && reloaded.DockBackgroundCustomTintColor == "#A0B0C0" && Math.Abs(reloaded.DockBackgroundCustomTintOpacity - 0.44) < 0.0001
            && Math.Abs(reloaded.DockBackgroundCustomLuminosity - 0.37) < 0.0001
            && reloaded.DockShadow && Math.Abs(reloaded.DockShadowOpacity - 0.35) < 0.0001,
            "Restart lost independent Dock preferences.");
        Check(reloaded.HorizontalPosition == 0.3 && reloaded.BottomOffset == 40
            && reloaded.BubbleHorizontalPosition == 0.2 && reloaded.BubbleVerticalPosition == 0.8,
            "Dock preferences disturbed Shelf or Bubble placement.");

        session.BeginPreview();
        var draft = session.Current with
        {
            DockStyle = DockStyle.Connected, DockIconSize = 64, DockHorizontalPosition = 1, DockBottomOffset = 200,
            DockBackground = DockBackgroundKind.MicaAlt, DockBackgroundCustomColor = "#334455",
            DockBackgroundCustomOpacity = 0.55, DockBackgroundCustomTintColor = "#667788",
            DockBackgroundCustomTintOpacity = 0.81, DockBackgroundCustomLuminosity = 0.25,
            DockShadow = false, DockShadowOpacity = 0.8
        };
        session.Preview(draft);
        Check(session.Current.DockIconSize == 64 && session.Current.DockHorizontalPosition == 1
            && session.Current.DockStyle == DockStyle.Connected
            && session.Current.DockBottomOffset == 200 && session.Current.DockBackground == DockBackgroundKind.MicaAlt
            && session.Current.DockBackgroundCustomColor == "#334455" && Math.Abs(session.Current.DockBackgroundCustomOpacity - 0.55) < 0.0001
            && session.Current.DockBackgroundCustomTintColor == "#667788" && Math.Abs(session.Current.DockBackgroundCustomTintOpacity - 0.81) < 0.0001
            && Math.Abs(session.Current.DockBackgroundCustomLuminosity - 0.25) < 0.0001
            && !session.Current.DockShadow && Math.Abs(session.Current.DockShadowOpacity - 0.8) < 0.0001
            && session.Current.HorizontalPosition == 0.3 && session.Current.BottomOffset == 40
            && session.Current.BubbleHorizontalPosition == 0.2 && session.Current.BubbleVerticalPosition == 0.8,
            "A Dock draft changed Shelf or Bubble placement.");
        Check((await new JsonSettingsStore(path).LoadAsync()).Settings.DockIconSize == 48,
            "Apply leaked Dock preferences to the settings file.");
        session.RollbackPreview();
        Check(!session.IsPreviewing && session.Current.DockIconSize == 48
            && session.Current.DockHorizontalPosition == 0.25 && session.Current.DockBottomOffset == 90
            && session.Current.DockBackground == DockBackgroundKind.CustomAcrylic
            && session.Current.DockBackgroundCustomColor == "#203040" && session.Current.DockBackgroundCustomTintColor == "#A0B0C0"
            && Math.Abs(session.Current.DockBackgroundCustomLuminosity - 0.37) < 0.0001
            && session.Current.DockShadow
            && Math.Abs(session.Current.DockShadowOpacity - 0.35) < 0.0001,
            "Cancel lost the saved Dock preferences.");

        await CheckDockEditorAsync(session, original);
        var afterEditor = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        Check(afterEditor.DockIconSize == original.DockIconSize
            && afterEditor.DockHorizontalPosition == original.DockHorizontalPosition
            && afterEditor.DockBottomOffset == original.DockBottomOffset
            && afterEditor.DockBackground == original.DockBackground
            && afterEditor.DockBackgroundCustomColor == original.DockBackgroundCustomColor
            && Math.Abs(afterEditor.DockBackgroundCustomOpacity - original.DockBackgroundCustomOpacity) < 0.0001
            && afterEditor.DockBackgroundCustomTintColor == original.DockBackgroundCustomTintColor
            && Math.Abs(afterEditor.DockBackgroundCustomTintOpacity - original.DockBackgroundCustomTintOpacity) < 0.0001
            && Math.Abs(afterEditor.DockBackgroundCustomLuminosity - original.DockBackgroundCustomLuminosity) < 0.0001
            && afterEditor.DockShadow == original.DockShadow
            && Math.Abs(afterEditor.DockShadowOpacity - original.DockShadowOpacity) < 0.0001
            && afterEditor.HorizontalPosition == original.HorizontalPosition
            && afterEditor.BottomOffset == original.BottomOffset,
            "The Dock editor's Apply and close changed persisted preferences.");

        session.BeginPreview();
        var savedDraft = original with
        {
            DockIconSize = 56, DockHorizontalPosition = 0.75, DockBottomOffset = 24,
            DockBackground = DockBackgroundKind.Transparent, DockBackgroundCustomColor = "#445566",
            DockBackgroundCustomOpacity = 0.55, DockBackgroundCustomTintColor = "#778899",
            DockBackgroundCustomTintOpacity = 0.33, DockBackgroundCustomLuminosity = 0.9,
            DockShadow = true, DockShadowOpacity = 0.65
        };
        session.Preview(savedDraft);
        await session.SavePreviewAsync(savedDraft, updateStartup: false);
        var saved = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        Check(saved.DockIconSize == 56 && saved.DockHorizontalPosition == 0.75 && saved.DockBottomOffset == 24
            && saved.DockBackground == DockBackgroundKind.Transparent && saved.DockBackgroundCustomColor == "#445566"
            && Math.Abs(saved.DockBackgroundCustomOpacity - 0.55) < 0.0001 && saved.DockBackgroundCustomTintColor == "#778899"
            && Math.Abs(saved.DockBackgroundCustomTintOpacity - 0.33) < 0.0001 && Math.Abs(saved.DockBackgroundCustomLuminosity - 0.9) < 0.0001
            && saved.DockShadow && Math.Abs(saved.DockShadowOpacity - 0.65) < 0.0001
            && saved.Layout == LayoutMode.Dock && saved.HorizontalPosition == 0.3 && saved.BottomOffset == 40,
            "Save and restart lost the Dock layout/preferences or changed Shelf placement.");
        Check(startup.Writes == 0, "Dock preferences changed Windows startup.");
    }

    private static async Task CheckDockEditorAsync(SettingsSession session, UserSettings saved)
    {
        var applications = 0;
        var editor = new SettingsWindow(session, [], [], () => { applications++; return Task.CompletedTask; });
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.Closed += (_, _) => closed.TrySetResult();
        try
        {
            Check(((RadioButton)editor.FindName("LayoutDock")).IsEnabled
                && !((RadioButton)editor.FindName("LayoutCarousel")).IsEnabled,
                "Dock must be selectable while Carousel remains unavailable.");
            Check(((RadioButton)editor.FindName("LayoutDock")).IsChecked == true,
                "Settings did not select the already-saved Dock layout.");
            Check(((ListBoxItem)editor.FindName("DockOptionsCategory")).Visibility == Visibility.Visible
                && ((ListBoxItem)editor.FindName("ShelfOptionsCategory")).Visibility == Visibility.Collapsed,
                "Dock layout did not reveal Dock options and hide Shelf options.");
            editor.ShowCategory(SettingsCategory.DockOptions);
            Check(((SettingsPage)editor.FindName("DockOptionsPage")).Visibility == Visibility.Visible,
                "Dock options is not available as its own settings page.");
            var size = (Slider)editor.FindName("DockIconSizeSlider");
            var position = (Slider)editor.FindName("DockHorizontalPositionSlider");
            var offset = (Slider)editor.FindName("DockBottomOffsetSlider");
            var backgroundSelector = (ComboBox)editor.FindName("DockBackgroundSelector");
            var customColorOptions = (StackPanel)editor.FindName("DockCustomColorOptions");
            var customAcrylicOptions = (StackPanel)editor.FindName("DockCustomAcrylicOptions");
            var customColor = (TextBox)editor.FindName("DockBackgroundCustomColor");
            var customOpacity = (Slider)editor.FindName("DockBackgroundCustomOpacitySlider");
            var tintColor = (TextBox)editor.FindName("DockBackgroundCustomTintColor");
            var tintOpacity = (Slider)editor.FindName("DockBackgroundCustomTintOpacitySlider");
            var luminosity = (Slider)editor.FindName("DockBackgroundCustomLuminositySlider");
            var shadow = (CheckBox)editor.FindName("DockShadow");
            var shadowSlider = (Slider)editor.FindName("DockShadowSlider");
            var shadowOptions = (StackPanel)editor.FindName("DockShadowOptions");
            var preview = (DockSettingsPreview)editor.FindName("DockPreview");
            Check(editor.FindName("DockFrostedGlass") is null,
                "The retired Dock frosted-glass checkbox must not be offered.");
            Check(backgroundSelector.Items.Count == 8
                && backgroundSelector.Items.OfType<ComboBoxItem>().Select(item => item.Tag).SequenceEqual(Enum.GetNames<DockBackgroundKind>()),
                "The Dock Background selector must list all eight kinds in enum order.");
            var swatches = backgroundSelector.Items.OfType<ComboBoxItem>()
                .Select(item => ((StackPanel)item.Content).Children[0] as DockBackgroundSwatch).ToArray();
            Check(swatches.All(swatch => swatch is not null)
                && swatches.Select(swatch => swatch!.Kind).SequenceEqual(Enum.GetValues<DockBackgroundKind>()),
                "Each Dock Background option must carry a material swatch for its kind.");
            var styleSelector = (ComboBox)editor.FindName("DockStyleSelector");
            Check(backgroundSelector.MinHeight == 32 && ((ComboBox)editor.FindName("DockMonitors")).MinHeight == 32
                && styleSelector.MinHeight == 32
                && swatches.All(swatch => swatch!.Width == 36 && swatch.Height == 18),
                "The closed Dock Background selector must match its sibling selectors and use compact swatches.");
            foreach (var kind in Enum.GetValues<DockBackgroundKind>())
            {
                var spec = new DockBackgroundSpec(kind, saved.DockBackgroundCustomColor, saved.DockBackgroundCustomOpacity,
                    saved.DockBackgroundCustomTintColor, saved.DockBackgroundCustomTintOpacity, saved.DockBackgroundCustomLuminosity);
                Check(DockAppearance.ResolveBackground(spec) is not null,
                    "The shared Dock material resolver must produce a brush for every background kind.");
            }
            Check(size.Value == saved.DockIconSize && position.Value == saved.DockHorizontalPosition
                && offset.Value == saved.DockBottomOffset
                && backgroundSelector.SelectedIndex == (int)saved.DockBackground
                && customColor.Text == saved.DockBackgroundCustomColor
                && Math.Abs(customOpacity.Value - saved.DockBackgroundCustomOpacity) < 0.0001
                && tintColor.Text == saved.DockBackgroundCustomTintColor
                && Math.Abs(tintOpacity.Value - saved.DockBackgroundCustomTintOpacity) < 0.0001
                && Math.Abs(luminosity.Value - saved.DockBackgroundCustomLuminosity) < 0.0001
                && shadow.IsChecked == saved.DockShadow && Math.Abs(shadowSlider.Value - saved.DockShadowOpacity) < 0.0001,
                "The Dock editor did not load saved independent preferences.");
            Check(customColorOptions.Visibility == (saved.DockBackground == DockBackgroundKind.CustomColor ? Visibility.Visible : Visibility.Collapsed)
                && customAcrylicOptions.Visibility == (saved.DockBackground == DockBackgroundKind.CustomAcrylic ? Visibility.Visible : Visibility.Collapsed),
                "Customization controls must be shown only for the relevant custom kind.");
            Check(preview.IconSize == saved.DockIconSize && preview.HorizontalPosition == saved.DockHorizontalPosition
                && preview.BottomOffset == saved.DockBottomOffset && preview.BackgroundKind == saved.DockBackground
                && preview.BackgroundSpec.CustomColor == saved.DockBackgroundCustomColor
                && Math.Abs(preview.BackgroundSpec.CustomOpacity - saved.DockBackgroundCustomOpacity) < 0.0001
                && preview.BackgroundSpec.CustomTintColor == saved.DockBackgroundCustomTintColor
                && Math.Abs(preview.BackgroundSpec.CustomTintOpacity - saved.DockBackgroundCustomTintOpacity) < 0.0001
                && Math.Abs(preview.BackgroundSpec.CustomLuminosity - saved.DockBackgroundCustomLuminosity) < 0.0001
                && preview.ShadowEnabled == saved.DockShadow
                && Math.Abs(preview.ShadowOpacity - saved.DockShadowOpacity) < 0.0001,
                "The Dock illustration did not follow saved preferences.");
            // Built-in kinds hide every customization panel; the custom kinds show only theirs.
            foreach (var kind in Enum.GetValues<DockBackgroundKind>())
            {
                backgroundSelector.SelectedIndex = (int)kind;
                Check(preview.BackgroundKind == kind
                    && customColorOptions.Visibility == (kind == DockBackgroundKind.CustomColor ? Visibility.Visible : Visibility.Collapsed)
                    && customAcrylicOptions.Visibility == (kind == DockBackgroundKind.CustomAcrylic ? Visibility.Visible : Visibility.Collapsed),
                    "Customization visibility did not follow the selected Dock Background kind.");
            }
            Check(shadowOptions.Visibility == (saved.DockShadow ? Visibility.Visible : Visibility.Collapsed),
                "The Dock shadow slider must be shown only while the shadow is enabled.");
            var appliedCounts = swatches.Select(swatch => swatch!.AppliedSpecCount).ToArray();
            position.Value = 0.26;
            Check(swatches.Select(swatch => swatch!.AppliedSpecCount).SequenceEqual(appliedCounts),
                "A non-material Dock field change must not push the live spec to any swatch.");
            tintOpacity.Value = 0.45;
            var afterTint = swatches.Select(swatch => swatch!.AppliedSpecCount).ToArray();
            Check(afterTint[(int)DockBackgroundKind.CustomAcrylic] == appliedCounts[(int)DockBackgroundKind.CustomAcrylic] + 1
                && afterTint.Where((count, index) => (DockBackgroundKind)index != DockBackgroundKind.CustomAcrylic)
                    .SequenceEqual(appliedCounts.Where((count, index) => (DockBackgroundKind)index != DockBackgroundKind.CustomAcrylic)),
                "A tint change must update only the Custom Acrylic swatch.");
            customOpacity.Value = 0.67;
            var afterOpacity = swatches.Select(swatch => swatch!.AppliedSpecCount).ToArray();
            Check(afterOpacity[(int)DockBackgroundKind.CustomColor] == afterTint[(int)DockBackgroundKind.CustomColor] + 1
                && afterOpacity.Where((count, index) => (DockBackgroundKind)index != DockBackgroundKind.CustomColor)
                    .SequenceEqual(afterTint.Where((count, index) => (DockBackgroundKind)index != DockBackgroundKind.CustomColor)),
                "An opacity change must update only the Custom Color swatch.");
            Check(!editor.IsSystemParametersSubscribed,
                "Settings must not subscribe to system-parameter changes before it is loaded.");
            editor.SettingsWindow_Loaded(editor, new RoutedEventArgs());
            editor.SettingsWindow_Loaded(editor, new RoutedEventArgs());
            Check(editor.IsSystemParametersSubscribed,
                "Loaded must subscribe to system-parameter changes exactly once.");
            editor.SystemParameters_StaticPropertyChanged(editor,
                new System.ComponentModel.PropertyChangedEventArgs(nameof(SystemParameters.HighContrast)));
            Check(swatches.All(swatch => swatch!.AppliedHighContrast == SystemParameters.HighContrast),
                "A high-contrast change must sync every Dock Background swatch immediately.");
            var afterHighContrast = swatches.Select(swatch => swatch!.AppliedSpecCount).ToArray();
            editor.SystemParameters_StaticPropertyChanged(editor,
                new System.ComponentModel.PropertyChangedEventArgs(nameof(SystemParameters.HighContrast)));
            editor.SystemParameters_StaticPropertyChanged(editor,
                new System.ComponentModel.PropertyChangedEventArgs("UnrelatedProperty"));
            Check(swatches.Select(swatch => swatch!.AppliedSpecCount).SequenceEqual(afterHighContrast),
                "Repeated or unrelated system-parameter events must not re-apply unchanged swatches.");
            editor.SettingsWindow_Unloaded(editor, new RoutedEventArgs());
            Check(!editor.IsSystemParametersSubscribed,
                "Unloaded must unsubscribe from system-parameter changes.");
            size.Value = 56;
            position.Value = 0.75;
            offset.Value = 24;
            tintColor.Text = "#80112233";
            tintOpacity.Value = 0.81;
            luminosity.Value = 0.25;
            backgroundSelector.SelectedIndex = (int)DockBackgroundKind.CustomAcrylic;
            Check(preview.BackgroundKind == DockBackgroundKind.CustomAcrylic
                && preview.BackgroundSpec.CustomTintColor == "#112233"
                && Math.Abs(preview.BackgroundSpec.CustomTintOpacity - 0.81) < 0.0001
                && Math.Abs(preview.BackgroundSpec.CustomLuminosity - 0.25) < 0.0001
                && customAcrylicOptions.Visibility == Visibility.Visible
                && customColorOptions.Visibility == Visibility.Collapsed,
                "The Dock illustration and swatches did not follow the edited custom acrylic values.");
            backgroundSelector.SelectedIndex = (int)DockBackgroundKind.CustomColor;
            customColor.Text = "not-a-color";
            Check(preview.BackgroundSpec.CustomColor == saved.DockBackgroundCustomColor,
                "An invalid custom color must fall back safely in the preview instead of crashing.");
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(applications == 0 && ((TextBlock)editor.FindName("Status")).Text.Contains("valid", StringComparison.OrdinalIgnoreCase),
                "Apply must reject an invalid custom color with guidance instead of previewing it.");
            customColor.Text = "#80445566";
            customOpacity.Value = 0.55;
            Check(customColorOptions.Visibility == Visibility.Visible
                && customAcrylicOptions.Visibility == Visibility.Collapsed
                && preview.BackgroundKind == DockBackgroundKind.CustomColor
                && preview.BackgroundSpec.CustomColor == "#445566"
                && Math.Abs(preview.BackgroundSpec.CustomOpacity - 0.55) < 0.0001,
                "The Dock illustration did not follow the edited custom color values.");
            shadow.IsChecked = false;
            Check(shadowOptions.Visibility == Visibility.Collapsed && !shadowSlider.IsEnabled
                && !preview.ShadowEnabled,
                "Turning off the Dock shadow must hide and disable its opacity slider.");
            shadow.IsChecked = true;
            shadowSlider.Value = 0.65;
            Check(shadowOptions.Visibility == Visibility.Visible && shadowSlider.IsEnabled
                && preview.IconSize == 56 && preview.HorizontalPosition == 0.75 && preview.BottomOffset == 24
                && preview.BackgroundKind == DockBackgroundKind.CustomColor && preview.ShadowEnabled
                && Math.Abs(preview.ShadowOpacity - 0.65) < 0.0001,
                "The Dock illustration did not follow edited preferences.");
            styleSelector.SelectedIndex = 1;
            Check(!shadow.IsEnabled && !shadowSlider.IsEnabled && !preview.ShadowEnabled
                && backgroundSelector.IsEnabled && customColorOptions.Visibility == Visibility.Visible
                && preview.BackgroundKind == DockBackgroundKind.CustomColor,
                "The Connected Dock style must disable and omit the tray shadow but keep the background controls.");
            styleSelector.SelectedIndex = 0;
            Check(shadow.IsEnabled && shadowSlider.IsEnabled && preview.ShadowEnabled,
                "Returning to the Separate Dock style must restore the shadow controls.");
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(applications == 1 && session.Current.DockIconSize == 56
                && session.Current.DockHorizontalPosition == 0.75 && session.Current.DockBottomOffset == 24
                && session.Current.DockBackground == DockBackgroundKind.CustomColor
                && session.Current.DockBackgroundCustomColor == "#445566"
                && Math.Abs(session.Current.DockBackgroundCustomOpacity - 0.55) < 0.0001
                && session.Current.DockBackgroundCustomTintColor == "#112233"
                && Math.Abs(session.Current.DockBackgroundCustomTintOpacity - 0.81) < 0.0001
                && Math.Abs(session.Current.DockBackgroundCustomLuminosity - 0.25) < 0.0001
                && session.Current.DockShadow
                && Math.Abs(session.Current.DockShadowOpacity - 0.65) < 0.0001,
                "Apply did not preview the Dock draft.");
            Check(session.Current.Layout == LayoutMode.Dock,
                "Apply did not preserve Dock as the selected layout.");
            Check(session.Current.Layout == saved.Layout
                && session.Current.HorizontalPosition == saved.HorizontalPosition
                && session.Current.BottomOffset == saved.BottomOffset
                && session.Current.BubbleHorizontalPosition == saved.BubbleHorizontalPosition
                && session.Current.BubbleVerticalPosition == saved.BubbleVerticalPosition,
                "Editing Dock preferences changed the saved layout or Shelf/Bubble placement.");
        }
        finally
        {
            editor.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Check(applications == 2 && !session.IsPreviewing,
            "Closing the Dock editor did not restore the preview.");
        Check(session.Current.DockIconSize == saved.DockIconSize
            && session.Current.DockHorizontalPosition == saved.DockHorizontalPosition
            && session.Current.DockBottomOffset == saved.DockBottomOffset
            && session.Current.DockBackground == saved.DockBackground
            && session.Current.DockBackgroundCustomColor == saved.DockBackgroundCustomColor
            && session.Current.DockBackgroundCustomTintColor == saved.DockBackgroundCustomTintColor
            && session.Current.DockShadow == saved.DockShadow
            && Math.Abs(session.Current.DockShadowOpacity - saved.DockShadowOpacity) < 0.0001,
            "Closing the Dock editor did not restore saved Dock preferences.");
    }

    private static async Task CoordinatorAsync(string root)
    {
        var path = Path.Combine(root, "coordinator.json");
        var startup = new FixtureStartup();
        var session = new SettingsSession(new JsonSettingsStore(path), startup);
        await session.LoadAsync();
        startup.FailWrites = true;
        await FailsAsync<InvalidOperationException>(() => session.SaveAsync(new() { LaunchAtLogon = true }));
        Check(!File.Exists(path) && !session.Current.LaunchAtLogon, "Failed startup mutation committed settings.");
        startup.FailWrites = false;
        await session.SaveAsync(new() { LaunchAtLogon = true });
        await File.WriteAllTextAsync(path, "{\"version\":99}");
        await FailsAsync<InvalidDataException>(() => session.SaveAsync(new() { LaunchAtLogon = false }));
        Check(startup.IsEnabled && session.Current.LaunchAtLogon, "Failed disk write did not restore startup/current preferences.");
        await session.LoadAsync();
        Check(startup.Writes == 3, "Reading recovered preferences must never mutate startup.");
        var savedBeforePreview = session.Current;
        session.BeginPreview();
        session.Preview(savedBeforePreview with { BottomOffset = 91, LaunchAtLogon = false });
        Check(session.IsPreviewing && session.Current.BottomOffset == 91 && startup.IsEnabled,
            "Preview changed startup or did not expose the in-memory draft.");
        Check((await new JsonSettingsStore(path).LoadAsync()).Settings.BottomOffset == savedBeforePreview.BottomOffset,
            "Preview leaked to the settings file.");
        session.Preview(session.Current with { BottomOffset = 73 });
        session.RollbackPreview();
        Check(!session.IsPreviewing && session.Current == savedBeforePreview,
            "Repeated preview rollback did not restore the original settings.");
        await session.ResetAsync();
        Check(startup.IsEnabled, "Settings reset silently removed logon startup.");
        await session.SaveAsync(new() { BottomOffset = 25 }, updateStartup: false);
        Check(startup.IsEnabled, "Runtime preference save changed startup.");
        session.BeginPreview();
        session.Preview(session.Current with { BottomOffset = 88 });
        await FailsAsync<InvalidOperationException>(() => session.SaveAsync(session.Current with { BottomOffset = 88 }));
        Check((await new JsonSettingsStore(path).LoadAsync()).Settings.BottomOffset == 25,
            "A background save path persisted an active preview draft.");
        session.RollbackPreview();
        var failedPreviewPath = Path.Combine(root, "preview-save-failure");
        Directory.CreateDirectory(failedPreviewPath);
        var failedPreviewSession = new SettingsSession(new JsonSettingsStore(failedPreviewPath), new FixtureStartup());
        await failedPreviewSession.LoadAsync();
        failedPreviewSession.BeginPreview();
        failedPreviewSession.Preview(failedPreviewSession.Current with { BottomOffset = 99 });
        await FailsAsync<IOException>(() => failedPreviewSession.SavePreviewAsync(failedPreviewSession.Current));
        Check(failedPreviewSession.IsPreviewing && failedPreviewSession.Current.BottomOffset == 99,
            "Failed preview save discarded the active draft before it could be rolled back.");
        failedPreviewSession.RollbackPreview();
        Check(failedPreviewSession.Current.BottomOffset == new UserSettings().BottomOffset,
            "Failed preview save did not retain rollback to the original settings.");
        var serializedStartup = new FixtureStartup();
        using var saveEntered = new ManualResetEventSlim();
        using var releaseSave = new ManualResetEventSlim();
        serializedStartup.BeforeWrite = () => { saveEntered.Set(); releaseSave.Wait(); };
        var serializedSession = new SettingsSession(new JsonSettingsStore(Path.Combine(root, "serialized-preview.json")), serializedStartup);
        await serializedSession.LoadAsync();
        await Task.WhenAll(
            serializedSession.UpdateAsync(current => current with { BoardWidgets = current.BoardWidgets with { FavoriteIds = ["demo:concurrent"] } }, updateStartup: false),
            serializedSession.UpdateAsync(current => current with { Layout = LayoutMode.Dock }, updateStartup: false));
        Check(serializedSession.Current.BoardWidgets.FavoriteIds.SequenceEqual(["demo:concurrent"])
            && serializedSession.Current.Layout == LayoutMode.Dock,
            "Concurrent atomic updates lost one field change.");
        serializedSession.BeginPreview();
        await FailsAsync<InvalidOperationException>(() => serializedSession.UpdateAsync(current => current with { Layout = LayoutMode.Shelf }, updateStartup: false));
        serializedSession.RollbackPreview();
        Check(serializedSession.Current.Layout == LayoutMode.Dock
            && serializedSession.Current.BoardWidgets.FavoriteIds.SequenceEqual(["demo:concurrent"]),
            "A rejected update during preview changed persisted settings.");
        var priorSave = Task.Run(() => serializedSession.SaveAsync(serializedSession.Current with { LaunchAtLogon = true }));
        Check(await Task.Run(() => saveEntered.Wait(TimeSpan.FromSeconds(5))), "The controlled save did not enter the startup mutation.");
        var previewStart = Task.Run(serializedSession.BeginPreview);
        releaseSave.Set();
        await priorSave;
        await previewStart;
        Check(serializedSession.IsPreviewing && serializedSession.Current.LaunchAtLogon,
            "Preview started from a stale settings snapshot while a prior save was queued.");
        serializedSession.Preview(serializedSession.Current with { BottomOffset = 87 });
        await FailsAsync<InvalidOperationException>(() => serializedSession.SaveAsync(serializedSession.Current));
        serializedSession.RollbackPreview();
    }

    private static async Task BoardPreviewRoundTripAsync(string root)
    {
        var path = Path.Combine(root, "board-preview.json");
        var startup = new FixtureStartup();
        var session = new SettingsSession(new JsonSettingsStore(path), startup);
        await session.LoadAsync();
        var defaults = session.Current.BoardWidgets;
        var original = session.Current with
        {
            BoardWidgets = defaults with
            {
                Appearance = new BoardAppearance { Material = BoardMaterial.DarkMetal, FontSize = 18 },
                FavoriteIds = ["demo:retained"],
                Widgets = defaults.Widgets.Select(widget => widget.Kind == BoardWidgetKind.Favorites
                    ? widget with { Enabled = true, Zone = BoardWidgetZone.Left, Order = 20 }
                    : widget).ToArray()
            }
        };
        await session.SaveAsync(original);

        var draft = original with
        {
            BoardHeight = 54,
            BoardWidth = 820,
            DropdownFontSize = 20,
            BoardWidgets = original.BoardWidgets with
            {
                Appearance = new BoardAppearance
                {
                    Material = BoardMaterial.WarmWood, Opacity = 0.7, BorderColor = "#CD9E71", BorderThickness = 3,
                    Shadow = false, Highlight = false, ImageCrop = ImageCropMode.Fit, ImagePosition = ImagePosition.Bottom,
                    FontSize = 21, FontWeight = BoardFontWeight.Medium, Spacing = 12, Text = "Favorites shelf",
                    LinkMenuColors = false, MenuBackground = "#30231C", MenuTextColor = "#F5E4CF", MenuSpacing = 10
                },
                FavoriteIds = ["demo:retained", "demo:second"],
                Widgets = original.BoardWidgets.Widgets.Select(widget => widget.Kind switch
                {
                    BoardWidgetKind.Favorites => widget with { Enabled = false, Zone = BoardWidgetZone.Center, Order = 18 },
                    BoardWidgetKind.Search => widget with { Enabled = true, Zone = BoardWidgetZone.Left, Order = 12 },
                    _ => widget
                }).ToArray()
            }
        };
        session.BeginPreview();
        session.Preview(draft);
        CheckBoardSettings(session.Current, draft, "Apply lost draft board preferences.");
        var finalDraft = draft with
        {
            BoardWidgets = draft.BoardWidgets with
            {
                Appearance = draft.BoardWidgets.Appearance with { ImageCrop = ImageCropMode.Stretch, MenuSpacing = 15 }
            }
        };
        session.Preview(finalDraft);
        CheckBoardSettings(session.Current, finalDraft, "Repeated Apply lost the latest draft board preferences.");
        CheckBoardSettings((await new JsonSettingsStore(path).LoadAsync()).Settings, original,
            "Apply wrote board preferences to disk before Save.");
        session.RollbackPreview();
        Check(!session.IsPreviewing, "Cancel left the board settings preview active.");
        CheckBoardSettings(session.Current, original, "Cancel lost the original board preferences or favorites.");

        session.BeginPreview();
        session.Preview(finalDraft);
        await session.SavePreviewAsync(finalDraft);
        var reloaded = await new JsonSettingsStore(path).LoadAsync();
        Check(reloaded.CanSave && !session.IsPreviewing && startup.Writes == 0,
            "Saving board preferences left preview active, touched startup or produced unreadable settings.");
        CheckBoardSettings(reloaded.Settings, finalDraft, "Save and restart lost board appearance, widget layout or favorites.");

        await CheckUnshownBoardEditorAsync(session, finalDraft);
        await UpdateDialogLifecycleAsync(session, root);
        CheckBoardSettings((await new JsonSettingsStore(path).LoadAsync()).Settings, finalDraft,
            "The board editor's Apply and close changed persisted preferences.");
    }

    private static async Task UpdateDialogLifecycleAsync(SettingsSession session, string root)
    {
        using var handler = new WaitingUpdateHandler();
        using var http = new HttpClient(handler);
        var dialog = new SettingsWindow(session, [], [], () => Task.CompletedTask, styleDataDirectory: root);
        dialog.SetUpdateServiceForTesting(new UpdateService(http, Path.Combine(root, "updates-fixture")));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Closed += (_, _) => closed.TrySetResult();
        Check(handler.RequestCount == 0 && !Directory.Exists(Path.Combine(root, "updates-fixture")),
            "Opening settings performed an update request or created a staging directory.");
        ((Button)dialog.FindName("CheckUpdates")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(handler.RequestCount == 1, "The explicit update check did not issue exactly one request.");
        dialog.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await handler.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!session.IsPreviewing && PresentationSource.FromVisual(dialog) is null,
            "Closing settings during an update check did not finish its preview lifecycle.");
    }

    private sealed class WaitingUpdateHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            Started.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
            catch (OperationCanceledException) { Cancelled.TrySetResult(); throw; }
            throw new InvalidOperationException("The update fixture should have been cancelled.");
        }
    }

    private static async Task CheckUnshownBoardEditorAsync(SettingsSession session, UserSettings saved)
    {
        var noOpApplies = 0;
        var noOpRollbacks = 0;
        var untouched = new SettingsWindow(session, [], [], () => { noOpApplies++; return Task.CompletedTask; },
            rollbackApplied: _ => { noOpRollbacks++; return Task.CompletedTask; });
        var untouchedClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        untouched.Closed += (_, _) => untouchedClosed.TrySetResult();
        untouched.Close();
        await untouchedClosed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(noOpApplies == 0 && noOpRollbacks == 0 && !session.IsPreviewing,
            "Closing an unapplied editor invoked a runtime callback or left preview active.");

        var applications = 0;
        var editor = new SettingsWindow(session, [], [], () => { applications++; return Task.CompletedTask; });
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.Closed += (_, _) => closed.TrySetResult();
        try
        {
            var crop = (ComboBox)editor.FindName("BoardImageCrop");
            var opacity = (Slider)editor.FindName("SurfaceOpacity");
            Check(Equals(crop.SelectedItem, ImageCropMode.Stretch) && opacity.Value == 0.7,
                "The board editor did not load saved image fit and opacity.");
            crop.SelectedItem = ImageCropMode.Fill;
            opacity.Value = 0.45;
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var applied = session.Current.BoardWidgets;
            Check(PresentationSource.FromVisual(editor) is null && applications == 1
                && applied.Appearance.ImageCrop == ImageCropMode.Fill && applied.Appearance.Opacity == 0.45
                && applied.FavoriteIds.SequenceEqual(saved.BoardWidgets.FavoriteIds),
                "The board editor did not apply the changed controls off-screen while keeping favorites.");
            Check(applied.Widgets.OrderBy(widget => widget.Order).Select(widget => (widget.Kind, widget.Enabled, widget.Zone))
                .SequenceEqual(saved.BoardWidgets.Widgets.OrderBy(widget => widget.Order).Select(widget => (widget.Kind, widget.Enabled, widget.Zone))),
                "A board appearance edit changed widget order, enabled state or zones.");
        }
        finally
        {
            editor.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Check(applications == 2 && !session.IsPreviewing, "Closing the unshown editor did not apply rollback once.");
        CheckBoardSettings(session.Current, saved, "Closing the board editor did not restore the saved preferences.");
    }

    private static void CheckBoardSettings(UserSettings actual, UserSettings expected, string message)
    {
        Check(actual.BoardHeight == expected.BoardHeight && actual.BoardWidth == expected.BoardWidth
            && actual.DropdownFontSize == expected.DropdownFontSize
            && actual.BoardWidgets.Appearance == expected.BoardWidgets.Appearance
            && actual.BoardWidgets.Widgets.SequenceEqual(expected.BoardWidgets.Widgets)
            && actual.BoardWidgets.FavoriteIds.SequenceEqual(expected.BoardWidgets.FavoriteIds), message);
    }

    private static void NativeStartup(string root)
    {
        var folder = Path.Combine(root, "folder with spaces"); Directory.CreateDirectory(folder);
        var executable = Path.Combine(folder, "GameShelf.App.exe"); File.WriteAllText(executable, "owned registry fixture, never executed");
        var name = "GameShelf-test-" + Guid.NewGuid().ToString("N");
        var startup = new WindowsLogonStartup(executable, name);
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        try
        {
            Check(!startup.IsEnabled, "Unexpected test startup entry.");
            startup.SetEnabled(true);
            Check(startup.IsEnabled && (string?)key.GetValue(name) == "\"" + executable + "\" --logon", "Run command was not fixed/quoted.");
            startup.SetEnabled(false); Check(key.GetValue(name) is null, "Owned entry removal failed.");
            foreach (var unsupported in new[] { @"\\server\share\GameShelf.App.exe", executable + "\" --bad", Path.Combine(folder, "dotnet.exe") })
            {
                try { WindowsLogonStartup.BuildCommand(unsupported); throw new Exception("Unsupported startup path accepted."); }
                catch (InvalidOperationException) { }
            }
            key.SetValue(name, "foreign fixture");
            try { startup.SetEnabled(false); throw new Exception("Foreign Run entry removed."); } catch (InvalidOperationException) { }
            Check((string?)key.GetValue(name) == "foreign fixture", "Foreign Run entry was altered.");
        }
        finally { key.DeleteValue(name, false); }
    }

    private static void Instance(string root)
    {
        using var first = new SingleInstance(root);
        using var second = new SingleInstance(root);
        using var isolated = new SingleInstance(root + "-different");
        Check(first.IsPrimary && !second.IsPrimary && isolated.IsPrimary, "Single-instance guard does not isolate data directories.");
    }

    private static async Task TrayAsync(bool requireDesktop)
    {
        var counts = new int[6];
        var tray = new TrayController(() => counts[0]++, () => counts[1]++, () => counts[2]++, () => counts[3]++, () => counts[4]++, () => counts[5]++);
        try
        {
            if (requireDesktop) Check(tray.IsAvailable, "Actual Explorer tray registration failed.");
            foreach (var item in tray.Menu.Items.OfType<MenuItem>()) item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(counts.All(count => count == 1), "Tray actions were misrouted.");
            SendMessage(tray.Handle, 0x8001, 0, (nint)0x401); Check(counts[0] == 2, "Keyboard tray activation failed.");
            var changes = 0; tray.AvailabilityChanged += (_, _) => changes++;
            SendMessage(tray.Handle, RegisterWindowMessage("TaskbarCreated"), 0, 0);
            await Task.Delay(50);
            Check(changes == 1 && (!requireDesktop || tray.IsAvailable), "Tray shell-recreation path failed.");
        }
        finally { tray.Dispose(); }
        Check(!tray.IsAvailable, "Disposed tray remains registered.");
    }

    private static async Task MetadataDialogAsync(string root)
    {
        var path = Path.Combine(root, "metadata-dialog.json");
        var session = new SettingsSession(new JsonSettingsStore(path), new FixtureStartup());
        await session.LoadAsync();
        var original = new GameEntry("steam:20", "Original title", "STEAM", "#000000");
        var applied = false;
        var dialog = new MetadataWindow(session, original, () => applied = true);
        dialog.Loaded += async (_, _) =>
        {
            ((TextBox)dialog.FindName("GameTitle")).Clear();
            ((Button)dialog.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(50);
            Check(!applied && session.Current.Metadata.Count == 0 && !dialog.IsSaving, "Invalid title committed metadata.");
            ((TextBox)dialog.FindName("GameTitle")).Text = "Local title";
            ((TextBox)dialog.FindName("Notes")).Text = "Notes stay local";
            ((Button)dialog.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timeout.Tick += (_, _) => { timeout.Stop(); dialog.Close(); };
        timeout.Start();
        var saved = dialog.ShowDialog(); timeout.Stop();
        Check(saved == true && applied, "Metadata dialog did not save/apply.");
        var restarted = await new JsonSettingsStore(path).LoadAsync();
        Check(restarted.Settings.Metadata[original.Id] == new GameMetadata("Local title", "Notes stay local"), "Metadata dialog lost persisted edits.");
        var reset = new MetadataWindow(session, original, () => { });
        reset.Loaded += (_, _) =>
        {
            ((Button)reset.FindName("Reset")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)reset.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        timeout.Tick += (_, _) => reset.Close();
        timeout.Start(); reset.ShowDialog(); timeout.Stop();
        Check(session.Current.Metadata.Count == 0, "Restoring the original metadata retained an override.");
    }

    private static async Task DialogAsync(string root)
    {
        var session = new SettingsSession(new JsonSettingsStore(Path.Combine(root, "dialog.json")), new FixtureStartup());
        await session.LoadAsync();
        var applied = false;
        var dialog = new SettingsWindow(session, [new("demo-01", "Owned fixture", "Demo", "#000000", IsDemo: true)],
            [new("fixture-monitor", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true)], () => { applied = true; return Task.CompletedTask; });
        dialog.Loaded += (_, _) =>
        {
            Check(((CheckBox)dialog.FindName("Dragging")).IsChecked == false, "Settings enabled dragging by default.");
            ((CheckBox)dialog.FindName("Dragging")).IsChecked = true;
            Check(((CheckBox)dialog.FindName("AutomaticArtwork")).IsChecked == true, "Automatic artwork must default to enabled.");
            ((CheckBox)dialog.FindName("AutomaticArtwork")).IsChecked = false;
            Check(((RadioButton)dialog.FindName("LayoutShelf")).IsChecked == true, "Shelf must remain the default layout choice.");
            Check(((RadioButton)dialog.FindName("LayoutDock")).IsEnabled && !((RadioButton)dialog.FindName("LayoutCarousel")).IsEnabled,
                "Dock must be available while Carousel remains unavailable.");
            Check(dialog.FindName("LayoutBubble") is null, "Retired layout must not be offered.");
            Check(((ListBoxItem)dialog.FindName("ShelfOptionsCategory")).Visibility == Visibility.Visible
                && ((ListBoxItem)dialog.FindName("DockOptionsCategory")).Visibility == Visibility.Collapsed,
                "Shelf mode must show Shelf options and hide Dock options.");
            ((RadioButton)dialog.FindName("LayoutDock")).IsChecked = true;
            Check(((ListBoxItem)dialog.FindName("ShelfOptionsCategory")).Visibility == Visibility.Collapsed
                && ((ListBoxItem)dialog.FindName("DockOptionsCategory")).Visibility == Visibility.Visible,
                "Dock mode must hide Shelf options and reveal Dock options.");
            ((Slider)dialog.FindName("Bottom")).Value = 55;
            ((Slider)dialog.FindName("ItemSize")).Value = 75;
            Check(((TextBox)dialog.FindName("BoardText")).Text == "GAME SHELF" && ((CheckBox)dialog.FindName("BoardFit")).IsChecked == true
                && !((Slider)dialog.FindName("BoardWidth")).IsEnabled, "Shelf board settings did not start at their defaults.");
            ((TextBox)dialog.FindName("BoardText")).Text = "Owned\tboard";
            ((TextBox)dialog.FindName("BoardColor")).Text = "#112233";
            ((TextBox)dialog.FindName("BoardTextColor")).Text = "#FFEEDD";
            ((Slider)dialog.FindName("BoardHeight")).Value = 40;
            ((CheckBox)dialog.FindName("BoardFit")).IsChecked = false;
            Check(((Slider)dialog.FindName("BoardWidth")).IsEnabled, "Unchecking Fit did not enable the board width.");
            ((Slider)dialog.FindName("BoardWidth")).Value = 1200;
            ((Slider)dialog.FindName("BoardRadiusTopLeft")).Value = 0;
            ((Slider)dialog.FindName("BoardRadiusTopRight")).Value = 10;
            ((Slider)dialog.FindName("BoardRadiusBottomRight")).Value = 20;
            ((Slider)dialog.FindName("BoardRadiusBottomLeft")).Value = 30;
            Check(((Slider)dialog.FindName("DropdownFontSize")).Value == 14, "Dropdown text size did not default to 14.");
            ((Slider)dialog.FindName("DropdownFontSize")).Value = 20;
            Check(((Border)dialog.FindName("BoardPreview")).CornerRadius == new CornerRadius(0, 10, 20, 30),
                "The board preview did not follow the corner radii.");
            ((Button)dialog.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(dialog.IsVisible && session.Current.BottomOffset == 55 && !File.Exists(Path.Combine(root, "dialog.json")),
                "Apply did not preview in memory while keeping the dialog open.");
            ((Button)dialog.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        // A bounded fail-safe prevents a broken async save from leaving CI in a modal window.
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timeout.Tick += (_, _) => { timeout.Stop(); dialog.Close(); };
        timeout.Start();
        var saved = dialog.ShowDialog(); timeout.Stop();
        Check(saved == true && applied && session.Current.BottomOffset == 55 && session.Current.GameOrder.SequenceEqual(["demo-01"]), "Actual settings dialog failed to persist/apply.");
        Check((await new JsonSettingsStore(Path.Combine(root, "dialog.json")).LoadAsync()).Settings.EnableShelfDragging,
            "Actual movement checkbox did not survive restart.");
        Check(!session.Current.AutomaticArtwork, "Automatic artwork preference was not saved.");
        Check(session.Current is { BoardText: "Ownedboard", BoardColor: "#112233", BoardTextColor: "#FFEEDD", BoardHeight: 40, BoardWidth: 1200, BoardImagePath: null,
            BoardRadiusTopLeft: 0, BoardRadiusTopRight: 10, BoardRadiusBottomRight: 20, BoardRadiusBottomLeft: 30, DropdownFontSize: 20 },
            "Shelf board choices were not saved (control characters must be removed from the text).");
        Check(session.Current.Layout == LayoutMode.Dock
            && (await new JsonSettingsStore(Path.Combine(root, "dialog.json")).LoadAsync()).Settings.Layout == LayoutMode.Dock,
            "Dock layout choice did not survive saving and restart.");
        var cancelSession = new SettingsSession(new JsonSettingsStore(Path.Combine(root, "cancel-preview.json")), new FixtureStartup());
        await cancelSession.LoadAsync();
        var cancelDialog = new SettingsWindow(cancelSession, [], [], () => Task.CompletedTask);
        cancelDialog.Loaded += (_, _) =>
        {
            ((Slider)cancelDialog.FindName("ItemSize")).Value = 75;
            ((Button)cancelDialog.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(cancelSession.Current.ShelfItemScale == 0.75 && !File.Exists(Path.Combine(root, "cancel-preview.json")),
                "Cancel scenario did not establish a nondurable preview.");
            cancelDialog.Close();
        };
        var cancelTimeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        cancelTimeout.Tick += (_, _) => { cancelTimeout.Stop(); cancelDialog.Close(); };
        cancelTimeout.Start(); cancelDialog.ShowDialog(); cancelTimeout.Stop();
        Check(cancelSession.Current.ShelfItemScale == 1 && !cancelSession.IsPreviewing
            && !File.Exists(Path.Combine(root, "cancel-preview.json")),
            "Closing Settings did not roll back the applied preview.");
        var reloaded = new SettingsSession(new JsonSettingsStore(Path.Combine(root, "dialog.json")), new FixtureStartup());
        await reloaded.LoadAsync();
        var reopened = new SettingsWindow(reloaded, [], [], () => Task.CompletedTask);
        Check(((RadioButton)reopened.FindName("LayoutDock")).IsChecked == true,
            "Reopened settings lost the Dock layout choice.");
        Check(((ListBoxItem)reopened.FindName("DockOptionsCategory")).Visibility == Visibility.Visible
            && ((ListBoxItem)reopened.FindName("ShelfOptionsCategory")).Visibility == Visibility.Collapsed,
            "Reopened settings did not keep the mode-specific navigation.");
        reopened.Close();
    }

    private sealed class FixtureStartup : ILogonStartup
    {
        public bool IsEnabled { get; private set; }
        public bool FailWrites { get; set; }
        public int Writes { get; private set; }
        public Action? BeforeWrite { get; set; }
        public void SetEnabled(bool enabled) { if (FailWrites) throw new InvalidOperationException("Owned fixture failure."); BeforeWrite?.Invoke(); IsEnabled = enabled; Writes++; }
    }
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
}
