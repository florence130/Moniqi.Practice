using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests.Core.Native;

public sealed class CombatProfileSpellSpeedTests
{
    private static CombatStatsSnapshot Stats => new(100,1,28,90,0,false,90,
        390,390,2400,390,2600,1100,1400,1400,400,400,400,1007,
        0,0,0,5,2600,0,0,0,null,DateTimeOffset.UnixEpoch,Array.Empty<string>());
    private static CombatEquipmentObservation Equipment(int delta=0) => new(100,DateTimeOffset.UnixEpoch,605,true,
        Array.Empty<EquipmentSlotObservation>(),new(true,new Dictionary<uint,int>{{46,delta}},
            new Dictionary<string,IReadOnlyDictionary<uint,int>>(),Array.Empty<string>()),Array.Empty<string>());

    [Test]
    public void ActualAndProjectedSpellSpeedRetainExactSameIdentitySourceAndOnlyStat46Delta()
    {
        var result=CombatProfileReader.SpellSpeeds(Stats,Equipment(-83),100,28,true);
        Assert.That(result.Current,Is.EqualTo(1007));
        Assert.That(result.Projected,Is.EqualTo(924));
        var missingDelta=Equipment() with { Sync=Equipment().Sync with { StatDelta=new Dictionary<uint,int>{{45,-999},{5,-50}} } };
        Assert.That(CombatProfileReader.SpellSpeeds(Stats,missingDelta,100,28,true).Projected,Is.EqualTo(1007));
    }

    [Test]
    public void IncompleteOrUnsupportedProjectionDoesNotDiscardReliableCurrentSpellSpeed()
    {
        var equipment=Equipment(-83);
        var cases=new[] { equipment with { FullCoverage=false },
            equipment with { TargetItemLevel=600 },
            equipment with { Unsupported=new[]{"Equipment context unknown"} },
            equipment with { Sync=equipment.Sync with { Supported=false } },
            equipment with { Sync=equipment.Sync with { Unsupported=new[]{"Missing slot"} } } };
        foreach(var item in cases)
        {
            var result=CombatProfileReader.SpellSpeeds(Stats,item,100,28,true);
            Assert.That(result.Current,Is.EqualTo(1007));
            Assert.That(result.Projected,Is.Null);
        }
        Assert.That(CombatProfileReader.SpellSpeeds(Stats,equipment,100,28,false),Is.EqualTo(((int?)1007,(int?)null)));
    }

    [Test]
    public void ActorJobLevelAndSyncChangesInvalidateBothSpeedValues()
    {
        var invalidStats=new[] { Stats with { EntityId=0 },Stats with { EntityId=0xE0000000 },
            Stats with { ClassJobId=21 }, Stats with { EffectiveLevel=89 },Stats with { IsLevelSynced=true } };
        foreach(var stats in invalidStats)
            Assert.That(CombatProfileReader.SpellSpeeds(stats,Equipment(),100,28,true),Is.EqualTo(((int?)null,(int?)null)));
        Assert.That(CombatProfileReader.SpellSpeeds(Stats,Equipment() with { EntityId=200 },100,28,true).Current,Is.Null);
        Assert.That(CombatProfileReader.SpellSpeeds(Stats,Equipment(),200,28,true).Current,Is.Null);
        Assert.That(CombatProfileReader.SpellSpeeds(Stats,Equipment(),100,24,true).Current,Is.Null);
    }

    [TestCase(0)] [TestCase(399)] [TestCase(100001)] [TestCase(int.MaxValue)]
    public void UnknownOrOutOfBoundsActualSpeedIsNotReplacedWithFourHundred(int speed)
    {
        var result=CombatProfileReader.SpellSpeeds(Stats with { SpellSpeed=speed },Equipment(),100,28,true);
        Assert.That(result.Current,Is.Null);Assert.That(result.Projected,Is.Null);
    }

    [TestCase(-608)] [TestCase(int.MinValue)] [TestCase(int.MaxValue)]
    public void InvalidProjectedSpeedStaysNullWithoutOverflowOrChangingActual(int delta)
    {
        var result=CombatProfileReader.SpellSpeeds(Stats,Equipment(delta),100,28,true);
        Assert.That(result.Current,Is.EqualTo(1007));Assert.That(result.Projected,Is.Null);
    }

    [TestCase(400)] [TestCase(100000)]
    public void SupportedBoundarySpeedsAreRetained(int speed)
    {
        var result=CombatProfileReader.SpellSpeeds(Stats with { SpellSpeed=speed },Equipment(),100,28,true);
        Assert.That(result.Current,Is.EqualTo(speed));Assert.That(result.Projected,Is.EqualTo(speed));
    }

    [Test]
    public void OlderObservationJsonLeavesNewNullableSpeedFieldsUnknown()
    {
        var profiles=new CombatProfileBuildResult(null,null,false,Array.Empty<string>(),Array.Empty<string>());
        var older=new CombatProfileObservation(100,DateTimeOffset.UnixEpoch,69,40,30,"Fixture",Array.Empty<uint>(),profiles);
        var document=JsonSerializer.SerializeToNode(older)!.AsObject();
        document.Remove(nameof(CombatProfileObservation.CurrentSpellSpeed));
        document.Remove(nameof(CombatProfileObservation.ProjectedSpellSpeed));
        var restored=JsonSerializer.Deserialize<CombatProfileObservation>(document.ToJsonString())!;
        Assert.That(restored.CurrentSpellSpeed,Is.Null);Assert.That(restored.ProjectedSpellSpeed,Is.Null);
        var current=older with { CurrentSpellSpeed=1007,ProjectedSpellSpeed=924 };
        var roundtrip=JsonSerializer.Deserialize<CombatProfileObservation>(JsonSerializer.Serialize(current))!;
        Assert.That(roundtrip.CurrentSpellSpeed,Is.EqualTo(1007));Assert.That(roundtrip.ProjectedSpellSpeed,Is.EqualTo(924));
    }
}
