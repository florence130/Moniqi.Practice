using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player.Kits;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void DragoonModelSettlesOneLitanyAcrossJobAndObservedPartyEffects(bool own, bool other)
    {
        var model = NumericBridge(22, "DRG", new ObserveTransport(transport), () => new(.999m, .999m, 1));
        var self = model.SourceActor;
        model.SetFriendlyParty([self]);
        var player = game.Player!;
        var peer = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(actor => actor.ClassJob == 22);
        Assert.That(transport.TryBind(peer, out var peerToken), Is.True);
        var grant = new DragoonKit().Find(3557, 90)!.Grants.Single(g => g.Party);
        var buffs = new CombatPartyBuffCoordinator(self.WorldId, self.Generation, new HashSet<uint> { grant.StatusId }, new HashSet<uint>());
        var observed = new List<CombatPartyBuffObservation>();
        void Receive(SimCharacter caster, CombatActorToken source)
        {
            var status = player.GrantFrom(grant.StatusId, grant.Duration, grant.Param2, caster.GameObjectId)!;
            Assert.That(status.SourceObject.Id, Is.EqualTo(source.GameObjectId));
            observed.Add(new(source, self, status.StatusId, status.Stacks, status.RemainingTime, status.Revision, false));
        }
        if (own)
        {
            P1LifeInput(model, "BATTLE_LITANY", 121);
            model.Advance(1, false);
            Assert.That(model.Resource("BATTLE_LITANY"), Is.GreaterThan(0));
            Receive(player, self);
        }
        if (other) Receive(peer, peerToken!);
        buffs.Observe(0, observed);
        model.SetPartyEffects(buffs.ForRecipient(self, model.Snapshot.GetProperty("time").GetDouble()));
        P1LifeInput(model, "TRUE_THRUST", 122);
        model.Advance(2, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        var hit = results.Single(r => r.ActionId == 75 && r.FormulaRevision == CombatHitSettlement.Revision);
        var steps = hit.CalculationSteps!;
        var natural = .05m + decimal.Floor(200m * (steps["criticalHit"] - 400) / 1900) / 1000;
        Assert.That(steps["criticalChance"], Is.EqualTo(natural + .1m));
    }
}
