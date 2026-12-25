using System.Windows;
using System.Windows.Input;
using GameShelf.App.Audio;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

/// <summary>Silent: cues go to a recorder, and the real output is only given a device that does not exist.</summary>
internal static partial class Program
{
    private sealed class SoundRecorder : ISoundOutput
    {
        internal List<(string Sound, float Gain, SoundMix Mix)> Played { get; } = [];
        public void Play(string sound, float gain, SoundMix mix) => Played.Add((sound, gain, mix));
        public void Dispose() { }
        internal string Take()
        {
            var sounds = string.Join(",", Played.Select(item => item.Sound));
            Played.Clear();
            return sounds;
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        internal long Now { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Now;
    }

    private static async Task CheckSoundsAsync()
    {
        CheckSoundPolicy();
        CheckSoundCatalog();
        foreach (var bad in new[] { Array.Empty<byte>(), new byte[64], "RIFF\0\0\0\0WAVEdata~~~~"u8.ToArray() })
        {
            try { SoundClip.Parse(bad); }
            catch (System.IO.InvalidDataException) { continue; }
            throw new Exception("A malformed sound was accepted.");
        }

        var output = new WaveOutSoundOutput(deviceId: 9999);
        for (var i = 0; i < 3; i++) output.Play("game-shelf/launch", 1, SoundMix.Overlap);
        await UntilAsync(() => output.Handled == 3);
        Require(output.Started == 0, "A missing audio device accepted a sound.");
        output.Dispose();
        output.Dispose();
        output.Play("game-shelf/launch", 1, SoundMix.Overlap);
        CheckShelfHighlight();
        CheckDockHighlight();
        Console.WriteLine("PASS: sound policy, bundled packs and clips, missing device and Shelf/Dock highlight cues (silent).");
    }

    private static void CheckSoundCatalog()
    {
        Require(SoundCatalog.Packs.Count == 13 && SoundCatalog.Sounds.Count == 3 + 12 * 72, "A bundled sound pack is incomplete.");
        foreach (var pack in SoundCatalog.Packs)
            foreach (var cue in Enum.GetValues<SoundCue>())
                Require(SoundCatalog.Find(pack.Sounds.Get(cue)) is not null, $"{pack.Name} has no {cue} sound.");
        var defaults = Enum.GetValues<SoundCue>().Select(cue => new SoundSet().Get(cue)).ToArray();
        foreach (var sound in SoundCatalog.Sounds)
        {
            // Windows N editions have no MP3 codec; the default pack must work there too.
            if (!Mp3Decoder.IsAvailable && !defaults.Contains(sound.Id)) continue;
            var clip = SoundCatalog.Load(sound.Id);
            var peak = clip.Max(sample => Math.Abs((int)sample));
            Require(clip.Length is > 300 and < 88200 && peak is > 2000 and < 32000 && peak * sound.Gain < 32768
                && Math.Abs((int)clip[0]) < 3000 && Math.Abs((int)clip[^1]) < 1000,
                $"{sound.Id} is silent, clipped, too long or ends abruptly (length {clip.Length}, peak {peak}, edges {clip[0]} and {clip[^1]}).");
        }
        if (!Mp3Decoder.IsAvailable) Console.WriteLine("SKIP: uisfx decoding; this Windows has no MP3 codec.");
        foreach (var unknown in new[] { "glass/missing", "../hover", "glass/hover.mp3" })
        {
            try { SoundCatalog.Load(unknown); }
            catch (System.IO.InvalidDataException) { continue; }
            throw new Exception($"An unknown sound was loaded: {unknown}.");
        }
    }

    private static void CheckSoundPolicy()
    {
        const string hover = "game-shelf/hover", launch = "game-shelf/launch", error = "game-shelf/error";
        var settings = new UserSettings();
        var paused = false;
        var time = new ManualTime();
        var recorder = new SoundRecorder();
        var deferred = new List<Action>();
        void RunDeferred() { var actions = deferred.ToArray(); deferred.Clear(); foreach (var action in actions) action(); }
        using var sounds = new SoundEffects(recorder, () => settings, () => paused, time, deferred.Add);
        sounds.Play(SoundCue.Launch);
        Require(recorder.Take() == "", "Sound effects must be silent by default.");

        settings = settings with { SoundEffectsEnabled = true };
        sounds.Play(SoundCue.Hover);
        time.Now = 69;
        sounds.Play(SoundCue.Hover);
        sounds.Play(SoundCue.Launch);
        time.Now = 70;
        sounds.Play(SoundCue.Hover);
        Require(recorder.Played.All(item => item.Gain == 0.25f), "50% volume must play at a quarter amplitude.");
        Require(recorder.Take() == $"{hover},{launch},{hover}", "Hover must be limited without delaying other cues.");

        time.Now = 1000;
        settings = settings with { HoverSoundEnabled = false };
        sounds.Play(SoundCue.Hover);
        sounds.Play(SoundCue.Error);
        Require(recorder.Played is [(error, _, SoundMix.Replace)], "Hover must be mutable on its own, and a failure must replace other sounds.");
        recorder.Take();

        time.Now = 2000;
        sounds.Play(SoundCue.MenuClose);
        Require(recorder.Take() == "", "A closing sound must wait for the action that may follow.");
        RunDeferred();
        Require(recorder.Take() == "minimal/close", "A menu that only closes must be heard.");
        sounds.Play(SoundCue.DetailsClose);
        sounds.Play(SoundCue.Launch);
        RunDeferred();
        time.Now = 2200;
        sounds.Play(SoundCue.MenuClose);
        RunDeferred();
        Require(recorder.Take() == launch, "A launch must not blend with what it closes, before or after.");
        time.Now = 3000;
        sounds.Play(SoundCue.MenuClose);
        sounds.Play(SoundCue.DetailsOpen);
        RunDeferred();
        Require(recorder.Take() == "minimal/expand", "Opening details from a menu must play one sound.");
        sounds.Play(SoundCue.DockShow);
        sounds.Play(SoundCue.DockHide);
        Require(recorder.Take() == "", "Dock movement must be silent by default.");
        settings = settings with { DockHideSoundEnabled = true };
        sounds.Play(SoundCue.DockHide);
        Require(recorder.Take() == "minimal/sleep", "Dock hiding must be audible once enabled.");

        settings = settings with { Sounds = settings.Sounds.With(SoundCue.Launch, "glass/achievement").With(SoundCue.Error, "future/unknown") };
        sounds.Play(SoundCue.Launch);
        sounds.Play(SoundCue.Error);
        Require(recorder.Take() == $"glass/achievement,{error}", "Chosen sounds must play, and unknown ones must fall back to the default.");

        paused = true;
        sounds.Play(SoundCue.Error);
        paused = false;
        settings = settings with { SoundEffectsVolumePercent = 0 };
        sounds.Play(SoundCue.Launch);
        Require(recorder.Take() == "", "A paused desktop or zero volume must be silent.");
        settings = new();
        sounds.Preview("game-shelf/launch", 100);
        sounds.Preview("glass/missing", 100);
        Require(recorder.Played is [(launch, 1f, SoundMix.Replace)], "A preview must play at the given volume while sounds are off.");
    }

    private static void CheckShelfHighlight()
    {
        var shelf = new ShelfView();
        // Hit testing skips elements without a presentation source; this one never shows.
        using var source = CreateHiddenBoardSource(shelf, new Size(1040, shelf.Height));
        shelf.ShowGames(RefreshGames, null, null);
        ArrangeDetached(shelf, new Size(1040, shelf.Height));
        var cases = Descendants<GameCase>(shelf).ToArray();
        var highlights = 0;
        shelf.GameHighlighted += (_, _) => highlights++;
        Point Middle(GameCase item) => item.TranslatePoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2), shelf);

        InvokePrivate(shelf, "UpdatePointer", Middle(cases[0]), true);
        Require(highlights == 1, $"Pointing at a case must highlight it once, not {highlights} times.");
        InvokePrivate(shelf, "UpdatePointer", Middle(cases[0]) + new Vector(2, 0), true);
        Require(highlights == 1, "Moving within a case highlighted it again.");
        InvokePrivate(shelf, "UpdatePointer", Middle(cases[2]), false);
        Require(highlights == 1 && ReferenceEquals(GetField(shelf, "_activeCase"), cases[2]),
            "A closing menu must restore hover without a highlight.");
        shelf.ShowGames(RefreshGames, null, null, force: true);
        Require(highlights == 1, "A library refresh raised a highlight.");

        ArrangeDetached(shelf, new Size(1040, shelf.Height));
        cases = Descendants<GameCase>(shelf).ToArray();
        shelf.ShowLaunchFeedback(RefreshGames[1].Id, CaseLaunchState.Launching);
        SetField(shelf, "_pinnedLaunchId", RefreshGames[1].Id);
        InvokePrivate(shelf, "UpdatePointer", Middle(cases[0]), true);
        Require(highlights == 1, "A launch-pinned cover raised a highlight.");
        shelf.ShowLaunchFeedback(RefreshGames[1].Id, CaseLaunchState.None);
    }

    private static void CheckDockHighlight()
    {
        var dock = new DockView();
        dock.SetGames(RefreshGames);
        var size = new Size(dock.LiquidMetrics.StageWidth, dock.LiquidMetrics.StageHeight);
        ArrangeDetached(dock, size);
        dock.SettleLiquidForTesting();
        var highlights = 0;
        dock.GameHighlighted += (_, _) => highlights++;

        var y = size.Height - 40;
        var points = Enumerable.Range(0, (int)size.Width).Select(x => new Point(x, y))
            .Where(point => (int)InvokePrivate(dock, "LiquidHitTest", point)! == 0).ToArray();
        Require(points.Length > 0, "No Dock point hits the first game.");
        var first = points[points.Length / 2];
        InvokePrivate(dock, "MovePointer", first);
        Require(highlights == 1 && (string?)GetField(dock, "_hoverId") == RefreshGames[0].Id, "Pointing at a Dock game must highlight it once.");
        InvokePrivate(dock, "MovePointer", first + new Vector(1, 0));
        Require(highlights == 1, "Moving within a Dock game highlighted it again.");

        dock.SetGames(RefreshGames.Reverse().ToArray());
        ArrangeDetached(dock, size);
        InvokePrivate(dock, "MovePointer", first + new Vector(1, 0));
        Require(highlights == 1, "A refresh under a stationary pointer raised a highlight.");

        InvokePrivate(dock, "MoveFocus", Key.End);
        Require(highlights == 2, "Keyboard navigation must highlight the next Dock game.");
        InvokePrivate(dock, "MoveFocus", Key.Right);
        Require(highlights == 2, "Navigating past the last Dock game raised a highlight.");
        SetField(dock, "_menuJustClosed", true);
        InvokePrivate(dock, "MovePointer", first);
        Require(highlights == 2, "The first move after a menu closed raised a highlight.");
    }

    private static async Task CheckLaunchSoundsAsync()
    {
        using var fixture = await RefreshFixture.CreateAsync(LayoutMode.Shelf);
        var controller = fixture.Controller;
        var recorder = new SoundRecorder();
        SetField(controller, "_sounds", new SoundEffects(recorder, () => new() { SoundEffectsEnabled = true }, () => false));
        await fixture.LaunchAsync("refresh-a");
        Require(recorder.Take() == "game-shelf/launch", "An accepted launch must play exactly one sound.");
        InvokePrivate(controller, "ShowLaunchFeedback", "refresh-a", CaseLaunchState.Failed);
        Require(recorder.Take() == "game-shelf/error", "A failed launch must play the failure sound once.");
        foreach (var state in new[] { CaseLaunchState.Cancelled, CaseLaunchState.Suppressed, CaseLaunchState.None })
            InvokePrivate(controller, "ShowLaunchFeedback", "refresh-a", state);
        Require(recorder.Take() == "", "Cancelled, suppressed and cleared launches must be silent.");
        Console.WriteLine("PASS: launch and failure cues play once per attempt.");
    }
}
