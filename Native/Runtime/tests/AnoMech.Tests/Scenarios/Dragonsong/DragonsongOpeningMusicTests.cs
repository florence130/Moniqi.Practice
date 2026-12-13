using System;
using System.IO;
using AnoMech.Core.Game;
using Lumina;
using NVorbis;

namespace AnoMech.Tests;

public class DragonsongOpeningMusicTests
{
    [Test]
    public void OpeningTrackCanResumeAtSubFrameOffsets()
    {
        var sqpack = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(sqpack)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK to read the installed opening track.");
        using var data = new GameData(sqpack!);
        var file = data.GetFile("music/ex4/BGM_EX4_Event_Soten.scd");
        Assert.That(file, Is.Not.Null);
        var ogg = ScdOgg.Extract(file!.Data, out var error);
        Assert.That(ogg, Is.Not.Null, error);
        using var reference = new VorbisReader(new MemoryStream(ogg!), true);
        var reader = new VorbisReader(new MemoryStream(ogg!), true);
        try
        {
            Assert.That(reader.TotalSamples, Is.GreaterThan(16384), "Index the stream as the player does before seeking.");
            var expected = new float[16384 * reader.Channels];
            Assert.That(reference.ReadSamples(expected, 0, expected.Length), Is.EqualTo(expected.Length));
            var output = new float[4096 * reader.Channels];
            foreach (var frame in new[] { 0, 1, 220, 441, 8191, 220 })
            {
                MusicPlayer.SeekFrame(ref reader, ogg!, frame);
                Assert.That(reader.ReadSamples(output, 0, output.Length), Is.EqualTo(output.Length));
                Assert.That(output.AsSpan().SequenceEqual(expected.AsSpan(frame * reader.Channels, output.Length)), Is.True, $"Frame {frame}");
            }
        }
        finally { reader.Dispose(); }
    }
}
