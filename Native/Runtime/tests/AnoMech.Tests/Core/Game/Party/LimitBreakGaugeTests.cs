using AnoMech.Core.Game.Party;
namespace AnoMech.Tests;
public sealed class LimitBreakGaugeTests
{
    private static LimitBreakPartyMember[] Standard() => new uint[]{21,19,24,28,22,20,23,25}.Select((job,index)=>new LimitBreakPartyMember(job,(PartyRole)index)).ToArray();
    [Test]
    public void P5MechanicCreditsRequireAnActiveEncounterAndRespectCapacity()
    {
        FakeGame.Install();
        var gauge = new LimitBreakGauge(() => null);
        gauge.CreditDragonsongP5Mechanic(true);
        Assert.That(gauge.CurrentUnits, Is.Zero);
        gauge.ConfigureEncounterPassive(Standard(), 3, 220, 0);
        gauge.CreditDragonsongP5Mechanic(false);
        for (int i = 0; i < 4; ++i) gauge.CreditDragonsongP5Mechanic(true);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(10000));
        gauge.Set(2.99f);
        gauge.CreditDragonsongP5Mechanic(true);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(30000));
    }

    [Test]
    public void SelectedEncounterChangesCapacityAndRateWithoutRefillingAndRestartsAfterSpend()
    {
        FakeGame.Install(); var gauge = new LimitBreakGauge(() => null);
        gauge.ConfigureEncounterPassive(Standard(), 2, 140, 0);
        gauge.AdvanceReferencePassive(3, true);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(140));
        gauge.Set(3);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(20000));
        gauge.ConfigureEncounterPassive(Standard(), 3, 220, 3);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(20000));
        gauge.AdvanceReferencePassive(6, true);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(20220));
        gauge.ConfigureEncounterPassive(Standard(), 3, 110, 7);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(20220));
        gauge.Spend();
        gauge.AdvanceReferencePassive(9.9, true);
        Assert.That(gauge.CurrentUnits, Is.Zero);
        gauge.AdvanceReferencePassive(10, true);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(110));
        gauge.ConfigureEncounterPassive(Standard(), 3, 220, 10);
        gauge.AdvanceReferencePassive(13, true);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(330));
        gauge.Restore();
        Assert.That(gauge.AvailableBars, Is.EqualTo(3));
        gauge.ConfigureReferencePassive(Standard());
        gauge.AdvanceReferencePassive(3, true);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(220));
    }

    [Test]
    public void InvalidEncounterPoliciesLeaveTheGaugeUntouched()
    {
        FakeGame.Install(); var gauge = new LimitBreakGauge(() => null);
        gauge.Set(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => gauge.ConfigureEncounterPassive(Standard(), 3, 10000, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => gauge.ConfigureEncounterPassive(Standard(), 2, 220, 0));
        Assert.That(gauge.CurrentUnits, Is.EqualTo(10000));
    }
    [Test]
    public void ReferenceTicksPreserveRemainderSpendAndResetWithoutFreeGauge()
    {
        FakeGame.Install(); var gauge=new LimitBreakGauge(()=>null);
        Assert.That(gauge.ConfigureReferencePassive(Standard()),Is.True);
        gauge.AdvanceReferencePassive(2.9,true); Assert.That(gauge.CurrentUnits,Is.Zero);
        gauge.AdvanceReferencePassive(3,true); Assert.That(gauge.CurrentUnits,Is.EqualTo(220));
        gauge.AdvanceReferencePassive(6,true); Assert.That(gauge.CurrentUnits,Is.EqualTo(440));
        gauge.AdvanceReferencePassive(6,true); Assert.That(gauge.CurrentUnits,Is.EqualTo(440));
        gauge.AdvanceReferencePassive(60,false); Assert.That(gauge.CurrentUnits,Is.EqualTo(440));
        gauge.AdvanceReferencePassive(63,true); Assert.That(gauge.CurrentUnits,Is.EqualTo(660));
        gauge.Spend(); gauge.AdvanceReferencePassive(66,true); Assert.That(gauge.CurrentUnits,Is.EqualTo(220));
        gauge.AdvanceReferencePassive(1000,true); Assert.That(gauge.CurrentUnits,Is.EqualTo(30000));
        var oldEpoch=gauge.ObservationEpoch; gauge.Restore();
        Assert.That(gauge.CurrentUnits,Is.Zero); Assert.That(gauge.ObservationEpoch,Is.Not.EqualTo(oldEpoch));
        Assert.That(gauge.PassiveGenerationEnabled,Is.False);
        gauge.ConfigureReferencePassive(Standard()); gauge.AdvanceReferencePassive(3,true); Assert.That(gauge.CurrentUnits,Is.EqualTo(220));
    }
    [Test]
    public void UnsupportedCompositionNeverGuessesPenalty()
    {
        FakeGame.Install(); var gauge=new LimitBreakGauge(()=>null);var party=Standard();
        party[1]=party[0]; Assert.That(gauge.ConfigureReferencePassive(party),Is.False);
        gauge.AdvanceReferencePassive(1000,true);Assert.That(gauge.CurrentUnits,Is.Zero);
        party=Standard();party[1]=party[1] with { Role=PartyRole.CasterDps };
        Assert.That(gauge.ConfigureReferencePassive(party),Is.False);
        Assert.That(gauge.ConfigureReferencePassive(Standard().Take(7)),Is.False);
    }
    [Test]
    public void ObservationsRequireProvenanceOrderedTimeAndCurrentRunRevision()
    {
        FakeGame.Install();var gauge=new LimitBreakGauge(()=>null);
        var first=new LimitBreakObservation(gauge.ObservationEpoch,gauge.Revision,100,3,10000,220,"fixture-only",new string('A',64),"row1");
        Assert.That(gauge.TryApplyObservation(first,out _),Is.True);
        Assert.That(gauge.TryApplyObservation(first with { ExpectedRevision=gauge.Revision },out _),Is.False);
        Assert.That(gauge.TryApplyObservation(first with { ExpectedRevision=gauge.Revision,EventReference="row2",TimestampMilliseconds=99 },out _),Is.False);
        Assert.That(gauge.TryApplyObservation(first with { ExpectedRevision=gauge.Revision,EventReference="row2",SourceSha256="unknown" },out _),Is.False);
        var queued=first with { ExpectedRevision=gauge.Revision,EventReference="row2",TimestampMilliseconds=200 };
        gauge.Spend(); Assert.That(gauge.TryApplyObservation(queued,out _),Is.False);Assert.That(gauge.CurrentUnits,Is.Zero);
        gauge.Restore();Assert.That(gauge.TryApplyObservation(queued with { ExpectedRevision=gauge.Revision },out _),Is.False);
    }
}
