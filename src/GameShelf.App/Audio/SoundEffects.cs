using GameShelf.Core.Settings;

namespace GameShelf.App.Audio;

/// <summary>How a sound treats the ones already playing.</summary>
public enum SoundMix
{
    /// <summary>Dropped when too much is playing.</summary>
    Optional,
    Overlap,
    /// <summary>Stops the others first.</summary>
    Replace
}

/// <summary>Plays short sounds. Implementations never throw or block: a missing audio device is silence.</summary>
public interface ISoundOutput : IDisposable
{
    /// <param name="sound">A <see cref="SoundCatalog"/> identifier.</param>
    /// <param name="gain">Linear amplitude; a little above 1 is allowed for the loudest cues.</param>
    void Play(string sound, float gain, SoundMix mix);
}

/// <summary>Decides whether and how a cue is heard, from the live preferences and the desktop pause state.</summary>
/// <param name="defer">Runs an action once the current input is handled; immediately when omitted.</param>
public sealed class SoundEffects(ISoundOutput output, Func<UserSettings> preferences, Func<bool> isPaused,
    TimeProvider? time = null, Action<Action>? defer = null) : IDisposable
{
    /// <summary>A pointer sweep across packed spines must not become a rattle.</summary>
    internal static readonly TimeSpan HoverInterval = TimeSpan.FromMilliseconds(70);
    /// <summary>A menu reports closing only after its fade, by when the chosen action has already been heard.</summary>
    internal static readonly TimeSpan ClosingInterval = TimeSpan.FromMilliseconds(250);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long? _lastHover, _lastAction;
    private int _closing;

    public void Play(SoundCue cue)
    {
        var settings = preferences();
        if (!settings.SoundEffectsEnabled || !settings.IsSoundEnabled(cue) || isPaused()) return;
        switch (cue)
        {
            case SoundCue.Hover:
                if (IsWithin(_lastHover, HoverInterval)) return;
                _lastHover = _time.GetTimestamp();
                break;
            case SoundCue.MenuClose or SoundCue.DetailsClose:
                // Something that closes because of another action must not blur that action's sound.
                if (IsWithin(_lastAction, ClosingInterval)) return;
                var closing = ++_closing;
                (defer ?? (action => action()))(() => { if (closing == _closing) PlayNow(cue, settings); });
                return;
            case SoundCue.DockShow or SoundCue.DockHide:
                break;
            default:
                _closing++;
                _lastAction = _time.GetTimestamp();
                break;
        }
        PlayNow(cue, settings);
    }

    /// <summary>For Settings: an unsaved choice and volume, heard regardless of the saved preferences.</summary>
    public void Preview(string sound, double volumePercent)
    {
        if (SoundCatalog.Find(sound) is { } known) PlayAt(known, volumePercent, SoundMix.Replace);
    }

    private bool IsWithin(long? earlier, TimeSpan interval) =>
        earlier is { } at && _time.GetElapsedTime(at, _time.GetTimestamp()) < interval;

    private void PlayNow(SoundCue cue, UserSettings settings) => PlayAt(SoundCatalog.Resolve(settings.Sounds, cue), settings.SoundEffectsVolumePercent,
        cue switch
        {
            SoundCue.Hover => SoundMix.Optional,
            // A failure replaces the launch sound instead of blending with it.
            SoundCue.Error => SoundMix.Replace,
            _ => SoundMix.Overlap
        });

    private void PlayAt(SoundInfo sound, double volumePercent, SoundMix mix)
    {
        // Squared, because loudness is not linear in amplitude.
        var level = (float)Math.Clamp(volumePercent / 100, 0, 1);
        if (level > 0) output.Play(sound.Id, level * level * sound.Gain, mix);
    }

    public void Dispose() => output.Dispose();
}
