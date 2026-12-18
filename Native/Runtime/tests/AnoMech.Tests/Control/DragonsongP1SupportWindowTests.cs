using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private void ReleaseP1WindowAbility(uint action)
    {
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(action), bridge.Failure);
        Assert.That(BeginP6Support(plan!), Is.True, bridge.Failure);
        Assert.That(ReleaseP6Support(plan!), Is.True, bridge.Failure);
    }

    [TestCase(92.226f)] // .42 Ruin II at 91.426
    [TestCase(92.516f)] // .43 Ruin II at 91.716
    public void P1SupportWindowBlessingUsesTheRealEosWeaveBeforeSuccor(float time)
    {
        StartP1Source("SCH", PartyRole.ShieldHealer);
        PrepareP6Eos();
        PrimeP6Weave();
        SetP6Clock(time);
        var patient = game.World.Party.Get(PartyRole.CasterDps)!;
        fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth / 2;
        var before = patient.Health;
        Assert.That(bridge.Resource("AETHERFLOW"), Is.Zero);
        ReleaseP1WindowAbility(16543);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 16544), Is.False);
        AdvanceP6Pet(1.2);
        var heal = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 16544);
        Assert.That(heal.Source, Is.EqualTo(bridge.Summons.Single().Pawn!.EntityId));
        Assert.That(patient.Health, Is.GreaterThan(before));
        Assert.That(bridge.Resource("AETHERFLOW"), Is.Zero);
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void P1SupportWindowBlessingWaitsForBothEosAndInjury(bool eos, bool injured)
    {
        StartP1Source("SCH", PartyRole.ShieldHealer);
        if (eos) PrepareP6Eos();
        SetP6Clock(92.5f);
        if (injured) fake.BattleCharas.ActorAt(source.Proxy!.Slot)!.Health = source.MaxHealth / 2;
        var entry = P6Fight.PlannedP1Support(game.World, source, out var now).Single(e => e.Action == 16543);
        Assert.That(P6Fight.EvaluateP1Support(game.World, source, bridge, entry, now, out _),
            Is.EqualTo(DragonsongFight.P1SupportReadiness.Waiting));
    }

    [TestCase(92.5f, 3583u)]
    [TestCase(96.2f, 188u)]
    public void P1SupportWindowBlessingYieldsToIndomAndThirdHolySoil(float time, uint earlier)
    {
        StartP1Source("SCH", PartyRole.ShieldHealer);
        SetP6Clock(time);
        var due = P6Fight.PlannedP1Support(game.World, source, out var now);
        var ordered = ClientCombatRuntime.OrderP1Support(due, 1.2, now)
            .Where(e => e.Action == earlier || e.Action == 16543).Select(e => e.Action);
        Assert.That(ordered, Is.EqualTo(new[] { earlier, 16543u }));
    }

    [TestCase(91.397f)] // .43 Assize
    [TestCase(91.95f)]  // Both abilities are eligible on the first weave.
    public void P1SupportWindowPlenaryFollowsAssizeBeforeMedicaAndCureIII(float assizeAt)
    {
        StartP1Source("WHM", PartyRole.RegenHealer);
        PrimeP6Weave();
        SetP6Clock(assizeAt);
        foreach (var role in new[] { PartyRole.CasterDps, PartyRole.ShieldHealer })
        {
            var member = game.World.Party.Get(role)!;
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 2;
        }
        ReleaseP1WindowAbility(3571);
        AdvanceP6Pet(.75);
        ReleaseP1WindowAbility(7433);
        AdvanceP6Pet(94.979 - assizeAt - .75);
        Assert.That(bridge.Resource("CONFESSION"), Is.Positive, "Medica resolved at 94.979 in .43");
        AdvanceP6Pet(97.608 - 94.979);
        Assert.That(bridge.Resource("CONFESSION"), Is.Positive, "Cure III resolved at 97.608 in .43");
        var window = DragonsongFight.P1SupportSteps.Single(e => e.Key == "p1-ref-plenary2");
        Assert.That(window.Until + .8f, Is.LessThan(97.608f), "Allow for the original Confession delay.");
    }

    [Test]
    public void P1SupportWindowAxeSentinelCoversTheEarlierSwingAndHeavensflame()
    {
        StartP1Source("PLD", PartyRole.OffTank);
        P1OriginalInput("FAST_BLADE", "axe-weave", .8);
        SetP6Clock(74.95f);
        ReleaseP1WindowAbility(17);
        AdvanceP6Pet(.8);
        Assert.That(source.FindStatus(74, source.GameObjectId)?.RemainingTime, Is.GreaterThan(89.8f - 75.75f));
    }

    [Test]
    public void P1SupportWindowAxeRampartBridgesSheltronBeforeTheNextSwing()
    {
        StartP1Source("PLD", PartyRole.OffTank);
        SetP6Clock(88.52f);
        Assert.That(bridge.Press("HOLY_SHELTRON", "flame-cover", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("flame-cover"), Is.True);
        AdvanceP6Pet(.8);
        P1OriginalInput("FAST_BLADE", "flame-weave", 1.95);
        SetP6Clock(91.27f);
        ReleaseP1WindowAbility(7531);
        AdvanceP6Pet(1);
        Assert.That(source.FindStatus(1191, source.GameObjectId)?.RemainingTime, Is.GreaterThan(109.952f - 92.27f));
    }
}
