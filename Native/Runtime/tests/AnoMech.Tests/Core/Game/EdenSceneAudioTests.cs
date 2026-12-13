using System;
using AnoMech.Windows;
using NUnit.Framework;

namespace AnoMech.Tests;

[TestFixture]
public class EdenSceneAudioTests
{
    [TestCase(1f, 0f, .25f, -.5f)]
    [TestCase(0f, 1f, -.75f, .5f)]
    [TestCase(.5f, .25f, -.0625f, -.125f)]
    public void BothStereoBusesKeepTheirOwnGain(float effects, float voice, float left, float right)
    {
        float[] stereo = [.25f, -.5f, 7];
        EdenSceneAudio.Mix(stereo.AsSpan(0, 2), [-.75f, .5f], effects, voice);
        Assert.That(stereo, Is.EqualTo(new[] { left, right, 7f }));
    }

    [Test]
    public void EndingUsesEffectsAndStopsAtTheLastFrame()
    {
        float[] stereo = [.125f, .25f, -.5f, .75f, 7, 7];
        EdenSceneAudio.Mix(stereo.AsSpan(0, 4), [], .5f, 0f);
        Assert.That(stereo, Is.EqualTo(new[] { .0625f, .125f, -.25f, .375f, 7f, 7f }));
    }
}
