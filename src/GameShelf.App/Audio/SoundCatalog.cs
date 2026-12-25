using System.IO;
using System.IO.Compression;
using System.Text.Json;
using GameShelf.Core.Settings;

namespace GameShelf.App.Audio;

public sealed record SoundPackInfo(string Id, string Name, string Description, SoundSet Sounds);

/// <param name="Gain">Relative level, so that frequent sounds stay quieter than rare ones.</param>
public sealed record SoundInfo(string Id, string Name, string PackId, string PackName, string Category, string Description, float Gain);

/// <summary>The bundled sounds and read-only packs: the app's own three sounds, and the one-shots of uisfx.</summary>
public static class SoundCatalog
{
    /// <summary>The level uisfx gives an ordinary cue; its clips are already about as loud as the app's own.</summary>
    private const float ReferenceVolume = 0.2f;
    private const string Resources = "GameShelf.App.Audio.Sounds.";
    private static readonly Dictionary<string, SoundInfo> ById;

    static SoundCatalog()
    {
        using var stream = Open("uisfx.json");
        var source = JsonSerializer.Deserialize<Source>(stream, JsonSerializerOptions.Web) ?? throw new InvalidDataException("Missing sound catalog.");
        const string own = SoundSet.DefaultPack, ownName = "Game Shelf", ownCategory = "Game Shelf";
        Packs =
        [
            new(own, ownName, "The original Game Shelf sounds.", new()),
            .. source.Packs.Select(pack => new SoundPackInfo(pack.Id, pack.Name, pack.Description,
                Enum.GetValues<SoundCue>().Aggregate(new SoundSet(), (set, cue) => set.With(cue, $"{pack.Id}/{MatchingSound(cue)}"))))
        ];
        Sounds =
        [
            new($"{own}/hover", "Hover", own, ownName, ownCategory, "A game is highlighted.", 1),
            new($"{own}/launch", "Launch", own, ownName, ownCategory, "A game is launched.", 1),
            new($"{own}/error", "Error", own, ownName, ownCategory, "A game could not be launched.", 1),
            .. source.Cues.SelectMany(cue => source.Packs.Select(pack => new SoundInfo($"{pack.Id}/{cue.Id}", cue.Name,
                pack.Id, pack.Name, cue.Category, cue.Description, cue.Volume / ReferenceVolume)))
        ];
        ById = Sounds.ToDictionary(sound => sound.Id, StringComparer.Ordinal);
    }

    public static IReadOnlyList<SoundPackInfo> Packs { get; }
    /// <summary>Grouped by category, then by sound.</summary>
    public static IReadOnlyList<SoundInfo> Sounds { get; }

    public static SoundInfo? Find(string id) => ById.GetValueOrDefault(id);

    /// <summary>The sound to play for a cue; one from another version of the app becomes the default.</summary>
    public static SoundInfo Resolve(SoundSet sounds, SoundCue cue) => Find(sounds.Get(cue)) ?? ById[new SoundSet().Get(cue)];

    /// <summary>The uisfx cue made for the same moment.</summary>
    internal static string MatchingSound(SoundCue cue) => cue switch
    {
        SoundCue.Hover => "hover",
        SoundCue.Launch => "start",
        SoundCue.Error => "error",
        SoundCue.MenuOpen => "open",
        SoundCue.MenuClose => "close",
        SoundCue.DetailsOpen => "expand",
        SoundCue.DetailsClose => "collapse",
        SoundCue.DockShow => "wake",
        SoundCue.DockHide => "sleep",
        _ => throw new ArgumentOutOfRangeException(nameof(cue))
    };

    /// <summary>16-bit mono PCM at <see cref="SoundClip.SampleRate"/>.</summary>
    internal static short[] Load(string id)
    {
        if (Find(id) is not { } sound) throw new InvalidDataException($"Unknown sound: {id}.");
        if (sound.PackId == SoundSet.DefaultPack)
        {
            using var wav = Open(id.Replace('/', '-') + ".wav");
            return SoundClip.Parse(ReadAll(wav));
        }
        using var archive = new ZipArchive(Open("uisfx.zip"), ZipArchiveMode.Read);
        // The sounds of the default pack are WAVs, which play on every edition of Windows.
        if (archive.GetEntry(id + ".wav") is { } plain)
        {
            using var wav = plain.Open();
            return SoundClip.Parse(ReadAll(wav));
        }
        using var mp3 = (archive.GetEntry(id + ".mp3") ?? throw new InvalidDataException($"Missing sound: {id}.")).Open();
        return Mp3Decoder.Decode(ReadAll(mp3));
    }

    private static Stream Open(string name) => typeof(SoundCatalog).Assembly.GetManifestResourceStream(Resources + name)
        ?? throw new InvalidDataException($"Missing sound resource: {name}.");

    private static byte[] ReadAll(Stream stream)
    {
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private sealed record Source(SourcePack[] Packs, SourceCue[] Cues);
    private sealed record SourcePack(string Id, string Name, string Description);
    private sealed record SourceCue(string Id, string Name, string Category, string Description, float Volume);
}
