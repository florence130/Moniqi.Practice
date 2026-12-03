using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.System.Scheduler.Base;
using FFXIVClientStructs.FFXIV.Client.System.Scheduler.Resource;

namespace AnoMech.Tests;

public sealed unsafe class ActionTimelineReadbackTests
{
    [TestCase(false)] [TestCase(true)]
    public void AValidNativeSchedulerRemainsReadableWithoutAnOuterResourceHandle(bool hasSchedulerResource)
    {
        SchedulerTimeline scheduler = default;
        SchedulerResource resource = default;
        scheduler.SchedulerResource = hasSchedulerResource ? &resource : null;
        scheduler.CurrentTimestamp = 31.75f;
        Assert.That(resource.Resource == null, Is.True);
        var readable = BattleCharaProxy.TryReadTimelinePlayback(&scheduler, out var playback);
        Assert.That(readable, Is.True);
        Assert.That(playback.Present, Is.True);
        Assert.That(playback.Timestamp, Is.EqualTo(31.75f));
        Assert.That(resource.Resource == null && scheduler.CurrentTimestamp == 31.75f, Is.True,
            "Reading a native scheduler must not allocate resources or advance playback.");
    }

    [Test]
    public void AUnavailableNativeSchedulerDoesNotImplyCompletion()
    {
        Assert.That(BattleCharaProxy.TryReadTimelinePlayback(null, out _), Is.False);
    }

    [TestCase(float.NaN)] [TestCase(float.PositiveInfinity)] [TestCase(float.NegativeInfinity)]
    public void InvalidNativePlaybackPositionsRemainUnknown(float timestamp)
    {
        SchedulerTimeline scheduler = default;
        scheduler.CurrentTimestamp = timestamp;
        Assert.That(BattleCharaProxy.TryReadTimelinePlayback(&scheduler, out _), Is.False);
    }
}
