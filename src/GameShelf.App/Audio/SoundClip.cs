using System.Buffers.Binary;
using System.IO;

namespace GameShelf.App.Audio;

/// <summary>An embedded cue: 16-bit mono PCM at <see cref="SampleRate"/>.</summary>
internal static class SoundClip
{
    internal const int SampleRate = 44100;

    internal static short[] Load(SoundCue cue)
    {
        using var stream = typeof(SoundClip).Assembly.GetManifestResourceStream($"GameShelf.App.Audio.Sounds.{cue}.wav")
            ?? throw new InvalidDataException($"Missing sound: {cue}.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return Parse(memory.ToArray());
    }

    internal static short[] Parse(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Not a WAV file.");
        var supported = false;
        for (var offset = 12; offset + 8 <= wav.Length;)
        {
            var size = BinaryPrimitives.ReadUInt32LittleEndian(wav[(offset + 4)..]);
            var body = wav[(offset + 8)..];
            if (size > body.Length) break;
            var chunk = body[..(int)size];
            if (wav.Slice(offset, 4).SequenceEqual("fmt "u8) && chunk.Length >= 16)
                supported = BinaryPrimitives.ReadUInt16LittleEndian(chunk) == 1
                    && BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]) == 1
                    && BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]) == SampleRate
                    && BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]) == 16;
            else if (supported && wav.Slice(offset, 4).SequenceEqual("data"u8))
            {
                var samples = new short[chunk.Length / 2];
                for (var i = 0; i < samples.Length; i++)
                    samples[i] = BinaryPrimitives.ReadInt16LittleEndian(chunk[(i * 2)..]);
                return samples;
            }
            // Chunks are padded to an even length.
            offset += 8 + chunk.Length + (chunk.Length & 1);
        }
        throw new InvalidDataException("Sounds must be 16-bit mono PCM at 44.1 kHz.");
    }
}
