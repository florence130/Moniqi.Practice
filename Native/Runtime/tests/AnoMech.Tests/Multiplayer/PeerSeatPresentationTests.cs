using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class PeerCombatFeedbackTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void OwnerHostAndObserverSeeOneSummonHelperAndOnePlacement(bool eden)
    {
        const PartyRole caster = PartyRole.CasterDps, healer = PartyRole.RegenHealer;
        var command = eden ? 36992u : 7427u;
        var helper = eden ? 36993u : 7428u;
        var model = eden ? 4038u : 1930u;
        var point = Vector3.Zero;
        static void Summon(TestClient c, PlayerActionStep step) =>
            c.Fake.UserActions.Act(new(step, ActionType.Action, 25798, c.Game.Player!.GameObjectId.Id,
                step == PlayerActionStep.CastStarted ? 1.5f : 0, 181));
        static void Place(TestClient c, Vector3 at, uint action, ushort input) =>
            c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, action,
                CombatDsrLeyLinesRules.GroundTarget, 0, input, at));
        static int Bells(TestClient c) => c.Game.World.Children.OfType<SimEnemy>()
            .Count(e => e.IsActive && e.BNpcBaseId == GroundPresentation.Bell.Base);
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (22.4, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (23, 1, c => Summon(c, PlayerActionStep.CastStarted)),
            (23, 2, c =>
            {
                point = c.Game.Player!.Proxy!.Position + Vector3.UnitX * 3;
                Place(c, point, 3569, 183);
            }),
            (24.55, 1, c => Summon(c, PlayerActionStep.Resolved)),
            (25.3, 2, c => Place(c, point, 25862, 184)),
            (27.3, 1, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, command,
                Boss(c).GameObjectId.Id, 0, 182))),
            (29, 2, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 28509,
                c.Game.Player!.GameObjectId.Id, 0, 185))),
            (33.1, 0, c =>
            {
                var received = c.StreamTaken.Select(t => t.Message).OfType<PeerStatusResultMessage>()
                    .Where(m => m.Views != null).ToArray();
                var summon = received.First(m => m.Views!.Summon?.PetRow == 23);
                var cue = received.Last(m => m.Views!.PetAction == helper);
                var bell = received.Last(m => m.Views!.Fields.Any(f => f.Action == 25862));
                var again = typeof(MultiplayerManager).GetMethod("ReceivePeerStatuses", Private)!;
                foreach (var previous in new[] { summon, cue, bell }) again.Invoke(c.Multiplayer, [previous]);
                var original = cue.Views!;
                var future = original with { Revision = original.Revision + 100 };
                foreach (var invalid in new[] { future with { Life = original.Life + 1 },
                             future with { PetAction = 140 }, future with { Summon = original.Summon!.Value with { PetRow = 6 } } })
                    again.Invoke(c.Multiplayer, [cue with { Views = invalid }]);
            })
        ];
        foreach (var client in new[] { 1, 2, 0 })
        {
            inputs.Add((26.8, client, c =>
            {
                var owner = c.Game.World.Party.Get(caster)!;
                Assert.That(c.Fake.BattleCharas.ReadOwnedPets(owner.EntityId)!.Select(p => p.ModelCharaId),
                    Is.EqualTo(new uint[] { 411 }), $"{c.Seat} Carbuncle");
                Assert.That(c.Fake.GroundVfx.Instances.Count(v => v.Row == 1771 && v.Position == point && v.Releases == 0),
                    Is.EqualTo(1), $"{c.Seat} Asylum");
                Assert.That(Bells(c), Is.EqualTo(1), $"{c.Seat} Bell");
            }));
            inputs.Add((33.4, client, c =>
            {
                var id = c.Game.World.Party.Get(caster)!.EntityId;
                var pet = c.Fake.BattleCharas.ReadOwnedPets(id)!.Single();
                Assert.That(pet.ModelCharaId, Is.EqualTo(model), c.Seat.ToString());
                var effects = c.Fake.BattleCharas.ActionEffects.Where(e => e.Source == pet.EntityId &&
                    e.Effect.ActionId == helper).ToArray();
                Assert.That(effects, Is.Not.Empty, $"{c.Seat} pet action {helper}");
                Assert.That(effects.All(e => e.Effect.SourceSequence == 0), Is.True);
                Assert.That(Bells(c), Is.Zero, $"{c.Seat} Bell was detonated");
            }));
        }
        var run = CheckRoom(eden, [(caster, 27), (healer, 24)], inputs, end: 34);
        var clients = run.Peers.Prepend(run.Host).ToArray();
        var counts = clients.Select(c => c.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == helper)).ToArray();
        Assert.That(counts.Distinct().Count(), Is.EqualTo(1), string.Join(", ", counts));
        foreach (var c in clients)
            Assert.That(c.Fake.GroundVfx.Instances.Where(v => v.Row == 1771 && v.Position == point)
                .Select(v => v.Releases), Is.EqualTo(new[] { 1 }), $"{c.Seat} cleanup");
    }
}
