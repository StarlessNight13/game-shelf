using GameShelf.Core.Settings;

namespace GameShelf.App.Audio;

public enum SoundCue { Hover, Launch, Error }

/// <summary>Plays short cues. Implementations never throw or block: a missing audio device is silence.</summary>
public interface ISoundOutput : IDisposable
{
    /// <param name="gain">Linear amplitude, 0–1.</param>
    void Play(SoundCue cue, float gain);
}

/// <summary>Decides whether a cue is heard, from the live preferences and the desktop pause state.</summary>
public sealed class SoundEffects(ISoundOutput output, Func<UserSettings> preferences, Func<bool> isPaused,
    TimeProvider? time = null) : IDisposable
{
    /// <summary>A pointer sweep across packed spines must not become a rattle.</summary>
    internal static readonly TimeSpan HoverInterval = TimeSpan.FromMilliseconds(70);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long? _lastHover;

    public void Play(SoundCue cue)
    {
        var settings = preferences();
        if (!settings.SoundEffectsEnabled || isPaused()) return;
        if (cue == SoundCue.Hover)
        {
            if (!settings.HoverSoundEnabled) return;
            var now = _time.GetTimestamp();
            if (_lastHover is { } last && _time.GetElapsedTime(last, now) < HoverInterval) return;
            _lastHover = now;
        }
        PlayAt(cue, settings.SoundEffectsVolumePercent);
    }

    /// <summary>The Settings test button: an unsaved volume, heard regardless of the saved preferences.</summary>
    public void PlayTest(double volumePercent) => PlayAt(SoundCue.Launch, volumePercent);

    private void PlayAt(SoundCue cue, double volumePercent)
    {
        // Squared, because loudness is not linear in amplitude.
        var level = (float)Math.Clamp(volumePercent / 100, 0, 1);
        if (level > 0) output.Play(cue, level * level);
    }

    public void Dispose() => output.Dispose();
}
