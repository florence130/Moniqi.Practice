using System;
using System.IO;
using System.Threading;
using NAudio.Wave;
using NVorbis;

namespace AnoMech.Core.Game;

// Volume scales the samples: the output device's own volume would change the game's.
internal sealed class MusicPlayer : IDisposable
{
    private VorbisReader reader;
    private readonly byte[] ogg;
    private readonly WaveOutEvent output;
    // A track without LoopStart/LoopEnd tags plays once, as its SCD loop is empty too.
    private readonly bool loops;
    private readonly long loopStart;
    private readonly long loopEnd;
    private const float FadeInSeconds = 1f;
    private readonly long fadeInFrames;
    private long framesPlayed;
    private long publishedFrame;
    private readonly int sampleRate;
    private readonly float sourceGain;
    private float[] samples = [];
    private readonly object gate = new();
    private volatile float volume;
    private bool disposed;

    public float Volume
    {
        get => volume;
        set => volume = Math.Clamp(value, 0f, 1f);
    }

    public double PositionSeconds => (double)Volatile.Read(ref publishedFrame) / sampleRate;

    internal static void SeekFrame(ref VorbisReader reader, byte[] ogg, long frame)
    {
        // Seeking inside the opening Vorbis block can stall the next read. Consume that prefix
        // sequentially. The largest permitted Vorbis block has 8192 frames.
        if (frame >= 8192)
        {
            _ = reader.TotalSamples; // Build the page index for a reopened stream before seeking.
            reader.SamplePosition = frame;
            return;
        }
        if (frame < reader.SamplePosition || reader.IsEndOfStream)
        {
            // NVorbis can report position zero after a rewind while returning different audio.
            var fresh = new VorbisReader(new MemoryStream(ogg, writable: false), true);
            reader.Dispose();
            reader = fresh;
        }
        var remaining = checked((int)(frame - reader.SamplePosition) * reader.Channels);
        if (remaining == 0) return;
        var scratch = System.Buffers.ArrayPool<float>.Shared.Rent(remaining);
        try
        {
            while (remaining > 0)
            {
                var read = reader.ReadSamples(scratch, 0, remaining);
                if (read == 0) throw new EndOfStreamException();
                remaining -= read;
            }
        }
        finally { System.Buffers.ArrayPool<float>.Shared.Return(scratch); }
    }

    // Back by `seconds` of the track (not before its start; across the loop point back to its end), so a
    // fight held through a stall stays on the beat. The output buffer still plays what it holds (~200ms).
    public void Rewind(double seconds)
    {
        lock (gate)
        {
            if (disposed || seconds <= 0) return;
            var target = reader.SamplePosition - (long)(seconds * reader.SampleRate);
            if (loops && reader.SamplePosition >= loopStart && target < loopStart)
                target = loopEnd - (loopStart - target) % (loopEnd - loopStart);
            SeekFrame(ref reader, ogg, Math.Max(0L, target));
            Volatile.Write(ref publishedFrame, reader.SamplePosition);
        }
    }

    private MusicPlayer(VorbisReader reader, byte[] ogg, float initialVolume, float sourceGain)
    {
        this.sourceGain = sourceGain;
        this.reader = reader;
        this.ogg = ogg;
        sampleRate = reader.SampleRate;
        var hasStart = long.TryParse(reader.Tags.GetTagSingle("LoopStart", false), out var start);
        var hasEnd = long.TryParse(reader.Tags.GetTagSingle("LoopEnd", false), out var end);
        loops = hasStart && hasEnd && start >= 0 && end > start;
        loopStart = loops ? start : 0;
        loopEnd = loops ? Math.Min(end, reader.TotalSamples) : reader.TotalSamples;
        fadeInFrames = (long)(FadeInSeconds * reader.SampleRate);
        Volume = initialVolume;
        output = new WaveOutEvent { DesiredLatency = 200 };
        output.Init(new RawSourceWaveStream(new PcmStream(this), new WaveFormat(reader.SampleRate, 16, reader.Channels)));
    }

    public static MusicPlayer? Start(byte[] ogg, double seconds, float initialVolume, out string error, float sourceGain = 1f)
    {
        error = "";
        MusicPlayer? player = null;
        try
        {
            var reader = new VorbisReader(new MemoryStream(ogg, writable: false), true);
            try { player = new MusicPlayer(reader, ogg, initialVolume, sourceGain); }
            catch { reader.Dispose(); throw; }
            var target = Math.Max(0L, (long)(seconds * reader.SampleRate));
            if (player.loops && target >= player.loopEnd)
                target = player.loopStart + (target - player.loopStart) % (player.loopEnd - player.loopStart);
            if (target >= reader.TotalSamples)
            {
                error = $"{seconds:F2}s is past the end of a track that doesn't loop ({reader.TotalSamples / (double)reader.SampleRate:F2}s)";
                player.Dispose();
                return null;
            }
            SeekFrame(ref player.reader, ogg, target);
            Volatile.Write(ref player.publishedFrame, player.reader.SamplePosition);
            player.output.Play();
            return player;
        }
        catch (Exception e)
        {
            error = $"{e.GetType().Name}: {e.Message}";
            player?.Dispose();
            return null;
        }
    }

    private int ReadPcm(byte[] buffer, int offset, int count)
    {
        var channels = reader.Channels;
        var sampleCount = count / (2 * channels) * channels;
        if (samples.Length < sampleCount) samples = new float[sampleCount];
        Fill(samples, sampleCount);
        for (var i = 0; i < sampleCount; i++)
        {
            var value = (short)Math.Clamp(samples[i] * 32767f, -32768f, 32767f);
            buffer[offset + 2 * i] = (byte)value;
            buffer[offset + 2 * i + 1] = (byte)(value >> 8);
        }
        return sampleCount * 2;
    }

    private void Fill(float[] buffer, int count)
    {
        lock (gate)
        {
            if (disposed)
            {
                Array.Clear(buffer, 0, count);
                return;
            }
            var channels = reader.Channels;
            var written = 0;
            var emptyReads = 0;
            while (written < count)
            {
                var framesLeft = loopEnd - reader.SamplePosition;
                var wanted = (int)Math.Min(count - written, Math.Max(framesLeft, 0) * channels);
                var got = wanted > 0 ? reader.ReadSamples(buffer, written, wanted) : 0;
                written += got;
                if (got > 0 && reader.SamplePosition < loopEnd) { emptyReads = 0; continue; }
                // A stream that yields nothing at its own loop start would spin here.
                if (!loops || (got == 0 && ++emptyReads > 1))
                {
                    Array.Clear(buffer, written, count - written);
                    break;
                }
                SeekFrame(ref reader, ogg, loopStart);
            }
            Volatile.Write(ref publishedFrame, reader.SamplePosition);
            var v = volume;
            for (var i = 0; i < count; i++)
            {
                var frame = framesPlayed + i / channels;
                var sample = buffer[i];
                if (sourceGain != 1f) sample = BoostSample(sample, sourceGain);
                buffer[i] = sample * (frame < fadeInFrames ? v * frame / fadeInFrames : v);
            }
            framesPlayed += count / channels;
        }
    }

    internal static float BoostSample(float sample, float gain)
    {
        // Smoothly compress peaks so a louder phase retains detail at full player volume.
        return sample * gain / (1f + (gain - 1f) * MathF.Abs(sample));
    }

    public void Dispose()
    {
        output.Stop();
        output.Dispose();
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            reader.Dispose();
        }
    }

    private sealed class PcmStream(MusicPlayer player) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => long.MaxValue;
        public override long Position { get => 0; set { } }
        public override int Read(byte[] buffer, int offset, int count) => player.ReadPcm(buffer, offset, count);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
