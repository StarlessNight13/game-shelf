using System.IO;
using GameShelf.Core.Artwork;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

await PlaytimeChecks.RunAsync();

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

// A slow source must not hold back the finished ones on a first load.
{
    var fast = new GatedLibrarySource("fast");
    var slow = new GatedLibrarySource("slow");
    var catalog = new GameLibraryCatalog([fast, slow]);
    var partials = new List<GameLibrarySnapshot>();
    var shown = new TaskCompletionSource();
    void Partial(GameLibrarySnapshot snapshot) { partials.Add(snapshot); shown.TrySetResult(); }
    var grace = TimeSpan.FromMilliseconds(20);
    var limit = TimeSpan.FromSeconds(5);

    fast.Release("fast:1");
    var load = catalog.RefreshAsync(grace, Partial);
    await shown.Task.WaitAsync(limit);
    Require(!load.IsCompleted && partials.Count == 1 && partials[0].Games.Single().Id == "fast:1"
        && partials[0].Providers.Single().SourceId == "fast", "A partial library must hold exactly the finished sources.");
    slow.Release("slow:1");
    var final = await load.WaitAsync(limit);
    Require(partials.Count == 1 && final.Games.Count == 2 && final.Providers.Count == 2, "The final library is incomplete.");

    partials.Clear();
    await catalog.RefreshAsync(TimeSpan.FromSeconds(30), Partial).WaitAsync(limit);
    Require(partials.Count == 0, "Sources finishing within the grace period must not publish a partial library.");

    // Nothing has finished when the grace period ends: the first source to finish is shown.
    fast.Reset(); slow.Reset(); shown = new();
    load = catalog.RefreshAsync(grace, Partial);
    await Task.Delay(100);
    Require(partials.Count == 0, "A partial library was published before any source finished.");
    fast.Release("fast:1");
    await shown.Task.WaitAsync(limit);
    slow.Fail();
    final = await load.WaitAsync(limit);
    Require(final.Games.Single().Id == "fast:1"
        && final.Providers.Single(p => p.SourceId == "slow").Issues.Single().Code == "provider-failed",
        "A failing slow source must be isolated.");

    // A finished source without games is not worth showing: the wait goes on.
    var empty = new GatedLibrarySource("empty");
    var three = new GameLibraryCatalog([empty, fast, slow]);
    empty.ReleaseNothing(); fast.Reset(); slow.Reset(); partials.Clear(); shown = new();
    load = three.RefreshAsync(grace, Partial);
    await Task.Delay(100);
    Require(partials.Count == 0, "An empty partial library was published.");
    fast.Release("fast:1");
    await shown.Task.WaitAsync(limit);
    Require(partials.Single().Games.Count == 1 && !load.IsCompleted, "The first games were not shown.");
    slow.Release("slow:1");
    await load.WaitAsync(limit);

    fast.Reset(); slow.Reset(); partials.Clear(); shown = new();
    load = catalog.RefreshAsync(grace, Partial);
    fast.ReleaseNothing();
    await Task.Delay(100);
    slow.Release("slow:1");
    Require((await load.WaitAsync(limit)).Games.Count == 1 && partials.Count == 0, "An empty library was published before the final one.");

    fast.Reset(); fast.Release("fast:1");
    slow.Reset(); partials.Clear(); shown = new();
    using var stop = new CancellationTokenSource();
    load = catalog.RefreshAsync(grace, Partial, stop.Token);
    await shown.Task.WaitAsync(limit);
    stop.Cancel();
    try
    {
        await load.WaitAsync(limit);
        throw new Exception("A cancelled load must not return results.");
    }
    catch (OperationCanceledException) { }
}

// Usage ordering: all directions, stable ranking, hidden entries and manual restoration.
var usageGames = games.Take(4).ToArray();
var usageSettings = new UserSettings
{
    GameLaunchCounts = usageGames.Select((game, index) => (game.Id, Count: 4L - index))
        .ToDictionary(item => item.Id, item => item.Count)
};
Require(usageSettings.UsageSortingEnabled && usageSettings.UsageSortDirection == UsageSortDirection.CenterOut,
    "Usage sorting must default on, center out.");
foreach (var (direction, expected) in new[]
{
    (UsageSortDirection.LeftToRight, new[] { 0, 1, 2, 3 }),
    (UsageSortDirection.RightToLeft, new[] { 3, 2, 1, 0 }),
    (UsageSortDirection.CenterOut, new[] { 2, 0, 1, 3 })
})
    Require((usageSettings with { UsageSortDirection = direction }).Project(usageGames)
        .Select(game => game.Id).SequenceEqual(expected.Select(index => usageGames[index].Id)), "Usage direction mismatch.");
Require((usageSettings with { HiddenGames = [usageGames[0].Id] }).Project(usageGames)
    .Select(game => game.Id).SequenceEqual(new[] { usageGames[3].Id, usageGames[1].Id, usageGames[2].Id }),
    "Hidden games must not consume center-out slots.");
Require((usageSettings with { UsageSortingEnabled = false, GameOrder = usageGames.Reverse().Select(game => game.Id).ToArray() })
    .Project(usageGames).Select(game => game.Id).SequenceEqual(usageGames.Reverse().Select(game => game.Id)),
    "Turning usage sorting off must restore manual order.");
var usageRoundTrip = System.Text.Json.JsonSerializer.Deserialize<UserSettings>(System.Text.Json.JsonSerializer.Serialize(usageSettings))!;
usageRoundTrip.Validate();
Require(usageRoundTrip.GameLaunchCounts.SequenceEqual(usageSettings.GameLaunchCounts), "Usage counts must round trip.");

// Layout-mode preference contract.
var defaults = new UserSettings();
Require(defaults.BubbleAppearance == BubbleAppearance.Circle, "Default bubble appearance must be Circle.");
Require((int)BubbleAppearance.Circle == 0 && (int)BubbleAppearance.Hexagon == 1, "Appearance persistence values changed.");
Require(defaults.Layout == LayoutMode.Shelf, "Default layout must be Shelf.");
Require(defaults.BubbleHorizontalPosition == 1 && defaults.BubbleVerticalPosition == 0, "Default bubble placement must be (1,0).");
Require((int)LayoutMode.Dock == 2, "Dock must keep layout value 2.");
Require(defaults.DockIconSize == UserSettings.DefaultDockIconSize && defaults.DockIconSize == 40
    && defaults.DockHorizontalPosition == 0.5 && defaults.DockBottomOffset == 12
    && !defaults.DockShadow && !UserSettings.DefaultDockShadow
    && defaults.DockShadowOpacity == UserSettings.DefaultDockShadowOpacity && defaults.DockShadowOpacity == 0.5,
    "Default dock preferences must be 40 DIP icons, centered, 12 DIP above the work area with no tray shadow.");
Require(defaults.DockBackground == DockBackgroundKind.Mica
    && defaults.DockBackgroundCustomColor == "#101214" && defaults.DockBackgroundCustomOpacity == 0.72
    && defaults.DockBackgroundCustomTintColor == "#101214" && defaults.DockBackgroundCustomTintOpacity == 0.72
    && defaults.DockBackgroundCustomLuminosity == 0.5,
    "Default dock background must be Mica with #101214 custom/tint colors at 0.72 opacity and 0.5 luminosity.");
Require(defaults.DockAppearanceAnimation == DockVisibilityAnimationKind.Unfold
    && defaults.DockDisappearanceAnimation is null
    && defaults.DockVisibilityAnimationSpeedPercent == 100
    && defaults.DockVisibilityAnimationIntensityPercent == 100
    && defaults.DockRespectReducedMotion
    && defaults.DockIdleAnimation == DockIdleAnimationKind.None,
    "Default dock visibility/idle animation settings must be Unfold / Match Appearance / 100% / 100% / respect reduced motion / idle None.");
Require(!defaults.DockSmartAutoHide && !UserSettings.DefaultDockSmartAutoHide,
    "Smart Auto-Hide must default to off.");
Require(Enum.GetValues<SoundCue>().All(cue => defaults.IsSoundEnabled(cue) == cue is not (SoundCue.DockShow or SoundCue.DockHide))
        && defaults.SoundPack == "game-shelf" && defaults.Sounds == new SoundSet(),
    "Every sound but the Dock's must default to on, using the Game Shelf pack.");
foreach (var cue in Enum.GetValues<SoundCue>())
{
    var changed = new SoundSet().With(cue, "glass/drop");
    Require(changed.Get(cue) == "glass/drop" && Enum.GetValues<SoundCue>().Count(other => changed.Get(other) != new SoundSet().Get(other)) == 1,
        $"Changing the {cue} sound must change only that one.");
}
Require(defaults is { SoundEffectsEnabled: false, SoundEffectsVolumePercent: 50, HoverSoundEnabled: true },
    "Sound effects must default to off, at 50% volume with hover included.");
var expectedVisibilityValues = new[] { 0, 1, 2, 3, 5, 6, 8, 12 };
Require((int)DockVisibilityAnimationKind.Unfold == 0 && (int)DockVisibilityAnimationKind.Glide == 1
    && (int)DockVisibilityAnimationKind.SpringRise == 2 && (int)DockVisibilityAnimationKind.Cascade == 3
    && (int)DockVisibilityAnimationKind.LiquidFormation == 5 && (int)DockVisibilityAnimationKind.AuroraFormation == 6
    && (int)DockVisibilityAnimationKind.CurtainReveal == 8 && (int)DockVisibilityAnimationKind.None == 12
    && Enum.GetValues<DockVisibilityAnimationKind>().Select(kind => (int)kind).Order().SequenceEqual(expectedVisibilityValues),
    "Dock visibility animation persistence values changed or retained retired values.");
Require((int)DockIdleAnimationKind.None == 0 && (int)DockIdleAnimationKind.Liquid == 1
    && (int)DockIdleAnimationKind.SurfaceSheen == 2 && (int)DockIdleAnimationKind.Ripples == 3
    && (int)DockIdleAnimationKind.BreathingTide == 4 && Enum.GetValues<DockIdleAnimationKind>().Length == 5,
    "Dock idle animation persistence values changed.");
Require((int)DockHoverAnimationKind.LiquidSwell == 0 && (int)DockHoverAnimationKind.Tidal == 1
    && (int)DockHoverAnimationKind.Ripple == 2 && (int)DockHoverAnimationKind.Accordion == 3
    && (int)DockHoverAnimationKind.Jelly == 4 && (int)DockHoverAnimationKind.SpotlightSweep == 5
    && (int)DockHoverAnimationKind.None == 6 && Enum.GetValues<DockHoverAnimationKind>().Length == 7,
    "Dock hover animation persistence values changed.");
Require(defaults is { DockHoverAnimation: DockHoverAnimationKind.LiquidSwell, DockHoverAnimationSpeedPercent: 100, DockHoverAnimationIntensityPercent: 100 },
    "Dock hover animation must default to today's Liquid Swell at 100%.");
Require((int)DockBackgroundKind.Transparent == 0 && (int)DockBackgroundKind.Solid == 1
    && (int)DockBackgroundKind.Mica == 2 && (int)DockBackgroundKind.MicaAlt == 3
    && (int)DockBackgroundKind.Acrylic == 4 && (int)DockBackgroundKind.AcrylicThin == 5
    && (int)DockBackgroundKind.CustomColor == 6 && (int)DockBackgroundKind.CustomAcrylic == 7,
    "Dock background persistence values changed.");
Require(defaults.DockAnchorMode == DockAnchorMode.EdgeConnected
    && (int)DockAnchorMode.EdgeConnected == 0 && (int)DockAnchorMode.Floating == 1
    && Enum.GetValues<DockAnchorMode>().Length == 2,
    "Dock Anchor Mode default or persistence values changed.");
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
    var sized = new UserSettings { DockWidth = 1800, DockHeight = 350, DockWidthPercent = 80, DockCornerRadius = 16, DockBottomSpace = 56 };
    await store.SaveAsync(sized);
    var sizedReloaded = (await store.LoadAsync()).Settings;
    Require(sizedReloaded.DockWidth == 1800 && sizedReloaded.DockHeight == 350
        && sizedReloaded.DockWidthPercent == 80 && sizedReloaded.DockCornerRadius == 16
        && sizedReloaded.DockBottomSpace == 56 && new UserSettings().DockBottomSpace == 0,
        "Dock dimensions must survive storage independently of legacy icon size.");
    Require(new UserSettings { DockIconSize = 48 }.DockHeight == 336
        && new UserSettings { DockIconSize = 48 }.DockWidth == 1248,
        "Missing dimensions must inherit the old proportional Dock size.");
    foreach (var invalidSize in new[]
    {
        sized with { DockWidthPercent = double.NaN }, sized with { DockWidthPercent = 101 },
        sized with { DockCornerRadius = -1 }, sized with { DockCornerRadius = 61 },
        sized with { DockBottomSpace = double.NaN }, sized with { DockBottomSpace = -1 }, sized with { DockBottomSpace = 201 },
        sized with { DockWidth = double.NaN }, sized with { DockWidth = 0 },
        sized with { DockWidth = 7681 }, sized with { DockHeight = double.PositiveInfinity },
        sized with { DockHeight = 223 }, sized with { DockHeight = 449 }
    })
    {
        try { await store.SaveAsync(invalidSize); throw new Exception("Invalid Dock dimensions were saved."); }
        catch (InvalidDataException) { }
    }
    var saved = new UserSettings
    {
        Layout = LayoutMode.Shelf, BubbleAppearance = BubbleAppearance.Hexagon,
        BubbleHorizontalPosition = 0.25, BubbleVerticalPosition = 0.75,
        DockIconSize = 48, DockHorizontalPosition = 0.25, DockBottomOffset = 180, DockBackground = DockBackgroundKind.Solid,
        DockShadow = true, DockShadowOpacity = 0.35
    };
    await store.SaveAsync(saved);
    var loaded = (await store.LoadAsync()).Settings;
    Require(loaded.BubbleAppearance == BubbleAppearance.Hexagon, "Round trip lost Hexagon appearance.");
    Require(loaded.Layout == LayoutMode.Shelf, "Round trip lost Layout.");
    Require(loaded.BubbleHorizontalPosition == 0.25, "Round trip lost horizontal bubble position.");
    Require(loaded.BubbleVerticalPosition == 0.75, "Round trip lost vertical bubble position.");
    Require(loaded.DockIconSize == 48 && loaded.DockHorizontalPosition == 0.25 && loaded.DockBottomOffset == 180
        && loaded.DockBackground == DockBackgroundKind.Solid && loaded.DockShadow && loaded.DockShadowOpacity == 0.35,
        "Round trip lost dock preferences or changed them with saved bubble placement.");
    Require(loaded.BottomOffset == defaults.BottomOffset && loaded.HorizontalPosition == defaults.HorizontalPosition,
        "Dock preferences must stay independent of Shelf placement.");

    var dockPath = Path.Combine(settingsRoot, "dock.json");
    var dockStore = new JsonSettingsStore(dockPath);
    await dockStore.LoadAsync();
    var dockSaved = new UserSettings
    {
        Layout = LayoutMode.Dock, DockStyle = DockStyle.Connected, DockIconSize = 32, DockHorizontalPosition = 0, DockBottomOffset = 0,
        DockAnchorMode = DockAnchorMode.Floating,
        DockShadow = true, DockShadowOpacity = 0.75,
        HorizontalPosition = 0.3, BubbleHorizontalPosition = 0.2
    };
    await dockStore.SaveAsync(dockSaved);
    var dockLoaded = (await dockStore.LoadAsync()).Settings;
    Require(dockLoaded.DockStyle == DockStyle.Connected && dockLoaded.Layout == LayoutMode.Dock && dockLoaded.DockIconSize == 32
        && dockLoaded.DockHorizontalPosition == 0 && dockLoaded.DockBottomOffset == 0
        && dockLoaded.DockAnchorMode == DockAnchorMode.Floating
        && dockLoaded.DockShadow && dockLoaded.DockShadowOpacity == 0.75
        && dockLoaded.HorizontalPosition == 0.3 && dockLoaded.BubbleHorizontalPosition == 0.2,
        "Dock layout (value 2), Anchor Mode and minimum dock preferences must round-trip without disturbing Shelf/Bubble placement.");
    Require(dockSaved with { DockAnchorMode = DockAnchorMode.EdgeConnected } is { DockStyle: DockStyle.Connected }
        && dockSaved with { DockAnchorMode = DockAnchorMode.Floating } == dockSaved
        && dockSaved != dockSaved with { DockAnchorMode = DockAnchorMode.EdgeConnected },
        "Dock Anchor Mode must survive record clone/with and equality paths.");

    var visPath = Path.Combine(settingsRoot, "visibility.json");
    var visStore = new JsonSettingsStore(visPath);
    await visStore.LoadAsync();
    var visSaved = new UserSettings
    {
        Layout = LayoutMode.Dock,
        DockAppearanceAnimation = DockVisibilityAnimationKind.Cascade,
        DockDisappearanceAnimation = DockVisibilityAnimationKind.LiquidFormation,
        DockVisibilityAnimationSpeedPercent = 150,
        DockVisibilityAnimationIntensityPercent = 75,
        DockRespectReducedMotion = false,
        DockIdleAnimation = DockIdleAnimationKind.Liquid,
        TitleFontFamily = "Courier New",
        TitleSizePercent = 145
    };
    await visStore.SaveAsync(visSaved);
    var visLoaded = (await visStore.LoadAsync()).Settings;
    Require(visLoaded.DockAppearanceAnimation == DockVisibilityAnimationKind.Cascade
        && visLoaded.DockDisappearanceAnimation == DockVisibilityAnimationKind.LiquidFormation
        && Math.Abs(visLoaded.DockVisibilityAnimationSpeedPercent - 150) < 0.0001
        && Math.Abs(visLoaded.DockVisibilityAnimationIntensityPercent - 75) < 0.0001
        && !visLoaded.DockRespectReducedMotion
        && visLoaded.DockIdleAnimation == DockIdleAnimationKind.Liquid
        && visLoaded.TitleFontFamily == "Courier New" && visLoaded.TitleSizePercent == 145
        && new UserSettings() is { TitleFontFamily: null, TitleSizePercent: 100 },
        "Title font, Dock visibility and idle animation settings must round-trip.");
    var autoHidePath = Path.Combine(settingsRoot, "smart-auto-hide.json");
    var autoHideStore = new JsonSettingsStore(autoHidePath);
    await autoHideStore.LoadAsync();
    await autoHideStore.SaveAsync(new UserSettings { DockSmartAutoHide = true });
    var autoHideOn = await autoHideStore.LoadAsync();
    Require(autoHideOn.CanSave && autoHideOn.Settings.DockSmartAutoHide, "Smart Auto-Hide must round-trip as enabled.");
    await autoHideStore.SaveAsync(autoHideOn.Settings with { DockSmartAutoHide = false });
    var autoHideOff = await autoHideStore.LoadAsync();
    Require(autoHideOff.CanSave && !autoHideOff.Settings.DockSmartAutoHide, "Smart Auto-Hide must round-trip as disabled.");
    await autoHideStore.SaveAsync(new UserSettings { SoundEffectsEnabled = true, SoundEffectsVolumePercent = 35, HoverSoundEnabled = false,
        SoundPack = "glass", Sounds = new() { Launch = "zen/drop" }, DockShowSoundEnabled = true });
    var sounds = await autoHideStore.LoadAsync();
    Require(sounds.CanSave && sounds.Settings is { SoundEffectsEnabled: true, SoundEffectsVolumePercent: 35, HoverSoundEnabled: false,
            SoundPack: "glass", Sounds.Launch: "zen/drop", Sounds.Hover: "game-shelf/hover", DockShowSoundEnabled: true },
        "Sound settings must round-trip.");
    foreach (var kind in Enum.GetValues<DockIdleAnimationKind>())
    {
        await visStore.SaveAsync(visSaved with { DockIdleAnimation = kind });
        var savedIdle = await visStore.LoadAsync();
        Require(savedIdle.CanSave && savedIdle.Settings.DockIdleAnimation == kind,
            $"Dock idle animation {kind} must round-trip.");
    }
    foreach (var kind in Enum.GetValues<DockHoverAnimationKind>())
    {
        await visStore.SaveAsync(visSaved with { DockHoverAnimation = kind, DockHoverAnimationSpeedPercent = 175, DockHoverAnimationIntensityPercent = 60 });
        var savedHover = await visStore.LoadAsync();
        Require(savedHover.CanSave && savedHover.Settings.DockHoverAnimation == kind
            && savedHover.Settings is { DockHoverAnimationSpeedPercent: 175, DockHoverAnimationIntensityPercent: 60 },
            $"Dock hover animation {kind} must round-trip.");
    }
    var reverseSaved = visSaved with { DockDisappearanceAnimation = null };
    await visStore.SaveAsync(reverseSaved);
    var reverseLoaded = (await visStore.LoadAsync()).Settings;
    Require(reverseLoaded.DockDisappearanceAnimation is null && reverseLoaded.DockAppearanceAnimation == DockVisibilityAnimationKind.Cascade,
        "Dock disappearance Match Appearance (null) must round-trip.");

    foreach (var retiredValue in new[] { 4, 7, 9, 10, 11 })
    {
        var retiredPath = Path.Combine(settingsRoot, $"retired-vis-{retiredValue}.json");
        var raw = $"{{\"version\":1,\"dockAppearanceAnimation\":{retiredValue},\"dockDisappearanceAnimation\":{retiredValue}}}";
        await File.WriteAllTextAsync(retiredPath, raw);
        var migrated = await new JsonSettingsStore(retiredPath).LoadAsync();
        Require(migrated.CanSave
            && migrated.Settings.DockAppearanceAnimation == DockVisibilityAnimationKind.Unfold
            && migrated.Settings.DockDisappearanceAnimation is null
            && await File.ReadAllTextAsync(retiredPath) == raw,
            $"Retired visibility value {retiredValue} must migrate safely to Unfold / Match Appearance and remain savable.");
    }
    foreach (var invalidVis in new[] { -1, 13, 999 })
    {
        var invalidVisPath = Path.Combine(settingsRoot, $"invalid-vis-{invalidVis}.json");
        var raw = $"{{\"version\":1,\"dockAppearanceAnimation\":{invalidVis},\"dockDisappearanceAnimation\":{invalidVis}}}";
        await File.WriteAllTextAsync(invalidVisPath, raw);
        var rejected = await new JsonSettingsStore(invalidVisPath).LoadAsync();
        Require(!rejected.CanSave
            && await File.ReadAllTextAsync(invalidVisPath) == raw,
            $"Unknown non-retired visibility value {invalidVis} must stay rejected read-only.");
    }

    foreach (var bad in new[]
    {
        visSaved with { DockAppearanceAnimation = (DockVisibilityAnimationKind)999 },
        visSaved with { DockDisappearanceAnimation = (DockVisibilityAnimationKind)999 },
        visSaved with { DockAppearanceAnimation = (DockVisibilityAnimationKind)4 },
        visSaved with { SoundEffectsVolumePercent = -1 },
        visSaved with { SoundPack = "" },
        visSaved with { SoundPack = "../pack" },
        visSaved with { Sounds = null! },
        visSaved with { Sounds = new() { Hover = null! } },
        visSaved with { Sounds = new() { Hover = "hover" } },
        visSaved with { Sounds = new() { Hover = "../secret/hover" } },
        visSaved with { SoundEffectsVolumePercent = 101 },
        visSaved with { SoundEffectsVolumePercent = double.NaN },
        visSaved with { TitleFontFamily = " " },
        visSaved with { TitleSizePercent = 74 },
        visSaved with { TitleSizePercent = 201 },
        visSaved with { TitleSizePercent = double.NaN },
        visSaved with { TitleFontFamily = "file:///C:/fonts/#Other" },
        visSaved with { TitleFontFamily = new string('a', 129) },
        visSaved with { DockHoverAnimation = (DockHoverAnimationKind)(-1) },
        visSaved with { DockHoverAnimation = (DockHoverAnimationKind)7 },
        visSaved with { DockHoverAnimationSpeedPercent = 49 },
        visSaved with { DockHoverAnimationSpeedPercent = 201 },
        visSaved with { DockHoverAnimationSpeedPercent = double.NaN },
        visSaved with { DockHoverAnimationIntensityPercent = 49 },
        visSaved with { DockHoverAnimationIntensityPercent = 151 },
        visSaved with { DockHoverAnimationIntensityPercent = double.NaN },
        visSaved with { DockIdleAnimation = (DockIdleAnimationKind)(-1) },
        visSaved with { DockIdleAnimation = (DockIdleAnimationKind)5 },
        visSaved with { DockIdleAnimation = (DockIdleAnimationKind)99 },
        visSaved with { DockVisibilityAnimationSpeedPercent = 49 },
        visSaved with { DockVisibilityAnimationSpeedPercent = 201 },
        visSaved with { DockVisibilityAnimationSpeedPercent = double.NaN },
        visSaved with { DockVisibilityAnimationIntensityPercent = 49 },
        visSaved with { DockVisibilityAnimationIntensityPercent = 151 },
        visSaved with { DockVisibilityAnimationIntensityPercent = double.PositiveInfinity },
    })
    {
        try { bad.Validate(); throw new Exception("Invalid dock visibility/idle animation settings were accepted."); }
        catch (InvalidDataException) { }
    }
    foreach (var badIdleJson in new[]
    {
        "{\"version\":1,\"dockIdleAnimation\":-1}",
        "{\"version\":1,\"dockIdleAnimation\":5}",
        "{\"version\":1,\"dockIdleAnimation\":99}"
    })
    {
        var badIdlePath = Path.Combine(settingsRoot, "invalid-idle-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(badIdlePath, badIdleJson);
        var invalidIdle = await new JsonSettingsStore(badIdlePath).LoadAsync();
        Require(!invalidIdle.CanSave
            && invalidIdle.Settings.DockIdleAnimation == DockIdleAnimationKind.None
            && await File.ReadAllTextAsync(badIdlePath) == badIdleJson,
            "Invalid DockIdleAnimation values must normalize to None and preserve data read-only.");
    }

    var legacyPath = Path.Combine(settingsRoot, "legacy.json");
    await File.WriteAllTextAsync(legacyPath, "{\"version\":1}");
    var legacy = (await new JsonSettingsStore(legacyPath).LoadAsync()).Settings;
    Require(legacy.DockStyle == DockStyle.Separate, "Legacy settings must keep Separate Dock styling.");
    Require(legacy.Layout == LayoutMode.Shelf, "Legacy settings must default to Shelf.");
    Require(legacy.BubbleHorizontalPosition == 1 && legacy.BubbleVerticalPosition == 0, "Legacy settings must default bubble placement to (1,0).");
    Require(legacy.DockIconSize == 40 && legacy.DockHorizontalPosition == 0.5 && legacy.DockBottomOffset == 12
        && legacy.DockBackground == DockBackgroundKind.Mica && !legacy.DockShadow && legacy.DockShadowOpacity == 0.5
        && legacy.DockAnchorMode == DockAnchorMode.EdgeConnected,
        "Legacy settings without dock fields must receive dock defaults.");
    foreach (var retiredCoverValue in new[] { 0, 1 })
    {
        var retiredCoverPath = Path.Combine(settingsRoot, $"retired-cover-{retiredCoverValue}.json");
        await File.WriteAllTextAsync(retiredCoverPath,
            $"{{\"version\":1,\"layout\":2,\"dockAnchorMode\":1,\"dockCoverMode\":{retiredCoverValue},\"dockHorizontalPosition\":0.25}}");
        var retiredCoverLoaded = await new JsonSettingsStore(retiredCoverPath).LoadAsync();
        Require(retiredCoverLoaded.CanSave
            && retiredCoverLoaded.Settings.Layout == LayoutMode.Dock
            && retiredCoverLoaded.Settings.DockAnchorMode == DockAnchorMode.Floating
            && retiredCoverLoaded.Settings.DockHorizontalPosition == 0.25,
            $"Legacy settings containing dockCoverMode={retiredCoverValue} must load cleanly and preserve other preferences.");
    }
    foreach (var badMode in new UserSettings[]
    {
        new() { DockAnchorMode = (DockAnchorMode)(-1) }, new() { DockAnchorMode = (DockAnchorMode)2 },
        new() { DockAnchorMode = (DockAnchorMode)99 }
    })
    {
        try { badMode.Validate(); throw new Exception("Expected Dock Anchor Mode validation failure."); }
        catch (InvalidDataException) { }
    }
    foreach (var badModeJson in new[]
    {
        "{\"version\":1,\"dockAnchorMode\":-1}", "{\"version\":1,\"dockAnchorMode\":2}",
        "{\"version\":1,\"dockAnchorMode\":99}"
    })
    {
        var badModePath = Path.Combine(settingsRoot, "invalid-mode-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(badModePath, badModeJson);
        var invalidMode = await new JsonSettingsStore(badModePath).LoadAsync();
        Require(!invalidMode.CanSave
            && invalidMode.Settings.DockAnchorMode == DockAnchorMode.EdgeConnected
            && await File.ReadAllTextAsync(badModePath) == badModeJson,
            "Invalid Dock Anchor Mode values must normalize to safe defaults and preserve data read-only.");
    }
    Require(legacy.DockAppearanceAnimation == DockVisibilityAnimationKind.Unfold
        && legacy.DockDisappearanceAnimation is null
        && legacy.DockVisibilityAnimationSpeedPercent == 100
        && legacy.DockVisibilityAnimationIntensityPercent == 100
        && legacy.DockRespectReducedMotion
        && legacy.DockHoverAnimation == DockHoverAnimationKind.LiquidSwell
        && legacy.DockIdleAnimation == DockIdleAnimationKind.None && !legacy.DockSmartAutoHide
        && legacy is { SoundEffectsEnabled: false, SoundEffectsVolumePercent: 50, HoverSoundEnabled: true },
        "Legacy settings without visibility/idle animation fields must receive defaults.");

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
        await File.WriteAllTextAsync(oldPath, "{\"version\":" + version + ",\"layout\":1,\"horizontalPosition\":0.3,\"bottomOffset\":40,\"bubbleHorizontalPosition\":0.2,\"bubbleVerticalPosition\":0.8,\"dockIconSize\":52,\"dockHorizontalPosition\":0.4,\"dockBottomOffset\":90}");
        var oldStore = new JsonSettingsStore(oldPath);
        var migrated = await oldStore.LoadAsync();
        Require(migrated.CanSave && migrated.Settings.BubbleAppearance == BubbleAppearance.Circle
            && migrated.Settings.Layout == LayoutMode.Shelf && migrated.Settings.HorizontalPosition == 0.3
            && migrated.Settings.BottomOffset == 40 && migrated.Settings.BubbleHorizontalPosition == 0.2
            && migrated.Settings.BubbleVerticalPosition == 0.8
            && migrated.Settings.DockIconSize == 52 && migrated.Settings.DockHorizontalPosition == 0.4
            && migrated.Settings.DockBottomOffset == 90
            && !migrated.Settings.DockShadow && migrated.Settings.DockShadowOpacity == 0.5,
            "Migration lost appearance defaults, existing positions or dock preferences.");
        await oldStore.SaveAsync(migrated.Settings);
        var migratedReloaded = (await oldStore.LoadAsync()).Settings;
        Require(migratedReloaded.BubbleAppearance == BubbleAppearance.Circle
            && migratedReloaded.HorizontalPosition == 0.3 && migratedReloaded.BottomOffset == 40
            && migratedReloaded.BubbleHorizontalPosition == 0.2 && migratedReloaded.BubbleVerticalPosition == 0.8
            && migratedReloaded.DockIconSize == 52 && migratedReloaded.DockHorizontalPosition == 0.4
            && migratedReloaded.DockBottomOffset == 90
            && !migratedReloaded.DockShadow && migratedReloaded.DockShadowOpacity == 0.5,
            "Circle round trip failed or altered existing dock preferences.");
    }
    // Retired Carousel value 3 must load as Shelf, keep other preferences and remain saveable.
    foreach (var version in new[] { 0, 1 })
    {
        var retiredPath = Path.Combine(settingsRoot, $"carousel-v{version}.json");
        await File.WriteAllTextAsync(retiredPath, "{\"version\":" + version + ",\"layout\":3,\"horizontalPosition\":0.3,\"bottomOffset\":40,\"dockIconSize\":52,\"dockHorizontalPosition\":0.4,\"dockBottomOffset\":90}");
        var retiredStore = new JsonSettingsStore(retiredPath);
        var retired = await retiredStore.LoadAsync();
        Require(retired.CanSave && retired.Settings.Layout == LayoutMode.Shelf && retired.Settings.Version == 1
            && retired.Settings.HorizontalPosition == 0.3 && retired.Settings.BottomOffset == 40
            && retired.Settings.DockIconSize == 52 && retired.Settings.DockHorizontalPosition == 0.4 && retired.Settings.DockBottomOffset == 90,
            "Retired Carousel layout value 3 must migrate to Shelf while keeping other preferences and saving enabled.");
        await retiredStore.SaveAsync(retired.Settings);
        var retiredReloaded = (await retiredStore.LoadAsync()).Settings;
        Require(retiredReloaded.Layout == LayoutMode.Shelf && retiredReloaded.HorizontalPosition == 0.3 && retiredReloaded.DockIconSize == 52,
            "Saving after retired Carousel migration must preserve Shelf and other preferences.");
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

    // Missing Dock fields receive defaults when older settings are loaded and saved,
    // without disturbing existing Shelf/Bubble preferences.
    var missingDockPath = Path.Combine(settingsRoot, "missing-dock.json");
    await File.WriteAllTextAsync(missingDockPath, "{\"version\":1,\"layout\":1,\"horizontalPosition\":0.3,\"bottomOffset\":40,\"bubbleHorizontalPosition\":0.2,\"bubbleVerticalPosition\":0.8}");
    var missingDockStore = new JsonSettingsStore(missingDockPath);
    var missingDock = await missingDockStore.LoadAsync();
    Require(missingDock.CanSave && missingDock.Settings.Layout == LayoutMode.Shelf
        && missingDock.Settings.HorizontalPosition == 0.3 && missingDock.Settings.BottomOffset == 40
        && missingDock.Settings.BubbleHorizontalPosition == 0.2 && missingDock.Settings.BubbleVerticalPosition == 0.8
        && missingDock.Settings.DockIconSize == 40 && missingDock.Settings.DockHorizontalPosition == 0.5
        && missingDock.Settings.DockBottomOffset == 12 && missingDock.Settings.DockBackground == DockBackgroundKind.Mica
        && missingDock.Settings.DockAnchorMode == DockAnchorMode.EdgeConnected
        && !missingDock.Settings.DockShadow && missingDock.Settings.DockShadowOpacity == 0.5,
        "Settings without Dock fields must default Dock preferences while preserving existing fields.");
    await missingDockStore.SaveAsync(missingDock.Settings);
    var missingDockReloaded = (await missingDockStore.LoadAsync()).Settings;
    Require(missingDockReloaded.Layout == LayoutMode.Shelf
        && missingDockReloaded.HorizontalPosition == 0.3 && missingDockReloaded.BottomOffset == 40
        && missingDockReloaded.BubbleHorizontalPosition == 0.2 && missingDockReloaded.BubbleVerticalPosition == 0.8
        && missingDockReloaded.DockIconSize == 40 && missingDockReloaded.DockHorizontalPosition == 0.5
        && missingDockReloaded.DockBottomOffset == 12 && missingDockReloaded.DockBackground == DockBackgroundKind.Mica
        && missingDockReloaded.DockAnchorMode == DockAnchorMode.EdgeConnected
        && !missingDockReloaded.DockShadow && missingDockReloaded.DockShadowOpacity == 0.5,
        "Saving migrated settings must preserve existing fields and store default Dock preferences.");

    // Dock preferences: inclusive bounds validate; out-of-range and non-finite values are rejected.
    foreach (var dock in new[]
    {
        new UserSettings { DockIconSize = 32, DockHorizontalPosition = 0, DockBottomOffset = 0 },
        new UserSettings { DockIconSize = 64, DockHorizontalPosition = 1, DockBottomOffset = 200 },
        new UserSettings { DockIconSize = 40, DockHorizontalPosition = 0.5, DockBottomOffset = 12 },
        new UserSettings { DockShadow = true, DockShadowOpacity = 0 },
        new UserSettings { DockShadow = true, DockShadowOpacity = 1 }
    })
        dock.Validate();
    foreach (var badDock in new UserSettings[]
    {
        new() { DockIconSize = 31.9 }, new() { DockIconSize = 64.1 },
        new() { DockIconSize = double.NaN }, new() { DockIconSize = double.PositiveInfinity },
        new() { DockIconSize = double.NegativeInfinity },
        new() { DockHorizontalPosition = -0.01 }, new() { DockHorizontalPosition = 1.01 },
        new() { DockHorizontalPosition = double.NaN }, new() { DockHorizontalPosition = double.PositiveInfinity },
        new() { DockBottomOffset = -0.1 }, new() { DockBottomOffset = 200.1 },
        new() { DockBottomOffset = double.NaN }, new() { DockBottomOffset = double.NegativeInfinity },
        new() { DockShadowOpacity = -0.01 }, new() { DockShadowOpacity = 1.01 },
        new() { DockShadowOpacity = double.NaN }, new() { DockShadowOpacity = double.PositiveInfinity },
        new() { DockShadowOpacity = double.NegativeInfinity }
    })
    {
        try { badDock.Validate(); throw new Exception("Expected dock validation failure."); }
        catch (InvalidDataException) { }
    }
    foreach (var badDockJson in new[]
    {
        "{\"version\":1,\"dockIconSize\":31}", "{\"version\":1,\"dockIconSize\":65}",
        "{\"version\":1,\"dockIconSize\":\"NaN\"}", "{\"version\":1,\"dockIconSize\":1e400}",
        "{\"version\":1,\"dockHorizontalPosition\":-0.1}", "{\"version\":1,\"dockHorizontalPosition\":1.1}",
        "{\"version\":1,\"dockBottomOffset\":-1}", "{\"version\":1,\"dockBottomOffset\":201}",
        "{\"version\":1,\"dockShadowOpacity\":-0.1}", "{\"version\":1,\"dockShadowOpacity\":1.1}"
    })
    {
        var badDockPath = Path.Combine(settingsRoot, "invalid-dock-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(badDockPath, badDockJson);
        var invalidDock = await new JsonSettingsStore(badDockPath).LoadAsync();
        Require(!invalidDock.CanSave && invalidDock.Settings.DockIconSize == 40
            && invalidDock.Settings.DockHorizontalPosition == 0.5 && invalidDock.Settings.DockBottomOffset == 12
            && !invalidDock.Settings.DockShadow && invalidDock.Settings.DockShadowOpacity == 0.5
            && await File.ReadAllTextAsync(badDockPath) == badDockJson,
            "Malformed dock values must preserve data read-only with safe defaults.");
    }

    // Dock background: every kind and customization field round-trips; legacy frosted-glass migrates.
    var backgroundStore = new JsonSettingsStore(Path.Combine(settingsRoot, "dock-background.json"));
    await backgroundStore.LoadAsync();
    foreach (var kind in Enum.GetValues<DockBackgroundKind>())
    {
        await backgroundStore.SaveAsync(new UserSettings { DockBackground = kind, DockBackgroundCustomColor = "#A1B2C3",
            DockBackgroundCustomOpacity = 0.25, DockBackgroundCustomTintColor = "#FEDCBA",
            DockBackgroundCustomTintOpacity = 0.33, DockBackgroundCustomLuminosity = 0.9 });
        var backgroundLoaded = (await backgroundStore.LoadAsync()).Settings;
        Require(backgroundLoaded.DockBackground == kind && backgroundLoaded.DockBackgroundCustomColor == "#A1B2C3"
            && backgroundLoaded.DockBackgroundCustomOpacity == 0.25 && backgroundLoaded.DockBackgroundCustomTintColor == "#FEDCBA"
            && backgroundLoaded.DockBackgroundCustomTintOpacity == 0.33 && backgroundLoaded.DockBackgroundCustomLuminosity == 0.9,
            $"Dock background {kind} and its customization fields must round-trip.");
    }
    foreach (var (legacyFrosted, expected) in new[] { (true, DockBackgroundKind.Mica), (false, DockBackgroundKind.Solid) })
    {
        var legacyBackgroundPath = Path.Combine(settingsRoot, $"legacy-background-{legacyFrosted}.json");
        await File.WriteAllTextAsync(legacyBackgroundPath, "{\"version\":1,\"dockFrostedGlass\":" + legacyFrosted.ToString().ToLowerInvariant() + "}");
        var legacyBackground = (await new JsonSettingsStore(legacyBackgroundPath).LoadAsync()).Settings;
        Require(legacyBackground.DockBackground == expected,
            $"Legacy dockFrostedGlass={legacyFrosted} must migrate to {expected}.");
    }
    foreach (var (json, expected) in new[]
    {
        ("{\"version\":1,\"dockFrostedGlass\":true,\"dockBackground\":0}", DockBackgroundKind.Transparent),
        ("{\"version\":1,\"dockFrostedGlass\":false,\"dockBackground\":2}", DockBackgroundKind.Mica)
    })
    {
        var bothPath = Path.Combine(settingsRoot, "background-both-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(bothPath, json);
        var both = (await new JsonSettingsStore(bothPath).LoadAsync()).Settings;
        Require(both.DockBackground == expected, "An explicit dockBackground must take precedence over dockFrostedGlass.");
    }
    foreach (var badBackground in new UserSettings[]
    {
        new() { DockBackground = (DockBackgroundKind)(-1) }, new() { DockBackground = (DockBackgroundKind)8 },
        new() { DockBackground = (DockBackgroundKind)99 },
        new() { DockBackgroundCustomColor = null! }, new() { DockBackgroundCustomColor = "" },
        new() { DockBackgroundCustomColor = "red" }, new() { DockBackgroundCustomColor = "#12345" },
        new() { DockBackgroundCustomColor = "#GGGGGG" }, new() { DockBackgroundCustomColor = "101214" },
        new() { DockBackgroundCustomTintColor = null! }, new() { DockBackgroundCustomTintColor = "" },
        new() { DockBackgroundCustomTintColor = "red" }, new() { DockBackgroundCustomTintColor = "#12345" },
        new() { DockBackgroundCustomTintColor = "#GGGGGG" }, new() { DockBackgroundCustomTintColor = "101214" },
        new() { DockBackgroundCustomOpacity = -0.01 }, new() { DockBackgroundCustomOpacity = 1.01 },
        new() { DockBackgroundCustomOpacity = double.NaN }, new() { DockBackgroundCustomOpacity = double.PositiveInfinity },
        new() { DockBackgroundCustomOpacity = double.NegativeInfinity },
        new() { DockBackgroundCustomTintOpacity = -0.01 }, new() { DockBackgroundCustomTintOpacity = 1.01 },
        new() { DockBackgroundCustomTintOpacity = double.NaN }, new() { DockBackgroundCustomTintOpacity = double.PositiveInfinity },
        new() { DockBackgroundCustomTintOpacity = double.NegativeInfinity },
        new() { DockBackgroundCustomLuminosity = -0.01 }, new() { DockBackgroundCustomLuminosity = 1.01 },
        new() { DockBackgroundCustomLuminosity = double.NaN }, new() { DockBackgroundCustomLuminosity = double.PositiveInfinity },
        new() { DockBackgroundCustomLuminosity = double.NegativeInfinity }
    })
    {
        try { badBackground.Validate(); throw new Exception("Expected dock background validation failure."); }
        catch (InvalidDataException) { }
    }
    foreach (var goodBackground in new UserSettings[]
    {
        new() { DockBackgroundCustomOpacity = 0, DockBackgroundCustomTintOpacity = 1, DockBackgroundCustomLuminosity = 0 },
        new() { DockBackgroundCustomOpacity = 1, DockBackgroundCustomTintOpacity = 0, DockBackgroundCustomLuminosity = 1 },
        new() { DockBackgroundCustomColor = "#80112233", DockBackgroundCustomTintColor = "#abcdef" }
    })
        goodBackground.Validate();
    foreach (var badBackgroundJson in new[]
    {
        "{\"version\":1,\"dockBackground\":99}", "{\"version\":1,\"dockBackground\":-1}",
        "{\"version\":1,\"dockBackgroundCustomColor\":\"red\"}", "{\"version\":1,\"dockBackgroundCustomOpacity\":1.1}",
        "{\"version\":1,\"dockBackgroundCustomLuminosity\":-0.1}"
    })
    {
        var badBackgroundPath = Path.Combine(settingsRoot, "invalid-background-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(badBackgroundPath, badBackgroundJson);
        var invalidBackground = await new JsonSettingsStore(badBackgroundPath).LoadAsync();
        Require(!invalidBackground.CanSave && invalidBackground.Settings.DockBackground == DockBackgroundKind.Mica
            && await File.ReadAllTextAsync(badBackgroundPath) == badBackgroundJson,
            "Invalid dock background values must preserve data read-only with safe defaults.");
    }

    // Dock launch animation: defaults, stable enum values, round-trips, legacy defaults, rejection.
    Require(defaults.DockLaunchAnimation == DockLaunchAnimationKind.SpringBounce
        && defaults.DockLaunchAnimationSpeed == 1.0 && defaults.DockLaunchAnimationIntensity == 1.0
        && defaults.DockLaunchAnimationColor == "#E11421"
        && defaults.DockAuroraColorMode == DockAuroraColorMode.Rgb
        && defaults.DockAuroraColorMovement == DockAuroraColorMovement.Flowing
        && defaults.DockAuroraBrightness == 1.0
        && defaults.DockAuroraGlowHeight is >= 60 and <= 100
        && defaults.DockAuroraMorphIntensity == 1.0
        && defaults.DockAuroraCustomColor1 == UserSettings.DefaultDockAuroraCustomColor1
        && defaults.DockAuroraCustomColor2 == UserSettings.DefaultDockAuroraCustomColor2
        && defaults.DockAuroraCustomColor3 == UserSettings.DefaultDockAuroraCustomColor3
        && defaults.Version == 1,
        "Launch/Aurora animation defaults must match the documented settings at schema version 1.");
    Require((int)DockLaunchAnimationKind.SpringBounce == 0 && (int)DockLaunchAnimationKind.Ripple == 2
        && (int)DockLaunchAnimationKind.EnergyCharge == 4 && (int)DockLaunchAnimationKind.Spotlight == 6
        && (int)DockLaunchAnimationKind.Shimmer == 10 && (int)DockLaunchAnimationKind.None == 11
        && (int)DockLaunchAnimationKind.AuroraLiquidMorph == 12 && (int)DockLaunchAnimationKind.AuroraDissolve == 13
        && Enum.GetValues<DockLaunchAnimationKind>().Length == 8,
        "Launch animation persistence values/order changed.");
    var launchAnimStore = new JsonSettingsStore(Path.Combine(settingsRoot, "launch-animation.json"));
    await launchAnimStore.LoadAsync();
    foreach (var kind in Enum.GetValues<DockLaunchAnimationKind>())
    {
        await launchAnimStore.SaveAsync(new UserSettings
        {
            DockLaunchAnimation = kind, DockLaunchAnimationSpeed = 1.75,
            DockLaunchAnimationIntensity = 0.6, DockLaunchAnimationColor = "#80112233",
            DockAuroraColorMode = DockAuroraColorMode.CustomColors,
            DockAuroraColorMovement = DockAuroraColorMovement.Breathing,
            DockAuroraBrightness = 1.25, DockAuroraGlowHeight = 96, DockAuroraMorphIntensity = 1.35,
            DockAuroraCustomColor1 = "#112233", DockAuroraCustomColor2 = "#445566", DockAuroraCustomColor3 = "#778899"
        });
        var loadedAnim = (await launchAnimStore.LoadAsync()).Settings;
        Require(loadedAnim.DockLaunchAnimation == kind && loadedAnim.DockLaunchAnimationSpeed == 1.75
            && loadedAnim.DockLaunchAnimationIntensity == 0.6 && loadedAnim.DockLaunchAnimationColor == "#80112233"
            && loadedAnim.DockAuroraColorMode == DockAuroraColorMode.CustomColors
            && loadedAnim.DockAuroraColorMovement == DockAuroraColorMovement.Breathing
            && loadedAnim.DockAuroraBrightness == 1.25 && loadedAnim.DockAuroraGlowHeight == 96
            && loadedAnim.DockAuroraMorphIntensity == 1.35
            && loadedAnim.DockAuroraCustomColor1 == "#112233"
            && loadedAnim.DockAuroraCustomColor2 == "#445566"
            && loadedAnim.DockAuroraCustomColor3 == "#778899",
            $"Launch/Aurora animation {kind} settings must round-trip.");
    }
    var legacyAnimPath = Path.Combine(settingsRoot, "legacy-launch-animation.json");
    await File.WriteAllTextAsync(legacyAnimPath, "{\"version\":1,\"layout\":2}");
    var legacyAnim = await new JsonSettingsStore(legacyAnimPath).LoadAsync();
    Require(legacyAnim.CanSave && legacyAnim.Settings.DockLaunchAnimation == DockLaunchAnimationKind.SpringBounce
        && legacyAnim.Settings.DockLaunchAnimationSpeed == 1.0 && legacyAnim.Settings.DockLaunchAnimationIntensity == 1.0
        && legacyAnim.Settings.DockLaunchAnimationColor == "#E11421",
        "Settings without launch-animation fields must receive defaults.");
    foreach (var retiredRaw in new[] { 1, 3, 5, 7, 8, 9 })
    {
        var retiredPath = Path.Combine(settingsRoot, $"retired-launch-{retiredRaw}.json");
        await File.WriteAllTextAsync(retiredPath, $"{{\"version\":1,\"layout\":2,\"dockLaunchAnimation\":{retiredRaw},\"dockHeight\":320}}");
        var migrated = await new JsonSettingsStore(retiredPath).LoadAsync();
        Require(migrated.CanSave && migrated.Settings.DockLaunchAnimation == DockLaunchAnimationKind.SpringBounce
            && migrated.Settings.Layout == LayoutMode.Dock && migrated.Settings.DockHeight == 320,
            $"Retired launch animation value {retiredRaw} must migrate cleanly to SpringBounce while preserving other settings.");
    }
    foreach (var badAnim in new UserSettings[]
    {
        new() { DockLaunchAnimation = (DockLaunchAnimationKind)(-1) }, new() { DockLaunchAnimation = (DockLaunchAnimationKind)14 },
        new() { DockLaunchAnimationSpeed = 0.49 }, new() { DockLaunchAnimationSpeed = 2.01 },
        new() { DockLaunchAnimationSpeed = double.NaN }, new() { DockLaunchAnimationSpeed = double.PositiveInfinity },
        new() { DockLaunchAnimationIntensity = 0.49 }, new() { DockLaunchAnimationIntensity = 1.51 },
        new() { DockLaunchAnimationIntensity = double.NaN }, new() { DockLaunchAnimationIntensity = double.NegativeInfinity },
        new() { DockLaunchAnimationColor = null! }, new() { DockLaunchAnimationColor = "" },
        new() { DockLaunchAnimationColor = "red" }, new() { DockLaunchAnimationColor = "#12345" },
        new() { DockLaunchAnimationColor = "#GGGGGG" }, new() { DockLaunchAnimationColor = "E11421" },
        new() { DockAuroraColorMode = (DockAuroraColorMode)99 }, new() { DockAuroraColorMovement = (DockAuroraColorMovement)(-1) },
        new() { DockAuroraBrightness = 0.49 }, new() { DockAuroraBrightness = 1.51 }, new() { DockAuroraBrightness = double.NaN },
        new() { DockAuroraGlowHeight = 39 }, new() { DockAuroraGlowHeight = 141 }, new() { DockAuroraGlowHeight = double.PositiveInfinity },
        new() { DockAuroraMorphIntensity = 0.49 }, new() { DockAuroraMorphIntensity = 1.51 }, new() { DockAuroraMorphIntensity = double.NaN },
        new() { DockAuroraCustomColor1 = "red" }, new() { DockAuroraCustomColor2 = "" }, new() { DockAuroraCustomColor3 = "#GGGGGG" }
    })
    {
        try { badAnim.Validate(); throw new Exception("Expected launch animation validation failure."); }
        catch (InvalidDataException) { }
    }
    foreach (var goodAnim in new UserSettings[]
    {
        new() { DockLaunchAnimationSpeed = 0.5, DockLaunchAnimationIntensity = 1.5 },
        new() { DockLaunchAnimationSpeed = 2.0, DockLaunchAnimationIntensity = 0.5 },
        new() { DockLaunchAnimationColor = "#80112233" }, new() { DockLaunchAnimationColor = "#e11421" },
        new() { DockAuroraBrightness = 0.5, DockAuroraGlowHeight = 40, DockAuroraMorphIntensity = 0.5 },
        new() { DockAuroraBrightness = 1.5, DockAuroraGlowHeight = 140, DockAuroraMorphIntensity = 1.5,
            DockAuroraColorMode = DockAuroraColorMode.CustomColors, DockAuroraColorMovement = DockAuroraColorMovement.Static,
            DockAuroraCustomColor1 = "#80112233" }
    })
        goodAnim.Validate();
    foreach (var badAnimJson in new[]
    {
        "{\"version\":1,\"dockLaunchAnimation\":14}", "{\"version\":1,\"dockLaunchAnimation\":-1}",
        "{\"version\":1,\"dockLaunchAnimationSpeed\":0.4}", "{\"version\":1,\"dockLaunchAnimationIntensity\":1.6}",
        "{\"version\":1,\"dockLaunchAnimationColor\":\"red\"}",
        "{\"version\":1,\"dockAuroraColorMode\":99}", "{\"version\":1,\"dockAuroraColorMovement\":99}",
        "{\"version\":1,\"dockAuroraBrightness\":0.1}", "{\"version\":1,\"dockAuroraGlowHeight\":10}",
        "{\"version\":1,\"dockAuroraMorphIntensity\":2}", "{\"version\":1,\"dockAuroraCustomColor1\":\"bad\"}"
    })
    {
        var badAnimPath = Path.Combine(settingsRoot, "invalid-launch-animation-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(badAnimPath, badAnimJson);
        var invalidAnim = await new JsonSettingsStore(badAnimPath).LoadAsync();
        Require(!invalidAnim.CanSave && invalidAnim.Settings.DockLaunchAnimation == DockLaunchAnimationKind.SpringBounce
            && invalidAnim.Settings.DockLaunchAnimationColor == "#E11421"
            && await File.ReadAllTextAsync(badAnimPath) == badAnimJson,
            "Invalid launch animation values must preserve data read-only with safe defaults.");
    }

    // Explicit reset restores Anchor/Cover defaults and preserves archived preferences.
    var modeResetStore = new JsonSettingsStore(Path.Combine(settingsRoot, "dock-modes-reset.json"));
    await modeResetStore.LoadAsync();
    await modeResetStore.SaveAsync(new UserSettings
    {
        Layout = LayoutMode.Dock, DockStyle = DockStyle.Connected,
        DockAnchorMode = DockAnchorMode.Floating,
        DockBackground = DockBackgroundKind.Transparent
    });
    await modeResetStore.ResetAsync();
    var resetModes = (await modeResetStore.LoadAsync()).Settings;
    Require(resetModes.Layout == LayoutMode.Shelf && resetModes.DockStyle == DockStyle.Separate
        && resetModes.DockAnchorMode == DockAnchorMode.EdgeConnected
        && resetModes.DockBackground == DockBackgroundKind.Mica,
        "Reset must restore Shelf, Separate and default Anchor Mode preferences.");
    Require(Directory.GetFiles(settingsRoot, "dock-modes-reset.json.preserved-*").Length == 1,
        "Reset must preserve the previous settings file.");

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

Require(new UserSettings().DockStyle == DockStyle.Separate, "Dock style must default to Separate.");
var connectedStyleJson = System.Text.Json.JsonSerializer.Serialize(new UserSettings { DockStyle = DockStyle.Connected });
Require(System.Text.Json.JsonSerializer.Deserialize<UserSettings>(connectedStyleJson)!.DockStyle == DockStyle.Connected,
    "Connected Dock style must survive persistence.");
try
{
    (new UserSettings { DockStyle = (DockStyle)99 }).Validate();
    throw new Exception("Unknown Dock styles must be rejected.");
}
catch (InvalidDataException) { }

// ArtworkCrop defaults, validation, normalization, layout, pan and focal-preserving zoom.
{
    static void Near(double actual, double expected, string message, double tolerance = 1e-4)
        => Require(Math.Abs(actual - expected) <= tolerance, $"{message} (expected {expected:F6}, got {actual:F6})");

    var cropDefault = ArtworkCrop.Default;
    Require(cropDefault.IsDefault && cropDefault.IsValid && cropDefault.NormalizeOrNull() is null,
        "Default ArtworkCrop must be valid, default and normalize to null.");
    Require(new ArtworkCrop(0.50005, 0.49995, 1.00005).IsDefault
        && new ArtworkCrop(0.50005, 0.49995, 1.00005).NormalizeOrNull() is null,
        "Near-default ArtworkCrop must normalize to null.");
    Require(new ArtworkCrop(0.0, 0.0, 1.0).IsValid && new ArtworkCrop(1.0, 1.0, 4.0).IsValid,
        "Boundary ArtworkCrop values must be valid.");
    foreach (var bad in new[]
    {
        new ArtworkCrop(-0.01, 0.5, 1.0),
        new ArtworkCrop(1.01, 0.5, 1.0),
        new ArtworkCrop(0.5, -0.01, 1.0),
        new ArtworkCrop(0.5, 1.01, 1.0),
        new ArtworkCrop(0.5, 0.5, 0.99),
        new ArtworkCrop(0.5, 0.5, 4.01),
        new ArtworkCrop(double.NaN, 0.5, 1.0),
        new ArtworkCrop(0.5, double.PositiveInfinity, 1.0),
        new ArtworkCrop(0.5, 0.5, double.NegativeInfinity)
    })
    {
        Require(!bad.IsValid, $"Invalid ArtworkCrop was accepted: {bad}");
        Require(bad.Clamp().IsValid, $"Clamped ArtworkCrop must be valid: {bad}");
    }
    Require(new ArtworkCrop(0.25, 0.5, 1.0).RoughlyEquals(new ArtworkCrop(0.25005, 0.5, 1.0))
        && !new ArtworkCrop(0.25, 0.5, 1.0).RoughlyEquals(new ArtworkCrop(0.26, 0.5, 1.0))
        && cropDefault.RoughlyEquals(null),
        "ArtworkCrop.RoughlyEquals mismatch.");

    // 600x900 cover inside 48x428 spine viewport: baseScale = 428/900, scaledW ≈ 285.333, overhangX ≈ 237.333.
    var coverLayout = cropDefault.ComputeLayout(600, 900, 48, 428);
    Near(coverLayout.ScaledHeight, 428.0, "Cover scaled height must match viewport height.");
    Near(coverLayout.ScaledWidth, 600.0 * (428.0 / 900.0), "Cover scaled width mismatch.");
    Near(coverLayout.OverhangX, coverLayout.ScaledWidth - 48.0, "Cover horizontal overhang mismatch.");
    Near(coverLayout.OverhangY, 0.0, "Cover vertical overhang must be zero at zoom 1.");
    Near(coverLayout.ImageLeft, -coverLayout.OverhangX * 0.5, "Center cover crop must center horizontally.");
    Near(coverLayout.ViewboxWidth, 48.0 / coverLayout.ScaledWidth, "Cover viewbox width mismatch.");
    Near(coverLayout.ViewboxHeight, 1.0, "Cover viewbox height mismatch.");
    Near(coverLayout.ViewboxX, (1.0 - coverLayout.ViewboxWidth) * 0.5, "Center cover viewbox X mismatch.");
    Require(coverLayout.CanPanX && !coverLayout.CanPanY, "Cover should pan horizontally only at zoom 1.");

    // Landscape 1920x1080 inside 48x428.
    var wideLayout = new ArtworkCrop(0.0, 0.5, 1.0).ComputeLayout(1920, 1080, 48, 428);
    Near(wideLayout.ImageLeft, 0.0, "Left-edge landscape crop must align left edge to 0.");
    Near(wideLayout.ViewboxX, 0.0, "Left-edge landscape viewbox X must be 0.");
    Require(wideLayout.CanPanX && !wideLayout.CanPanY, "Landscape should pan horizontally only.");

    // Tall 40x900 inside 48x428: scales to fill width, overhangs vertically.
    var tallLayout = new ArtworkCrop(0.5, 1.0, 1.0).ComputeLayout(40, 900, 48, 428);
    Near(tallLayout.ScaledWidth, 48.0, "Tall scaled width must match viewport width.");
    Require(tallLayout.OverhangY > 0.5 && !tallLayout.CanPanX && tallLayout.CanPanY, "Tall image should pan vertically only.");
    Near(tallLayout.ImageTop, -tallLayout.OverhangY, "Bottom-edge tall crop must align bottom edge.");

    // Exact 48x428 at zoom 1 cannot pan; at zoom 2 can pan both axes.
    var exactLayout = cropDefault.ComputeLayout(48, 428, 48, 428);
    Require(!exactLayout.CanPanX && !exactLayout.CanPanY && exactLayout.ViewboxWidth == 1.0 && exactLayout.ViewboxHeight == 1.0,
        "Exact-fit image must not pan at zoom 1.");
    var zoomedExact = new ArtworkCrop(0.5, 0.5, 2.0).ComputeLayout(48, 428, 48, 428);
    Require(zoomedExact.CanPanX && zoomedExact.CanPanY, "Zoomed exact image must pan on both axes.");
    Near(zoomedExact.ViewboxWidth, 0.5, "2x zoomed viewbox width must be 0.5.");
    Near(zoomedExact.ViewboxHeight, 0.5, "2x zoomed viewbox height must be 0.5.");

    // PanBy clamps to both edges and reverses cleanly with no dead zone.
    var pannedLeft = cropDefault.PanBy(10000, 0, 600, 900, 48, 428);
    Near(pannedLeft.OffsetX, 0.0, "PanBy right-shift must clamp to OffsetX=0.");
    var pannedBack = pannedLeft.PanBy(-20, 0, 600, 900, 48, 428);
    Require(pannedBack.OffsetX > 0.0, "PanBy must reverse immediately from the edge.");
    var pannedRight = pannedBack.PanBy(-10000, 0, 600, 900, 48, 428);
    Near(pannedRight.OffsetX, 1.0, "PanBy left-shift must clamp to OffsetX=1.");

    // WithZoom preserves focal center and clamps out-of-range zoom.
    var offCenter = new ArtworkCrop(0.2, 0.5, 1.0);
    var beforeZoom = offCenter.ComputeLayout(600, 900, 48, 428);
    var beforeCenterU = beforeZoom.ViewboxX + beforeZoom.ViewboxWidth * 0.5;
    var zoomedIn = offCenter.WithZoom(2.0, 600, 900, 48, 428);
    var afterZoom = zoomedIn.ComputeLayout(600, 900, 48, 428);
    var afterCenterU = afterZoom.ViewboxX + afterZoom.ViewboxWidth * 0.5;
    Near(afterCenterU, beforeCenterU, "WithZoom must preserve horizontal focal center.");
    Near(zoomedIn.Zoom, 2.0, "WithZoom zoom level mismatch.");
    var zoomedOut = zoomedIn.WithZoom(0.2, 600, 900, 48, 428);
    Near(zoomedOut.Zoom, ArtworkCrop.MinimumZoom, "WithZoom must clamp below MinimumZoom.");
    Near(zoomedOut.OffsetY, ArtworkCrop.DefaultOffset, "Zooming back to 1.0 must recenter collapsed Y axis.");
    Near(zoomedIn.WithZoom(10.0, 600, 900, 48, 428).Zoom, ArtworkCrop.MaximumZoom, "WithZoom must clamp above MaximumZoom.");

    Console.WriteLine("PASS: artwork crop contract.");
}

sealed class GatedLibrarySource(string id) : IGameLibrarySource
{
    private TaskCompletionSource<IReadOnlyList<GameEntry>> _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public string SourceId => id;
    public void Release(string game) => _gate.TrySetResult([new(game, game, "Fixture", "#384F63")]);
    public void ReleaseNothing() => _gate.TrySetResult([]);
    public void Fail() => _gate.TrySetException(new IOException("fixture"));
    public void Reset() => _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<IReadOnlyList<GameEntry>> ScanAsync(CancellationToken cancellationToken = default) =>
        _gate.Task.WaitAsync(cancellationToken);
}
