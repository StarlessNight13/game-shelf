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
        internal List<(SoundCue Cue, float Gain)> Played { get; } = [];
        public void Play(SoundCue cue, float gain) => Played.Add((cue, gain));
        public void Dispose() { }
        internal string Take()
        {
            var cues = string.Join(",", Played.Select(item => item.Cue));
            Played.Clear();
            return cues;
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
        foreach (var cue in Enum.GetValues<SoundCue>())
        {
            var clip = SoundClip.Load(cue);
            var peak = clip.Max(sample => Math.Abs((int)sample));
            Require(clip.Length is > 1000 and < 44100 && peak is > 3000 and < 32000 && clip[0] == 0 && clip[^1] == 0,
                $"The {cue} sound is silent, clipped, too long or ends abruptly (peak {peak}).");
        }
        foreach (var bad in new[] { Array.Empty<byte>(), new byte[64], "RIFF\0\0\0\0WAVEdata~~~~"u8.ToArray() })
        {
            try { SoundClip.Parse(bad); }
            catch (System.IO.InvalidDataException) { continue; }
            throw new Exception("A malformed sound was accepted.");
        }

        var output = new WaveOutSoundOutput(deviceId: 9999);
        for (var i = 0; i < 3; i++) output.Play(SoundCue.Launch, 1);
        await UntilAsync(() => output.Handled == 3);
        Require(output.Started == 0, "A missing audio device accepted a sound.");
        output.Dispose();
        output.Dispose();
        output.Play(SoundCue.Launch, 1);
        CheckShelfHighlight();
        CheckDockHighlight();
        Console.WriteLine("PASS: sound policy, embedded clips, missing device and Shelf/Dock highlight cues (silent).");
    }

    private static void CheckSoundPolicy()
    {
        var settings = new UserSettings();
        var paused = false;
        var time = new ManualTime();
        var recorder = new SoundRecorder();
        using var sounds = new SoundEffects(recorder, () => settings, () => paused, time);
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
        Require(recorder.Take() == "Hover,Launch,Hover", "Hover must be limited without delaying other cues.");

        time.Now = 1000;
        settings = settings with { HoverSoundEnabled = false };
        sounds.Play(SoundCue.Hover);
        sounds.Play(SoundCue.Error);
        Require(recorder.Take() == "Error", "Hover must be mutable on its own.");
        paused = true;
        sounds.Play(SoundCue.Error);
        paused = false;
        settings = settings with { SoundEffectsVolumePercent = 0 };
        sounds.Play(SoundCue.Launch);
        Require(recorder.Take() == "", "A paused desktop or zero volume must be silent.");
        settings = new();
        sounds.PlayTest(100);
        Require(recorder.Played is [(SoundCue.Launch, 1f)], "Test must play at the given volume while sounds are off.");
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
        Require(recorder.Take() == "Launch", "An accepted launch must play exactly one sound.");
        InvokePrivate(controller, "ShowLaunchFeedback", "refresh-a", CaseLaunchState.Failed);
        Require(recorder.Take() == "Error", "A failed launch must play the failure sound once.");
        foreach (var state in new[] { CaseLaunchState.Cancelled, CaseLaunchState.Suppressed, CaseLaunchState.None })
            InvokePrivate(controller, "ShowLaunchFeedback", "refresh-a", state);
        Require(recorder.Take() == "", "Cancelled, suppressed and cleared launches must be silent.");
        Console.WriteLine("PASS: launch and failure cues play once per attempt.");
    }
}
