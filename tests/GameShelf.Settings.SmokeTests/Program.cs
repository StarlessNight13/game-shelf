using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GameShelf.App.Background;
using GameShelf.App.Hosting;
using GameShelf.App.Settings;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;
using Microsoft.Win32;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        var result = 1;
        app.Startup += async (_, _) =>
        {
            var root = Path.Combine(Path.GetTempPath(), "GameShelf-settings-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                if (args.Contains("--bubble-settings-only", StringComparer.Ordinal))
                {
                    await DialogAsync(root);
                    Console.WriteLine("PASS: focused Bubble settings choice, visibility, save and restore.");
                    result = 0;
                    return;
                }
                await StorageAsync(root);
                ProjectionAndPlacement();
                await CoordinatorAsync(root);
                NativeStartup(root);
                Instance(root);
                await TrayAsync(args.Contains("--desktop"));
                if (args.Contains("--background", StringComparer.Ordinal))
                    Console.WriteLine("PASS: background settings storage/projection/startup/instance/tray callbacks. SKIP: settings and metadata dialogs.");
                else
                {
                    await DialogAsync(root);
                    await MetadataDialogAsync(root);
                    Console.WriteLine("Settings persistence, recovery, projection, placement, startup, instance and tray checks passed.");
                }
                result = 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception.GetType().Name + ": " + exception.Message); }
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
            Metadata = new() { ["steam:20"] = new("Local title", "Offline notes\nSecond line") } };
        await store.SaveAsync(first);
        await store.SaveAsync(first with { BottomOffset = 60 });
        var restarted = await new JsonSettingsStore(path).LoadAsync();
        Check(restarted.CanSave && restarted.Settings.BottomOffset == 60 && restarted.Settings.GameOrder.SequenceEqual(first.GameOrder)
            && restarted.Settings.HiddenGames.SequenceEqual(first.HiddenGames) && restarted.Settings.MonitorDevice == "fixture-monitor", "Restart lost settings.");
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
        await session.ResetAsync();
        Check(startup.IsEnabled, "Settings reset silently removed logon startup.");
        await session.SaveAsync(new() { BottomOffset = 25 }, updateStartup: false);
        Check(startup.IsEnabled, "Runtime preference save changed startup.");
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
            Check(!((RadioButton)dialog.FindName("LayoutDock")).IsEnabled && !((RadioButton)dialog.FindName("LayoutCarousel")).IsEnabled,
                "Planned layouts must stay unavailable.");
            Check(((StackPanel)dialog.FindName("BubbleOptions")).Visibility == Visibility.Collapsed,
                "Shelf must hide Bubble appearance options.");
            Check(((RadioButton)dialog.FindName("BubbleCircle")).IsChecked == true,
                "Settings must select Circle by default.");
            ((RadioButton)dialog.FindName("LayoutBubble")).IsChecked = true;
            Check(((StackPanel)dialog.FindName("BubbleOptions")).Visibility == Visibility.Visible,
                "Choosing Action Bubble did not reveal its options.");
            ((RadioButton)dialog.FindName("BubbleHexagon")).IsChecked = true;
            ((RadioButton)dialog.FindName("LayoutShelf")).IsChecked = true;
            Check(((StackPanel)dialog.FindName("BubbleOptions")).Visibility == Visibility.Collapsed,
                "Returning to Shelf must hide Bubble appearance options.");
            ((RadioButton)dialog.FindName("LayoutBubble")).IsChecked = true;
            Check(((RadioButton)dialog.FindName("BubbleHexagon")).IsChecked == true,
                "Switching layouts discarded the unsaved appearance choice.");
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
        Check(session.Current.Layout == LayoutMode.ActionBubble
            && (await new JsonSettingsStore(Path.Combine(root, "dialog.json")).LoadAsync()).Settings.Layout == LayoutMode.ActionBubble,
            "Action Bubble layout choice did not survive saving and restart.");
        var reloaded = new SettingsSession(new JsonSettingsStore(Path.Combine(root, "dialog.json")), new FixtureStartup());
        await reloaded.LoadAsync();
        Check(reloaded.Current.BubbleAppearance == BubbleAppearance.Hexagon
            && reloaded.Current.BubbleHorizontalPosition == 1 && reloaded.Current.BubbleVerticalPosition == 0,
            "Saved Hexagon appearance or existing Bubble placement was lost.");
        var reopened = new SettingsWindow(reloaded, [], [], () => Task.CompletedTask);
        Check(((RadioButton)reopened.FindName("BubbleHexagon")).IsChecked == true,
            "Reopened settings did not restore Hexagon.");
        Check(((Slider)reopened.FindName("ItemSize")).Value == 75 && session.Current.ShelfItemScale == 0.75,
            "Saved item size was not restored in Settings.");
        Check(((RadioButton)reopened.FindName("LayoutBubble")).IsChecked == true
            && ((StackPanel)reopened.FindName("BubbleOptions")).Visibility == Visibility.Visible,
            "Reopened settings lost the saved Action Bubble layout choice.");
        reopened.Close();
    }

    private sealed class FixtureStartup : ILogonStartup
    {
        public bool IsEnabled { get; private set; }
        public bool FailWrites { get; set; }
        public int Writes { get; private set; }
        public void SetEnabled(bool enabled) { if (FailWrites) throw new InvalidOperationException("Owned fixture failure."); IsEnabled = enabled; Writes++; }
    }
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
}
