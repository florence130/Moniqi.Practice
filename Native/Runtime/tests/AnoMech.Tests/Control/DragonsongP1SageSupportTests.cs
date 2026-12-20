using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed class DragonsongP1SageSupportTests
{
    [TestCase(0d, 2.5f, true)]
    [TestCase(.4d, 1f, true)]
    [TestCase(0d, 2.51f, false)]
    [TestCase(0d, -.1f, false)]
    public void P1SageHolosCanTakeTheLastSlotBeforeAnotherDosis(double gcd, float remaining, bool urgent)
    {
        var step = DragonsongFight.P1SupportSteps.Single(s => s.Key == "p1-flame-holos");
        var holos = new DragonsongFight.P1SupportEntry(step, null, step.Action);
        var dosis = new DragonsongFight.P1SupportEntry(new("dosis", 40, 24312, PartyRole.ShieldHealer, 80, 86, ReferenceGcd: 0), null, 24312);
        Assert.That(step.Recovery, Is.False);
        Assert.That(ClientCombatRuntime.OrderP1Support([dosis, holos], gcd, step.Until - remaining).First(),
            Is.SameAs(urgent ? holos : dosis));
    }
}

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private void ReleaseP1SageSupport(uint expected)
    {
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(expected), bridge.Failure);
        Assert.That(BeginP6Support(plan!), Is.True, bridge.Failure);
        if (plan!.Cast.CastSeconds > 0) AdvanceP6Pet(plan.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(plan), Is.True, bridge.Failure);
    }

    [Test]
    public void P1SageReservesOnlyTheAssignedWindowsAndReleasesSurplus()
    {
        StartP1Source("SGE", PartyRole.ShieldHealer);
        SetP6Clock(7.77f);
        var opening = P6Fight.P1SageReservations(game.World, source, bridge);
        foreach (var action in new uint[] { 24296, 24303, 24299, 24310 })
            Assert.That(opening.Holds(action), Is.True, $"Opening action {action}");
        Assert.That(opening.Holds(24302), Is.False, "Early Physis II can recharge before Heavensflame");
        SetP6Clock(30.46f);
        Assert.That(P6Fight.P1SageReservations(game.World, source, bridge).Holds(24302), Is.True);
        SetP6Clock(40f);
        var surplus = P6Fight.P1SageReservations(game.World, source, bridge);
        Assert.That(surplus.Holds(24296), Is.False, "A full gauge can fund a single-target recovery here");
        Assert.That(surplus.Holds(24310), Is.True);
        P6Fight.SourceOwnsP1Support = false;
        Assert.That(P6Fight.P1SageReservations(game.World, source, bridge), Is.EqualTo(default(DragonsongFight.P1SageReserve)));
    }

    [TestCase(12.5f, 1, 45u, 24284u)]
    [TestCase(71f, 3, 60u, 24286u)]
    public void P1SageUsesNecessaryOriginalHealingWhileInstantActionsAreReserved(float at, int patients, uint percent, uint action)
    {
        StartP1Source("SGE", PartyRole.ShieldHealer);
        // Establish Kardia through its normal input before measuring discretionary healing.
        SetP6Clock(at - 1.5f);
        ReleaseP1SageSupport(24285);
        AdvanceP6Pet(1.5);
        Assert.That(bridge.FriendlyLinks, Has.Count.EqualTo(1));
        SetP6Clock(at);
        var members = game.World.Party.AllMembers().Where(m => m != source).Take(patients).ToArray();
        foreach (var member in members)
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth * percent / 100;
        var before = members[0].Health;
        ReleaseP1SageSupport(action);
        AdvanceP6Pet(1.2);
        Assert.That(members[0].Health, Is.GreaterThan(before));
        Assert.That(bridge.Resource("ADDERSGALL"), Is.EqualTo(3));
        Assert.That(bridge.Actions(24310).Single(a => a.Key == "HOLOS").Ready, Is.True);
    }

    [Test]
    public void P1SageBlazePairLeavesTheTimerRunningForSecondHoly()
    {
        StartP1Source("SGE", PartyRole.ShieldHealer);
        SetP6Clock(24);
        ReleaseP1SageSupport(24298);
        Assert.That(bridge.Resource("ADDERSGALL"), Is.EqualTo(2));
        bridge.Advance(8);
        SetP6Clock(32);
        var patient = game.World.Party.Get(PartyRole.CasterDps)!;
        fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth / 2;
        ReleaseP1SageSupport(24299);
        Assert.That(bridge.Resource("ADDERSGALL"), Is.EqualTo(1));
        Assert.That(P6Fight.P1SageReservations(game.World, source, bridge).Holds(24296), Is.True);
        SetP6Clock(58.5f);
        var holy = P6Fight.PlannedP1Support(game.World, source, out var now).Single(e => e.Action == 24298);
        Assert.That(P6Fight.EvaluateP1Support(game.World, source, bridge, holy, now, out _),
            Is.EqualTo(DragonsongFight.P1SupportReadiness.Waiting), "The phase clock alone cannot grant a stack");
        bridge.Advance(26.5);
        Assert.That(bridge.Resource("ADDERSGALL"), Is.EqualTo(2));
        ReleaseP1SageSupport(24298);
        Assert.That(bridge.Resource("ADDERSGALL"), Is.EqualTo(1));
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [Test]
    public void P1SageHolosProtectsTheThreeHeavensflameCasualtiesAtFullHealth()
    {
        StartP1Source("SGE", PartyRole.ShieldHealer);
        SetP6Clock(80);
        ReleaseP1SageSupport(24302);
        AdvanceP6Pet(3);
        SetP6Clock(83);
        Assert.That(game.World.Party.AllMembers().All(m => m.Health == m.MaxHealth), Is.True);
        ReleaseP1SageSupport(24310);
        AdvanceP6Pet(.9);
        foreach (var seat in new[] { PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.CasterDps })
        {
            var member = game.World.Party.Get(seat)!;
            Assert.That(member.FindStatus(3003, source.GameObjectId), Is.Not.Null, seat.ToString());
            Assert.That(member.FindStatus(3365, source.GameObjectId), Is.Not.Null, seat.ToString());
        }
        Assert.That(bridge.Actions(24310).Single(a => a.Key == "HOLOS").Ready, Is.False);
        Assert.That(bridge.Resource("ADDERSGALL"), Is.EqualTo(3));
    }

    [Test]
    public void P1SageWaitsForAnInjuredReturneeBeforeSpendingIxochole()
    {
        StartP1Source("SGE", PartyRole.ShieldHealer);
        SetP6Clock(92);
        var patient = game.World.Party.Get(PartyRole.CasterDps)!;
        var entry = P6Fight.PlannedP1Support(game.World, source, out var now).Single(e => e.Action == 24299);
        Assert.That(P6Fight.EvaluateP1Support(game.World, source, bridge, entry, now, out _),
            Is.EqualTo(DragonsongFight.P1SupportReadiness.Waiting));
        fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth * 4 / 5;
        patient.SetPosition(new Vector3(60, 0, 0));
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(24299));
        Assert.That(bridge.Resource("ADDERSGALL"), Is.EqualTo(3));
        patient.SetPosition(Vector3.Zero);
        ReleaseP1SageSupport(24299);
        AdvanceP6Pet(3);
        SetP6Clock(95);
        ReleaseP1SageSupport(24298);
        Assert.That(bridge.Resource("ADDERSGALL"), Is.EqualTo(1));
    }
}
