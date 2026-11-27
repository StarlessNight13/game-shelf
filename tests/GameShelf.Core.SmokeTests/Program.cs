using System.IO;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

IGameLibrarySource source = new DemoGameLibrarySource();
var games = await source.ScanAsync();

Require(source.SourceId == "demo", "Demo source identifier is wrong.");
Require(games.Count >= 5, "Not enough sample cases for visual inspection.");
Require(games.All(g => g.IsDemo), "Sample provider must never imply real installed games.");
Require(games.All(g => !string.IsNullOrWhiteSpace(g.Id) && !string.IsNullOrWhiteSpace(g.Title)),
    "Each demo case must have an ID and title.");
Require(games.Select(g => g.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == games.Count,
    "Demo IDs must be unique.");
Require(games.All(g => g.LaunchTarget is null), "Demo entries must not contain launch targets.");

using var cancellation = new CancellationTokenSource();
cancellation.Cancel();
try
{
    await source.ScanAsync(cancellation.Token);
    throw new Exception("A cancelled scan must not return results.");
}
catch (OperationCanceledException)
{
    // Expected behavior.
}

// Layout-mode preference contract.
var defaults = new UserSettings();
Require(defaults.BubbleAppearance == BubbleAppearance.Circle, "Default bubble appearance must be Circle.");
Require((int)BubbleAppearance.Circle == 0 && (int)BubbleAppearance.Hexagon == 1, "Appearance persistence values changed.");
Require(defaults.Layout == LayoutMode.Shelf, "Default layout must be Shelf.");
Require(defaults.BubbleHorizontalPosition == 1 && defaults.BubbleVerticalPosition == 0, "Default bubble placement must be (1,0).");
Require(defaults.BoardWidgets.Widgets.Single(w => w.Enabled).Kind == BoardWidgetKind.GameCount
    && defaults.BoardWidgets.Widgets.Single(w => w.Enabled).Zone == BoardWidgetZone.Center, "Fresh widget default must be centered GameCount only.");
Require(defaults.BoardWidgets.Widgets.Length == Enum.GetValues<BoardWidgetKind>().Length, "Fresh widget defaults must include every widget kind.");

var settingsRoot = Path.Combine(Path.GetTempPath(), "GameShelf-core-settings-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(settingsRoot);
try
{
    var settingsPath = Path.Combine(settingsRoot, "settings.json");
    var store = new JsonSettingsStore(settingsPath);
    await store.LoadAsync();
    var saved = new UserSettings { Layout = LayoutMode.ActionBubble, BubbleAppearance = BubbleAppearance.Hexagon, BubbleHorizontalPosition = 0.25, BubbleVerticalPosition = 0.75 };
    await store.SaveAsync(saved);
    var loaded = (await store.LoadAsync()).Settings;
    Require(loaded.BubbleAppearance == BubbleAppearance.Hexagon, "Round trip lost Hexagon appearance.");
    Require(loaded.Layout == LayoutMode.ActionBubble, "Round trip lost Layout.");
    Require(loaded.BubbleHorizontalPosition == 0.25, "Round trip lost horizontal bubble position.");
    Require(loaded.BubbleVerticalPosition == 0.75, "Round trip lost vertical bubble position.");

    var legacyPath = Path.Combine(settingsRoot, "legacy.json");
    await File.WriteAllTextAsync(legacyPath, "{\"version\":1}");
    var legacy = (await new JsonSettingsStore(legacyPath).LoadAsync()).Settings;
    Require(legacy.Layout == LayoutMode.Shelf, "Legacy settings must default to Shelf.");
    Require(legacy.BubbleHorizontalPosition == 1 && legacy.BubbleVerticalPosition == 0, "Legacy settings must default bubble placement to (1,0).");

    Require(legacy.BubbleAppearance == BubbleAppearance.Circle, "Legacy settings must default to Circle.");
    var oldBoardPath = Path.Combine(settingsRoot, "old-board.json");
    await File.WriteAllTextAsync(oldBoardPath, "{\"version\":1,\"boardColor\":\"#123456\",\"boardTextColor\":\"#abcdef\",\"boardText\":\"LEGACY\",\"dropdownFontSize\":19}");
    var oldBoard = (await new JsonSettingsStore(oldBoardPath).LoadAsync()).Settings;
    Require(oldBoard.BoardWidgets.Appearance.Text == "LEGACY" && oldBoard.BoardWidgets.Appearance.BorderColor == "#B0121418"
        && oldBoard.BoardWidgets.Appearance.MenuTextColor == "#abcdef"
        && oldBoard.BoardWidgets.Appearance.FontWeight == BoardFontWeight.Bold
        && oldBoard.BoardWidgets.Widgets.Single(w => w.Enabled).Kind == BoardWidgetKind.LibraryLabel,
        "Legacy board appearance must migrate into the enabled LibraryLabel widget.");
    var widgets = new BoardWidgetSettings
    {
        Appearance = new BoardAppearance { Material = BoardMaterial.DarkMetal, Opacity = 0.7, FontFamily = "Arial", FontSize = 18, FontWeight = BoardFontWeight.Bold, LinkMenuColors = false, MenuBackground = "#010203" },
        Widgets = Enum.GetValues<BoardWidgetKind>().Select((kind, index) => new BoardWidget(kind, index < 3, (BoardWidgetZone)(index % 3), index)).ToArray(),
        FavoriteIds = ["steam:42", "manual:game"]
    };
    var widgetStore = new JsonSettingsStore(Path.Combine(settingsRoot, "widgets.json"));
    await widgetStore.LoadAsync();
    await widgetStore.SaveAsync(new UserSettings { BoardWidgets = widgets });
    var widgetRoundTrip = (await widgetStore.LoadAsync()).Settings.BoardWidgets;
    Require(widgetRoundTrip == widgets || (widgetRoundTrip.Appearance == widgets.Appearance
        && widgetRoundTrip.Widgets.SequenceEqual(widgets.Widgets) && widgetRoundTrip.FavoriteIds.SequenceEqual(widgets.FavoriteIds)),
        "Widget appearance, arrangements and favorite IDs must round-trip.");
    new BoardStylePreset { Appearance = widgets.Appearance, Widgets = widgets.Widgets }.Validate();
    var original = new UserSettings { BoardWidgets = widgets, BoardHeight = 44, BoardImagePath = Path.Combine(settingsRoot, "local.png"),
        GameOrder = ["game-a"], HiddenGames = ["game-b"], LaunchAtLogon = true };
    var preset = BoardStylePreset.Capture(original);
    var target = new UserSettings { BoardWidgets = new BoardWidgetSettings { FavoriteIds = ["steam:favorite"] }, GameOrder = ["other"],
        HiddenGames = ["hidden"], LaunchAtLogon = false, HorizontalPosition = 0.2 };
    var applied = preset.ApplyTo(target);
    Require(applied.BoardHeight == 44 && applied.BoardImagePath == original.BoardImagePath
        && applied.BoardWidgets.Widgets.SequenceEqual(original.BoardWidgets.Widgets)
        && applied.BoardWidgets.FavoriteIds.SequenceEqual(["steam:favorite"]) && applied.GameOrder.SequenceEqual(["other"])
        && applied.HiddenGames.SequenceEqual(["hidden"]) && !applied.LaunchAtLogon && applied.HorizontalPosition == 0.2,
        "Preset capture/apply must preserve full visual settings and unrelated user settings.");
    try { new BoardWidgetSettings { Appearance = null! }.Validate(); throw new Exception("Expected null appearance failure."); }
    catch (InvalidDataException) { }
    try { new BoardStylePreset { BoardHeight = 121 }.Validate(); throw new Exception("Expected invalid preset failure."); }
    catch (InvalidDataException) { }
    foreach (var bad in new[] { new BoardWidgetSettings { Appearance = new BoardAppearance { Opacity = 2 } },
        new BoardWidgetSettings { Widgets = [new(BoardWidgetKind.GameCount, true, BoardWidgetZone.Left, 0)] } })
    { try { bad.Validate(); throw new Exception("Expected widget validation failure."); } catch (InvalidDataException) { } }
    foreach (var version in new[] { 0, 1 })
    {
        var oldPath = Path.Combine(settingsRoot, $"bubble-v{version}.json");
        await File.WriteAllTextAsync(oldPath, "{\"version\":" + version + ",\"layout\":1,\"horizontalPosition\":0.3,\"bottomOffset\":40,\"bubbleHorizontalPosition\":0.2,\"bubbleVerticalPosition\":0.8}");
        var oldStore = new JsonSettingsStore(oldPath);
        var migrated = await oldStore.LoadAsync();
        Require(migrated.CanSave && migrated.Settings.BubbleAppearance == BubbleAppearance.Circle
            && migrated.Settings.Layout == LayoutMode.ActionBubble && migrated.Settings.HorizontalPosition == 0.3
            && migrated.Settings.BottomOffset == 40 && migrated.Settings.BubbleHorizontalPosition == 0.2
            && migrated.Settings.BubbleVerticalPosition == 0.8, "Migration lost appearance defaults or existing positions.");
        await oldStore.SaveAsync(migrated.Settings);
        Require((await oldStore.LoadAsync()).Settings.BubbleAppearance == BubbleAppearance.Circle, "Circle round trip failed.");
    }
    foreach (var bad in new[] { -1, 2, 999 })
    {
        try { new UserSettings { BubbleAppearance = (BubbleAppearance)bad }.Validate(); throw new Exception("Expected appearance validation failure."); }
        catch (InvalidDataException) { }
        var badPath = Path.Combine(settingsRoot, $"invalid-appearance-{bad}.json");
        var json = "{\"version\":1,\"bubbleAppearance\":" + bad + "}";
        await File.WriteAllTextAsync(badPath, json);
        var invalid = await new JsonSettingsStore(badPath).LoadAsync();
        Require(!invalid.CanSave && invalid.Settings.BubbleAppearance == BubbleAppearance.Circle
            && await File.ReadAllTextAsync(badPath) == json, "Invalid appearance must preserve data read-only with safe defaults.");
    }

    // Validation rejects out-of-range and non-finite positions.
    foreach (var bad in new[] { -0.1, 1.1, double.NaN, double.PositiveInfinity })
    {
        try { new UserSettings { BubbleHorizontalPosition = bad }.Validate(); throw new Exception("Expected validation failure."); }
        catch (InvalidDataException) { }
        try { new UserSettings { BubbleVerticalPosition = bad }.Validate(); throw new Exception("Expected validation failure."); }
        catch (InvalidDataException) { }
    }
    // Undefined enum value.
    try { new UserSettings { Layout = (LayoutMode)999 }.Validate(); throw new Exception("Expected validation failure."); }
    catch (InvalidDataException) { }

    // Shelf board: defaults validate, saved choices round-trip, and out-of-range/unsafe values are rejected.
    new UserSettings().Validate();
    var board = new UserSettings
    {
        BoardHeight = 64, BoardWidth = 1800, BoardColor = "#80112233", BoardTextColor = "#ffffff",
        BoardText = "My shelf", BoardImagePath = Path.Combine(settingsRoot, "board.png"),
        BoardRadiusTopLeft = 0, BoardRadiusTopRight = 12, BoardRadiusBottomRight = 60, BoardRadiusBottomLeft = 4.5,
        DropdownFontSize = 22
    };
    board.Validate();
    var boardStore = new JsonSettingsStore(Path.Combine(settingsRoot, "board.json"));
    await boardStore.LoadAsync();
    await boardStore.SaveAsync(board);
    var boardLoaded = (await boardStore.LoadAsync()).Settings;
    Require(boardLoaded.BoardHeight == 64 && boardLoaded.BoardWidth == 1800 && boardLoaded.BoardColor == "#80112233"
        && boardLoaded.BoardTextColor == "#ffffff" && boardLoaded.BoardText == "My shelf" && boardLoaded.BoardImagePath == board.BoardImagePath
        && boardLoaded is { BoardRadiusTopLeft: 0, BoardRadiusTopRight: 12, BoardRadiusBottomRight: 60, BoardRadiusBottomLeft: 4.5, DropdownFontSize: 22 },
        "Shelf board preferences did not round-trip.");
    new UserSettings { BoardText = "" }.Validate();
    foreach (var bad in new UserSettings[]
    {
        new() { BoardHeight = 7 }, new() { BoardHeight = 121 }, new() { BoardHeight = double.NaN },
        new() { BoardWidth = 199 }, new() { BoardWidth = 4001 }, new() { BoardWidth = -1 }, new() { BoardWidth = double.PositiveInfinity },
        new() { BoardColor = "red" }, new() { BoardColor = "#12345" }, new() { BoardColor = "#GGGGGG" }, new() { BoardTextColor = "" },
        new() { BoardText = new string('x', 65) }, new() { BoardText = "a\nb" }, new() { BoardText = null! },
        new() { BoardRadiusTopLeft = -1 }, new() { BoardRadiusTopRight = 61 }, new() { BoardRadiusBottomRight = double.NaN },
        new() { BoardRadiusBottomLeft = double.PositiveInfinity },
        new() { DropdownFontSize = 9 }, new() { DropdownFontSize = 29 }, new() { DropdownFontSize = double.NaN },
        new() { BoardImagePath = "" }, new() { BoardImagePath = "relative.png" }, new() { BoardImagePath = "C:\\a\tb.png" }
    })
    {
        try { bad.Validate(); throw new Exception("Expected shelf board validation failure."); }
        catch (InvalidDataException) { }
    }
}
finally { Directory.Delete(settingsRoot, true); }

Console.WriteLine($"PASS: demo library contract ({games.Count} sample entries).");
Console.WriteLine("PASS: layout-mode preference contract.");
Console.WriteLine("PASS: shelf board preference contract.");

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
