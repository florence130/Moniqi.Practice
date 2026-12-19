using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class PeerShieldOwnershipTests
{
    private const PartyRole Caster = PartyRole.OffTank;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static void Impact(TestClient client, SimCharacter target, uint damage, uint through)
    {
        var game = client.Game;
        var prior = game.GodMode;
        try
        {
            game.GodMode = false;
            var impact = game.World.PrepareEnemyDamageAbsorption?.Invoke(target, damage);
            Assert.That(impact, Is.Not.Null, string.Join("\n", client.Log.Warnings.TakeLast(6)));
            Assert.That(impact!.HealthDamage, Is.EqualTo(through));
            Assert.That(impact.IsCurrent(), Is.True);
            var execution = Guid.NewGuid();
            Assert.That(impact.Commit(execution), Is.True);
            impact.Confirm(execution);
            impact.Confirm(execution);
        }
        finally { game.GodMode = prior; }
    }

    [Test]
    public void HaimaRenewsFromOneConfirmedBreakAndAnOldBalanceCannotDispelItsReplacement()
    {
        const PartyRole sage = PartyRole.ShieldHealer;
        const PartyRole tank = PartyRole.MainTank;
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        RoomShieldLayer? first = null, second = null;
        static OwnedWorldCombatTransport Ledger(TestClient c) => (OwnedWorldCombatTransport)c.Game.World.PrepareEnemyDamageAbsorption!.Target!;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (var i = 0; i < 55; i++) inputs.Add((22.8 + i * .1, 1, _ => runtime!.Tick()));
        inputs.Add((23.45, 1, c =>
        {
            var target = c.Game.World.Party.Get(tank)!;
            c.Game.Player!.SetPosition(target.Position);
            c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 24305, target.GameObjectId.Id, 0, 114));
        }));
        inputs.Add((24.7, 1, c =>
        {
            var model = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetField("playerModel", Private)!.GetValue(runtime)!;
            first = Ledger(c).RoomShields().SingleOrDefault(layer => layer.Status == 2612);
            Assert.That(first, Is.Not.Null, $"{model.Failure} {model.LayeredBarrierReason} " +
                string.Join("\n", c.Log.Warnings.TakeLast(5)));
            Assert.That(first!.Source, Is.EqualTo(sage));
            Assert.That(first.Target, Is.EqualTo(tank));
        }));
        inputs.Add((25, 0, c =>
        {
            var target = c.Game.World.Party.Get(tank)!;
            Assert.That(Ledger(c).RoomShields().Single(l => l.Status == 2612), Is.EqualTo(first));
            Assert.That(target.FindStatus(2642, c.Game.World.Party.Get(sage)!.GameObjectId)?.Stacks, Is.EqualTo(5));
            Impact(c, target, first!.RemainingHp, 0);
        }));
        inputs.Add((26.1, 1, c =>
        {
            var model = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetField("playerModel", Private)!.GetValue(runtime)!;
            Assert.That(model.Faulted, Is.False, model.Failure);
            Assert.That(model.ConfirmedShieldBreaks, Is.EqualTo(1), model.LayeredBarrierReason);
            second = Ledger(c).RoomShields().Single(l => l.Status == 2612);
            Assert.That(second.Barrier, Is.Not.EqualTo(first!.Barrier));
            Assert.That(second.RemainingHp, Is.EqualTo(first.RemainingHp));
            Assert.That(second.ExpiresAt, Is.LessThanOrEqualTo(first.ExpiresAt));
            Assert.That(Ledger(c).ApplyRoomShield(first with { RemainingHp = 0 }, localSource: true), Is.False);
            Assert.That(c.Game.World.Party.Get(tank)!.FindStatus(2642, c.Game.Player!.GameObjectId)?.Stacks, Is.EqualTo(4));
        }));
        inputs.Add((26.5, 0, c =>
        {
            var target = c.Game.World.Party.Get(tank)!;
            Assert.That(Ledger(c).RoomShields().Single(l => l.Status == 2612), Is.EqualTo(second));
            Assert.That(target.FindStatus(2642, c.Game.World.Party.Get(sage)!.GameObjectId)?.Stacks, Is.EqualTo(4));
            Assert.That(Ledger(c).ApplyRoomShield(first! with { RemainingHp = 0 }, localSource: false), Is.False);
            Assert.That(Ledger(c).ApplyRoomShield(second! with { TargetLife = second.TargetLife + 1 }, localSource: false), Is.False);
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(second.RemainingHp));
            target.RemoveStatus(2612, c.Game.World.Party.Get(sage)!.GameObjectId);
        }));
        inputs.Add((27.9, 1, c =>
        {
            Assert.That(c.Game.World.Party.Get(tank)!.ConfirmedShieldHp, Is.Zero);
            Assert.That(c.StreamTaken.Select(row => row.Message).OfType<RoomShieldStateMessage>().SelectMany(m => m.Breaks).Count(), Is.EqualTo(1));
        }));
        inputs.Add((28.4, 1, _ => runtime!.Dispose()));
        inputs.Add((28.6, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026,
            new PlayerSeat(tank, false), [new PlayerSeat(sage, false)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 21 : 40), inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(6)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [TestCase(false, PartyRole.MainTank)]
    [TestCase(true, PartyRole.OffTank)]
    public void BlackestNightUsesAbsoluteHpAcrossTheRoomAndTriggersOnlyItsOwner(bool eden, PartyRole recipient)
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == (eden ? "fru.full" : "dragonsong.combat90"));
        ClientCombatRuntime? runtime = null;
        CombatJobModelBridge? model = null;
        RoomShieldLayer? issued = null;
        RoomShieldLayer[] observed = [];
        uint amount = 0;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (var i = 0; i < 58; i++) inputs.Add((22.8 + i * .1, 1, _ => runtime!.Tick()));
        inputs.Add((23.45, 1, c =>
        {
            var source = c.Game.Player!;
            var target = c.Game.World.Party.Get(recipient)!;
            source.SetPosition(target.Position);
            model = c.Game.PartyCombat?.ExistingPlayerModel(source) ??
                (CombatJobModelBridge?)typeof(ClientCombatRuntime).GetField("playerModel", Private)!.GetValue(runtime);
            Assert.That(model, Is.Not.Null);
            c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 7393, target.GameObjectId.Id, 0, 113));
        }));
        inputs.Add((24.65, 1, c =>
        {
            var target = c.Game.World.Party.Get(recipient)!;
            var transport = (OwnedWorldCombatTransport)c.Game.World.PrepareEnemyDamageAbsorption!.Target!;
            observed = transport.RoomShields().Where(layer => layer.Target == recipient).ToArray();
            amount = observed.SingleOrDefault(layer => layer.Source == Caster && layer.Status == 1178)?.RemainingHp ?? 0;
            Assert.That(amount, Is.Positive, $"DRK: {model!.Failure} / {model.BarrierReason} " +
                string.Join(" | ", runtime!.Results.Select(r => $"{r.ActionId}: {r.State} {r.Reason}")) +
                string.Join("\n", c.Log.Warnings.TakeLast(6)));
            Assert.That(target.FindStatus(1178, c.Game.Player!.GameObjectId), Is.Not.Null);
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(observed.Sum(layer => (long)layer.RemainingHp)));
            Assert.That(model.Resource("DARK_ARTS"), Is.Zero);
        }));
        inputs.Add((24.9, 0, c =>
        {
            var target = c.Game.World.Party.Get(recipient)!;
            var changes = c.StreamTaken.Select(row => row.Message).OfType<PeerStatusResultMessage>().ToArray();
            issued = changes.SelectMany(m => m.ShieldChanges ?? []).Single(l => l.Status == 1178 && l.RemainingHp > 0);
            Assert.That(issued.Source, Is.EqualTo(Caster));
            Assert.That(issued.Target, Is.EqualTo(recipient));
            Assert.That(issued.RemainingHp, Is.EqualTo(amount));
            var transport = (OwnedWorldCombatTransport)c.Game.World.PrepareEnemyDamageAbsorption!.Target!;
            var active = transport.RoomShields().Where(layer => layer.Target == recipient).ToArray();
            Assert.That(active, Is.EquivalentTo(observed), string.Join("\n", c.Log.Warnings.TakeLast(6)));
            // Eden's healer can also have pre-pull barriers here. Check the
            // reverse direction above, then isolate the DRK break callback.
            foreach (var layer in active.Where(layer => layer.Barrier != issued.Barrier))
                target.RemoveStatus(layer.Status, c.Game.World.Party.Get(layer.Source)!.GameObjectId);
            Assert.That(transport.RoomShields().Count(layer => layer.Target == recipient), Is.EqualTo(1));
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(amount));
            Assert.That(target.FindStatus(1178, c.Game.World.Party.Get(Caster)!.GameObjectId), Is.Not.Null);
            Assert.That(c.StreamTaken.Select(row => row.Message).OfType<PeerStatusResultMessage>().SelectMany(m => m.Changes)
                .Any(change => change.StatusId == 1178), Is.False);
            Impact(c, target, amount - 37, 0);
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(37));
        }));
        inputs.Add((25.55, 1, c =>
        {
            var target = c.Game.World.Party.Get(recipient)!;
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(37), "A sub-1% layer must survive a zero HUD percentage.");
            Assert.That(target.FindStatus(1178, c.Game.Player!.GameObjectId), Is.Not.Null);
            Assert.That(model!.Resource("DARK_ARTS"), Is.Zero);
        }));
        inputs.Add((26.05, 0, c =>
        {
            var target = c.Game.World.Party.Get(recipient)!;
            Impact(c, target, 58, 21);
            Assert.That(target.ConfirmedShieldHp, Is.Zero);
            Assert.That(target.HasStatus(1178), Is.False);
        }));
        inputs.Add((26.85, 1, c =>
        {
            var target = c.Game.World.Party.Get(recipient)!;
            Assert.That(target.ConfirmedShieldHp, Is.Zero);
            Assert.That(target.HasStatus(1178), Is.False);
            var receipts = c.StreamTaken.Select(row => row.Message).OfType<RoomShieldStateMessage>()
                .SelectMany(m => m.Breaks).Where(b => b.Barrier == issued!.Barrier).ToArray();
            Assert.That(receipts, Has.Length.EqualTo(1));
            Assert.That(receipts[0].Absorbed, Is.EqualTo(37));
            Assert.That(model!.Resource("DARK_ARTS"), Is.EqualTo(1), model.ShieldFeedbackReason);
            Assert.That(model.ShieldResourceCallbacks, Is.EqualTo(1));
            var transport = (OwnedWorldCombatTransport)c.Game.World.PrepareEnemyDamageAbsorption!.Target!;
            Assert.That(transport.ConfirmRoomBreak(receipts[0]), Is.False);
            Assert.That(transport.ApplyRoomShield(issued!, localSource: true), Is.False);
        }));
        inputs.Add((27.9, 0, c =>
        {
            Assert.That(c.Game.World.Party.Get(recipient)!.ConfirmedShieldHp, Is.Zero);
            Assert.That(c.StreamTaken.Select(row => row.Message).OfType<PeerStatusResultMessage>()
                .SelectMany(m => m.ShieldChanges ?? []).Count(layer => layer.Barrier == issued!.Barrier), Is.EqualTo(1));
        }));
        inputs.Add((28.65, 1, _ => runtime!.Dispose()));
        inputs.Add((28.8, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(Caster, false)],
            roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = eden ? (byte)100 : (byte)90;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)32;
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            },
            inLobby: eden ? null : c => c.Multiplayer.SelectRoomJob(c.IsHost ? 21 : 32), inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(8)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }
}
