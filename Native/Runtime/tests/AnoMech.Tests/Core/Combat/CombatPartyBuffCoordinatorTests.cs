using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatPartyBuffCoordinatorTests
{
    private readonly Guid world = Guid.NewGuid();
    private CombatActorToken Actor(uint id, long generation = 1) => new(world, generation, Guid.NewGuid(), id, id);
    private CombatPartyBuffCoordinator Coordinator() => new(world, 1, new HashSet<uint> { 1878, 1221, 2964 }, new HashSet<uint> { 1221 });

    [Test] public void FriendlyBuffsReachOnlyTheirObservedRecipientsAndDebuffsKeepTheEnemyIdentity()
    {
        var buffs = Coordinator(); var healer = Actor(1); var tank = Actor(2); var caster = Actor(3); var boss = Actor(10);
        buffs.Observe(20, [new(healer, tank, 1878, 1, 10, 0, false), new(healer, boss, 1221, 1, 15, 0, true)]);
        var tankEffects = buffs.ForRecipient(tank, 5); var casterEffects = buffs.ForRecipient(caster, 8);
        Assert.That(tankEffects, Has.Count.EqualTo(2)); Assert.That(casterEffects, Has.Count.EqualTo(1));
        Assert.That(tankEffects.Single(b => b.StatusId == 1878).Target, Is.Null);
        Assert.That(tankEffects.Single(b => b.StatusId == 1221).Target, Is.EqualTo(boss));
        Assert.That(tankEffects.Single(b => b.StatusId == 1221).Start, Is.EqualTo(5));
        Assert.That(casterEffects.Single().End, Is.EqualTo(23));
        Assert.That(buffs.ForRecipient(healer, 0).Single().OwnSource, Is.True);
        Assert.That(casterEffects.Single().OwnSource, Is.False);
    }

    [Test] public void RemovalStopsFutureApplicationsButKeepsTheEarlierDotSnapshotWindow()
    {
        var buffs = Coordinator(); var source = Actor(1); var recipient = Actor(2);
        buffs.Observe(10, [new(source, recipient, 1878, 1, 20, 0, false)]);
        buffs.Observe(13, [new(source, recipient, 1878, 1, 17, 0, false)]);
        Assert.That(buffs.RetainedWindows, Is.EqualTo(1));
        Assert.That(buffs.Revision, Is.EqualTo(1));
        buffs.Observe(16, []);
        Assert.That(buffs.Revision, Is.EqualTo(2));
        var effect = buffs.ForRecipient(recipient, 6).Single();
        Assert.That(effect.Start, Is.Zero); Assert.That(effect.End, Is.EqualTo(6));
        Assert.That(effect.Start <= 2 && effect.End > 2, Is.True);
        Assert.That(effect.Start <= 7 && effect.End > 7, Is.False);
    }

    [Test] public void RefreshAndStackChangeCloseTheirPreviousTierWithoutOverwritingItsHistory()
    {
        var buffs = Coordinator(); var source = Actor(1); var recipient = Actor(2);
        buffs.Observe(10, [new(source, recipient, 2964, 1, 20, 0, false)]);
        buffs.Observe(15, [new(source, recipient, 2964, 3, 20, 1, false)]);
        var effects = buffs.ForRecipient(recipient, 5);
        Assert.That(effects.Select(e => e.Stacks), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(effects[0].End, Is.EqualTo(effects[1].Start));
        Assert.That(effects[1].End, Is.EqualTo(25));
    }

    [Test] public void InvalidObservationsCannotPartiallyReplaceTheLastConfirmedFrame()
    {
        var buffs = Coordinator(); var source = Actor(1); var recipient = Actor(2);
        var valid = new CombatPartyBuffObservation(source, recipient, 1878, 1, 20, 0, false);
        buffs.Observe(10, [valid]);
        Assert.Throws<InvalidOperationException>(() => buffs.Observe(11, [valid, valid with { Target = Actor(3, 2) }]));
        Assert.Throws<InvalidOperationException>(() => buffs.Observe(11, [valid with { Remaining = double.NaN }]));
        Assert.Throws<InvalidOperationException>(() => buffs.Observe(11, [valid with { StatusId = 1221 }]));
        Assert.Throws<InvalidOperationException>(() => buffs.Observe(9, []));
        Assert.That(buffs.ForRecipient(recipient, 0).Single().End, Is.EqualTo(20));
    }

    [Test] public void NativeEntityIdReuseDoesNotTransferAnOldFriendlyEffectToANewActorInstance()
    {
        var buffs = Coordinator(); var source = Actor(1); var old = Actor(2); var replacement = Actor(2);
        buffs.Observe(0, [new(source, old, 1878, 1, 20, 0, false)]);
        Assert.That(buffs.ForRecipient(replacement, 0), Is.Empty);
    }

    [Test] public void HealingOnlyReconcilesRoundoffFromTheMatchingAdvance()
    {
        const double returned = 11.999999999999996;
        var tick = new CombatJobModelBridge.HealingTick(12, returned);
        var buffs = Coordinator();
        var effect = new CombatPartyBuffObservation(Actor(1), Actor(2), 1878, 1, 10, 0, false);
        buffs.Observe(12, [effect]);
        var time = tick.ObservationTime(returned);
        buffs.Observe(time, [effect]);
        Assert.That(buffs.ForRecipient(effect.Target, time).Single().End, Is.EqualTo(22));
        Assert.That(buffs.Revision, Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => buffs.Observe(tick.ObservationTime(Math.BitDecrement(returned)), []));
        var reversed = new CombatJobModelBridge.HealingTick(12, 11.999);
        Assert.Throws<InvalidOperationException>(() => buffs.Observe(reversed.ObservationTime(11.999), []));
    }

    [Test] public void OneUlpSourceTickRoundoffDoesNotReverseOrRefreshObservedWindows()
    {
        var buffs=Coordinator();var source=Actor(1);var target=Actor(2);
        var endpoint=34.250000000000014;var returned=34.25000000000001;
        var effect=new CombatPartyBuffObservation(source,target,1878,1,10,0,false);
        buffs.Observe(endpoint,[effect]);
        buffs.Observe(returned,[effect]);
        Assert.That(buffs.Revision,Is.EqualTo(1));
        Assert.That(buffs.RetainedWindows,Is.EqualTo(1));
        Assert.That(buffs.ForRecipient(target,endpoint).Single().End,Is.EqualTo(endpoint+10));
        Assert.Throws<InvalidOperationException>(()=>buffs.Observe(Math.BitDecrement(returned),[]));
        Assert.Throws<InvalidOperationException>(()=>buffs.Observe(double.NaN,[]));
        Assert.That(buffs.ForRecipient(target,endpoint).Single().End,Is.EqualTo(endpoint+10));
    }

    [Test] public void DuplicateProvidersRemainSeparateUntilTheSourceAppliesItsOwnBuffTypeStackingRules()
    {
        var buffs = Coordinator(); var first = Actor(1); var second = Actor(2); var recipient = Actor(3);
        buffs.Observe(10, [new(first, recipient, 1878, 1, 20, 0, false), new(second, recipient, 1878, 1, 20, 0, false)]);
        Assert.That(buffs.ForRecipient(recipient, 0), Has.Count.EqualTo(2));
    }
}
