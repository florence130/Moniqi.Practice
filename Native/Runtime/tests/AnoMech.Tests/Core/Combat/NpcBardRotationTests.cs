using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class NpcBardRotationTests
{
    private static NpcCombatPreset Preset() { Assert.That(NpcCombatPresets.TryGet(23,out var p),Is.True);return p!; }
    [Test]
    public void DirectGcdAndOffGcdHaveIndependentStartClocksAndSuccessCommit()
    {
        var rotation=new NpcBardRotation();var preset=Preset();
        var gcd=rotation.Prepare(preset,0);Assert.That(gcd.Action.ActionId,Is.EqualTo(16495));Assert.That(gcd.Action.Potency,Is.EqualTo(200));
        Assert.That(gcd.Action.PrimaryCostValue,Is.Zero);Assert.That(gcd.Action.BaseCastMilliseconds,Is.Zero);
        Assert.That(rotation.Commit(gcd),Is.False);Assert.That(rotation.MarkStarted(gcd),Is.True);
        Assert.That(rotation.Prepare(preset,.6).Supported,Is.False);
        Assert.That(rotation.MarkStarted(gcd),Is.False);
        Assert.That(rotation.SuccessfulGlobalActions,Is.Zero);Assert.That(rotation.Commit(gcd),Is.True);Assert.That(rotation.Commit(gcd),Is.False);
        var ogcd=rotation.Prepare(preset,.6);Assert.That(ogcd.Action.ActionId,Is.EqualTo(110));Assert.That(ogcd.RecastSeconds,Is.EqualTo(15));
        Assert.That(rotation.MarkStarted(ogcd),Is.True);rotation.Cancel(ogcd);Assert.That(rotation.Commit(ogcd),Is.False);
        Assert.That(rotation.OffGlobalReadyAt,Is.EqualTo(15.6));Assert.That(rotation.SuccessfulOffGlobalActions,Is.Zero);
        Assert.That(rotation.Prepare(preset,1.2).Supported,Is.False);
        var next=rotation.Prepare(preset,rotation.GlobalReadyAt);Assert.That(next.IsGlobalCooldown,Is.True);
        Assert.That(rotation.MarkStarted(next),Is.True);Assert.That(rotation.GlobalReadyAt,Is.LessThan(rotation.OffGlobalReadyAt));
        Assert.That(rotation.Commit(next),Is.True);Assert.That(rotation.SuccessfulGlobalActions,Is.EqualTo(2));
        Assert.That(NpcBardRotation.TryGetSpec(next,out var spec),Is.True);Assert.That(spec!.Range,Is.EqualTo(-1));
    }
    [Test]
    public void ResetInvalidatesPreparedAndInFlightPlansWithoutInventingCharges()
    {
        var rotation=new NpcBardRotation();var preset=Preset();var old=rotation.Prepare(preset,0);
        rotation.Reset();Assert.That(rotation.MarkStarted(old),Is.False);
        var first=rotation.Prepare(preset,0);Assert.That(rotation.MarkStarted(first),Is.True);rotation.Reset();Assert.That(rotation.Commit(first),Is.False);
        Assert.That(rotation.SuccessfulGlobalActions,Is.Zero);Assert.That(rotation.Prepare(preset,0).Action.ActionId,Is.EqualTo(16495));
        Assert.That(rotation.Prepare(preset,double.NaN).Supported,Is.False);
        Assert.That(rotation.Prepare(preset with { JobId=5 },0).Supported,Is.False);
        Assert.That(rotation.Prepare(preset with { Profile=preset.Profile with { Level=94 } },0).Supported,Is.False);
    }
}
