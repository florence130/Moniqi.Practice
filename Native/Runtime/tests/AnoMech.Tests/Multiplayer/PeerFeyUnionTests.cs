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
    public void FeyUnionUsesOneFairyAndClearsOnAllThreeClients(bool eden)
    {
        const PartyRole scholar = PartyRole.ShieldHealer;
        const PartyRole tank = PartyRole.MainTank;
        static void Summon(TestClient c, PlayerActionStep step) =>
            c.Fake.UserActions.Act(new(step, ActionType.Action, 17215, c.Game.Player!.GameObjectId.Id,
                step == PlayerActionStep.CastStarted ? 1.5f : 0, 200));
        static void Use(TestClient c, uint action, ushort sequence, SimCharacter target) =>
            c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, action, target.GameObjectId.Id, 0, sequence));
        static SimEnemy Fairy(TestClient c)
        {
            var owner = c.Game.World.Party.Get(scholar)!;
            var pet = c.Fake.BattleCharas.ReadOwnedPets(owner.EntityId)!.Single();
            return c.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.EntityId == pet.EntityId);
        }
        static void Check(TestClient c, bool active)
        {
            var pet = Fairy(c);
            Assert.That(pet.Proxy!.GetTetherId(0), Is.EqualTo(active ? 59 : 0), c.Name);
            if (active && c.Seat is scholar or tank)
                Assert.That(pet.TetherVfxOwner?.B, Is.SameAs(c.Game.World.Party.Get(tank)), c.Name);
        }
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (22.4, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (23, 1, c => Summon(c, PlayerActionStep.CastStarted)),
            (24.6, 1, c => Summon(c, PlayerActionStep.Resolved)),
            (26.1, 1, c => Use(c, 17864, 201, Boss(c))),
            (27.6, 1, c => Use(c, 166, 202, c.Game.Player!)),
            (29, 1, c => Use(c, 167, 203, Boss(c))),
            (30.5, 1, c => Use(c, 167, 204, Boss(c))),
            (32, 1, c =>
            {
                var model = LocalModel(c);
                Assert.That(model.Resource("FAERIE_GAUGE"), Is.EqualTo(20), model.Failure ?? model.PetCommandReason);
                Use(c, 7437, 205, c.Game.World.Party.Get(tank)!);
            }),
            (35, 1, c => Use(c, 7869, 206, c.Game.World.Party.Get(tank)!))
        ];
        foreach (var client in new[] { 1, 0, 2 })
        {
            inputs.Add((31, client, c =>
            {
                var actor = c.Game.World.Party.Get(tank)!;
                var target = actor == c.Game.Player ? c.Fake.BattleCharas.Player : c.Fake.BattleCharas.Find(actor.EntityId)!;
                target.HasDrawObject = target.IsModelReady = true;
            }));
            inputs.Add((34.5, client, c => Check(c, true)));
            inputs.Add((36.5, client, c => Check(c, false)));
        }
        var run = CheckRoom(eden, [(scholar, 28), (PartyRole.CasterDps, 27)], inputs, end: 38);
        var views = run.Host.StreamTaken.Select(t => t.Message).OfType<PeerStatusResultMessage>()
            .Where(m => m.PeerId == run.Peers[0].PeerId && m.Views?.Summon?.PetRow == 6)
            .Select(m => m.Views!.Summon!.Value).ToArray();
        Assert.That(views.Select(p => p.Instance).Distinct().Count(), Is.EqualTo(1));
        Assert.That(views.Any(p => p.UnionTarget == PacketActor.Seat(tank)), Is.True);
        Assert.That(views.Last().UnionTarget, Is.Zero);
    }
}
