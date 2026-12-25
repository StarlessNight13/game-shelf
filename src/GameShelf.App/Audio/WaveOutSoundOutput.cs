using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GameShelf.App.Audio;

/// <summary>
/// Plays overlapping cues through winmm on its own thread, which starts with the first cue. Devices are
/// closed when idle, so the next cue follows a changed default device and nothing holds an audio session.
/// </summary>
internal sealed class WaveOutSoundOutput(uint deviceId = WaveOutSoundOutput.DefaultDevice) : ISoundOutput
{
    private const uint DefaultDevice = uint.MaxValue; // WAVE_MAPPER
    private const int MaximumVoices = 4;
    private const int MaximumClips = 32;
    private const int IdleMilliseconds = 3000;
    /// <summary>A cue held up by a slow device is worse than none.</summary>
    private static readonly TimeSpan MaximumDelay = TimeSpan.FromMilliseconds(400);

    private readonly record struct Request(string Sound, float Gain, SoundMix Mix, long Timestamp);
    private readonly BlockingCollection<Request> _requests = new(8);
    private Thread? _worker;
    private bool _disposed;

    /// <summary>Cues the device accepted.</summary>
    internal int Started => Volatile.Read(ref _started);
    /// <summary>Cues taken off the queue, heard or not.</summary>
    internal int Handled => Volatile.Read(ref _handled);
    private int _started, _handled;

    /// <summary>Called on the UI thread only, like <see cref="Dispose"/>.</summary>
    public void Play(string sound, float gain, SoundMix mix)
    {
        if (_disposed) return;
        if (_worker is null)
        {
            _worker = new Thread(Run) { IsBackground = true, Name = "Sound effects" };
            _worker.Start();
        }
        _requests.TryAdd(new(sound, gain, mix, Stopwatch.GetTimestamp()));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // The worker closes its devices and the queue; waiting here could hang exit on a bad driver.
        _requests.CompleteAdding();
        if (_worker is null) _requests.Dispose();
    }

    private void Run()
    {
        var clips = new Dictionary<string, short[]>(StringComparer.Ordinal);
        var voices = new List<Voice>();
        while (!_requests.IsCompleted)
        {
            if (_requests.TryTake(out var request, voices.Count == 0 ? Timeout.Infinite : IdleMilliseconds))
            {
                try
                {
                    if (Stopwatch.GetElapsedTime(request.Timestamp) <= MaximumDelay && Start(request, clips, voices))
                        Interlocked.Increment(ref _started);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                { Debug.WriteLine(exception); }
                Interlocked.Increment(ref _handled);
            }
            else CloseIdle(voices);
        }
        foreach (var voice in voices) voice.Close();
        _requests.Dispose();
    }

    private bool Start(Request request, Dictionary<string, short[]> clips, List<Voice> voices)
    {
        if (!clips.TryGetValue(request.Sound, out var clip))
        {
            clip = SoundCatalog.Load(request.Sound);
            // Browsing the picker must not keep hundreds of decoded clips.
            if (clips.Count >= MaximumClips) clips.Clear();
            clips[request.Sound] = clip;
        }
        if (request.Mix == SoundMix.Replace)
            foreach (var playing in voices) playing.Stop();

        var voice = voices.Find(candidate => candidate.IsDone);
        if (voice is null && voices.Count >= MaximumVoices)
        {
            if (request.Mix == SoundMix.Optional) return false;
            voice = voices[0];
            voice.Stop();
        }
        if (voice is not null)
        {
            if (voice.Play(clip, request.Gain)) return true;
            // The device went away while the voice was open; reopen on the current default.
            voices.Remove(voice);
            voice.Close();
        }
        voice = Voice.Open(deviceId);
        if (voice is null) return false;
        if (!voice.Play(clip, request.Gain)) { voice.Close(); return false; }
        voices.Add(voice);
        return true;
    }

    private static void CloseIdle(List<Voice> voices)
    {
        foreach (var voice in voices.FindAll(candidate => candidate.IsDone))
        {
            voices.Remove(voice);
            voice.Close();
        }
    }

    /// <summary>One open device with at most one queued buffer.</summary>
    private sealed class Voice
    {
        private static readonly int FlagsOffset = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));
        private static readonly int HeaderSize = Marshal.SizeOf<WaveHeader>();
        private readonly nint _device;
        /// <summary>Header followed by its samples, both owned by the driver until the done flag is set.</summary>
        private nint _buffer;
        private long _deadline;

        private Voice(nint device) => _device = device;

        internal static Voice? Open(uint deviceId)
        {
            var format = new WaveFormat
            {
                Format = 1, Channels = 1, SampleRate = SoundClip.SampleRate,
                BytesPerSecond = SoundClip.SampleRate * 2, BlockAlign = 2, BitsPerSample = 16
            };
            return waveOutOpen(out var device, deviceId, ref format, 0, 0, 0) == 0 ? new(device) : null;
        }

        // A removed device may never report completion, so a buffer also counts as done well past its length.
        internal bool IsDone => _buffer == 0 || (Marshal.ReadInt32(_buffer, FlagsOffset) & 1) != 0
            || Stopwatch.GetTimestamp() > _deadline;

        internal bool Play(short[] clip, float gain)
        {
            if (!Release()) return false;
            var bytes = clip.Length * 2;
            var buffer = Marshal.AllocHGlobal(HeaderSize + bytes);
            Marshal.StructureToPtr(new WaveHeader { Data = buffer + HeaderSize, Length = (uint)bytes }, buffer, false);
            for (var i = 0; i < clip.Length; i++)
                Marshal.WriteInt16(buffer, HeaderSize + i * 2, (short)Math.Clamp(clip[i] * gain, short.MinValue, short.MaxValue));
            if (waveOutPrepareHeader(_device, buffer, HeaderSize) != 0)
            {
                Marshal.FreeHGlobal(buffer);
                return false;
            }
            _buffer = buffer;
            _deadline = Stopwatch.GetTimestamp()
                + (long)((clip.Length / (double)SoundClip.SampleRate + 2) * Stopwatch.Frequency);
            return waveOutWrite(_device, buffer, HeaderSize) == 0;
        }

        internal void Stop() => waveOutReset(_device);

        internal void Close()
        {
            Stop();
            Release();
            waveOutClose(_device);
        }

        private bool Release()
        {
            if (_buffer == 0) return true;
            // Leaves the buffer allocated if the driver still holds it.
            if (waveOutUnprepareHeader(_device, _buffer, HeaderSize) != 0) return false;
            Marshal.FreeHGlobal(_buffer);
            _buffer = 0;
            return true;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Format, Channels;
        public uint SampleRate, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public nint Data;
        public uint Length, Recorded;
        public nint User;
        public uint Flags, Loops;
        public nint Next, Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out nint device, uint deviceId, ref WaveFormat format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(nint device, nint header, int size);
    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(nint device, nint header, int size);
    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(nint device, nint header, int size);
    [DllImport("winmm.dll")]
    private static extern int waveOutReset(nint device);
    [DllImport("winmm.dll")]
    private static extern int waveOutClose(nint device);
}
