using System;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NVorbis;

namespace AnoMech.Windows;

// Both stereo stems feed the same device callback to keep dialogue and effects on one clock.
internal sealed class EdenSceneAudio : ISampleProvider, IDisposable
{
    private readonly VorbisReader effects;
    private readonly VorbisReader? voice;
    private readonly WaveOutEvent output;
    private float[] samples = [];
    internal volatile float EffectsVolume;
    internal volatile float VoiceVolume;
    public WaveFormat WaveFormat { get; }

    internal EdenSceneAudio(byte[] encodedEffects, byte[]? encodedVoice)
    {
        effects = new VorbisReader(new MemoryStream(encodedEffects, false), true);
        output = new WaveOutEvent { DesiredLatency = 100 };
        try
        {
            voice = encodedVoice == null ? null : new VorbisReader(new MemoryStream(encodedVoice, false), true);
            if (effects.SampleRate != 48000 || effects.Channels != 2 ||
                (voice != null && (voice.Channels != 2 || voice.SampleRate != effects.SampleRate || voice.TotalSamples != effects.TotalSamples)))
                throw new InvalidDataException("Unexpected scene audio format.");
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(effects.SampleRate, 2);
            output.Init(new SampleToWaveProvider16(this));
        }
        catch { output.Dispose(); voice?.Dispose(); effects.Dispose(); throw; }
    }

    internal void Play() => output.Play();

    public int Read(float[] buffer, int offset, int count)
    {
        int read = effects.ReadSamples(buffer, offset, count);
        var stereo = buffer.AsSpan(offset, read);
        ReadOnlySpan<float> dialogue = default;
        if (voice != null)
        {
            if (samples.Length < read) samples = new float[read];
            int received = 0;
            while (received < read)
            {
                int amount = voice.ReadSamples(samples, received, read - received);
                if (amount == 0) break;
                received += amount;
            }
            dialogue = samples.AsSpan(0, received);
        }
        Mix(stereo, dialogue, EffectsVolume, VoiceVolume);
        return read;
    }

    internal static void Mix(Span<float> stereo, ReadOnlySpan<float> dialogue, float effectsGain, float voiceGain)
    {
        for (int i = 0; i < stereo.Length; i++)
        {
            float sample = stereo[i] * effectsGain;
            if (i < dialogue.Length) sample += dialogue[i] * voiceGain;
            stereo[i] = Math.Clamp(sample, -1f, 1f);
        }
    }

    public void Dispose()
    {
        output.Dispose();
        voice?.Dispose();
        effects.Dispose();
    }
}
