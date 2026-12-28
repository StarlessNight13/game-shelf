using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using GameShelf.Core.Discovery;
using GameShelf.App.Discovery;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GameShelf.App.Background;
using GameShelf.App.Controls;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Presentation.LaunchAnimations;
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
                await DynamicAmbientLightingSettingsAsync(root);
                ProjectionAndPlacement();
                DockPreviewLayoutContracts();
                DockLaunchAnimationPreviewContracts();
                DockVisibilityPreviewContracts();
                DockPreviewPixelContracts();
                LiquidDockSettingsPreviewContracts();
                DockBackgroundSwatchContracts();
                WindowTitleBarChromeContracts();
                await FluentSettingsContractsAsync(root);
                await SaveKeepsSettingsOpenAsync(root);
                await CoordinatorAsync(root);
                await DockSettingsAsync(root);
                await SmartAutoHideSettingsAsync(root);
                await SoundSettingsChecks.RunAsync(root);
                await BoardPreviewRoundTripAsync(root);
                await LibraryPageContractsAsync(root);
                await PlaytimeChecks.RunAsync(root);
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
    private static bool Near(double left, double right) => Math.Abs(left - right) < 0.0001;
    private static bool NearSize(Size left, Size right) => Near(left.Width, right.Width) && Near(left.Height, right.Height);
    private static bool NearRect(Rect left, Rect right) =>
        Near(left.X, right.X) && Near(left.Y, right.Y) && Near(left.Width, right.Width) && Near(left.Height, right.Height);
    private static async Task FailsAsync<T>(Func<Task> action) where T : Exception
    { try { await action(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name); }

    private static void WindowTitleBarChromeContracts()
    {
        const uint bodyDarkColorRef = 0x00202020u;
        const int eInvalidArg = unchecked((int)0x80070057);

        Check(WindowTitleBarChrome.ToColorRef(0x36, 0x3B, 0x44) == 0x00443B36u,
            "Title bar COLORREF must use Win32 0x00BBGGRR byte order.");

        var active = WindowTitleBarChrome.ResolvePalette(isActive: true, highContrast: false);
        Check(active.UseDarkMode
            && active.CaptionColor == WindowTitleBarChrome.ActiveCaptionColor
            && active.CaptionColor != bodyDarkColorRef
            && active.TextColor == WindowTitleBarChrome.ActiveTextColor,
            "Active dark title bar must use a distinct caption shade and high-contrast text.");

        var inactive = WindowTitleBarChrome.ResolvePalette(isActive: false, highContrast: false);
        Check(inactive.UseDarkMode
            && inactive.CaptionColor == WindowTitleBarChrome.InactiveCaptionColor
            && inactive.CaptionColor != bodyDarkColorRef
            && inactive.CaptionColor != active.CaptionColor
            && inactive.TextColor == WindowTitleBarChrome.InactiveTextColor,
            "Inactive dark title bar must stay distinct from both the body and the active caption.");

        foreach (var isActive in new[] { true, false })
        {
            var hc = WindowTitleBarChrome.ResolvePalette(isActive, highContrast: true);
            Check(!hc.UseDarkMode
                && hc.CaptionColor == WindowTitleBarChrome.DwmwaColorDefault
                && hc.TextColor == WindowTitleBarChrome.DwmwaColorDefault,
                "High contrast must reset DWM title bar colors to system defaults.");
        }

        var calls = new List<(nint Handle, uint Attribute, uint Value)>();
        int Record(nint handle, uint attribute, uint value)
        {
            calls.Add((handle, attribute, value));
            return eInvalidArg;
        }

        WindowTitleBarChrome.ApplyToHandle(0, isActive: true, highContrast: false, Record);
        Check(calls.Count == 0, "Zero HWND must not call DwmSetWindowAttribute.");

        WindowTitleBarChrome.ApplyToHandle((nint)1234, isActive: true, highContrast: false, Record);
        Check(calls.SequenceEqual([
                ((nint)1234, WindowTitleBarChrome.DwmwaUseImmersiveDarkMode, 1u),
                ((nint)1234, WindowTitleBarChrome.DwmwaCaptionColor, WindowTitleBarChrome.ActiveCaptionColor),
                ((nint)1234, WindowTitleBarChrome.DwmwaTextColor, WindowTitleBarChrome.ActiveTextColor)
            ]),
            "Active dark handle update must apply dark mode, caption, and text colors even on E_INVALIDARG.");

        calls.Clear();
        WindowTitleBarChrome.ApplyToHandle((nint)1234, isActive: false, highContrast: false, Record);
        Check(calls.SequenceEqual([
                ((nint)1234, WindowTitleBarChrome.DwmwaUseImmersiveDarkMode, 1u),
                ((nint)1234, WindowTitleBarChrome.DwmwaCaptionColor, WindowTitleBarChrome.InactiveCaptionColor),
                ((nint)1234, WindowTitleBarChrome.DwmwaTextColor, WindowTitleBarChrome.InactiveTextColor)
            ]),
            "Inactive dark handle update must apply dark mode, inactive caption, and inactive text colors.");

        calls.Clear();
        WindowTitleBarChrome.ApplyToHandle((nint)1234, isActive: true, highContrast: true, Record);
        Check(calls.SequenceEqual([
                ((nint)1234, WindowTitleBarChrome.DwmwaCaptionColor, WindowTitleBarChrome.DwmwaColorDefault),
                ((nint)1234, WindowTitleBarChrome.DwmwaTextColor, WindowTitleBarChrome.DwmwaColorDefault)
            ]),
            "High contrast handle update must skip dark mode and reset caption and text colors.");

        var fixtureGame = new GameEntry("title-bar-fixture", "Fixture", "Demo", "#000000", IsDemo: true);
        Window[] dialogs =
        [
            new FluentDialog("Fixture", "Message"),
            new BoardColorPicker("Fixture", Color.FromRgb(0x36, 0x3B, 0x44)),
            new MetadataWindow(new UserSettings(), fixtureGame, (_, _) => { })
        ];
        foreach (var dialog in dialogs)
        {
            Check(WindowTitleBarChrome.IsAttached(dialog)
                && new WindowInteropHelper(dialog).Handle == 0,
                $"{dialog.GetType().Name} must attach title bar chrome without allocating an HWND.");
            WindowTitleBarChrome.Attach(dialog);
            Check(WindowTitleBarChrome.IsAttached(dialog)
                && new WindowInteropHelper(dialog).Handle == 0,
                $"Double-attaching title bar chrome to {dialog.GetType().Name} must be idempotent.");
            dialog.Close();
            Check(!WindowTitleBarChrome.IsAttached(dialog)
                && new WindowInteropHelper(dialog).Handle == 0,
                $"Closing {dialog.GetType().Name} must detach title bar chrome without allocating an HWND.");
        }
    }

    /// <summary>No store continuation (flush/replace/re-read) may return to the caller's UI context.</summary>
    private static async Task StoreLeavesCallerContextAsync(string path)
    {
        var store = new JsonSettingsStore(path);
        var caller = new CountingContext();
        var previous = SynchronizationContext.Current;
        Task work;
        SynchronizationContext.SetSynchronizationContext(caller);
        try { work = RunAsync(); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        await work;
        Check(caller.Posts == 0, "Settings file work resumed on the caller's context.");

        // Started under the counting context; the test itself never captures it.
        async Task RunAsync()
        {
            await store.LoadAsync().ConfigureAwait(false);
            SynchronizationContext.SetSynchronizationContext(caller);
            var save = store.SaveAsync(new());
            SynchronizationContext.SetSynchronizationContext(null);
            await save.ConfigureAwait(false);
            SynchronizationContext.SetSynchronizationContext(caller);
            var reset = store.ResetAsync();
            SynchronizationContext.SetSynchronizationContext(null);
            await reset.ConfigureAwait(false);
        }
    }

    private sealed class CountingContext : SynchronizationContext
    {
        private int _posts;
        public int Posts => Volatile.Read(ref _posts);
        public override void Post(SendOrPostCallback callback, object? state)
        {
            Interlocked.Increment(ref _posts);
            base.Post(callback, state);
        }
    }

    private static async Task StorageAsync(string root)
    {
        var path = Path.Combine(root, "storage", "settings.json");
        var store = new JsonSettingsStore(path);
        await StoreLeavesCallerContextAsync(Path.Combine(root, "context", "settings.json"));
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

    private static async Task DynamicAmbientLightingSettingsAsync(string root)
    {
        static void CheckAmbient(UserSettings settings, DynamicAmbientLightingValues expected, string message) =>
            Check(DynamicAmbientLightingValues.From(settings) == expected, message);

        // Old persisted settings omit the lighting properties entirely.
        var path = Path.Combine(root, "ambient-legacy.json");
        await File.WriteAllTextAsync(path, "{\"version\":1,\"bottomOffset\":35}");
        var session = new SettingsSession(new JsonSettingsStore(path), new FixtureStartup());
        await session.LoadAsync();
        Check(session.Current.BottomOffset == 35, "Legacy ambient fixture lost its other saved values.");
        CheckAmbient(session.Current, DynamicAmbientLightingValues.Default,
            "Omitted Dynamic Ambient Lighting settings must load the disabled defaults.");
        Check(!session.Current.DynamicAmbientLightingEnabled
            && Near(session.Current.DynamicAmbientLightingIntensityPercent, UserSettings.DefaultDynamicAmbientLightingIntensityPercent)
            && Near(session.Current.DynamicAmbientLightingRadiusDip, UserSettings.DefaultDynamicAmbientLightingRadiusDip)
            && Near(session.Current.DynamicAmbientLightingTransitionSpeedPercent, UserSettings.DefaultDynamicAmbientLightingTransitionSpeedPercent),
            "Omitted Dynamic Ambient Lighting properties must use the UserSettings defaults.");

        var custom = new DynamicAmbientLightingValues(true, 125, 180, 150);
        var modified = custom.ApplyTo(session.Current);
        CheckAmbient(modified, custom, "Dynamic Ambient Lighting values must round-trip through the record helpers.");

        // Preview exposes the draft in the session; rollback restores the loaded defaults.
        session.BeginPreview();
        session.Preview(modified);
        CheckAmbient(session.Current, custom, "Preview must expose unsaved Dynamic Ambient Lighting values.");
        session.RollbackPreview();
        CheckAmbient(session.Current, DynamicAmbientLightingValues.Default,
            "Rollback must restore the saved Dynamic Ambient Lighting values.");

        // Saving the preview persists non-default values across a fresh store load.
        session.BeginPreview();
        session.Preview(modified);
        await session.SavePreviewAsync(modified, updateStartup: false);
        Check(!session.IsPreviewing, "Saving a preview must end the preview session.");
        var persisted = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        CheckAmbient(persisted, custom, "Saved Dynamic Ambient Lighting values must survive reload.");
        var raw = await File.ReadAllTextAsync(path);
        Check(raw.Contains("\"dynamicAmbientLightingEnabled\": true")
            && raw.Contains("\"dynamicAmbientLightingIntensityPercent\": 125")
            && raw.Contains("\"dynamicAmbientLightingRadiusDip\": 180")
            && raw.Contains("\"dynamicAmbientLightingTransitionSpeedPercent\": 150"),
            "Saved Dynamic Ambient Lighting values must persist under their UserSettings property names.");
    }

    private static void ProjectionAndPlacement()
    {
        GameEntry Entry(string id) => new(id, id, "fixture", "#000000");
        var settings = new UserSettings { UsageSortingEnabled = false, GameOrder = ["absent", "b", "a"], HiddenGames = ["a"] };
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

    private static void DockLaunchAnimationPreviewContracts()
    {
        var preview = new DockSettingsPreview();
        preview.ReducedMotionOverrideForTesting = false;
        var ripple = new DockLaunchAnimationSpec
        {
            Kind = DockLaunchAnimationKind.Ripple, Speed = 1.5, Intensity = 1.2, ColorHex = "#112233"
        };
        Check(preview.PlayLaunchAnimationPreview(ripple)
            && preview.LaunchAnimationPlayCount == 1 && preview.ActiveLaunchAnimationCount == 1
            && preview.ActiveLaunchAnimationKind == DockLaunchAnimationKind.Ripple
            && preview.LaunchAnimationSpec == DockLaunchAnimationSpec.Normalize(ripple),
            "The highlighted preview icon did not play the shared Ripple preview spec.");
        // Behind-layer support: stage order is back overlay, content, front
        // overlay, and the engine's behind effects target the back overlay.
        Check(preview.StageForTesting.Children.Count == 3
            && ReferenceEquals(preview.StageForTesting.Children[0], preview.BehindOverlayForTesting)
            && preview.BehindOverlayForTesting.IsHitTestVisible == false,
            "The preview stage must start with the behind-icon overlay layer (before content and front overlay).");
        Check(preview.ReplayLaunchAnimationPreview() && preview.LaunchAnimationPlayCount == 2
            && preview.ActiveLaunchAnimationCount == 1,
            "Replaying the preview did not restart exactly one animation.");
        preview.CancelLaunchAnimationPreview();
        Check(preview.ActiveLaunchAnimationCount == 0,
            "Cancelling the preview left an animation active.");
        Check(!preview.PlayLaunchAnimationPreview(new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.None })
            && preview.LaunchAnimationPlayCount == 2 && preview.ActiveLaunchAnimationCount == 0,
            "The None preview must be a no-op that still cancels any running preview.");
        // Spotlight dims the other four icons and restores them on cancel.
        Check(preview.PlayLaunchAnimationPreview(new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Spotlight, ColorHex = "#445566" })
            && preview.IsSpotlightDimmed && preview.SpotlightDimCount >= 1,
            "A Spotlight preview did not dim the neighbouring preview icons.");
        preview.CancelLaunchAnimationPreview();
        Check(!preview.IsSpotlightDimmed && preview.ActiveLaunchAnimationCount == 0,
            "Cancelling a Spotlight preview did not restore the neighbouring icons.");
        // Reduced motion suppresses playback entirely.
        preview.ReducedMotionOverrideForTesting = true;
        var before = preview.LaunchAnimationPlayCount;
        Check(!preview.PlayLaunchAnimationPreview(ripple) && preview.LaunchAnimationPlayCount == before
            && preview.ActiveLaunchAnimationCount == 0,
            "Reduced motion must suppress launch-animation preview playback.");
        preview.ReducedMotionOverrideForTesting = false;
        Check(preview.PlayLaunchAnimationPreview(ripple) && preview.ActiveLaunchAnimationCount == 1,
            "Preview did not resume after reduced motion turned off.");
        preview.CancelLaunchAnimationPreview();
        // Aurora variants share the embedded ambient layer and clean up on cancel.
        var auroraPreview = new DockLaunchAnimationSpec
        {
            Kind = DockLaunchAnimationKind.AuroraLiquidMorph,
            AuroraColorMode = DockAuroraColorMode.CustomColors,
            AuroraBrightness = 1.2, AuroraGlowHeight = 96,
            AuroraColorMovement = DockAuroraColorMovement.Breathing,
            AuroraCustomColor1Hex = "#112233", AuroraCustomColor2Hex = "#445566", AuroraCustomColor3Hex = "#778899",
            AuroraMorphIntensity = 1.25
        };
        Check(preview.PlayLaunchAnimationPreview(auroraPreview)
            && preview.ActiveLaunchAnimationKind == DockLaunchAnimationKind.AuroraLiquidMorph
            && preview.LaunchAnimationSpec.AuroraMorphIntensity == 1.25
            && preview.ActiveAmbientLayerCount == 1 && preview.IsAuroraAmbientActive
            && preview.PreviewSceneForTesting.RenderTransform is TransformGroup { Children.Count: 3 }
            && preview.PreviewEffectOverlayForTesting.Children.Count == 0,
            "Aurora Liquid Morph preview did not start one shared ambient layer and scene transform without decorative blob overlays.");
        preview.CancelLaunchAnimationPreview();
        Check(preview.ActiveLaunchAnimationCount == 0 && preview.ActiveAmbientLayerCount == 0
            && !preview.IsAuroraAmbientActive && preview.IsPreviewSceneRestored
            && preview.PreviewEffectOverlayForTesting.Children.Count == 0,
            "Cancelling an Aurora preview must remove ambient light, overlays, clocks and scene transforms.");
        Check(preview.PlayLaunchAnimationPreview(preview.LaunchAnimationSpec with { Kind = DockLaunchAnimationKind.AuroraDissolve })
            && preview.ActiveLaunchAnimationKind == DockLaunchAnimationKind.AuroraDissolve
            && preview.ActiveAmbientLayerCount == 1 && preview.IsAuroraAmbientActive,
            "Aurora Dissolve preview must share the same embedded ambient renderer.");
        preview.CancelLaunchAnimationPreview();
        Check(preview.ActiveAmbientLayerCount == 0 && preview.IsPreviewSceneRestored,
            "Dissolve preview cancellation must restore the preview scene.");
        // Game icon colors preview must derive its palette from the representative
        // preview tint (the highlighted icon has no GameCasePresentation tint).
        var previewTintParsed = DockLaunchRgba.TryParse(preview.PreviewAuroraTintHexForTesting!, out var previewTint);
        Check(preview.PreviewAuroraTintHexForTesting == DockSettingsPreview.PreviewAuroraGameTintHex
            && previewTintParsed,
            "The preview environment must carry a representative Aurora game tint.");
        var tintedSpec = auroraPreview with
        {
            Kind = DockLaunchAnimationKind.AuroraLiquidMorph,
            AuroraColorMode = DockAuroraColorMode.GameIconColors,
            AuroraBrightness = 1, AuroraGlowHeight = 80,
            AuroraColorMovement = DockAuroraColorMovement.Static
        };
        Check(preview.PlayLaunchAnimationPreview(tintedSpec)
            && preview.ActiveAmbientLayerCount == 1 && preview.IsAuroraAmbientActive,
            "Game-icon-colors Aurora preview must start its ambient layer.");
        var expectedPalette = AuroraPaletteResolver.HueVariants(previewTint);
        Check(preview.LastAuroraGameTintHexForTesting == DockSettingsPreview.PreviewAuroraGameTintHex
            && preview.LastAuroraPaletteForTesting is not null
            && preview.LastAuroraPaletteForTesting!.SequenceEqual(expectedPalette)
            && !preview.LastAuroraPaletteForTesting!.SequenceEqual(AuroraPaletteResolver.RgbDefault),
            "Game-icon-colors preview palette must derive from the preview tint instead of the RGB default.");
        preview.CancelLaunchAnimationPreview();
        Check(preview.ActiveAmbientLayerCount == 0 && preview.IsPreviewSceneRestored,
            "Cancelling the tinted Aurora preview must restore the scene.");
        // Reduced motion mid-Aurora preview cancels the ambient layer and restores the scene.
        Check(preview.PlayLaunchAnimationPreview(auroraPreview)
            && preview.ActiveAmbientLayerCount == 1 && preview.IsAuroraAmbientActive,
            "Aurora preview restart must restore its ambient layer before the reduced-motion check.");
        preview.ReducedMotionOverrideForTesting = true;
        Check(preview.ActiveLaunchAnimationCount == 0 && preview.ActiveAmbientLayerCount == 0
            && !preview.IsAuroraAmbientActive && preview.IsPreviewSceneRestored
            && preview.PreviewEffectOverlayForTesting.Children.Count == 0,
            "Reduced motion mid-Aurora preview must cancel the ambient layer and restore the scene.");
        preview.ReducedMotionOverrideForTesting = false;
        // Natural completion path: graceful fade, then deterministic fade finish.
        Check(preview.PlayLaunchAnimationPreview(preview.LaunchAnimationSpec with { Kind = DockLaunchAnimationKind.AuroraDissolve })
            && preview.ActiveAmbientLayerCount == 1,
            "Dissolve preview must restart before the natural-completion check.");
        Check(preview.CompleteLaunchAnimationPreviewForTesting() && preview.AuroraSceneForTesting.IsFading,
            "Aurora preview completion must begin the shared fade rather than snapping off.");
        preview.AuroraSceneForTesting.ForceFinishFadeForTesting();
        Check(preview.ActiveLaunchAnimationCount == 0 && preview.ActiveAmbientLayerCount == 0
            && !preview.IsAuroraAmbientActive && preview.IsPreviewSceneRestored
            && preview.PreviewEffectOverlayForTesting.Children.Count == 0,
            "Natural Aurora preview completion must remove ambient light, overlays and scene transforms.");
        // Unload mid-Aurora cleans up ambient layer, overlays and scene.
        Check(preview.PlayLaunchAnimationPreview(auroraPreview)
            && preview.ActiveAmbientLayerCount == 1 && preview.IsAuroraAmbientActive,
            "Aurora preview must restart before the unload check.");
        preview.HandlePreviewUnloaded();
        Check(preview.ActiveLaunchAnimationCount == 0 && preview.ActiveAmbientLayerCount == 0
            && !preview.IsAuroraAmbientActive && preview.IsPreviewSceneRestored
            && preview.PreviewEffectOverlayForTesting.Children.Count == 0,
            "Unloading mid-Aurora preview must cancel ambient light, overlays and scene transforms.");
        preview.DockSettingsPreview_Loaded(preview, new RoutedEventArgs());
        // Unload cancels and unregisters.
        preview.HandlePreviewUnloaded();
        Check(preview.ActiveLaunchAnimationCount == 0 && !preview.IsLaunchAnimationActive,
            "Unloading the preview did not cancel its animation.");
        preview.DockSettingsPreview_Loaded(preview, new RoutedEventArgs());
        Check(preview.PlayLaunchAnimationPreview(ripple),
            "Preview did not play again after being reloaded.");
        preview.CancelLaunchAnimationPreview();
        // Connected/Separated and data updates keep working, and the engine
        // always receives a clamped base size (never the magnified size).
        preview.Connected = true;
        preview.Update(new UserSettings { DockStyle = DockStyle.Connected, DockIconSize = 64 });
        Check(preview.Connected && preview.LaunchAnimationBaseSize == 64,
            "The Connected preview update lost its style or base size.");
        preview.Update(new UserSettings { DockStyle = DockStyle.Separate, DockIconSize = 999 });
        Check(!preview.Connected && preview.LaunchAnimationBaseSize == 64,
            "The Separated preview update must clamp the base size to the engine range.");
        preview.CancelLaunchAnimationPreview();
    }

    private static void DockVisibilityPreviewContracts()
    {
        // Settings helper: accurate descriptions and qualitative labels that keep the numeric percent.
        Check(DockVisibilityAnimationSettingsHelper.DescriptionFor(DockVisibilityAnimationKind.Unfold)
                .Contains("center", StringComparison.OrdinalIgnoreCase)
            && DockVisibilityAnimationSettingsHelper.DescriptionFor(DockVisibilityAnimationKind.Unfold)
                .Contains("clip", StringComparison.OrdinalIgnoreCase)
            && !DockVisibilityAnimationSettingsHelper.DescriptionFor(DockVisibilityAnimationKind.Unfold)
                .Contains("scal", StringComparison.OrdinalIgnoreCase),
            "Unfold must be described as a center clip reveal, not a scale.");
        Check(DockVisibilityAnimationSettingsHelper.DescriptionFor(DockVisibilityAnimationKind.Glide)
                .Contains("slide", StringComparison.OrdinalIgnoreCase)
            && !DockVisibilityAnimationSettingsHelper.DescriptionFor(DockVisibilityAnimationKind.Glide)
                .Contains("screen edge", StringComparison.OrdinalIgnoreCase),
            "Glide must be described as sliding into place, matching the implemented effect.");
        Check(DockVisibilityAnimationSettingsHelper.EffectiveDescription(DockVisibilityAnimationKind.None, null)
                .Contains("Match Appearance", StringComparison.Ordinal),
            "Match Appearance must stay explicit in the effective description.");
        var swatch = new HexColorBrushConverter();
        Color? SwatchColor(string text) =>
            (swatch.Convert(text, typeof(Brush), null, System.Globalization.CultureInfo.InvariantCulture) as SolidColorBrush)?.Color;
        Check(SwatchColor(" #80FF4D6D ") == Color.FromRgb(0xFF, 0x4D, 0x6D) && SwatchColor("#FF4") == Colors.Transparent,
            "Dock color swatches must show the saved opaque color and stay empty for incomplete text.");
        Check(!DockVisibilityAnimationSettingsHelper.Animates(DockVisibilityAnimationKind.None, null)
            && !DockVisibilityAnimationSettingsHelper.Animates(DockVisibilityAnimationKind.None, DockVisibilityAnimationKind.None)
            && DockVisibilityAnimationSettingsHelper.Animates(DockVisibilityAnimationKind.None, DockVisibilityAnimationKind.Glide)
            && DockVisibilityAnimationSettingsHelper.Animates(DockVisibilityAnimationKind.Unfold, null),
            "Match Appearance resolving to None must count as no animation; only explicit kinds animate.");
        // Selector choices, names and descriptions come from the shared visibility catalog.
        var appearanceSelector = new ComboBox();
        DockVisibilityAnimationSettingsHelper.PopulateAppearanceSelector(appearanceSelector);
        var appearanceChoices = appearanceSelector.Items.OfType<ComboBoxItem>().ToArray();
        Check(appearanceChoices.Select(item => item.Tag as string)
                .SequenceEqual(DockVisibilityAnimationCatalog.AllKinds.Select(kind => kind.ToString()))
            && appearanceChoices.Select(item => item.Content as string)
                .SequenceEqual(DockVisibilityAnimationCatalog.AllKinds.Select(DockVisibilityAnimationCatalog.DisplayName))
            && DockVisibilityAnimationSettingsHelper.DescriptionFor(DockVisibilityAnimationKind.CurtainReveal)
                == DockVisibilityAnimationCatalog.DescriptionFor(DockVisibilityAnimationKind.CurtainReveal)
            && DockVisibilityAnimationSettingsHelper.DescriptionFor(DockVisibilityAnimationKind.CurtainReveal)
                .Contains("upward", StringComparison.OrdinalIgnoreCase)
            && DockVisibilityAnimationSettingsHelper.DescriptionFor(DockVisibilityAnimationKind.CurtainReveal)
                .Contains("bottom", StringComparison.OrdinalIgnoreCase)
            && !DockVisibilityAnimationSettingsHelper.DescriptionFor(DockVisibilityAnimationKind.CurtainReveal)
                .Contains("center outward", StringComparison.OrdinalIgnoreCase),
            "Visibility selector choices, names and descriptions must derive from the shared catalog (Curtain Reveal bottom-to-top).");
        var disappearanceSelector = new ComboBox();
        DockVisibilityAnimationSettingsHelper.PopulateDisappearanceSelector(disappearanceSelector);
        var disappearanceChoices = disappearanceSelector.Items.OfType<ComboBoxItem>().ToArray();
        Check(disappearanceChoices.Length == DockVisibilityAnimationCatalog.AllKinds.Count + 1
            && disappearanceChoices[0].Tag as string == DockVisibilityAnimationSettingsHelper.ReverseAppearanceTag
            && disappearanceChoices.Skip(1).Select(item => item.Tag as string)
                .SequenceEqual(DockVisibilityAnimationCatalog.AllKinds.Select(kind => kind.ToString()))
            && disappearanceChoices.Skip(1).Select(item => item.Content as string)
                .SequenceEqual(DockVisibilityAnimationCatalog.AllKinds.Select(DockVisibilityAnimationCatalog.DisplayName)),
            "Disappearance choices must lead with Match Appearance and derive the remaining names/order from the shared catalog.");

        // Isolated illustration: the same DockVisibilityAnimationController used by the live Dock
        // plays bounded previews without a dock window, launch or desktop interaction.
        var preview = new DockSettingsPreview();
        preview.ReducedMotionOverrideForTesting = false;
        var spec = new DockVisibilityAnimationSpec
        {
            AppearanceKind = DockVisibilityAnimationKind.Glide,
            DisappearanceKind = null,
            SpeedPercent = 150,
            IntensityPercent = 75,
            RespectReducedMotion = true
        };
        Check(Enum.GetValues<DockVisibilityAnimationKind>()
                .Where(kind => kind != DockVisibilityAnimationKind.None)
                .All(DockVisibilityAnimationCatalog.IsImplemented),
            "Every non-None Dock visibility animation kind must be registered as a real style.");
        Check(preview.IconVisibilityHostsForTesting.Count == DockPreviewLayout.ItemCount
            && preview.IconVisibilityHostsForTesting.All(host => preview.PreviewSceneForTesting.Children.Contains(host))
            && preview.PreviewSceneForTesting.Children.Contains(preview.TrayVisibilityHostForTesting),
            "The preview tray and all five icons must be real children of the visibility scene.");
        var previewGeometry = preview.CaptureVisibilityGeometryForTesting();
        var previewLayout = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition, preview.BottomOffset);
        var expectedContent = previewLayout.Tray;
        foreach (var item in previewLayout.Items) expectedContent = Rect.Union(expectedContent, item.Bounds);
        var expectedBaseline = DockPreviewLayout.ViewportHeight - DockPreviewLayout.BaselineInset;
        var expectedLayout = new Rect(expectedContent.Left, expectedContent.Top, expectedContent.Width,
            Math.Max(expectedContent.Bottom, expectedBaseline) - expectedContent.Top);
        Check(previewGeometry.TrayBounds is { } trayBounds
            && Math.Abs(trayBounds.X) < 0.0001 && Math.Abs(trayBounds.Y) < 0.0001
            && Math.Abs(trayBounds.Width - previewLayout.Tray.Width) < 0.0001
            && Math.Abs(trayBounds.Height - previewLayout.Tray.Height) < 0.0001,
            "The preview geometry must capture TrayBounds in the tray target's local coordinates.");
        Check(Math.Abs(previewGeometry.VisibleContentBounds.Left - expectedContent.Left) < 0.0001
            && Math.Abs(previewGeometry.VisibleContentBounds.Top - expectedContent.Top) < 0.0001
            && Math.Abs(previewGeometry.VisibleContentBounds.Width - expectedContent.Width) < 0.0001
            && Math.Abs(previewGeometry.VisibleContentBounds.Height - expectedContent.Height) < 0.0001
            && Math.Abs(previewGeometry.LayoutBounds.Left - expectedLayout.Left) < 0.0001
            && Math.Abs(previewGeometry.LayoutBounds.Top - expectedLayout.Top) < 0.0001
            && Math.Abs(previewGeometry.LayoutBounds.Width - expectedLayout.Width) < 0.0001
            && Math.Abs(previewGeometry.LayoutBounds.Height - expectedLayout.Height) < 0.0001
            && Math.Abs(previewGeometry.LayoutBounds.Bottom - expectedBaseline) < 0.0001
            && previewGeometry.LayoutBounds.Left > 0 && previewGeometry.LayoutBounds.Top > 0
            && previewGeometry.LayoutBounds.Height < DockPreviewLayout.ViewportHeight * 0.5,
            "Preview LayoutBounds must be dock-equivalent scene-coordinate bounds aligned to the tray/items and actual baseline.");
        var springContext = new DockVisibilityAnimationContext(DockVisibilityAnimationKind.SpringRise,
            DockVisibilityDirection.Appear, spec, previewGeometry, isPreview: true)
        {
            HighContrast = false,
            LiquidMorphAvailable = true
        };
        var springStart = DockVisibilityAnimationCatalog.GetOrFallback(DockVisibilityAnimationKind.SpringRise)
            .GetFrame(0, springContext);
        Check(springStart.TranslateY > 0 && springStart.TranslateY < 120,
            "SpringRise preview travel must be dock-scale, not based on the full 800x280 viewport.");
        var unfoldContext = new DockVisibilityAnimationContext(DockVisibilityAnimationKind.Unfold,
            DockVisibilityDirection.Appear, spec, previewGeometry, isPreview: true)
        {
            HighContrast = false,
            LiquidMorphAvailable = true
        };
        var unfoldMid = DockVisibilityAnimationCatalog.GetOrFallback(DockVisibilityAnimationKind.Unfold)
            .GetFrame(0.5, unfoldContext);
        Check(unfoldMid.Clip is { } unfoldClip
            && unfoldClip.Top >= previewGeometry.LayoutBounds.Top - 0.0001
            && unfoldClip.Bottom <= previewGeometry.LayoutBounds.Bottom + 0.0001
            && unfoldClip.Left >= previewGeometry.LayoutBounds.Left - 0.0001
            && unfoldClip.Right <= previewGeometry.LayoutBounds.Right + 0.0001
            && Math.Abs((unfoldClip.Left + unfoldClip.Right) / 2 - (previewGeometry.LayoutBounds.Left + previewGeometry.LayoutBounds.Width / 2)) < 0.0001
            && Math.Abs((unfoldClip.Top + unfoldClip.Bottom) / 2 - (previewGeometry.LayoutBounds.Top + previewGeometry.LayoutBounds.Height / 2)) < 0.0001,
            "Unfold preview clip origin must sit over the dock in _scene coordinates, not at the viewport center/top.");
        preview.Measure(new Size(DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight));
        preview.Arrange(new Rect(0, 0, DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight));
        var previewChildren = preview.Children.Cast<UIElement>().ToArray();
        var visibilityAmbientIndex = Array.IndexOf(previewChildren, preview.PreviewVisibilityAmbientHostForTesting);
        var sceneIndex = Array.IndexOf(previewChildren, preview.PreviewSceneForTesting);
        var launchAmbientIndex = Array.IndexOf(previewChildren, preview.PreviewAmbientHostForTesting);
        Check(visibilityAmbientIndex >= 0 && sceneIndex >= 0 && launchAmbientIndex >= 0
            && visibilityAmbientIndex < sceneIndex && launchAmbientIndex > sceneIndex,
            "Visibility ambient must be a separate layer behind _scene while launch ambient stays above unchanged.");
        var visibilityAmbientBounds = preview.VisibilityAmbientHostBoundsForTesting;
        Check(Math.Abs(visibilityAmbientBounds.Left - previewLayout.Tray.Left) < 0.0001
            && Math.Abs(visibilityAmbientBounds.Width - previewLayout.Tray.Width) < 0.0001
            && Math.Abs(visibilityAmbientBounds.Bottom - previewLayout.Tray.Bottom) < 0.0001
            && visibilityAmbientBounds.Height >= previewLayout.Tray.Height,
            "Visibility ambient must be anchored to the actual tray placement and baseline.");
        // Tray content must be measured/arranged in host-local space at the actual tray
        // slot size, never inherited from the full 800x280 scene measurement slot.
        var trayVisual = preview.TrayVisualForTesting;
        var trayHost = preview.TrayVisibilityHostForTesting;
        var expectedTraySize = new Size(previewLayout.Tray.Width, previewLayout.Tray.Height);
        var fullViewportSize = new Size(DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight);
        Check(preview.ClipToBounds,
            "Outer preview must clip animated content to its illustration viewport.");
        Check(NearSize(trayVisual.RenderSize, expectedTraySize)
            && Near(trayVisual.ActualWidth, expectedTraySize.Width)
            && Near(trayVisual.ActualHeight, expectedTraySize.Height)
            && NearSize(trayHost.RenderSize, expectedTraySize)
            && !NearSize(trayVisual.RenderSize, fullViewportSize)
            && !NearSize(trayHost.RenderSize, fullViewportSize)
            && NearRect(preview.TrayHostArrangedRectForTesting, previewLayout.Tray)
            && NearRect(preview.TrayLocalArrangedRectForTesting, new Rect(0, 0, expectedTraySize.Width, expectedTraySize.Height)),
            "The tray visual must render at local (0,0,trayWidth,trayHeight), aligned to the actual tray slot, not the 800x280 viewport measurement.");
        // Compact arrangement: changing icon size and arranging in a smaller slot must still
        // constrain tray content to the new actual local tray geometry through real invalidation.
        var initialIconSize = preview.IconSize;
        var initialHorizontal = preview.HorizontalPosition;
        var initialBottomOffset = preview.BottomOffset;
        var initialConnected = preview.Connected;
        preview.IconSize = UserSettings.MinimumDockIconSize;
        preview.Measure(new Size(320, 160));
        preview.Arrange(new Rect(0, 0, 320, 160));
        var compactLayout = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition, preview.BottomOffset);
        var compactTraySize = new Size(compactLayout.Tray.Width, compactLayout.Tray.Height);
        Check(!NearSize(compactTraySize, expectedTraySize)
            && NearSize(trayVisual.RenderSize, compactTraySize)
            && Near(trayVisual.ActualWidth, compactTraySize.Width)
            && Near(trayVisual.ActualHeight, compactTraySize.Height)
            && NearSize(trayHost.RenderSize, compactTraySize)
            && !NearSize(trayVisual.RenderSize, fullViewportSize)
            && !NearSize(trayVisual.RenderSize, new Size(320, 160))
            && NearRect(preview.TrayHostArrangedRectForTesting, compactLayout.Tray)
            && NearRect(preview.TrayLocalArrangedRectForTesting, new Rect(0, 0, compactTraySize.Width, compactTraySize.Height)),
            "Compact preview arrangement must advance layout and measure/arrange tray content at its actual local tray size and origin.");
        preview.IconSize = initialIconSize;
        preview.Measure(fullViewportSize);
        preview.Arrange(new Rect(0, 0, fullViewportSize.Width, fullViewportSize.Height));
        Check(NearSize(trayVisual.RenderSize, expectedTraySize)
            && NearSize(trayHost.RenderSize, expectedTraySize)
            && NearRect(preview.TrayHostArrangedRectForTesting, previewLayout.Tray),
            "Restoring the normal preview arrangement must restore the local tray geometry.");

        // Geometry changes that keep the same tray size (horizontal position, bottom offset,
        // Connected style) must still advance the scene/tray arrange slot.
        preview.HorizontalPosition = 0;
        preview.Measure(fullViewportSize);
        preview.Arrange(new Rect(0, 0, fullViewportSize.Width, fullViewportSize.Height));
        var leftPositionLayout = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition, preview.BottomOffset);
        Check(leftPositionLayout.Tray.Left < compactLayout.Tray.Left - 1
            && NearRect(preview.TrayHostArrangedRectForTesting, leftPositionLayout.Tray)
            && NearSize(trayHost.RenderSize, new Size(leftPositionLayout.Tray.Width, leftPositionLayout.Tray.Height))
            && NearSize(trayVisual.RenderSize, new Size(leftPositionLayout.Tray.Width, leftPositionLayout.Tray.Height)),
            "Moving the Dock horizontally must re-arrange the tray host at its new scene slot.");
        preview.HorizontalPosition = 1;
        preview.Measure(fullViewportSize);
        preview.Arrange(new Rect(0, 0, fullViewportSize.Width, fullViewportSize.Height));
        var rightPositionLayout = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition, preview.BottomOffset);
        Check(rightPositionLayout.Tray.Left > leftPositionLayout.Tray.Left + 1
            && NearRect(preview.TrayHostArrangedRectForTesting, rightPositionLayout.Tray)
            && NearSize(trayHost.RenderSize, new Size(rightPositionLayout.Tray.Width, rightPositionLayout.Tray.Height)),
            "Moving the Dock to the right extreme must re-arrange the tray host at its new scene slot.");
        preview.HorizontalPosition = initialHorizontal;
        preview.BottomOffset = UserSettings.MaximumDockBottomOffset;
        preview.Measure(fullViewportSize);
        preview.Arrange(new Rect(0, 0, fullViewportSize.Width, fullViewportSize.Height));
        var raisedLayout = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition, preview.BottomOffset);
        Check(raisedLayout.Tray.Bottom < previewLayout.Tray.Bottom - 1
            && NearSize(new Size(raisedLayout.Tray.Width, raisedLayout.Tray.Height), expectedTraySize)
            && NearRect(preview.TrayHostArrangedRectForTesting, raisedLayout.Tray)
            && NearSize(trayHost.RenderSize, expectedTraySize)
            && NearSize(trayVisual.RenderSize, expectedTraySize)
            && NearRect(preview.TrayLocalArrangedRectForTesting, new Rect(0, 0, expectedTraySize.Width, expectedTraySize.Height)),
            "Changing the bottom offset must re-arrange the same-size tray at the raised scene slot without changing local geometry.");
        preview.BottomOffset = initialBottomOffset;
        preview.Connected = true;
        preview.Measure(fullViewportSize);
        preview.Arrange(new Rect(0, 0, fullViewportSize.Width, fullViewportSize.Height));
        var connectedLayout = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition, 0);
        Check(connectedLayout.Tray.Bottom > previewLayout.Tray.Bottom + 1
            && NearRect(preview.TrayHostArrangedRectForTesting, connectedLayout.Tray)
            && NearSize(trayHost.RenderSize, expectedTraySize)
            && NearSize(trayVisual.RenderSize, expectedTraySize)
            && preview.VisibilityTrayCornerRadiusForTesting == new CornerRadius(expectedTraySize.Height / 2, expectedTraySize.Height / 2, 0, 0),
            "Switching to Connected must re-arrange the tray slot and apply its squared-bottom radii.");
        preview.Connected = initialConnected;
        preview.Measure(fullViewportSize);
        preview.Arrange(new Rect(0, 0, fullViewportSize.Width, fullViewportSize.Height));
        Check(NearSize(trayVisual.RenderSize, expectedTraySize)
            && NearRect(preview.TrayHostArrangedRectForTesting, previewLayout.Tray)
            && preview.VisibilityTrayCornerRadiusForTesting == new CornerRadius(expectedTraySize.Height / 2),
            "Restoring Separate geometry must restore the tray slot and rounded radii.");
        var none = preview.PlayVisibilityPreview(
            spec with { AppearanceKind = DockVisibilityAnimationKind.None }, DockVisibilityDirection.Appear);
        Check(none.Outcome == DockVisibilityPreviewOutcome.Instant
            && !preview.IsVisibilityPreviewActive && preview.VisibilityPreviewPlayCount == 0,
            "None must not start a visibility preview.");
        preview.ReducedMotionOverrideForTesting = true;
        var suppressed = preview.PlayVisibilityPreview(spec, DockVisibilityDirection.Appear);
        Check(suppressed.Outcome == DockVisibilityPreviewOutcome.Suppressed
            && !preview.IsVisibilityPreviewActive && preview.VisibilityPreviewPlayCount == 0,
            "Reduced motion must suppress the visibility preview when the setting respects it.");
        preview.ReducedMotionOverrideForTesting = false;

        // Every registered style plays through the real renderer (no fallback/no-op) and
        // tears down outer, tray, per-icon and ambient layers cleanly, including multi-track
        // Aurora/Liquid/Cascade/Unfold definitions.
        var previousLiquidOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
        try
        {
            foreach (var kind in Enum.GetValues<DockVisibilityAnimationKind>()
                         .Where(kind => kind != DockVisibilityAnimationKind.None))
            {
                var playsBefore = preview.VisibilityPreviewPlayCount;
                var played = preview.PlayVisibilityPreview(spec with { AppearanceKind = kind }, DockVisibilityDirection.Appear);
                Check(played.Outcome == DockVisibilityPreviewOutcome.Played && played.Kind == kind
                    && preview.IsVisibilityPreviewActive
                    && preview.VisibilityPreviewPlayCount == playsBefore + 1
                    && preview.ActiveVisibilityPreviewKind == kind
                    && preview.VisibilityPreviewEffectiveKindForTesting == kind
                    && !preview.VisibilityPreviewUsedFallbackForTesting
                    && preview.VisibilityPreviewState == DockVisibilityAnimationState.AnimatingAppear,
                    $"The {kind} appearance preview must play its registered style, not a fallback or no-op.");
                if (kind == DockVisibilityAnimationKind.Unfold)
                {
                    preview.AdvanceVisibilityPreviewForTesting(TimeSpan.FromMilliseconds(20));
                    Check(preview.PreviewSceneForTesting.RenderTransform is not null
                        && preview.TrayVisibilityHostForTesting.RenderTransform is not null
                        && preview.IconVisibilityHostsForTesting.All(host => host.RenderTransform is not null),
                        "The Unfold preview must drive the outer scene, tray host and every per-icon host independently.");
                    Check(NearSize(trayVisual.RenderSize, expectedTraySize)
                        && NearSize(trayHost.RenderSize, expectedTraySize)
                        && NearRect(preview.TrayLocalArrangedRectForTesting,
                            new Rect(0, 0, expectedTraySize.Width, expectedTraySize.Height)),
                        "Visibility animation must not change the tray's measured/arranged local geometry.");
                }
                if (!SystemParameters.HighContrast
                    && DockVisibilityAnimationCatalog.TryGet(kind, out var definition) && definition.UsesAmbientLayer)
                {
                    var sawAmbientFrame = false;
                    for (var step = 0; step < 120 && preview.IsVisibilityPreviewActive; step++)
                    {
                        preview.AdvanceVisibilityPreviewForTesting(TimeSpan.FromMilliseconds(15));
                        if (preview.VisibilityPreviewAmbientFrameForTesting.IsInactive) continue;
                        sawAmbientFrame = true;
                        Check(preview.PreviewVisibilityAmbientHostForTesting.Children.Count > 0
                            && preview.PreviewAmbientHostForTesting.Children.Count == 0,
                            $"The {kind} preview must render its timed visibility ambient layer behind the scene, without using the launch ambient host.");
                        break;
                    }
                    Check(sawAmbientFrame, $"The {kind} preview must produce a mid-transition ambient frame.");
                }
                preview.CancelVisibilityAnimationPreview();
                Check(!preview.IsVisibilityPreviewActive
                    && preview.AreVisibilitySceneLayersRestoredForTesting
                    && preview.VisibilityPreviewState == DockVisibilityAnimationState.IdleVisible
                    && Math.Abs(preview.VisibilityPreviewProgress - 1) < 0.0001,
                    $"Cancelling the {kind} preview must restore the scene, tray, per-icon and ambient layers.");
            }
        }
        finally
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousLiquidOverride;
        }

        var restoredLayout = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition, preview.BottomOffset);
        var restoredTraySize = new Size(restoredLayout.Tray.Width, restoredLayout.Tray.Height);
        Check(NearSize(trayVisual.RenderSize, restoredTraySize)
            && NearSize(trayHost.RenderSize, restoredTraySize)
            && NearRect(preview.TrayHostArrangedRectForTesting, restoredLayout.Tray)
            && NearRect(preview.TrayLocalArrangedRectForTesting, new Rect(0, 0, restoredTraySize.Width, restoredTraySize.Height))
            && preview.AreVisibilitySceneLayersRestoredForTesting,
            "Visibility preview cleanup must preserve the tray's local render geometry and restored host state.");
        var appear = preview.PlayVisibilityPreview(spec, DockVisibilityDirection.Appear);
        var afterAppearPlay = preview.VisibilityPreviewPlayCount;
        Check(appear.Outcome == DockVisibilityPreviewOutcome.Played && appear.Kind == DockVisibilityAnimationKind.Glide
            && preview.IsVisibilityPreviewActive && afterAppearPlay >= 1
            && preview.ActiveVisibilityPreviewKind == DockVisibilityAnimationKind.Glide
            && preview.VisibilityPreviewState == DockVisibilityAnimationState.AnimatingAppear,
            "The appearance preview must run the shared visibility controller on the isolated illustration.");
        var disappear = preview.PlayVisibilityPreview(spec, DockVisibilityDirection.Disappear);
        Check(disappear.Outcome == DockVisibilityPreviewOutcome.Played && disappear.Kind == DockVisibilityAnimationKind.Glide
            && preview.IsVisibilityPreviewActive && preview.VisibilityPreviewPlayCount == afterAppearPlay + 1
            && preview.VisibilityPreviewState == DockVisibilityAnimationState.AnimatingDisappear,
            "The disappearance preview must run the shared visibility controller on the isolated illustration.");
        preview.CancelVisibilityAnimationPreview();
        Check(!preview.IsVisibilityPreviewActive && preview.IsPreviewSceneRestored
            && preview.AreVisibilitySceneLayersRestoredForTesting
            && preview.VisibilityPreviewState == DockVisibilityAnimationState.IdleVisible
            && Math.Abs(preview.VisibilityPreviewProgress - 1) < 0.0001,
            "Cancelling a visibility preview must restore the illustration scene to visible.");
        // A launch-animation preview owns the same scene; starting one stops the visibility preview.
        Check(preview.PlayVisibilityPreview(spec, DockVisibilityDirection.Disappear).Outcome == DockVisibilityPreviewOutcome.Played
            && preview.IsVisibilityPreviewActive,
            "Disappearance preview must restart before the scene-ownership check.");
        Check(preview.PlayLaunchAnimationPreview(
                new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Ripple, ColorHex = "#112233" })
            && !preview.IsVisibilityPreviewActive && preview.IsPreviewSceneRestored
            && preview.AreVisibilitySceneLayersRestoredForTesting,
            "Starting a launch-animation preview must cancel and restore a running visibility preview.");
        preview.CancelLaunchAnimationPreview();
        // A suppressed launch preview (None or reduced motion) must not steal the scene
        // from an unrelated visibility preview.
        Check(preview.PlayVisibilityPreview(spec, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played
            && preview.IsVisibilityPreviewActive,
            "Visibility preview must restart before the suppressed-launch ownership check.");
        Check(!preview.PlayLaunchAnimationPreview(new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.None })
            && preview.IsVisibilityPreviewActive
            && preview.ActiveVisibilityPreviewKind == DockVisibilityAnimationKind.Glide,
            "A None launch preview must not cancel an active visibility preview.");
        preview.CancelLaunchAnimationPreview();
        preview.CancelVisibilityAnimationPreview();
        // Cancelling an inactive/suppressed launch preview must leave an active
        // visibility preview's scene transform and tracks untouched.
        preview.CancelVisibilityAnimationPreview();
        preview.ReducedMotionOverrideForTesting = false;
        Check(preview.PlayVisibilityPreview(spec, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played
            && preview.IsVisibilityPreviewActive,
            "Visibility preview must start before inactive launch cleanup.");
        preview.AdvanceVisibilityPreviewForTesting(TimeSpan.FromMilliseconds(40));
        var visibilityTransform = preview.PreviewSceneForTesting.RenderTransform;
        var visibilityProgress = preview.VisibilityPreviewProgress;
        Check(visibilityTransform is not null,
            "Active visibility preview must have a scene transform before inactive launch cleanup.");
        preview.CancelLaunchAnimationPreview();
        Check(preview.IsVisibilityPreviewActive
            && preview.ActiveVisibilityPreviewKind == DockVisibilityAnimationKind.Glide
            && ReferenceEquals(preview.PreviewSceneForTesting.RenderTransform, visibilityTransform)
            && Math.Abs(preview.VisibilityPreviewProgress - visibilityProgress) < 0.0001
            && !preview.IsLaunchAnimationActive,
            "Inactive launch cleanup must not reset or cancel an active visibility preview.");
        preview.CancelVisibilityAnimationPreview();
        // Reduced motion with an explicit visibility override must survive unrelated
        // Dock control updates that invoke launch-preview cancellation.
        preview.ReducedMotionOverrideForTesting = true;
        var overrideSpec = spec with { RespectReducedMotion = false };
        Check(preview.PlayVisibilityPreview(overrideSpec, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played
            && preview.IsVisibilityPreviewActive,
            "Visibility preview must play when its setting overrides system reduced motion.");
        preview.AdvanceVisibilityPreviewForTesting(TimeSpan.FromMilliseconds(40));
        var overrideTransform = preview.PreviewSceneForTesting.RenderTransform;
        Check(overrideTransform is not null,
            "Visibility override preview must have a scene transform before unrelated updates.");
        preview.SetLaunchAnimationReducedMotion(true);
        preview.CancelLaunchAnimationPreview();
        preview.SetLaunchAnimationSpec(new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.None });
        Check(preview.IsVisibilityPreviewActive
            && preview.ActiveVisibilityPreviewKind == DockVisibilityAnimationKind.Glide
            && ReferenceEquals(preview.PreviewSceneForTesting.RenderTransform, overrideTransform),
            "Suppressed/inactive launch cleanup under reduced motion must keep the overriding visibility preview active and intact.");
        preview.ReducedMotionOverrideForTesting = false;
        preview.CancelVisibilityAnimationPreview();
        Check(!preview.IsVisibilityPreviewActive && preview.AreVisibilitySceneLayersRestoredForTesting,
            "Cancelling the reduced-motion-override visibility preview must restore all layers.");
        preview.ReducedMotionOverrideForTesting = false;
        Check(preview.PlayVisibilityPreview(spec, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played
            && preview.IsVisibilityPreviewActive,
            "Visibility preview must restart before the respectful reduced-motion check.");
        preview.ReducedMotionOverrideForTesting = true;
        Check(!preview.IsVisibilityPreviewActive && preview.AreVisibilitySceneLayersRestoredForTesting,
            "Reduced motion must still cancel a visibility preview that respects it.");
        preview.ReducedMotionOverrideForTesting = false;

        // A truly active launch/Aurora preview still tears down its own scene/ambient layers.
        Check(preview.PlayLaunchAnimationPreview(new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraDissolve })
            && preview.IsLaunchAnimationActive && preview.ActiveAmbientLayerCount == 1,
            "Aurora launch preview must start before the active-teardown check.");
        preview.CancelLaunchAnimationPreview();
        Check(!preview.IsLaunchAnimationActive && preview.ActiveAmbientLayerCount == 0
            && preview.IsPreviewSceneRestored && preview.AreVisibilitySceneLayersRestoredForTesting,
            "Cancelling a truly active Aurora launch preview must still tear down its scene and ambient layers.");

        // Preview tray corner radii and transparent/high-contrast sheen suppression match
        // the live Dock's visibility tray applier contract.
        var previousBackgroundSpec = preview.BackgroundSpec;
        var previousConnected = preview.Connected;
        preview.Connected = false;
        preview.BackgroundSpec = previousBackgroundSpec with { Kind = DockBackgroundKind.Solid };
        var separateTrayHeight = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition, preview.BottomOffset).Tray.Height;
        var separateRadius = new CornerRadius(separateTrayHeight / 2);
        Check(preview.VisibilityTrayCornerRadiusForTesting == separateRadius
            && preview.VisibilityTraySheenSuppressedForTesting == SystemParameters.HighContrast,
            "Separate preview tray must expose its rounded corner radius and suppress sheen only in high contrast.");
        var sheenPlaysBefore = preview.VisibilityPreviewPlayCount;
        Check(preview.PlayVisibilityPreview(spec with { AppearanceKind = DockVisibilityAnimationKind.LiquidFormation }, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played
            && preview.VisibilityPreviewPlayCount == sheenPlaysBefore + 1,
            "Liquid Formation preview must start before the tray sheen check.");
        var sawSheenBorder = false;
        for (var step = 0; step < 40 && preview.IsVisibilityPreviewActive && !sawSheenBorder; step++)
        {
            preview.AdvanceVisibilityPreviewForTesting(TimeSpan.FromMilliseconds(20));
            var trayPanel = (Panel)preview.TrayVisibilityHostForTesting;
            var sheen = trayPanel.Children.OfType<Border>().FirstOrDefault();
            if (sheen is null) continue;
            sawSheenBorder = true;
            Check(sheen.CornerRadius == separateRadius,
                "Preview tray sheen must use the actual Separate tray corner radius.");
        }
        if (!SystemParameters.HighContrast)
            Check(sawSheenBorder, "Opaque preview tray must allow visibility sheen.");
        else
            Check(!sawSheenBorder, "High-contrast preview tray must suppress visibility sheen.");
        preview.CancelVisibilityAnimationPreview();

        preview.BackgroundSpec = previousBackgroundSpec with { Kind = DockBackgroundKind.Transparent };
        Check(preview.VisibilityTraySheenSuppressedForTesting,
            "Transparent preview tray must suppress visibility sheen.");
        Check(preview.PlayVisibilityPreview(spec with { AppearanceKind = DockVisibilityAnimationKind.LiquidFormation }, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played,
            "Liquid Formation preview must restart for the transparent-sheen check.");
        var transparentSheenSeen = false;
        for (var step = 0; step < 50 && preview.IsVisibilityPreviewActive; step++)
        {
            preview.AdvanceVisibilityPreviewForTesting(TimeSpan.FromMilliseconds(20));
            var trayPanel = (Panel)preview.TrayVisibilityHostForTesting;
            if (trayPanel.Children.OfType<Border>().Any()) transparentSheenSeen = true;
        }
        Check(!transparentSheenSeen, "Transparent preview tray must never receive a specular sheen overlay.");
        preview.CancelVisibilityAnimationPreview();

        preview.Connected = true;
        preview.BackgroundSpec = previousBackgroundSpec with { Kind = DockBackgroundKind.Solid };
        var connectedTrayHeight = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition, 0).Tray.Height;
        var connectedRadius = new CornerRadius(connectedTrayHeight / 2, connectedTrayHeight / 2, 0, 0);
        Check(preview.VisibilityTrayCornerRadiusForTesting == connectedRadius,
            "Connected preview tray must expose its squared-bottom corner radii.");
        if (!SystemParameters.HighContrast)
        {
            Check(preview.PlayVisibilityPreview(spec with { AppearanceKind = DockVisibilityAnimationKind.LiquidFormation }, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played,
                "Liquid Formation preview must restart for the Connected-sheen radius check.");
            var sawConnectedSheen = false;
            for (var step = 0; step < 40 && preview.IsVisibilityPreviewActive && !sawConnectedSheen; step++)
            {
                preview.AdvanceVisibilityPreviewForTesting(TimeSpan.FromMilliseconds(20));
                var trayPanel = (Panel)preview.TrayVisibilityHostForTesting;
                var sheen = trayPanel.Children.OfType<Border>().FirstOrDefault();
                if (sheen is null) continue;
                sawConnectedSheen = true;
                Check(sheen.CornerRadius == connectedRadius,
                    "Preview tray sheen must use the actual Connected tray corner radii.");
            }
            Check(sawConnectedSheen, "Connected opaque preview tray must allow visibility sheen with its corner radii.");
            preview.CancelVisibilityAnimationPreview();
        }
        preview.Connected = previousConnected;
        preview.BackgroundSpec = previousBackgroundSpec;
        preview.CancelVisibilityAnimationPreview();

        // Unload tears the controller down and restores the scene.
        Check(preview.PlayVisibilityPreview(spec, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played
            && preview.IsVisibilityPreviewActive,
            "Appearance preview must restart before the unload check.");
        preview.HandlePreviewUnloaded();
        Check(!preview.IsVisibilityPreviewActive && preview.IsPreviewSceneRestored
            && preview.AreVisibilitySceneLayersRestoredForTesting,
            "Unloading the illustration must cancel and restore a visibility preview.");
    }

    private static void DockPreviewPixelContracts()
    {
        // Pixel-level detached WPF regression for the actual Settings Viewbox composition.
        // The tray must draw inside its local layout slot; the old bug rendered a huge tray
        // starting around the center icon and extending to the right viewport edge.
        foreach (var style in new[] { DockStyle.Separate, DockStyle.Connected })
        {
            var preview = new DockSettingsPreview();
            preview.ReducedMotionOverrideForTesting = false;
            preview.Update(new UserSettings
            {
                DockStyle = style,
                DockBackground = DockBackgroundKind.Solid,
                DockShadow = false,
                DockIconSize = UserSettings.DefaultDockIconSize,
                DockHorizontalPosition = UserSettings.DefaultDockHorizontalPosition,
                DockBottomOffset = UserSettings.DefaultDockBottomOffset
            });
            var viewbox = new Viewbox
            {
                MaxHeight = 190,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                Child = preview
            };
            var root = new Border
            {
                Width = 640,
                Height = 190,
                Padding = new Thickness(8),
                Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14)),
                Child = viewbox
            };
            var layout = DockPreviewLayout.Calculate(preview.IconSize, preview.HorizontalPosition,
                style == DockStyle.Connected ? 0 : preview.BottomOffset);
            var tray = layout.Tray;
            var traySize = new Size(tray.Width, tray.Height);
            var trayBrush = (SolidColorBrush)DockAppearance.ResolveBackground(
                DockBackgroundSpec.From(new UserSettings { DockBackground = DockBackgroundKind.Solid }));
            var trayColor = trayBrush.Color;

            var bitmap = RenderDetachedPreview(root, 640, 190);
            Check(NearSize(preview.TrayVisualForTesting.RenderSize, traySize)
                && NearSize(preview.TrayVisibilityHostForTesting.RenderSize, traySize)
                && NearRect(preview.TrayHostArrangedRectForTesting, tray),
                $"{style} Viewbox preview must lay out the tray visual at its local tray size and actual slot.");
            AssertTrayPixels(bitmap, preview.TransformToAncestor(root), layout, trayColor, $"{style} rest");

            // Visibility preview using the sheen/blur/ambient AuroraFormation style:
            // play through natural completion, run a layout/render cycle, then re-check.
            Check(preview.PlayVisibilityPreview(new DockVisibilityAnimationSpec
                {
                    AppearanceKind = DockVisibilityAnimationKind.AuroraFormation,
                    RespectReducedMotion = false,
                    SpeedPercent = 100,
                    IntensityPercent = 100
                }, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played,
                $"{style} Viewbox preview must start an Aurora Formation visibility preview before the pixel check.");
            preview.AdvanceVisibilityPreviewForTesting(TimeSpan.FromSeconds(2));
            Check(!preview.IsVisibilityPreviewActive && preview.AreVisibilitySceneLayersRestoredForTesting
                && NearSize(preview.TrayVisualForTesting.RenderSize, traySize)
                && NearRect(preview.TrayLocalArrangedRectForTesting, new Rect(0, 0, traySize.Width, traySize.Height)),
                $"{style} Aurora visibility completion must restore tray geometry and layers.");
            bitmap = RenderDetachedPreview(root, 640, 190);
            AssertTrayPixels(bitmap, preview.TransformToAncestor(root), layout, trayColor, $"{style} after visibility");

            // Launch/Aurora preview (Aurora Liquid Morph): complete the shared fade,
            // run a layout/render cycle, then re-check.
            var previousLiquid = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            try
            {
                Check(preview.PlayLaunchAnimationPreview(new DockLaunchAnimationSpec
                    {
                        Kind = DockLaunchAnimationKind.AuroraLiquidMorph,
                        ColorHex = "#112233"
                    }),
                    $"{style} Viewbox preview must start an Aurora launch preview before the pixel check.");
                Check(preview.CompleteLaunchAnimationPreviewForTesting(),
                    $"{style} launch preview completion must begin its shared fade.");
                preview.AuroraSceneForTesting.ForceFinishFadeForTesting();
                preview.CancelLaunchAnimationPreview();
            }
            finally
            {
                DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousLiquid;
            }
            Check(!preview.IsLaunchAnimationActive && preview.ActiveAmbientLayerCount == 0
                && preview.IsPreviewSceneRestored && preview.AreVisibilitySceneLayersRestoredForTesting
                && NearSize(preview.TrayVisualForTesting.RenderSize, traySize)
                && NearRect(preview.TrayLocalArrangedRectForTesting, new Rect(0, 0, traySize.Width, traySize.Height)),
                $"{style} launch preview completion must restore tray geometry and layers.");
            bitmap = RenderDetachedPreview(root, 640, 190);
            AssertTrayPixels(bitmap, preview.TransformToAncestor(root), layout, trayColor, $"{style} after launch");
        }
    }

    private static void LiquidDockSettingsPreviewContracts()
    {
        var preview = new DockSettingsPreview();
        preview.ReducedMotionOverrideForTesting = false;
        preview.HighContrastOverrideForTesting = false;
        preview.LiquidPreviewEnabled = true;

        Check(preview.IsLiquidSurfaceVisibleForTesting
            && preview.PreviewSceneForTesting.Visibility == Visibility.Collapsed
            && preview.AnchorMode == DockAnchorMode.EdgeConnected,
            "Enabling Liquid preview must show the liquid surface with default Edge-Connected anchor.");

        var initialSnap = preview.CurrentLiquidRenderSnapshotForTesting
            ?? throw new InvalidOperationException("Liquid preview must publish an initial render snapshot.");
        Check(initialSnap.Contour.TopContour.Count == 128
            && initialSnap.Contour.BottomContour.Count == 40
            && initialSnap.Items.Count == DockSettingsPreview.LiquidPreviewItemCount
            && Math.Abs(initialSnap.EdgeMix - 1.0) < 0.001
            && Math.Abs(initialSnap.Contour.BottomY - initialSnap.Contour.StageHeight) < 0.001
            && initialSnap.Items.All(item => Math.Abs(item.BleedImageScale - 1.0) < 0.0001),
            "Initial liquid snapshot must carry 128/40 contours, flush edge bottom, and non-double-scaled bleed images.");

        var originalArtworks = initialSnap.Items.Select(item => item.Artwork).ToArray();
        Check(originalArtworks.All(art => art is not null),
            "Liquid Settings preview must supply borrowed placeholder artwork for all items.");

        // Smooth morph to Floating without instant snap.
        preview.SetLiquidAnchor(DockAnchorMode.Floating);
        var midRunning = false;
        var sawIntermediateEdge = false;
        for (var step = 0; step < 12; step++)
        {
            midRunning = preview.AdvanceLiquidPreviewForTesting(TimeSpan.FromMilliseconds(16));
            var mid = preview.CurrentLiquidRenderSnapshotForTesting!;
            if (mid.EdgeMix is > 0.05 and < 0.95) sawIntermediateEdge = true;
        }
        Check(midRunning && sawIntermediateEdge,
            "Switching Anchor must smoothly morph through intermediate frames.");

        // Advance to settled Floating endpoint and verify 26 DIP gap (default non-responsive preview metrics).
        for (var step = 0; step < 240; step++)
        {
            if (!preview.AdvanceLiquidPreviewForTesting(TimeSpan.FromMilliseconds(16)))
                break;
        }
        var settled = preview.CurrentLiquidRenderSnapshotForTesting!;
        Check(!preview.IsLiquidRenderingAttachedForTesting
            && Math.Abs(settled.EdgeMix - 0.0) < 0.01
            && Math.Abs((settled.Contour.StageHeight - settled.Contour.BottomY) - 26.0) < 0.05
            && settled.Items.Zip(originalArtworks, (item, art) => ReferenceEquals(item.Artwork, art)).All(same => same),
            "Settled Floating preview must detach rendering, show the 26 DIP gap, and reuse artwork instances.");

        // Hover wave preview raises top and lowers bottom symmetrically in Floating Liquid Bleed.
        var restMinTop = settled.Contour.TopContour.Min(p => p.Y);
        var restMaxBottom = settled.Contour.BottomContour.Max(p => p.Y);
        preview.SetLiquidHoverPreview(true, DockSettingsPreview.LiquidDefaultHoverIndex);
        for (var step = 0; step < 60; step++)
            preview.AdvanceLiquidPreviewForTesting(TimeSpan.FromMilliseconds(16));
        var hovered = preview.CurrentLiquidRenderSnapshotForTesting!;
        var hoveredItem = hovered.Items[DockSettingsPreview.LiquidDefaultHoverIndex];
        Check(hoveredItem.HoverProgress > 0.5 && hoveredItem.TitleVisibility > 0.5 && hoveredItem.LocalWaveLift > 1.0
            && hovered.Contour.TopContour.Min(p => p.Y) < restMinTop - 1.0
            && hovered.Contour.BottomContour.Max(p => p.Y) > restMaxBottom + 1.0,
            "Floating Liquid Bleed hover preview must lift top, bulge bottom, and reveal the focused item's title.");
        preview.SetLiquidHoverPreview(false);

        // Reduced motion snaps immediately with zero active rendering subscription.
        preview.ReducedMotionOverrideForTesting = true;
        preview.SetLiquidAnchor(DockAnchorMode.EdgeConnected);
        var snapped = preview.CurrentLiquidRenderSnapshotForTesting!;
        Check(!preview.IsLiquidRenderingAttachedForTesting
            && Math.Abs(snapped.EdgeMix - 1.0) < 0.001
            && snapped.ReducedMotion,
            "Reduced motion must snap liquid anchor immediately with no rendering loop.");

        // High Contrast propagates cleanly to renderer snapshot.
        preview.HighContrastOverrideForTesting = true;
        var hcSnap = preview.CurrentLiquidRenderSnapshotForTesting!;
        Check(hcSnap.HighContrast && preview.LiquidRendererForTesting.HighContrastOverride == true,
            "High contrast override must propagate into LiquidDockRenderer.");

        // Single-loop coexistence with Visibility preview and Launch preview.
        preview.HighContrastOverrideForTesting = false;
        preview.ReducedMotionOverrideForTesting = false;
        preview.SetLiquidAnchor(DockAnchorMode.EdgeConnected);
        Check(preview.PlayVisibilityPreview(new DockVisibilityAnimationSpec
            {
                AppearanceKind = DockVisibilityAnimationKind.Glide,
                RespectReducedMotion = false
            }, DockVisibilityDirection.Appear).Outcome == DockVisibilityPreviewOutcome.Played
            && !preview.IsLiquidRenderingAttachedForTesting
            && !preview.IsLiquidSurfaceVisibleForTesting,
            "Playing a visibility preview must suspend the liquid loop and hide the liquid surface.");
        preview.CancelVisibilityAnimationPreview();
        Check(preview.IsLiquidSurfaceVisibleForTesting,
            "Cancelling a visibility preview must restore the liquid preview surface.");

        // Offscreen pixel sanity across both anchors and HC inside the Settings Viewbox.
        var viewbox = new Viewbox
        {
            MaxHeight = 190,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            Child = preview
        };
        var root = new Border { Width = 640, Height = 190, Padding = new Thickness(8), Child = viewbox };
        foreach (var (anchor, hc) in new[]
                 {
                     (DockAnchorMode.EdgeConnected, false),
                     (DockAnchorMode.Floating, false),
                     (DockAnchorMode.EdgeConnected, true)
                 })
        {
            preview.HighContrastOverrideForTesting = hc;
            preview.SetLiquidAnchor(anchor, snap: true);
            var bmp = RenderDetachedPreview(root, 640, 190);
            Check(bmp.PixelWidth == 640 && bmp.PixelHeight == 190,
                $"Offscreen liquid preview render failed for {anchor}/hc={hc}.");
        }
        preview.HandlePreviewUnloaded();
        Check(!preview.IsLiquidRenderingAttachedForTesting,
            "Unloading must detach the liquid rendering loop.");
    }

    private static async Task FluentSettingsContractsAsync(string root)
    {
        var session = new SettingsSession(new JsonSettingsStore(Path.Combine(root, "fluent-settings.json")), new FixtureStartup());
        await session.LoadAsync();
        await session.SaveAsync(new UserSettings { Layout = LayoutMode.Dock });
        await CheckDockEditorAsync(session, session.Current);

        var floatingSession = new SettingsSession(new JsonSettingsStore(Path.Combine(root, "fluent-dock-visible.json")), new FixtureStartup());
        await floatingSession.LoadAsync();
        await floatingSession.SaveAsync(new UserSettings
        {
            Layout = LayoutMode.Dock,
            DockAnchorMode = DockAnchorMode.Floating,
            DockWidthPercent = 75
        });
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = new SettingsWindow(floatingSession, [],
            [new("fixture-monitor", new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), true)],
            () => Task.CompletedTask);
        editor.Closed += (_, _) => closed.TrySetResult();
        try
        {
            Check(((StackPanel)editor.FindName("DockCornerRadiusOptions")).Visibility == Visibility.Visible,
                "Floating corner radius options must start visible when saved anchor is Floating.");
            Check(((StackPanel)editor.FindName("DockHorizontalPositionOptions")).Visibility == Visibility.Visible,
                "Dock horizontal position options must start visible when saved width is below 100%.");
            Check(!((Button)editor.FindName("Save")).IsEnabled,
                "Save must start disabled for a clean Floating narrow-width Dock draft.");
        }
        finally { editor.Close(); await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
    }

    private static RenderTargetBitmap RenderDetachedPreview(FrameworkElement root, int width, int height)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        return bitmap;
    }

    private static Color ReadDetachedPixel(RenderTargetBitmap bitmap, GeneralTransform transform, Point previewPoint)
    {
        var point = transform.Transform(previewPoint);
        var x = (int)Math.Round(point.X);
        var y = (int)Math.Round(point.Y);
        if (x < 0 || y < 0 || x >= bitmap.PixelWidth || y >= bitmap.PixelHeight) return Colors.Transparent;
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    private static bool NearColor(Color left, Color right, int tolerance) =>
        Math.Abs(left.A - right.A) <= tolerance
        && Math.Abs(left.R - right.R) <= tolerance
        && Math.Abs(left.G - right.G) <= tolerance
        && Math.Abs(left.B - right.B) <= tolerance;

    private static void AssertTrayPixels(RenderTargetBitmap bitmap, GeneralTransform transform,
        DockPreviewResult layout, Color trayColor, string label)
    {
        var tray = layout.Tray;
        var expected = new[]
        {
            new Point(tray.Left + 40, tray.Bottom - 4),
            new Point(tray.Left + tray.Width / 2, tray.Bottom - 4),
            new Point(tray.Right - 40, tray.Bottom - 4)
        };
        var forbidden = new[]
        {
            new Point(tray.Right + 20, tray.Bottom - 10),
            new Point(DockPreviewLayout.ViewportWidth - 16, tray.Top + 12),
            new Point(tray.Left - 20, tray.Bottom - 10),
            new Point(tray.Left + tray.Width / 2, tray.Top - 10)
        };
        foreach (var point in expected)
        {
            var pixel = ReadDetachedPixel(bitmap, transform, point);
            Check(NearColor(pixel, trayColor, 10),
                $"{label}: expected opaque tray pixels at preview {point}, got {pixel}.");
        }
        foreach (var point in forbidden)
        {
            var pixel = ReadDetachedPixel(bitmap, transform, point);
            Check(!NearColor(pixel, trayColor, 18),
                $"{label}: found misplaced tray pixels at forbidden preview {point}: {pixel}.");
        }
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
        // NormalizeHexColor normalizes color text to #RRGGBB (dropping alpha);
        // the Settings window preserves untouched externally stored #AARRGGBB
        // and normalizes edited fields via the same helper.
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
            DockAnchorMode = DockAnchorMode.Floating,
            DockShadow = true,
            DockShadowOpacity = 0.35,
            DockLaunchAnimation = DockLaunchAnimationKind.Ripple,
            DockLaunchAnimationSpeed = 1.25,
            DockLaunchAnimationIntensity = 1.1,
            DockLaunchAnimationColor = "#224466",
            DockAuroraColorMode = DockAuroraColorMode.GameIconColors,
            DockAuroraBrightness = 1.15,
            DockAuroraGlowHeight = 92,
            DockAuroraColorMovement = DockAuroraColorMovement.Breathing,
            DockAuroraCustomColor1 = "#102030",
            DockAuroraCustomColor2 = "#405060",
            DockAuroraCustomColor3 = "#708090",
            DockAuroraMorphIntensity = 1.25
        };
        await session.SaveAsync(original, updateStartup: false);
        var reloaded = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        Check(reloaded.DockIconSize == 48 && reloaded.DockHorizontalPosition == 0.25
            && reloaded.DockBottomOffset == 90 && reloaded.DockBackground == DockBackgroundKind.CustomAcrylic
            && reloaded.DockBackgroundCustomColor == "#203040" && Math.Abs(reloaded.DockBackgroundCustomOpacity - 0.66) < 0.0001
            && reloaded.DockBackgroundCustomTintColor == "#A0B0C0" && Math.Abs(reloaded.DockBackgroundCustomTintOpacity - 0.44) < 0.0001
            && Math.Abs(reloaded.DockBackgroundCustomLuminosity - 0.37) < 0.0001
            && reloaded.DockAnchorMode == DockAnchorMode.Floating
            && reloaded.DockShadow && Math.Abs(reloaded.DockShadowOpacity - 0.35) < 0.0001
            && reloaded.DockLaunchAnimation == DockLaunchAnimationKind.Ripple
            && Math.Abs(reloaded.DockLaunchAnimationSpeed - 1.25) < 0.0001
            && Math.Abs(reloaded.DockLaunchAnimationIntensity - 1.1) < 0.0001
            && reloaded.DockLaunchAnimationColor == "#224466"
            && reloaded.DockAuroraColorMode == DockAuroraColorMode.GameIconColors
            && reloaded.DockAuroraColorMovement == DockAuroraColorMovement.Breathing
            && Math.Abs(reloaded.DockAuroraBrightness - 1.15) < 0.0001
            && Math.Abs(reloaded.DockAuroraGlowHeight - 92) < 0.0001
            && Math.Abs(reloaded.DockAuroraMorphIntensity - 1.25) < 0.0001
            && reloaded.DockAuroraCustomColor1 == "#102030"
            && reloaded.DockAuroraCustomColor2 == "#405060"
            && reloaded.DockAuroraCustomColor3 == "#708090",
            "Restart lost independent Dock/Aurora preferences.");
        Check(reloaded.HorizontalPosition == 0.3 && reloaded.BottomOffset == 40
            && reloaded.BubbleHorizontalPosition == 0.2 && reloaded.BubbleVerticalPosition == 0.8,
            "Dock preferences disturbed Shelf or Bubble placement.");

        session.BeginPreview();
        var draft = session.Current with
        {
            DockStyle = DockStyle.Connected, DockIconSize = 64, DockHorizontalPosition = 1, DockBottomOffset = 200,
            DockAnchorMode = DockAnchorMode.Floating,
            DockBackground = DockBackgroundKind.MicaAlt, DockBackgroundCustomColor = "#334455",
            DockBackgroundCustomOpacity = 0.55, DockBackgroundCustomTintColor = "#667788",
            DockBackgroundCustomTintOpacity = 0.81, DockBackgroundCustomLuminosity = 0.25,
            DockShadow = false, DockShadowOpacity = 0.8,
            DockLaunchAnimation = DockLaunchAnimationKind.AuroraDissolve, DockLaunchAnimationSpeed = 0.75,
            DockLaunchAnimationIntensity = 1.4, DockLaunchAnimationColor = "#778899",
            DockAuroraColorMode = DockAuroraColorMode.CustomColors,
            DockAuroraBrightness = 0.8, DockAuroraGlowHeight = 120,
            DockAuroraColorMovement = DockAuroraColorMovement.Flowing,
            DockAuroraCustomColor1 = "#112233", DockAuroraCustomColor2 = "#445566", DockAuroraCustomColor3 = "#778899",
            DockAuroraMorphIntensity = 0.9
        };
        session.Preview(draft);
        Check(session.Current.DockIconSize == 64 && session.Current.DockHorizontalPosition == 1
            && session.Current.DockStyle == DockStyle.Connected
            && session.Current.DockBottomOffset == 200 && session.Current.DockBackground == DockBackgroundKind.MicaAlt
            && session.Current.DockBackgroundCustomColor == "#334455" && Math.Abs(session.Current.DockBackgroundCustomOpacity - 0.55) < 0.0001
            && session.Current.DockBackgroundCustomTintColor == "#667788" && Math.Abs(session.Current.DockBackgroundCustomTintOpacity - 0.81) < 0.0001
            && Math.Abs(session.Current.DockBackgroundCustomLuminosity - 0.25) < 0.0001
            && session.Current.DockAnchorMode == DockAnchorMode.Floating
            && !session.Current.DockShadow && Math.Abs(session.Current.DockShadowOpacity - 0.8) < 0.0001
            && session.Current.DockLaunchAnimation == DockLaunchAnimationKind.AuroraDissolve
            && Math.Abs(session.Current.DockLaunchAnimationSpeed - 0.75) < 0.0001
            && Math.Abs(session.Current.DockLaunchAnimationIntensity - 1.4) < 0.0001
            && session.Current.DockLaunchAnimationColor == "#778899"
            && session.Current.DockAuroraColorMode == DockAuroraColorMode.CustomColors
            && session.Current.DockAuroraColorMovement == DockAuroraColorMovement.Flowing
            && Math.Abs(session.Current.DockAuroraBrightness - 0.8) < 0.0001
            && Math.Abs(session.Current.DockAuroraGlowHeight - 120) < 0.0001
            && Math.Abs(session.Current.DockAuroraMorphIntensity - 0.9) < 0.0001
            && session.Current.DockAuroraCustomColor1 == "#112233"
            && session.Current.DockAuroraCustomColor2 == "#445566"
            && session.Current.DockAuroraCustomColor3 == "#778899"
            && session.Current.HorizontalPosition == 0.3 && session.Current.BottomOffset == 40
            && session.Current.BubbleHorizontalPosition == 0.2 && session.Current.BubbleVerticalPosition == 0.8,
            "A Dock draft changed Shelf or Bubble placement or lost Aurora fields.");
        Check((await new JsonSettingsStore(path).LoadAsync()).Settings.DockIconSize == 48
            && (await new JsonSettingsStore(path).LoadAsync()).Settings.DockLaunchAnimationColor == "#224466",
            "Apply leaked Dock preferences to the settings file.");
        session.RollbackPreview();
        Check(!session.IsPreviewing && session.Current.DockIconSize == 48
            && session.Current.DockHorizontalPosition == 0.25 && session.Current.DockBottomOffset == 90
            && session.Current.DockBackground == DockBackgroundKind.CustomAcrylic
            && session.Current.DockBackgroundCustomColor == "#203040" && session.Current.DockBackgroundCustomTintColor == "#A0B0C0"
            && Math.Abs(session.Current.DockBackgroundCustomLuminosity - 0.37) < 0.0001
            && session.Current.DockAnchorMode == DockAnchorMode.Floating
            && session.Current.DockShadow
            && Math.Abs(session.Current.DockShadowOpacity - 0.35) < 0.0001
            && session.Current.DockLaunchAnimation == DockLaunchAnimationKind.Ripple
            && Math.Abs(session.Current.DockLaunchAnimationSpeed - 1.25) < 0.0001
            && Math.Abs(session.Current.DockLaunchAnimationIntensity - 1.1) < 0.0001
            && session.Current.DockLaunchAnimationColor == "#224466"
            && session.Current.DockAuroraColorMode == DockAuroraColorMode.GameIconColors
            && Math.Abs(session.Current.DockAuroraBrightness - 1.15) < 0.0001
            && Math.Abs(session.Current.DockAuroraGlowHeight - 92) < 0.0001
            && session.Current.DockAuroraColorMovement == DockAuroraColorMovement.Breathing
            && Math.Abs(session.Current.DockAuroraMorphIntensity - 1.25) < 0.0001
            && session.Current.DockAuroraCustomColor1 == "#102030",
            "Cancel lost the saved Dock preferences.");

        await CheckDockEditorAsync(session, original);
        var afterEditor = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        Check(afterEditor.DockIconSize == original.DockIconSize
            && afterEditor.DockHorizontalPosition == original.DockHorizontalPosition
            && afterEditor.DockBottomOffset == original.DockBottomOffset
            && afterEditor.DockBackground == original.DockBackground
            && afterEditor.DockAnchorMode == original.DockAnchorMode
            && afterEditor.DockBackgroundCustomColor == original.DockBackgroundCustomColor
            && Math.Abs(afterEditor.DockBackgroundCustomOpacity - original.DockBackgroundCustomOpacity) < 0.0001
            && afterEditor.DockBackgroundCustomTintColor == original.DockBackgroundCustomTintColor
            && Math.Abs(afterEditor.DockBackgroundCustomTintOpacity - original.DockBackgroundCustomTintOpacity) < 0.0001
            && Math.Abs(afterEditor.DockBackgroundCustomLuminosity - original.DockBackgroundCustomLuminosity) < 0.0001
            && afterEditor.DockShadow == original.DockShadow
            && Math.Abs(afterEditor.DockShadowOpacity - original.DockShadowOpacity) < 0.0001
            && afterEditor.DockLaunchAnimation == original.DockLaunchAnimation
            && Math.Abs(afterEditor.DockLaunchAnimationSpeed - original.DockLaunchAnimationSpeed) < 0.0001
            && Math.Abs(afterEditor.DockLaunchAnimationIntensity - original.DockLaunchAnimationIntensity) < 0.0001
            && afterEditor.DockLaunchAnimationColor == original.DockLaunchAnimationColor
            && afterEditor.DockAuroraColorMode == original.DockAuroraColorMode
            && Math.Abs(afterEditor.DockAuroraBrightness - original.DockAuroraBrightness) < 0.0001
            && Math.Abs(afterEditor.DockAuroraGlowHeight - original.DockAuroraGlowHeight) < 0.0001
            && afterEditor.DockAuroraColorMovement == original.DockAuroraColorMovement
            && afterEditor.DockAuroraCustomColor1 == original.DockAuroraCustomColor1
            && Math.Abs(afterEditor.DockAuroraMorphIntensity - original.DockAuroraMorphIntensity) < 0.0001
            && afterEditor.HorizontalPosition == original.HorizontalPosition
            && afterEditor.BottomOffset == original.BottomOffset,
            "The Dock editor's Apply and close changed persisted preferences.");

        session.BeginPreview();
        var savedDraft = original with
        {
            DockIconSize = 56, DockHorizontalPosition = 0.75, DockBottomOffset = 24,
            DockAnchorMode = DockAnchorMode.Floating,
            DockBackground = DockBackgroundKind.Transparent, DockBackgroundCustomColor = "#445566",
            DockBackgroundCustomOpacity = 0.55, DockBackgroundCustomTintColor = "#778899",
            DockBackgroundCustomTintOpacity = 0.33, DockBackgroundCustomLuminosity = 0.9,
            DockShadow = true, DockShadowOpacity = 0.65,
            DockLaunchAnimation = DockLaunchAnimationKind.AuroraDissolve, DockLaunchAnimationSpeed = 1.8,
            DockLaunchAnimationIntensity = 0.6, DockLaunchAnimationColor = "#AABBCC",
            DockAuroraColorMode = DockAuroraColorMode.CustomColors,
            DockAuroraBrightness = 1.35, DockAuroraGlowHeight = 108,
            DockAuroraColorMovement = DockAuroraColorMovement.Static,
            DockAuroraCustomColor1 = "#123456", DockAuroraCustomColor2 = "#234567", DockAuroraCustomColor3 = "#345678",
            DockAuroraMorphIntensity = 1.4
        };
        session.Preview(savedDraft);
        await session.SavePreviewAsync(savedDraft, updateStartup: false);
        var saved = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        Check(saved.DockIconSize == 56 && saved.DockHorizontalPosition == 0.75 && saved.DockBottomOffset == 24
            && saved.DockAnchorMode == DockAnchorMode.Floating
            && saved.DockBackground == DockBackgroundKind.Transparent && saved.DockBackgroundCustomColor == "#445566"
            && Math.Abs(saved.DockBackgroundCustomOpacity - 0.55) < 0.0001 && saved.DockBackgroundCustomTintColor == "#778899"
            && Math.Abs(saved.DockBackgroundCustomTintOpacity - 0.33) < 0.0001 && Math.Abs(saved.DockBackgroundCustomLuminosity - 0.9) < 0.0001
            && saved.DockShadow && Math.Abs(saved.DockShadowOpacity - 0.65) < 0.0001
            && saved.DockLaunchAnimation == DockLaunchAnimationKind.AuroraDissolve
            && Math.Abs(saved.DockLaunchAnimationSpeed - 1.8) < 0.0001
            && Math.Abs(saved.DockLaunchAnimationIntensity - 0.6) < 0.0001
            && saved.DockLaunchAnimationColor == "#AABBCC"
            && saved.DockAuroraColorMode == DockAuroraColorMode.CustomColors
            && saved.DockAuroraColorMovement == DockAuroraColorMovement.Static
            && Math.Abs(saved.DockAuroraBrightness - 1.35) < 0.0001
            && Math.Abs(saved.DockAuroraGlowHeight - 108) < 0.0001
            && Math.Abs(saved.DockAuroraMorphIntensity - 1.4) < 0.0001
            && saved.DockAuroraCustomColor1 == "#123456"
            && saved.DockAuroraCustomColor2 == "#234567"
            && saved.DockAuroraCustomColor3 == "#345678"
            && saved.Layout == LayoutMode.Dock && saved.HorizontalPosition == 0.3 && saved.BottomOffset == 40,
            "Save and restart lost the Dock layout/preferences or changed Shelf placement.");
        Check(startup.Writes == 0, "Dock preferences changed Windows startup.");
        await CheckDockColorAlphaPreservationAsync(root);
    }

    private static async Task CheckDockColorAlphaPreservationAsync(string root)
    {
        var path = Path.Combine(root, "dock-alpha.json");
        var startup = new FixtureStartup();
        var session = new SettingsSession(new JsonSettingsStore(path), startup);
        await session.LoadAsync();
        var saved = session.Current with
        {
            Layout = LayoutMode.Dock,
            DockBackground = DockBackgroundKind.CustomColor,
            DockBackgroundCustomColor = "#80203040",
            DockBackgroundCustomOpacity = 0.61,
            DockBackgroundCustomTintColor = "#40A0B0C0",
            DockBackgroundCustomTintOpacity = 0.42,
            DockBackgroundCustomLuminosity = 0.37,
            DockLaunchAnimation = DockLaunchAnimationKind.Ripple,
            DockLaunchAnimationColor = "#80224466",
            DockAuroraColorMode = DockAuroraColorMode.CustomColors,
            DockAuroraCustomColor1 = "#80102030",
            DockAuroraCustomColor2 = "#40405060",
            DockAuroraCustomColor3 = "#C0708090"
        };
        await session.SaveAsync(saved, updateStartup: false);
        var reloaded = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        Check(reloaded.DockBackgroundCustomColor == "#80203040"
            && reloaded.DockBackgroundCustomTintColor == "#40A0B0C0"
            && reloaded.DockLaunchAnimationColor == "#80224466"
            && reloaded.DockAuroraCustomColor1 == "#80102030"
            && reloaded.DockAuroraCustomColor2 == "#40405060"
            && reloaded.DockAuroraCustomColor3 == "#C0708090",
            "External #AARRGGBB Dock colors were not preserved by storage.");

        var applications = 0;
        var editor = new SettingsWindow(session, [],
            [new("fixture-monitor", new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), true)],
            () => { applications++; return Task.CompletedTask; });
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.Closed += (_, _) => closed.TrySetResult();
        try
        {
            var customColor = (TextBox)editor.FindName("DockBackgroundCustomColor");
            var tintColor = (TextBox)editor.FindName("DockBackgroundCustomTintColor");
            var launchColor = (TextBox)editor.FindName("DockLaunchAnimationColor");
            var auroraColor1 = (TextBox)editor.FindName("DockAuroraCustomColor1");
            var auroraColor2 = (TextBox)editor.FindName("DockAuroraCustomColor2");
            var auroraColor3 = (TextBox)editor.FindName("DockAuroraCustomColor3");
            Check(customColor.Text == saved.DockBackgroundCustomColor
                && tintColor.Text == saved.DockBackgroundCustomTintColor
                && launchColor.Text == saved.DockLaunchAnimationColor
                && auroraColor1.Text == saved.DockAuroraCustomColor1
                && auroraColor2.Text == saved.DockAuroraCustomColor2
                && auroraColor3.Text == saved.DockAuroraCustomColor3,
                "Untouched externally stored Dock colors must keep their alpha in the settings fields.");
            ((Slider)editor.FindName("DockHeightSlider")).Value = 364;
            ((Slider)editor.FindName("DockWidthSlider")).Value = 80;
            Check(editor.FindName("DockIconSizeSlider") is null, "The retired icon size control must be absent.");
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var untouched = session.Current;
            Check(applications == 1 && untouched.DockHeight == 364 && untouched.DockWidthPercent == 80
                && untouched.DockBackgroundCustomColor == saved.DockBackgroundCustomColor
                && untouched.DockBackgroundCustomTintColor == saved.DockBackgroundCustomTintColor
                && untouched.DockLaunchAnimationColor == saved.DockLaunchAnimationColor
                && untouched.DockAuroraCustomColor1 == saved.DockAuroraCustomColor1
                && untouched.DockAuroraCustomColor2 == saved.DockAuroraCustomColor2
                && untouched.DockAuroraCustomColor3 == saved.DockAuroraCustomColor3,
                "Ordinary Apply changed untouched externally stored Dock color alpha values.");
            customColor.Text = "#80AABBCC";
            launchColor.Text = "#40112233";
            auroraColor1.Text = "#30DDEEFF";
            ((Slider)editor.FindName("DockBottomOffsetSlider")).Value = 21;
            ((Slider)editor.FindName("DockBottomSpaceSlider")).Value = 56;
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var edited = session.Current;
            Check(applications == 2 && edited.DockHeight == 364 && edited.DockWidthPercent == 80 && edited.DockBottomOffset == 21
                && saved.DockBottomSpace == 0 && edited.DockBottomSpace == 56
                && edited.DockBackgroundCustomColor == "#AABBCC"
                && edited.DockLaunchAnimationColor == "#112233"
                && edited.DockAuroraCustomColor1 == "#DDEEFF"
                && edited.DockBackgroundCustomTintColor == saved.DockBackgroundCustomTintColor
                && edited.DockAuroraCustomColor2 == saved.DockAuroraCustomColor2
                && edited.DockAuroraCustomColor3 == saved.DockAuroraCustomColor3,
                "Edited Dock colors must normalize to #RRGGBB while untouched fields keep external alpha.");
            Check((await new JsonSettingsStore(path).LoadAsync()).Settings.DockBackgroundCustomColor == "#80203040",
                "Apply wrote preview Dock colors to the settings file.");
        }
        finally
        {
            editor.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Check(applications == 3 && !session.IsPreviewing
            && session.Current.DockBackgroundCustomColor == saved.DockBackgroundCustomColor
            && session.Current.DockIconSize == saved.DockIconSize,
            "Closing the Dock color fixture did not restore the externally stored alpha settings.");
        Check(startup.Writes == 0, "Dock color preservation checks changed Windows startup.");
    }

    private static async Task CheckDockEditorAsync(SettingsSession session, UserSettings saved)
    {
        var runtimePreviews = 0;
        UserSettings? animationDraft = null;
        UserSettings? idleDraft = null;
        (UserSettings Draft, bool Play)? hoverDraft = null;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = new SettingsWindow(session, [],
            [new("fixture-monitor", new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), true)],
            () => { runtimePreviews++; return Task.CompletedTask; },
            previewAnimation: (draft, direction) => { animationDraft = draft; return "Live preview fixture"; },
            previewIdleAnimation: draft => { idleDraft = draft; return "Idle preview fixture"; },
            previewHoverAnimation: (draft, play) => { hoverDraft = (draft, play); return "Hover preview fixture"; });
        editor.Closed += (_, _) => closed.TrySetResult();
        try
        {
            Check(WindowTitleBarChrome.IsAttached(editor),
                "Settings window must attach title bar chrome.");
            Check(editor.FindName("DockPreview") is null && editor.FindName("ShelfPreview") is null
                && editor.FindName("DockLaunchAnimationReplay") is null
                && editor.FindName("DockAppearancePreviewButton") is null
                && editor.FindName("DockLiquidHoverPreview") is null,
                "Settings must not contain embedded illustrations or illustration replay controls.");
            foreach (var name in new[] { "PreviewLaunchAnimation", "PreviewAppearanceAnimation", "PreviewDisappearanceAnimation", "PreviewHoverAnimationButton" })
                Check(editor.FindName(name) is Button { ToolTip: "Preview animation" } button
                    && AutomationProperties.GetName(button).StartsWith("Preview ", StringComparison.Ordinal),
                    "Each animation selector must expose an explicit Preview animation button.");
            Check(editor.WindowStartupLocation == WindowStartupLocation.CenterScreen,
                "Settings window must open centered on screen rather than over the bottom-aligned owner.");
            Check(editor.Content is Grid { Margin: var margin } && margin == new Thickness(8),
                "Settings content and footer must retain a compact 8-DIP outer inset.");
            Check(editor.FindName("DockCoverModeCircles") is null
                && editor.FindName("DockCoverModeLiquidBleed") is null,
                "Removed Circles/Covers radio buttons must not exist in Dock settings.");
            var anchor = (RadioButton)editor.FindName("DockAnchorModeFloating");
            var edgeAnchor = (RadioButton)editor.FindName("DockAnchorModeEdgeConnected");
            var cornerRadiusOptions = (StackPanel)editor.FindName("DockCornerRadiusOptions");
            var cornerRadiusSlider = (Slider)editor.FindName("DockCornerRadiusSlider");
            var widthSlider = (Slider)editor.FindName("DockWidthSlider");
            var horizontalOptions = (StackPanel)editor.FindName("DockHorizontalPositionOptions");
            var horizontalSlider = (Slider)editor.FindName("DockHorizontalPositionSlider");
            Check(anchor.ReadLocalValue(FrameworkElement.StyleProperty) == DependencyProperty.UnsetValue,
                "Dock selectors must inherit the Fluent RadioButton style.");
            Check(cornerRadiusOptions.Visibility == (saved.DockAnchorMode == DockAnchorMode.Floating ? Visibility.Visible : Visibility.Collapsed),
                "Floating corner radius visibility must match the saved anchor mode.");
            Check(horizontalOptions.Visibility == (saved.DockWidthPercent < 100 - 1e-6 ? Visibility.Visible : Visibility.Collapsed),
                "Dock horizontal position visibility must match whether saved width is below 100%.");

            anchor.IsChecked = true;
            Check(cornerRadiusOptions.Visibility == Visibility.Visible,
                "Floating anchor must show Floating corner radius options.");
            cornerRadiusSlider.Value = 36;
            edgeAnchor.IsChecked = true;
            Check(cornerRadiusOptions.Visibility == Visibility.Collapsed,
                "Edge-Connected anchor must hide Floating corner radius options.");
            anchor.IsChecked = true;
            Check(cornerRadiusOptions.Visibility == Visibility.Visible && Math.Abs(cornerRadiusSlider.Value - 36) < 1e-6,
                "Switching back to Floating must show Floating corner radius and preserve its value.");

            var widthReset = (Button)editor.FindName("ResetDockWidthSlider");
            widthSlider.Value = 100;
            Check(widthReset.Visibility == Visibility.Hidden, "A Dock slider at its default must not offer a reset.");
            widthSlider.Value = 80;
            Check(widthReset.Visibility == Visibility.Visible, "A changed Dock slider must offer its reset.");
            Check(horizontalOptions.Visibility == Visibility.Visible,
                "Dock width below 100% must show horizontal position options.");
            horizontalSlider.Value = 0.25;
            widthSlider.Value = 100;
            Check(horizontalOptions.Visibility == Visibility.Collapsed,
                "Dock width at 100% must hide horizontal position options.");
            widthSlider.Value = 75;
            Check(horizontalOptions.Visibility == Visibility.Visible && Math.Abs(horizontalSlider.Value - 0.25) < 1e-6,
                "Lowering Dock width below 100% must show horizontal position and preserve its value.");

            var spaceSlider = (Slider)editor.FindName("DockBottomSpaceSlider");
            spaceSlider.Value = 40;
            ((Button)editor.FindName("ResetDockPlacementOptions")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(spaceSlider.Value == 0, "Resetting position and size must remove the space below the Dock.");
            Check(Math.Abs(widthSlider.Value - 100) < 1e-6 && horizontalOptions.Visibility == Visibility.Collapsed,
                "Resetting position and size must restore 100% width and hide horizontal position options.");
            Check(widthReset.Visibility == Visibility.Hidden, "Resetting the section must also hide its slider resets.");
            Check(edgeAnchor.IsChecked == true && cornerRadiusOptions.Visibility == Visibility.Collapsed,
                "Resetting position and size must restore Edge-Connected and hide Floating corner radius options.");

            cornerRadiusSlider.Value = saved.DockCornerRadius;
            widthSlider.Value = saved.DockWidthPercent;
            horizontalSlider.Value = saved.DockHorizontalPosition;
            anchor.IsChecked = true;
            var regularSelector = (ComboBox)editor.FindName("DockStyleSelector");
            regularSelector.ApplyTemplate();
            foreach (var name in new[] { "DockLaunchAnimationSelector", "DockAppearanceAnimationSelector",
                "DockDisappearanceAnimationSelector", "DockIdleAnimationSelector", "DockHoverAnimationSelector" })
            {
                var selector = (ComboBox)editor.FindName(name);
                selector.ApplyTemplate();
                Check(selector.Template is { } template && ReferenceEquals(template, regularSelector.Template)
                    && template.FindName("PART_Popup", selector) is Popup { Child: not null },
                    $"{name} must use the same Fluent dropdown template as the other Settings selectors.");
            }
            var launch = (GameShelf.App.Controls.AnimationSelectorComboBox)editor.FindName("DockLaunchAnimationSelector");
            var launchTags = launch.Items.OfType<ComboBoxItem>().Select(item => item.Tag as string).ToArray();
            var expectedLaunchTags = DockLaunchAnimationCatalog.All.Select(m => m.Kind.ToString()).ToArray();
            Check(launchTags.Length == 8 && launchTags.SequenceEqual(expectedLaunchTags),
                "Launch animation selector must expose the 8 curated Liquid-native options in catalog order.");
            foreach (var kind in Enum.GetValues<DockLaunchAnimationKind>())
            {
                Check(DockLaunchAnimationSettingsHelper.TrySelectByTag(launch, kind)
                    && DockLaunchAnimationSettingsHelper.SelectedKind(launch, DockLaunchAnimationKind.None) == kind,
                    $"Launch animation selector must round-trip non-contiguous kind {kind}.");
            }
            DockLaunchAnimationSettingsHelper.TrySelectByTag(launch, DockLaunchAnimationKind.None);
            animationDraft = null;
            DockLaunchAnimationSettingsHelper.TrySelectByTag(launch, DockLaunchAnimationKind.Ripple);
            Check(animationDraft?.DockLaunchAnimation == DockLaunchAnimationKind.Ripple,
                "Selecting a launch animation must trigger an immediate live preview.");
            // Mouse-wheel scrolling on a closed selector must never change its selected item.
            var wheelArgs = new System.Windows.Input.MouseWheelEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, -120)
            {
                RoutedEvent = UIElement.PreviewMouseWheelEvent,
                Source = launch
            };
            launch.RaiseEvent(wheelArgs);
            Check(DockLaunchAnimationSettingsHelper.SelectedKind(launch, DockLaunchAnimationKind.None) == DockLaunchAnimationKind.Ripple
                && wheelArgs.Handled,
                "Mouse-wheel scrolling on AnimationSelectorComboBox must not change selection.");
            var idle = (GameShelf.App.Controls.AnimationSelectorComboBox)editor.FindName("DockIdleAnimationSelector");
            var idleItems = idle.Items.OfType<ComboBoxItem>().Select(item => item.Tag as string).ToArray();
            Check(idleItems.SequenceEqual(["None", "Liquid", "SurfaceSheen", "Ripples", "BreathingTide"]),
                "Idle animation selector must expose every idle option in order.");
            foreach (var kind in new[] { DockIdleAnimationKind.SurfaceSheen, DockIdleAnimationKind.Ripples, DockIdleAnimationKind.BreathingTide })
            {
                Check(DockIdleAnimationSettingsHelper.TrySelectByTag(idle, kind)
                    && idleDraft?.DockIdleAnimation == kind
                    && ((TextBlock)editor.FindName("DockIdleAnimationDescription")).Text == DockIdleAnimationSettingsHelper.DescriptionFor(kind),
                    $"Selecting {kind} must update its description and trigger immediate preview.");
            }
            DockIdleAnimationSettingsHelper.TrySelectByTag(idle, DockIdleAnimationKind.Liquid);
            Check(idleDraft?.DockIdleAnimation == DockIdleAnimationKind.Liquid
                && ((TextBlock)editor.FindName("DockIdleAnimationDescription")).Text.Contains("liquid", StringComparison.OrdinalIgnoreCase),
                "Selecting Liquid idle animation must update its description and trigger immediate preview.");
            ((Button)editor.FindName("ResetIdleAnimationOptions")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(DockIdleAnimationSettingsHelper.SelectedKind(idle, DockIdleAnimationKind.Liquid) == DockIdleAnimationKind.None,
                "Resetting idle animation must restore None.");
            DockIdleAnimationSettingsHelper.TrySelectByTag(idle, DockIdleAnimationKind.Liquid);
            Check(((StackPanel)editor.FindName("DockLaunchAnimationColorOptions")).Visibility == Visibility.Visible,
                "Launch effect options must still follow the selected animation without an illustration.");
            ((Button)editor.FindName("PreviewLaunchAnimation")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(animationDraft?.DockLaunchAnimation == DockLaunchAnimationKind.Ripple
                && animationDraft.DockAnchorMode == DockAnchorMode.Floating
                && session.Current == saved && runtimePreviews == 0,
                "Animation preview must forward the unsaved draft to the live Dock without saving or applying preferences.");
            var hover = (GameShelf.App.Controls.AnimationSelectorComboBox)editor.FindName("DockHoverAnimationSelector");
            var hoverSpeed = (Slider)editor.FindName("DockHoverAnimationSpeedSlider");
            var hoverIntensity = (Slider)editor.FindName("DockHoverAnimationIntensitySlider");
            Visibility HoverOption(string name) => ((StackPanel)editor.FindName($"DockHoverAnimation{name}Options")).Visibility;
            Check(hover.Items.OfType<ComboBoxItem>().Select(item => item.Tag as string)
                .SequenceEqual(["LiquidSwell", "Tidal", "Ripple", "Accordion", "Jelly", "SpotlightSweep", "None"])
                && DockHoverAnimationSettingsHelper.SelectedKind(hover, DockHoverAnimationKind.None) == DockHoverAnimationKind.LiquidSwell,
                "Hover animation selector must list every option in order and start on Liquid Swell.");
            foreach (var kind in Enum.GetValues<DockHoverAnimationKind>().Reverse())
            {
                hoverDraft = null;
                DockHoverAnimationSettingsHelper.TrySelectByTag(hover, kind);
                Check(hoverDraft is { Play: true } && hoverDraft.Value.Draft.DockHoverAnimation == kind
                    && ((TextBlock)editor.FindName("DockHoverAnimationDescription")).Text == DockHoverAnimationSettingsHelper.DescriptionFor(kind)
                    && HoverOption("Speed") == (kind == DockHoverAnimationKind.None ? Visibility.Collapsed : Visibility.Visible)
                    && HoverOption("Intensity") == (kind is DockHoverAnimationKind.None or DockHoverAnimationKind.Accordion ? Visibility.Collapsed : Visibility.Visible),
                    $"Selecting {kind} must play it and show only the sliders it uses.");
            }
            DockHoverAnimationSettingsHelper.TrySelectByTag(hover, DockHoverAnimationKind.Jelly);
            hoverSpeed.Value = 150;
            hoverIntensity.Value = 75;
            Check(hoverDraft is { Play: false, Draft: { DockHoverAnimationSpeedPercent: 150, DockHoverAnimationIntensityPercent: 75 } },
                "Hover sliders must apply to the running Dock without replaying the tour.");
            ((Button)editor.FindName("ResetHoverAnimationOptions")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(hoverDraft is { Play: false, Draft: { DockHoverAnimation: DockHoverAnimationKind.LiquidSwell, DockHoverAnimationSpeedPercent: 100, DockHoverAnimationIntensityPercent: 100 } },
                "Resetting hover animation must restore Liquid Swell at 100% and show it on the Dock.");
            DockHoverAnimationSettingsHelper.TrySelectByTag(hover, DockHoverAnimationKind.Jelly);
            hoverSpeed.Value = 150;
            ((Button)editor.FindName("PreviewHoverAnimationButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(hoverDraft is { Play: true, Draft.DockHoverAnimation: DockHoverAnimationKind.Jelly } && session.Current == saved && runtimePreviews == 0,
                "Hover preview must play the unsaved draft without saving it.");
            var titleFont = (GameShelf.App.Controls.AnimationSelectorComboBox)editor.FindName("TitleFontSelector");
            var fonts = titleFont.Items.OfType<GameTitleFontChoice>().ToArray();
            Check(titleFont.SelectedIndex == 0 && fonts[0].Name is null && fonts.Length > 1,
                "The title font selector must start on Default and list installed fonts.");
            titleFont.SelectedItem = fonts.Single(font => font.Name == "Courier New");
            var titleSize = (Slider)editor.FindName("TitleSizeSlider");
            titleSize.Value = 150;
            ((Button)editor.FindName("ResetTitleFontOptions")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(titleFont.SelectedIndex == 0 && titleSize.Value == 100, "Resetting game titles must restore the default font and size.");
            titleSize.Value = 150;
            titleFont.SelectedItem = fonts.Single(font => font.Name == "Courier New");
            var preview = (Button)editor.FindName("Apply");
            Check(Equals(preview.Content, "Preview"), "The runtime preview action must be labeled Preview.");
            preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(runtimePreviews == 1
                && session.Current.DockAnchorMode == DockAnchorMode.Floating
                && session.Current.DockLaunchAnimation == DockLaunchAnimationKind.Ripple
                && session.Current.DockIdleAnimation == DockIdleAnimationKind.Liquid
                && session.Current is { DockHoverAnimation: DockHoverAnimationKind.Jelly, DockHoverAnimationSpeedPercent: 150 }
                && session.Current is { TitleFontFamily: "Courier New", TitleSizePercent: 150 }
                && session.Current.DockStyle == saved.DockStyle
                && session.Current.DockBackground == saved.DockBackground
                && session.Current.DockBottomOffset == saved.DockBottomOffset,
                "Preview must update runtime preferences while preserving legacy settings.");
        }
        finally { editor.Close(); await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        Check(!WindowTitleBarChrome.IsAttached(editor),
            "Closing Settings must detach title bar chrome.");
        Check(session.Current == saved, "Closing Settings must restore the preferences from before Preview.");
    }

    private static async Task SaveKeepsSettingsOpenAsync(string root)
    {
        var path = Path.Combine(root, "save-stays-open.json");
        var session = new SettingsSession(new JsonSettingsStore(path), new FixtureStartup());
        await session.LoadAsync();
        var editor = new SettingsWindow(session, [], [], () => Task.CompletedTask);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.Closed += (_, _) => closed.TrySetResult();
        var save = (Button)editor.FindName("Save");
        var bottom = (Slider)editor.FindName("Bottom");
        try
        {
            Check(!save.IsEnabled, "Save must start disabled for an unchanged draft.");
            bottom.Value = 42;
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(save.IsEnabled, "A preference edit must enable Save.");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (var wait = 0; editor.IsSaving && wait < 500; wait++) await Task.Delay(10);
            Check(!editor.IsSaving && !closed.Task.IsCompleted && session.IsPreviewing && !save.IsEnabled,
                "Save must keep Settings open, establish a new preview baseline and disable Save.");
            Check((await new JsonSettingsStore(path).LoadAsync()).Settings.BottomOffset == 42,
                "Save must persist the changed preference.");
            bottom.Value = 60;
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(save.IsEnabled, "Editing after Save must re-enable it.");
            bottom.Value = 42;
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!save.IsEnabled, "Reverting to the saved value must disable Save again.");
            bottom.Value = 60;
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(session.Current.BottomOffset == 60, "A later Preview must remain available after Save.");
        }
        finally { editor.Close(); await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        Check(session.Current.BottomOffset == 42 && !session.IsPreviewing,
            "Close after further edits must restore the latest save, not the initial settings.");
    }

    private static async Task SmartAutoHideSettingsAsync(string root)
    {
        var path = Path.Combine(root, "smart-auto-hide-settings.json");
        var session = new SettingsSession(new JsonSettingsStore(path), new FixtureStartup());
        await session.LoadAsync();
        await session.SaveAsync(session.Current with { Layout = LayoutMode.Dock }, updateStartup: false);
        Check(!session.Current.DockSmartAutoHide && !(await new JsonSettingsStore(path).LoadAsync()).Settings.DockSmartAutoHide,
            "Smart Auto-Hide must default to off.");
        var previewCalls = 0;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = new SettingsWindow(session, [], [], () => Task.CompletedTask,
            previewAnimation: (_, _) => { previewCalls++; return "Preview"; });
        editor.Closed += (_, _) => closed.TrySetResult();
        var autoHide = (CheckBox)editor.FindName("DockSmartAutoHide");
        var save = (Button)editor.FindName("Save");
        var apply = (Button)editor.FindName("Apply");
        var sectionReset = (Button)editor.FindName("ResetVisibilityAnimationOptions");
        var dockReset = (Button)editor.FindName("ResetDockOptionsButton");
        try
        {
            Check(autoHide.IsChecked == false && !save.IsEnabled, "Smart Auto-Hide must load its default and leave Save disabled.");
            var beforeToggle = previewCalls;
            autoHide.IsChecked = true;
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(save.IsEnabled && previewCalls == beforeToggle, "Toggling Smart Auto-Hide must dirty the draft without starting an animation preview.");
            Check(!session.Current.DockSmartAutoHide, "A Smart Auto-Hide toggle must stay in the draft until Preview or Save.");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(session.Current.DockSmartAutoHide && session.IsPreviewing, "Preview must carry Smart Auto-Hide into the session.");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (var wait = 0; editor.IsSaving && wait < 500; wait++) await Task.Delay(10);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!editor.IsSaving && !closed.Task.IsCompleted && (await new JsonSettingsStore(path).LoadAsync()).Settings.DockSmartAutoHide,
                "Save must keep Settings open and persist Smart Auto-Hide.");
            var beforeSectionReset = previewCalls;
            sectionReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(autoHide.IsChecked == false && save.IsEnabled && previewCalls == beforeSectionReset,
                "The visibility animation section reset must clear Smart Auto-Hide in the draft without starting a preview.");
            autoHide.IsChecked = true;
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            dockReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(autoHide.IsChecked == false, "Reset all Dock options must clear Smart Auto-Hide in the draft.");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!session.Current.DockSmartAutoHide, "Preview must carry the reset default into the session.");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (var wait = 0; editor.IsSaving && wait < 500; wait++) await Task.Delay(10);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!(await new JsonSettingsStore(path).LoadAsync()).Settings.DockSmartAutoHide,
                "Save must persist the reset default as off.");
            autoHide.IsChecked = true;
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(session.Current.DockSmartAutoHide && session.IsPreviewing, "An unsaved Smart Auto-Hide preview must be applied before Cancel.");
        }
        finally { editor.Close(); await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        Check(!session.Current.DockSmartAutoHide && !session.IsPreviewing
            && !(await new JsonSettingsStore(path).LoadAsync()).Settings.DockSmartAutoHide,
            "Cancel must restore the last saved Smart Auto-Hide value and leave the saved file unchanged.");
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
            MonitorDevice = "fixture-monitor",
            EnableShelfDragging = true,
            BoardHeight = 46,
            BoardWidth = 760,
            BoardColor = "#14273A",
            BoardImagePath = Path.Combine(root, "owned-board.png"),
            BoardText = "Legacy fixture",
            BoardTextColor = "#F1E2D3",
            BoardRadiusTopLeft = 3,
            BoardRadiusTopRight = 4,
            BoardRadiusBottomRight = 5,
            BoardRadiusBottomLeft = 6,
            DropdownFontSize = 19,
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
        var check = (Button)dialog.FindName("CheckUpdates");
        var cancel = (Button)dialog.FindName("CancelUpdate");
        bool Shown(string name) => ((Button)dialog.FindName(name)).Visibility == Visibility.Visible;
        Check(Shown("CheckUpdates") && !Shown("CancelUpdate") && !Shown("DownloadUpdate") && !Shown("InstallUpdate"),
            "Updates must start by offering only the check.");
        check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(Shown("CheckUpdates") && !check.IsEnabled && Shown("CancelUpdate") && cancel.IsEnabled,
            "A running check must stay in place, disabled, beside its Cancel action.");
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
        var editor = new SettingsWindow(session, [],
            [
                new DesktopMonitor("fixture-monitor", new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), true),
                new DesktopMonitor("fixture-second", new Rect(1920, 0, 1920, 1080), new Rect(1920, 0, 1920, 1040), false)
            ],
            () => { applications++; return Task.CompletedTask; });
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.Closed += (_, _) => closed.TrySetResult();
        try
        {
            foreach (var removed in new[]
            {
                "BoardPreview", "StyleLibraryControls", "SavedStyles", "StyleName", "StyleIncludeImage",
                "BoardWidgets", "BoardText", "BoardTextColor", "BoardHeight", "BoardFit", "BoardWidth",
                "BoardRadiusTopLeft", "BoardRadiusTopRight", "BoardRadiusBottomRight", "BoardRadiusBottomLeft",
                "BoardColor", "BoardImageName", "BoardMaterial", "SurfaceOpacity", "BorderColor",
                "BorderThicknessSlider", "BoardShadow", "BoardHighlight", "BoardFontFamily", "BoardFontWeightPicker",
                "BoardFontSize", "WidgetSpacing", "BoardImageCrop", "BoardImagePosition", "DropdownFontSize",
                "LinkMenuColors", "MenuBackground", "MenuTextColor", "MenuSpacing", "Dragging"
            })
                Check(editor.FindName(removed) is null, $"Removed legacy control {removed} must not be offered.");
            Check(editor.FindName("ShelfPreviewBorder") is null && editor.FindName("ShelfPreview") is null,
                "Settings must omit the removed Shelf illustration.");
            var shelfMonitors = (ComboBox)editor.FindName("Monitors");
            var dockMonitors = (ComboBox)editor.FindName("DockMonitors");
            Check(shelfMonitors.Items.Count == 3 && dockMonitors.Items.Count == 3
                && shelfMonitors.Items[0].ToString() == "Follow primary display"
                && dockMonitors.Items[0].ToString() == "Follow primary display"
                && shelfMonitors.SelectedIndex == 1 && dockMonitors.SelectedIndex == 1,
                "The display selectors must lead with Follow primary display and load the saved monitor.");
            shelfMonitors.SelectedIndex = 2;
            Check(dockMonitors.SelectedIndex == 2, "A Shelf display choice must sync to Dock.");
            dockMonitors.SelectedIndex = 0;
            Check(shelfMonitors.SelectedIndex == 0, "A Dock display choice must sync to Shelf.");
            Check(Math.Abs(((Slider)editor.FindName("ItemSize")).Value - saved.ShelfItemScale * 100) < 0.0001
                && ((Slider)editor.FindName("Bottom")).Value == saved.BottomOffset,
                "The background editor did not load supported Shelf preferences.");
            var sizeReset = (Button)editor.FindName("ResetItemSize");
            ((Slider)editor.FindName("ItemSize")).Value = 100;
            Check(sizeReset.Visibility == Visibility.Hidden, "Shelf item size at its default must not offer a reset.");
            ((Slider)editor.FindName("ItemSize")).Value = 80;
            Check(sizeReset.Visibility == Visibility.Visible, "A changed Shelf item size must offer its reset.");
            ((Slider)editor.FindName("Bottom")).Value = 48;
            shelfMonitors.SelectedIndex = 2;
            Check(dockMonitors.SelectedIndex == 2, "The selected non-primary display must sync before Apply.");
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var applied = session.Current;
            Check(applications == 1 && Math.Abs(applied.ShelfItemScale - 0.8) < 0.0001
                && applied.BottomOffset == 48 && applied.MonitorDevice == "fixture-second"
                && applied.Layout == saved.Layout,
                "The background editor did not apply supported preferences or the selected monitor.");
            CheckBoardSettings(applied, saved,
                "Ordinary Apply changed or lost legacy stored board, widget or dragging values.");
            ((RadioButton)editor.FindName("LayoutDock")).IsChecked = true;
            dockMonitors.SelectedIndex = 0;
            Check(shelfMonitors.SelectedIndex == 0, "Follow primary display must sync while Dock is selected.");
            ((Slider)editor.FindName("Bottom")).Value = 49;
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(applications == 2 && session.Current.Layout == LayoutMode.Dock
                && session.Current.MonitorDevice is null && session.Current.BottomOffset == 49,
                "Selecting Follow primary display in Dock mode must apply a null monitor preference.");
            CheckBoardSettings(session.Current, saved,
                "Dock Apply changed or lost legacy stored board, widget or dragging values.");
        }
        finally
        {
            editor.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Check(applications == 3 && !session.IsPreviewing, "Closing the unshown editor did not apply rollback once.");
        CheckBoardSettings(session.Current, saved, "Closing the board editor did not restore the saved preferences.");
        Check(session.Current.MonitorDevice == saved.MonitorDevice && session.Current.Layout == saved.Layout,
            "Closing the background editor did not restore the saved display or layout.");
    }

    /// <summary>Library page behavior on a dialog that is never shown, with a temporary manual catalog.</summary>
    private static async Task LibraryPageContractsAsync(string root)
    {
        var folder = Path.Combine(root, "library-page");
        Directory.CreateDirectory(folder);
        var manual = new ManualGameLibrarySource(Path.Combine(folder, "manual.json"));
        var fixture = new FixtureLibrarySource(
        [
            new("steam:10", "Amber Orchard", "STEAM", "#335577", Installation: new("steam", "10", folder, InstallationState.Installed)),
            new("steam:20", "Brass Tides", "STEAM", "#775533", Installation: new("steam", "20", folder, InstallationState.Installed)),
            new("steam:30", "Cinder Vale", "STEAM", "#447744", Installation: new("steam", "30", folder, InstallationState.Installed))
        ]);
        using var library = new LibraryController(new GameLibraryCatalog([fixture, manual]), manual);
        await library.RefreshAsync(true);
        var path = Path.Combine(folder, "settings.json");
        var session = new SettingsSession(new JsonSettingsStore(path), new FixtureStartup());
        await session.LoadAsync();
        await session.SaveAsync(session.Current with
        {
            InstalledLibrary = true, GameOrder = ["steam:20", "epic:gone", "steam:10"], HiddenGames = ["steam:10"],
            UsageSortingEnabled = true, UsageSortDirection = UsageSortDirection.LeftToRight
        }, updateStartup: false);

        static async Task SettleAsync() => await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        static bool Dirty(SettingsWindow window) => ((Button)window.FindName("Save")).IsEnabled;
        static async Task CloseAsync(SettingsWindow window)
        {
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        (SettingsWindow, LibrarySettingsView) Open()
        {
            var window = new SettingsWindow(session, library.Snapshot.Games, [], () => Task.CompletedTask, library: library);
            return (window, (LibrarySettingsView)window.FindName("LibraryView"));
        }

        var (dialog, view) = Open();
        var sort = (ComboBox)view.FindName("SortBy");
        var search = (TextBox)view.FindName("Search");
        var hiddenOnly = (ToggleButton)view.FindName("HiddenOnly");
        UserSettings Draft() => view.ApplyTo(session.Current);
        LibraryGameRow Row(string id) => view.Rows.Single(row => row.Id == id);
        string Order() => string.Join(",", view.Rows.Select(row => row.Id));
        string Listed() => string.Join(",", view.ShownRows.Select(row => row.Id));
        string Count() => ((TextBlock)view.FindName("Count")).Text;
        await SettleAsync();
        Check(!Dirty(dialog), "Opening the library page dirtied the draft.");
        Check(Order() == "steam:20,epic:gone,steam:10,steam:30", "Rows must follow the saved order with new games last.");

        // A saved game that is no longer installed is not listed or counted, but keeps its place.
        Check(Listed() == "steam:20,steam:10,steam:30" && Count() == "2 shown · 1 hidden"
            && Draft().GameOrder.Contains("epic:gone"), "A game missing from the library is listed or lost its place: " + Listed() + " / " + Count());

        // Sorting: one selector, both directions, manual keeps the direction.
        Check(sort.SelectedIndex == 2, "Saved usage sorting was not selected.");
        foreach (var (index, direction) in new[]
        {
            (1, UsageSortDirection.CenterOut), (2, UsageSortDirection.LeftToRight), (3, UsageSortDirection.RightToLeft)
        })
        {
            sort.SelectedIndex = index;
            Check(Draft().UsageSortingEnabled && Draft().UsageSortDirection == direction, "Sort selector mapped to the wrong direction.");
            sort.SelectedIndex = 0;
            Check(!Draft().UsageSortingEnabled && Draft().UsageSortDirection == direction, "Manual order lost the usage direction.");
        }
        sort.SelectedIndex = 1;
        Check(!view.Move(Row("steam:10"), -1) && !Row("steam:10").CanMove, "Usage sorting must disable moving.");
        sort.SelectedIndex = 0;

        // Moving and its limits. Moves count listed rows and pass the unlisted one.
        Check(view.Move(Row("steam:20"), 1) && Listed() == "steam:10,steam:20,steam:30"
            && view.Move(Row("steam:20"), -1) && Listed() == "steam:20,steam:10,steam:30", "An unlisted game took up a move: " + Listed());
        Check(!view.Move(Row("steam:20"), -1) && !view.Move(Row("steam:30"), 1), "A move left the list.");
        Check(view.Move(Row("steam:30"), -2) && Listed() == "steam:30,steam:20,steam:10", "Move to top failed.");
        Check(view.Move(Row("steam:30"), 1) && Listed() == "steam:20,steam:30,steam:10"
            && Draft().GameOrder.SequenceEqual(view.Rows.Select(row => row.Id)), "Move down did not reach the draft.");
        search.Text = "brass";
        Check(view.ShownRows.Single().Id == "steam:20" && !view.Move(Row("steam:20"), 1) && Row("steam:20").MoveBlocked is not null,
            "A search must filter the list and disable moves.");
        search.Text = "no such game";
        Check(view.ShownRows.Count == 0 && ((FrameworkElement)view.FindName("EmptyState")).Visibility == Visibility.Visible,
            "A search without results needs its empty state.");
        search.Text = "";
        hiddenOnly.IsChecked = true;
        Check(view.ShownRows.Single().Id == "steam:10" && !view.Move(Row("steam:10"), -1), "The hidden filter must disable moves.");
        hiddenOnly.IsChecked = false;

        // Visibility round trip.
        Row("steam:20").Visible = false;
        Check(Draft().HiddenGames.Order().SequenceEqual(["steam:10", "steam:20"]), "Hiding did not reach the draft.");
        Row("steam:10").Visible = true;
        Check(Draft().HiddenGames.SequenceEqual(["steam:20"]), "Showing did not reach the draft.");

        static string[] Headers(ContextMenu menu) => menu.Items.OfType<MenuItem>().Select(item => (string)item.Header).ToArray();
        var menu = view.BuildMenu(Row("steam:20"));
        menu.PlacementTarget = new Button { FontFamily = (FontFamily)view.FindResource("GlyphFontFamily") };
        Check(menu.Items.OfType<MenuItem>().All(item => item.FontFamily.Equals(SystemFonts.MenuFontFamily)),
            "The game menu inherited its trigger's icon font.");
        Check(!Headers(menu).Any(header => header.StartsWith("Remove", StringComparison.Ordinal)), "Menu actions do not match the row.");

        // A library change keeps unsaved order, visibility and selection.
        var games = (ListBox)view.FindName("Games");
        games.SelectedItem = Row("steam:20");
        var edited = Order();
        fixture.Games.Add(new("steam:40", "Dune Lantern", "STEAM", "#556677", Installation: new("steam", "40", folder, InstallationState.Installed)));
        var uninstalled = fixture.Games.Single(game => game.Id == "steam:30");
        fixture.Games.Remove(uninstalled);
        await view.RefreshLibraryAsync();
        Check(Order() == edited + ",steam:40" && Listed() == "steam:20,steam:10,steam:40" && Count() == "2 shown · 1 hidden"
            && !Row("steam:20").Visible && ReferenceEquals(games.SelectedItem, Row("steam:20")),
            "Merging a refreshed library lost unsaved edits or still lists an uninstalled game: " + Listed() + " / " + Count());
        fixture.Games.Add(uninstalled);
        await view.RefreshLibraryAsync();
        Check(Listed() == "steam:20,steam:30,steam:10,steam:40" && ReferenceEquals(games.SelectedItem, Row("steam:20")),
            "A reinstalled game did not return to its place: " + Listed());

        // Adding uses a real executable header but never runs the file.
        var executable = Path.Combine(folder, "Owned Fixture Game.exe");
        File.Copy(Environment.ProcessPath!, executable);
        var addedId = ManualGameLibrarySource.Identity(executable);
        ((CheckBox)view.FindName("Installed")).IsChecked = false;
        await view.AddAsync(executable);
        Check(Row(addedId) is { IsFound: true, IsManual: true, Title: "Owned Fixture Game" } && view.Rows[^1].Id == addedId
            && library.UsesInstalledLibrary && !Draft().InstalledLibrary, "Adding a game lost the draft library mode or did not show it in the list.");
        Check(Headers(view.BuildMenu(Row(addedId))).Contains("Remove from library…"), "A manual game cannot be removed.");

        // Game details stay in the draft until Save.
        var detailsDialog = view.CreateDetailsDialog(Row(addedId))!;
        ((TextBox)detailsDialog.FindName("GameTitle")).Text = "Renamed fixture";
        ((TextBox)detailsDialog.FindName("Notes")).Text = "Draft note";
        ((Button)detailsDialog.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Check(Row(addedId).Title == "Renamed fixture" && Draft().Metadata[addedId] == new GameMetadata("Renamed fixture", "Draft note")
            && !session.Current.Metadata.ContainsKey(addedId) && Dirty(dialog), "Edited details must wait in the draft.");
        detailsDialog.Close();
        await CloseAsync(dialog);
        var stored = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        Check(!stored.Metadata.ContainsKey(addedId) && !session.Current.Metadata.ContainsKey(addedId)
            && stored.HiddenGames.SequenceEqual(["steam:10"]), "Cancel kept library edits.");

        (dialog, view) = Open();
        sort = (ComboBox)view.FindName("SortBy");
        view.SetDetails(addedId, new GameMetadata("Kept title", "Kept note"), executable);
        Row(addedId).Visible = false;
        ((Button)dialog.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (var wait = 0; dialog.IsSaving && wait < 500; wait++) await Task.Delay(10);
        await SettleAsync();
        stored = (await new JsonSettingsStore(path).LoadAsync()).Settings;
        Check(stored.Metadata[addedId] == new GameMetadata("Kept title", "Kept note") && stored.ExecutableOverrides[addedId] == executable
            && stored.HiddenGames.Contains(addedId) && !Dirty(dialog), "Save did not keep the library edits.");

        // A change in the library alone must not dirty a clean draft.
        fixture.Games.Add(new("steam:50", "Ember Quay", "STEAM", "#665544", Installation: new("steam", "50", folder, InstallationState.Installed)));
        await view.RefreshLibraryAsync();
        await SettleAsync();
        Check(view.Rows[^1].Id == "steam:50" && !Dirty(dialog), "A refresh marked an unedited draft as changed.");

        // Removal: confirmation, immediate catalog change and a cleaned draft.
        view.ConfirmRemoval = _ => false;
        await view.RemoveAsync(Row(addedId));
        Check(library.Snapshot.Games.Any(game => game.Id == addedId) && view.Rows.Any(row => row.Id == addedId), "A declined removal removed the game.");
        var catalogPath = Path.Combine(folder, "manual.json");
        var catalog = await File.ReadAllTextAsync(catalogPath);
        var errors = new List<string>();
        view.ShowError = (_, message) => errors.Add(message);
        view.ConfirmRemoval = _ => true;
        await File.WriteAllTextAsync(catalogPath, "unreadable fixture");
        await view.RemoveAsync(Row(addedId));
        Check(errors.Count == 1 && view.Rows.Any(row => row.Id == addedId) && Draft().GameOrder.Contains(addedId)
            && Draft().Metadata.ContainsKey(addedId), "A failed removal must leave the row and draft in place.");
        await File.WriteAllTextAsync(catalogPath, catalog);
        await view.RemoveAsync(Row(addedId));
        var removed = Draft();
        Check(view.Rows.All(row => row.Id != addedId) && library.Snapshot.Games.All(game => game.Id != addedId)
            && !removed.GameOrder.Contains(addedId) && !removed.HiddenGames.Contains(addedId)
            && !removed.Metadata.ContainsKey(addedId) && !removed.ExecutableOverrides.ContainsKey(addedId)
            && File.Exists(executable), "Removal did not clean the draft, or touched the game's file.");

        // Sources: one row per provider, and no message dropped.
        fixture.Issues = [new("warn", "A manifest was skipped."), new("warn", "A manifest was skipped."),
            new("broken", "A library folder is unreadable.", LibraryIssueSeverity.Error)];
        await view.RefreshLibraryAsync();
        var source = view.Sources.Single(row => row.Id == "steam");
        Check(view.Sources.Select(row => row.Name).SequenceEqual(["Steam", "Epic Games", "Xbox", "Added by you"])
            && source.Severity == LibraryIssueSeverity.Error && source.Status.Contains("A library folder is unreadable.", StringComparison.Ordinal)
            && source.More.SequenceEqual(["A manifest was skipped. (2)"]), "Source status lost a message.");

        // Reset restores source options only.
        var order = Order();
        ((Button)view.FindName("ResetLibraryOptions")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!Draft().InstalledLibrary && Draft().UsageSortingEnabled && Draft().UsageSortDirection == UsageSortDirection.CenterOut
            && Order() == order, "Reset source options changed the wrong values.");
        await CloseAsync(dialog);

        // Without a controller the list still edits, and source actions are off.
        var plain = new SettingsWindow(session, [new("demo-01", "Owned fixture", "Demo", "#000000", IsDemo: true)], [], () => Task.CompletedTask);
        var plainView = (LibrarySettingsView)plain.FindName("LibraryView");
        Check(!((Button)plainView.FindName("Refresh")).IsEnabled && !((Button)plainView.FindName("AddGameButton")).IsEnabled
            && plainView.Sources.All(row => !row.CanAdd) && plainView.Rows.Any(row => row.Id == "demo-01"),
            "The page without a library must disable source actions and keep the list.");
        await CloseAsync(plain);
    }

    private sealed class FixtureLibrarySource(IEnumerable<GameEntry> games) : IGameLibrarySource
    {
        public List<GameEntry> Games { get; } = games.ToList();
        public IReadOnlyList<LibraryIssue> Issues { get; set; } = [];
        public string SourceId => "steam";
        public Task<IReadOnlyList<GameEntry>> ScanAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameEntry>>(Games.ToArray());
        public Task<GameLibrarySourceResult> ScanWithDiagnosticsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameLibrarySourceResult(Games.ToArray(), Issues));
    }

    private static void CheckBoardSettings(UserSettings actual, UserSettings expected, string message)
    {
        Check(actual.BoardHeight == expected.BoardHeight && actual.BoardWidth == expected.BoardWidth
            && actual.BoardColor == expected.BoardColor && actual.BoardImagePath == expected.BoardImagePath
            && actual.BoardText == expected.BoardText && actual.BoardTextColor == expected.BoardTextColor
            && actual.BoardRadiusTopLeft == expected.BoardRadiusTopLeft
            && actual.BoardRadiusTopRight == expected.BoardRadiusTopRight
            && actual.BoardRadiusBottomRight == expected.BoardRadiusBottomRight
            && actual.BoardRadiusBottomLeft == expected.BoardRadiusBottomLeft
            && actual.DropdownFontSize == expected.DropdownFontSize
            && actual.EnableShelfDragging == expected.EnableShelfDragging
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
        var path = Path.Combine(root, "dialog.json");
        var session = new SettingsSession(new JsonSettingsStore(path), new FixtureStartup());
        await session.LoadAsync();
        var legacy = session.Current with
        {
            EnableShelfDragging = true,
            BoardHeight = 40,
            BoardWidth = 1200,
            BoardColor = "#112233",
            BoardText = "Ownedboard",
            BoardTextColor = "#FFEEDD",
            BoardRadiusTopLeft = 0,
            BoardRadiusTopRight = 10,
            BoardRadiusBottomRight = 20,
            BoardRadiusBottomLeft = 30,
            DropdownFontSize = 20
        };
        await session.SaveAsync(legacy, updateStartup: false);
        var applied = false;
        var dialog = new SettingsWindow(session, [new("demo-01", "Owned fixture", "Demo", "#000000", IsDemo: true)],
            [new("fixture-monitor", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true)], () => { applied = true; return Task.CompletedTask; });
        dialog.Loaded += async (_, _) =>
        {
            Check(dialog.FindName("Dragging") is null && dialog.FindName("BoardText") is null
                && dialog.FindName("StyleLibraryControls") is null && dialog.FindName("BoardWidgets") is null
                && dialog.FindName("BoardImageCrop") is null && dialog.FindName("BoardPreview") is null,
                "Removed legacy settings controls must not be offered.");
            Check(((CheckBox)((FrameworkElement)dialog.FindName("ArtworkView")).FindName("AutomaticArtwork")).IsChecked == true, "Automatic artwork must default to enabled.");
            ((CheckBox)((FrameworkElement)dialog.FindName("ArtworkView")).FindName("AutomaticArtwork")).IsChecked = false;
            Check(((RadioButton)dialog.FindName("LayoutShelf")).IsChecked == true, "Shelf must remain the default layout choice.");
            Check(((RadioButton)dialog.FindName("LayoutDock")).IsEnabled && dialog.FindName("LayoutCarousel") is null,
                "Dock must be available and the retired Carousel layout option must be absent.");
            Check(dialog.FindName("LayoutBubble") is null, "Retired layout must not be offered.");
            Check(((ListBoxItem)dialog.FindName("ShelfOptionsCategory")).Visibility == Visibility.Visible
                && ((ListBoxItem)dialog.FindName("DockOptionsCategory")).Visibility == Visibility.Collapsed,
                "Shelf mode must show Shelf options and hide Dock options.");
            var shelfMonitors = (ComboBox)dialog.FindName("Monitors");
            var dockMonitors = (ComboBox)dialog.FindName("DockMonitors");
            Check(shelfMonitors.Items.Count == 2 && dockMonitors.Items.Count == 2
                && shelfMonitors.Items[0].ToString() == "Follow primary display"
                && dockMonitors.Items[0].ToString() == "Follow primary display"
                && shelfMonitors.SelectedIndex == 0 && dockMonitors.SelectedIndex == 0,
                "Settings must start with Follow primary display selected in both monitor selectors.");
            shelfMonitors.SelectedIndex = 1;
            Check(dockMonitors.SelectedIndex == 1, "Shelf display choice did not sync to Dock.");
            dockMonitors.SelectedIndex = 0;
            Check(shelfMonitors.SelectedIndex == 0, "Dock display choice did not sync to Shelf.");
            ((RadioButton)dialog.FindName("LayoutDock")).IsChecked = true;
            Check(((ListBoxItem)dialog.FindName("ShelfOptionsCategory")).Visibility == Visibility.Collapsed
                && ((ListBoxItem)dialog.FindName("DockOptionsCategory")).Visibility == Visibility.Visible,
                "Dock mode must hide Shelf options and reveal Dock options.");
            ((Slider)dialog.FindName("Bottom")).Value = 55;
            ((Slider)dialog.FindName("ItemSize")).Value = 75;
            Check(dialog.FindName("ShelfPreviewBorder") is null && dialog.FindName("ShelfPreview") is null,
                "Settings must omit the removed Shelf illustration.");
            ((Button)dialog.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(dialog.IsVisible && session.Current.BottomOffset == 55 && !File.Exists(path),
                "Apply did not preview in memory while keeping the dialog open.");
            CheckBoardSettings(session.Current, legacy,
                "Apply changed or lost legacy stored board, widget or dragging values.");
            Check(session.Current.Layout == LayoutMode.Dock && session.Current.MonitorDevice is null,
                "Apply did not preview the Dock layout and Follow primary display choice.");
            ((Button)dialog.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (var wait = 0; dialog.IsSaving && wait < 500; wait++) await Task.Delay(10);
            Check(dialog.IsVisible && !((Button)dialog.FindName("Save")).IsEnabled,
                "Save must keep the actual dialog open and disable the clean Save action.");
            dialog.Close();
        };
        // A bounded fail-safe prevents a broken async save from leaving CI in a modal window.
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timeout.Tick += (_, _) => { timeout.Stop(); dialog.Close(); };
        timeout.Start();
        var saved = dialog.ShowDialog(); timeout.Stop();
        Check(applied && session.Current.BottomOffset == 55 && session.Current.GameOrder.SequenceEqual(["demo-01"]), "Actual settings dialog failed to persist/apply.");
        var restarted = await new JsonSettingsStore(path).LoadAsync();
        Check(restarted.CanSave && restarted.Settings.EnableShelfDragging,
            "Legacy dragging preference did not survive Settings Save and restart.");
        CheckBoardSettings(restarted.Settings, legacy,
            "Settings Save changed or lost legacy stored board, widget or dragging values.");
        Check(!session.Current.AutomaticArtwork, "Automatic artwork preference was not saved.");
        Check(session.Current.Layout == LayoutMode.Dock && restarted.Settings.Layout == LayoutMode.Dock
            && session.Current.MonitorDevice is null && restarted.Settings.MonitorDevice is null,
            "Dock layout and Follow primary display choice did not survive saving and restart.");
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
        var reloaded = new SettingsSession(new JsonSettingsStore(path), new FixtureStartup());
        await reloaded.LoadAsync();
        var reopened = new SettingsWindow(reloaded, [], [], () => Task.CompletedTask);
        Check(((RadioButton)reopened.FindName("LayoutDock")).IsChecked == true,
            "Reopened settings lost the Dock layout choice.");
        Check(((ListBoxItem)reopened.FindName("DockOptionsCategory")).Visibility == Visibility.Visible
            && ((ListBoxItem)reopened.FindName("ShelfOptionsCategory")).Visibility == Visibility.Collapsed,
            "Reopened settings did not keep the mode-specific navigation.");
        Check(((ComboBox)reopened.FindName("Monitors")).Items.Count == 1
            && ((ComboBox)reopened.FindName("Monitors")).Items[0].ToString() == "Follow primary display"
            && ((ComboBox)reopened.FindName("DockMonitors")).SelectedIndex == 0,
            "Reopened settings must offer Follow primary display when no monitors are enumerated.");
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
