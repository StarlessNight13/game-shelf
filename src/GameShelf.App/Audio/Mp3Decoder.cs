using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GameShelf.App.Audio;

/// <summary>Decodes the bundled MP3s with the codec that comes with Windows. The "N" editions lack it.</summary>
internal static class Mp3Decoder
{
    private const int QueryOnly = 1, WholeStream = 0x10 | 0x20; // ACM_STREAMCONVERTF_START and _END
    /// <summary>What an MP3 decoder adds in front, on top of the delay the encoder records.</summary>
    private const int DecoderDelay = 529;
    /// <summary>Quieter samples at either end are not worth playing.</summary>
    private const int Silence = 48;
    private static readonly int[] Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];

    internal static bool IsAvailable { get; } = CheckAvailable();

    internal static short[] Decode(byte[] mp3)
    {
        var (frames, delay) = SkipInfo(SkipTag(mp3));
        // Only what the bundle contains: MPEG-1 layer III, 44.1 kHz, constant bit rate; some clips are stereo.
        if (frames.Length < 4 || frames[0] != 0xFF || (frames[1] & 0xFE) != 0xFA || (frames[2] >> 4) is 0 or 15
            || (frames[2] & 0x0C) != 0)
            throw new InvalidDataException("Unsupported MP3 format.");
        var channels = frames[3] >> 6 == 3 ? 1 : 2;
        var (source, target) = Formats(Bitrates[frames[2] >> 4] * 1000, channels);
        Check(acmStreamOpen(out var stream, 0, ref source, ref target, 0, 0, 0, 0));
        try
        {
            Check(acmStreamSize(stream, (uint)frames.Length, out var capacity, 0));
            var input = Marshal.AllocHGlobal(frames.Length);
            var output = Marshal.AllocHGlobal((int)capacity);
            try
            {
                Marshal.Copy(frames, 0, input, frames.Length);
                var header = new StreamHeader
                {
                    Size = (uint)Marshal.SizeOf<StreamHeader>(),
                    Source = input, SourceLength = (uint)frames.Length,
                    Target = output, TargetLength = capacity
                };
                Check(acmStreamPrepareHeader(stream, ref header, 0));
                try
                {
                    Check(acmStreamConvert(stream, ref header, WholeStream));
                    var samples = new short[header.TargetUsed / 2];
                    Marshal.Copy(output, samples, 0, samples.Length);
                    return Trim(channels == 1 ? samples : ToMono(samples), delay);
                }
                finally
                {
                    header.SourceLength = (uint)frames.Length;
                    header.TargetLength = capacity;
                    acmStreamUnprepareHeader(stream, ref header, 0);
                }
            }
            finally { Marshal.FreeHGlobal(input); Marshal.FreeHGlobal(output); }
        }
        finally { acmStreamClose(stream, 0); }
    }

    private static bool CheckAvailable()
    {
        try
        {
            var (source, target) = Formats(64000, 1);
            return acmStreamOpenQuery(0, 0, ref source, ref target, 0, 0, 0, QueryOnly) == 0;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    private static ReadOnlySpan<byte> SkipTag(ReadOnlySpan<byte> mp3)
    {
        if (mp3.Length < 10 || !mp3[..3].SequenceEqual("ID3"u8)) return mp3;
        var size = 10 + (mp3[6] << 21 | mp3[7] << 14 | mp3[8] << 7 | mp3[9]);
        return size < mp3.Length ? mp3[size..] : [];
    }

    /// <summary>The encoder's first frame holds no sound, only facts such as how much padding follows.</summary>
    private static (byte[] Frames, int Delay) SkipInfo(ReadOnlySpan<byte> frames)
    {
        if (frames.Length < 4 || frames[0] != 0xFF) return (frames.ToArray(), 0);
        var info = 4 + (frames[3] >> 6 == 3 ? 17 : 32);
        var bitrate = Bitrates[Math.Min(frames[2] >> 4, 14)];
        var length = 144 * bitrate * 1000 / SoundClip.SampleRate + (frames[2] >> 1 & 1);
        if (frames.Length <= length || length < info + 144 || !(frames.Slice(info, 4).SequenceEqual("Info"u8) || frames.Slice(info, 4).SequenceEqual("Xing"u8)))
            return (frames.ToArray(), 0);
        return (frames[length..].ToArray(), (frames[info + 141] << 4 | frames[info + 142] >> 4) + DecoderDelay);
    }

    private static short[] ToMono(short[] samples)
    {
        var mono = new short[samples.Length / 2];
        for (var i = 0; i < mono.Length; i++) mono[i] = (short)((samples[i * 2] + samples[i * 2 + 1]) / 2);
        return mono;
    }

    private static short[] Trim(short[] samples, int delay)
    {
        var start = Array.FindIndex(samples, Math.Min(delay, samples.Length), sample => Math.Abs((int)sample) > Silence);
        var end = Array.FindLastIndex(samples, sample => Math.Abs((int)sample) > Silence);
        if (start < 0) throw new InvalidDataException("The decoded sound is silent.");
        return samples[start..(end + 1)];
    }

    private static (Mp3Format Source, WaveFormat Target) Formats(int bitrate, int channels) =>
    (
        new()
        {
            Wave = new()
            {
                Format = 0x55, Channels = (ushort)channels, SampleRate = SoundClip.SampleRate,
                BytesPerSecond = (uint)bitrate / 8, BlockAlign = 1, ExtraSize = 12
            },
            Id = 1, Flags = 2 /* MPEGLAYER3_FLAG_PADDING_OFF */, FramesPerBlock = 1,
            BlockSize = (ushort)(144 * bitrate / SoundClip.SampleRate)
        },
        new()
        {
            Format = 1, Channels = (ushort)channels, SampleRate = SoundClip.SampleRate,
            BytesPerSecond = (uint)(SoundClip.SampleRate * 2 * channels), BlockAlign = (ushort)(2 * channels), BitsPerSample = 16
        }
    );

    private static void Check(int result)
    {
        if (result != 0) throw new InvalidDataException($"The sound could not be decoded ({result}).");
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormat
    {
        public ushort Format, Channels;
        public uint SampleRate, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Mp3Format
    {
        public WaveFormat Wave;
        public ushort Id;
        public uint Flags;
        public ushort BlockSize, FramesPerBlock, CodecDelay;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StreamHeader
    {
        public uint Size, Status;
        public nint User, Source;
        public uint SourceLength, SourceUsed;
        public nint SourceUser, Target;
        public uint TargetLength, TargetUsed;
        public nint TargetUser;
        public DriverData Reserved;
    }

    [InlineArray(16)]
    private struct DriverData { private uint _value; }

    [DllImport("msacm32.dll")]
    private static extern int acmStreamOpen(out nint stream, nint driver, ref Mp3Format source, ref WaveFormat target, nint filter, nint callback, nint instance, uint flags);
    [DllImport("msacm32.dll", EntryPoint = "acmStreamOpen")]
    private static extern int acmStreamOpenQuery(nint stream, nint driver, ref Mp3Format source, ref WaveFormat target, nint filter, nint callback, nint instance, uint flags);
    [DllImport("msacm32.dll")]
    private static extern int acmStreamSize(nint stream, uint input, out uint output, uint flags);
    [DllImport("msacm32.dll")]
    private static extern int acmStreamPrepareHeader(nint stream, ref StreamHeader header, uint flags);
    [DllImport("msacm32.dll")]
    private static extern int acmStreamConvert(nint stream, ref StreamHeader header, uint flags);
    [DllImport("msacm32.dll")]
    private static extern int acmStreamUnprepareHeader(nint stream, ref StreamHeader header, uint flags);
    [DllImport("msacm32.dll")]
    private static extern int acmStreamClose(nint stream, uint flags);
}
