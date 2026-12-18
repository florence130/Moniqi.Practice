using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private void RefillScholarForSoil()
    {
        Assert.That(owned.TryBind(boss, out var enemy), Is.True);
        Assert.That(bridge.Press("RUIN_II", "soil-combat", [enemy!], false, true) && bridge.CompleteInput("soil-combat"), Is.True);
        Step(2.6);
        Assert.That(bridge.Press("AETHERFLOW", "soil-refill", [actor], true, true) && bridge.CompleteInput("soil-refill"), Is.True);
        Step(1);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(3));
    }

    [Test]
    public void ScholarSoilTimingMeteorsProtectOnlyTheLastStackUntilUltimateEnd()
    {
        StartLaterPhaseSource("SCH", "P2", PartyRole.ShieldHealer, numerical: true);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(120.03f + DragonsongP2SanctityMeteorsState.FirstTowersAt);
        DragonsongP2SanctityMeteorsScenario.ReserveUltimateEndSoil(game.World);
        Assert.That(P6Fight.SoilReserved(game.World), Is.False, "Isolated meteors have no following Ultimate End.");
        P6Fight.Progression = new DragonsongProgression(game.World, P6Fight, new DragonsongPhaseActors(game.World, P6Fight));
        DragonsongP2SanctityMeteorsScenario.ReserveUltimateEndSoil(game.World);
        Assert.That(P6Fight.UltimateEndSupportPlanned, Is.False);
        RefillScholarForSoil();
        bool Held() => (bool)typeof(ClientCombatRuntime).GetMethod("HoldsFinalSoilStack", Private)!.Invoke(runtime, [source, bridge])!;
        Assert.That(owned.TryBind(recipient, out var tank), Is.True);
        Assert.That(bridge.Press("LUSTRATE", "meteor-single", [tank!], true, true) && bridge.CompleteInput("meteor-single"), Is.True);
        Step(1.2);
        Assert.That(Held(), Is.False);
        Assert.That(bridge.Press("INDOMITABILITY", "meteor-group", [actor], true, true) && bridge.CompleteInput("meteor-group"), Is.True);
        Step(3);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(1));
        Assert.That(bridge.Actions(7434).Any(a => a.Ready), Is.True);
        Assert.That(Held(), Is.True);
        Step(7.4);
        Assert.That(P6Fight.SoilReserved(game.World), Is.True);
        source.SetPosition(new Vector3(0, 0, -4));
        recipient.SetPosition(new Vector3(0, 0, -14));
        var outside = game.World.Party.Get(PartyRole.CasterDps)!;
        outside.SetPosition(new Vector3(0, 0, 14));
        SetP6Clock(148.64f);
        P6Fight.PlanUltimateEndSupport(game.World, () => boss);
        Step(9);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.Zero);
        Assert.That(recipient.FindStatus(299, source.GameObjectId), Is.Not.Null);
        Assert.That(outside.FindStatus(299, source.GameObjectId), Is.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 188).Effect.Position, Is.EqualTo(source.Proxy!.Position));
    }

    [TestCase(0)]
    [TestCase(1)]
    public void ScholarSoilTimingTowerAndGigaflareCoverBothEndsOfTheTrain(int index)
    {
        StartLaterPhaseSource("SCH", "P7", PartyRole.ShieldHealer, numerical: true);
        var cycle = new DragonsongP7State(game.World.Rng, _ => true).Cycles[index];
        RefillScholarForSoil();
        SetP6Clock(cycle.AkhMornCastAt);
        Assert.That(DragonsongP7Scenario.TryPlanTowerSoil(game.World, () => boss), Is.False);
        P6Fight.SetFinalOutputDeadline(220f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        source.SetPosition(cycle.Spots[0]);
        recipient.SetPosition(cycle.Spots[2]);
        var queued = DragonsongP7Scenario.TryPlanTowerSoil(game.World, () => boss);
        Assert.That(queued, Is.True);
        Step(2.5);
        Assert.That(recipient.FindStatus(299, source.GameObjectId), Is.Not.Null);
        DragonsongP7Scenario.PlanAkhMornDefense(game.World, () => boss, index, queued);
        void Until(float time) => Step(time - P6Fight.LogTime(game.World)!.Value);
        Until(cycle.TowerAt[^1] + .63f);
        Assert.That(recipient.FindStatus(299, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2));
        Until(cycle.GigaflareAt[0] - 4.5f);
        Assert.That(recipient.FindStatus(299, source.GameObjectId), Is.Null);
        DragonsongP7Scenario.PlanGigaflareMitigation(game.World, () => boss, index == 0);
        if (index == 0) DragonsongFight.Plan(game.World, 2.5f, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField, () => boss, patience: 8.5f);
        Until(cycle.GigaflareAt[0]);
        Assert.That(recipient.FindStatus(299, source.GameObjectId), Is.Not.Null);
        Until(cycle.GigaflareAt[^1] + DragonsongActions.GigaflaresEdgeAoe.Timing.DamageDelay);
        Assert.That(recipient.FindStatus(299, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(1));
        var fields = fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == 188).ToArray();
        Assert.That(fields, Has.Length.EqualTo(2));
        Assert.That(fields.All(e => e.Effect.Position == game.World.Coordinates.ToGlobal(Vector3.Zero)), Is.True);
    }
}
