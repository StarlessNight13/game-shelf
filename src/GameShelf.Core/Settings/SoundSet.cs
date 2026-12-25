namespace GameShelf.Core.Settings;

/// <summary>What happened, not what it sounds like.</summary>
public enum SoundCue { Hover, Launch, Error, MenuOpen, MenuClose, DetailsOpen, DetailsClose, DockShow, DockHide }

/// <summary>One bundled sound per cue, as "pack/sound". The defaults are the built-in Game Shelf pack.</summary>
public sealed record SoundSet
{
    public const string DefaultPack = "game-shelf";

    public string Hover { get; init; } = "game-shelf/hover";
    public string Launch { get; init; } = "game-shelf/launch";
    public string Error { get; init; } = "game-shelf/error";
    public string MenuOpen { get; init; } = "minimal/open";
    public string MenuClose { get; init; } = "minimal/close";
    public string DetailsOpen { get; init; } = "minimal/expand";
    public string DetailsClose { get; init; } = "minimal/collapse";
    public string DockShow { get; init; } = "minimal/wake";
    public string DockHide { get; init; } = "minimal/sleep";

    public string Get(SoundCue cue) => cue switch
    {
        SoundCue.Hover => Hover,
        SoundCue.Launch => Launch,
        SoundCue.Error => Error,
        SoundCue.MenuOpen => MenuOpen,
        SoundCue.MenuClose => MenuClose,
        SoundCue.DetailsOpen => DetailsOpen,
        SoundCue.DetailsClose => DetailsClose,
        SoundCue.DockShow => DockShow,
        SoundCue.DockHide => DockHide,
        _ => throw new ArgumentOutOfRangeException(nameof(cue))
    };

    public SoundSet With(SoundCue cue, string sound) => cue switch
    {
        SoundCue.Hover => this with { Hover = sound },
        SoundCue.Launch => this with { Launch = sound },
        SoundCue.Error => this with { Error = sound },
        SoundCue.MenuOpen => this with { MenuOpen = sound },
        SoundCue.MenuClose => this with { MenuClose = sound },
        SoundCue.DetailsOpen => this with { DetailsOpen = sound },
        SoundCue.DetailsClose => this with { DetailsClose = sound },
        SoundCue.DockShow => this with { DockShow = sound },
        SoundCue.DockHide => this with { DockHide = sound },
        _ => throw new ArgumentOutOfRangeException(nameof(cue))
    };

    /// <summary>Checks the shape only: a sound this version does not know falls back when played.</summary>
    internal bool IsValid => Enum.GetValues<SoundCue>().All(cue => Get(cue) is { } sound && sound.Split('/') is [var pack, var name]
        && IsPackId(pack) && IsPackId(name));

    /// <summary>A built-in pack's name or a saved pack's identifier.</summary>
    public static bool IsPackId(string? value) => value is { Length: > 0 and <= 64 }
        && value.AsSpan().IndexOfAnyExcept("abcdefghijklmnopqrstuvwxyz0123456789-") < 0;

    public void Validate()
    {
        if (!IsValid) throw new InvalidDataException("Unsupported sound choices.");
    }
}
