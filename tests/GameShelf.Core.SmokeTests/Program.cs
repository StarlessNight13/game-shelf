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
}
finally { Directory.Delete(settingsRoot, true); }

Console.WriteLine($"PASS: demo library contract ({games.Count} sample entries).");
Console.WriteLine("PASS: layout-mode preference contract.");

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
