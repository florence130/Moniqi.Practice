using System.Reflection;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class PeerResurrectionTests
{
    private const PartyRole Healer = PartyRole.RegenHealer, Recipient = PartyRole.OffTank;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static SimCharacter Body(TestClient c) => c.Game.World.Party.Get(Recipient)!;
    private static CombatJobModelBridge Model(TestClient c) =>
        c.Game.PartyCombat?.ExistingPlayerModel(c.Game.Player!) ??
        (CombatJobModelBridge)typeof(ClientCombatRuntime).GetField("playerModel", Private)!.GetValue(c.Multiplayer.PeerCombatRuntime)!;

    [TestCase(false, true)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(true, false)]
    public void ALocalSpellNeedsOneRecipientDecisionAndOneSharedRevival(bool eden, bool accept)
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == (eden ? "fru.full" : "dragonsong.combat90"));
        var rules = CombatResurrectionRules.Embedded.Data;
        long death = -1;
        Vector3 castPosition = default;
        Guid execution = default;
        void Cast(TestClient c, PlayerActionStep step, float cast = 0) =>
            c.Fake.UserActions.Act(new(step, ActionType.Action, 125, Body(c).GameObjectId.Id, cast, 121));
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (2, 0, c =>
            {
                Assert.That(c.Multiplayer.RemoteCombatSeat(Body(c)), Is.True);
                Assert.That(c.Game.Kill((ISimPartyMember)Body(c), "room raise"), Is.True);
                death = Body(c).LifeRevision;
            }),
            (2.6, 1, c =>
            {
                Assert.That(c.Multiplayer.PeerOwnsLocalCombat, Is.True);
                Assert.That(Body(c).Dead, Is.True);
                Assert.That(Body(c).LifeRevision, Is.EqualTo(death));
                castPosition = Body(c).Position + new Vector3(3, 0, 0);
                c.Game.Player!.SetPosition(castPosition);
                var raise = Model(c).SelectManualAction(125, allowQueue: false);
                Assert.That(raise, Is.Not.Null);
                Assert.That(raise!.CastSeconds, Is.Positive);
                Cast(c, PlayerActionStep.CastStarted, raise.CastSeconds);
            }),
            (10.7, 1, c => Cast(c, PlayerActionStep.Resolved)),
            (10.8, 1, c => Cast(c, PlayerActionStep.Resolved)),
            (11.8, 1, c =>
            {
                var model = Model(c);
                Assert.That(model.Faulted, Is.False, model.Failure);
                var releases = c.StreamSent.Select(t => t.Message).OfType<ActedMessage>()
                    .Where(m => m.ActionId == 125 && m.Step == PlayerActionStep.Resolved).ToArray();
                Assert.That(releases, Has.Length.EqualTo(1), model.ResurrectionReason);
                execution = releases[0].Resurrection!.Execution;
                Assert.That(releases[0].Resurrection!.Death, Is.EqualTo(death));
                Assert.That(Body(c).ResurrectionPending, Is.False);
                Assert.That(Body(c).Dead, Is.True);
                c.Game.Player!.SetPosition(castPosition + new Vector3(4, 0, 0));
                Assert.That(c.Fake.BattleCharas.ActionEffects.Count(e => e.Source == c.Game.Player!.EntityId &&
                    e.Effect.ActionId == 125), Is.EqualTo(1));
            }),
            (12, 0, c =>
            {
                Assert.That(Body(c).Dead && Body(c).ResurrectionPending, Is.True);
                var delivered = c.StreamTaken.Select(t => t.Message).OfType<ActedMessage>().Single(m => m.Resurrection != null);
                typeof(MultiplayerManager).GetMethod("OnPeerActed", Private)!.Invoke(c.Multiplayer, [delivered]);
                Assert.That(c.StreamSent.Select(t => t.Message).OfType<ResurrectionOfferMessage>()
                    .Count(m => m.Seconds > 0 && m.Id == execution), Is.EqualTo(1));
            }),
            (12.2, 2, c =>
            {
                var invite = c.StreamTaken.Select(t => t.Message).OfType<ResurrectionOfferMessage>().Single(m => m.Seconds > 0);
                Assert.That(invite.Id, Is.EqualTo(execution));
                Assert.That(invite.Owner, Is.EqualTo(c.PeerId));
                Assert.That(c.Multiplayer.DecideLocalResurrection(Guid.NewGuid(), accept), Is.False);
                Assert.That(c.Multiplayer.DecideLocalResurrection(invite.Id, accept), Is.True);
                Assert.That(c.Multiplayer.DecideLocalResurrection(invite.Id, !accept), Is.False);
            }),
            (14.4, 0, c => Assert.That(Body(c).Dead, Is.True)),
            (15.2, 0, c =>
            {
                Assert.That(Body(c).Dead, Is.EqualTo(!accept));
                Assert.That(Body(c).LifeRevision, Is.EqualTo(death + (accept ? 1 : 0)));
                Assert.That(Body(c).ResurrectionPending, Is.False);
                var delivered = c.StreamTaken.Select(t => t.Message).OfType<ActedMessage>().Single(m => m.Resurrection != null);
                typeof(MultiplayerManager).GetMethod("OnPeerActed", Private)!.Invoke(c.Multiplayer, [delivered]);
                Assert.That(Body(c).ResurrectionPending, Is.False, "A declined death must not receive the same offer twice.");
            }),
            (15.3, 2, c =>
            {
                var player = c.Game.Player!;
                Assert.That(player.Dead, Is.EqualTo(!accept));
                Assert.That(player.LifeRevision, Is.EqualTo(death + (accept ? 1 : 0)));
                Assert.That(player.ResurrectionActionLocked, Is.EqualTo(accept));
                if (!accept) return;
                Assert.That(Vector3.Distance(player.Position, castPosition), Is.LessThan(.15f));
                Assert.That(player.Health, Is.EqualTo((uint)((ulong)player.MaxHealth * (uint)rules.HealthPercent / 100)));
                Assert.That(player.Proxy!.Mana, Is.EqualTo((uint)((ulong)player.Proxy.MaxMana * (uint)rules.ManaPercent / 100)));
                Assert.That(Model(c).SourceDeathStateReason, Is.Null);
                Assert.That(player.ConfirmedResurrectionLife, Is.EqualTo(player.LifeRevision));
                Assert.That(player.SpellResurrectionLife, Is.EqualTo(player.LifeRevision));
            }),
            (20.4, 2, c =>
            {
                var player = c.Game.Player!;
                Assert.That(player.ResurrectionActionLocked, Is.False);
                if (!accept) { Assert.That(player.Dead, Is.True); return; }
                var transport = (OwnedWorldCombatTransport)c.Game.World.PrepareEnemyDamageAbsorption!.Target!;
                Assert.That(transport.TryBind(player, out var token), Is.True);
                NpcCombatPresets.TryGet(21, out var preset);
                transport.ProjectResurrectionAttributes(token!, preset!.Profile, out var primary);
                Assert.That(primary, Is.EqualTo(100 - rules.WeaknessReductionPercent));
                Assert.That(player.ResurrectionWindows, Has.Count.EqualTo(1));
            }),
            (21, 0, c => c.Game.Reset())
        ];
        for (int client = 1; client <= 2; client++)
        {
            for (int tick = 0; tick < 200; tick++)
                inputs.Add((.6 + tick * .1, client, c => c.Multiplayer.PeerCombatRuntime!.Tick()));
            inputs.Add((20.7, client, c => c.Multiplayer.PeerCombatRuntime!.Dispose()));
        }
        static byte Job(TestClient c) => c.Seat switch { Healer => 24, Recipient => 21, _ => 19 };
        var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026, new(PartyRole.MainTank, false),
            [new(Healer, false), new(Recipient, false)], roomDuty: duty, publishDuty: true, configure: c =>
            {
                c.Fake.BattleCharas.Player.ClassJob = Job(c);
                c.Fake.BattleCharas.Player.MaxMana = c.Fake.BattleCharas.Player.Mana = 10000;
                if (eden) c.Fake.BattleCharas.Player.Level = 100;
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (!c.IsHost) c.Do(() => _ = new ClientCombatRuntime(c.Game));
            }, inLobby: eden ? null : c => c.Multiplayer.SelectRoomJob(Job(c)), inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(8)));
        Assert.That(run.InputsLeft, Is.Zero, string.Join("\n", run.Host.Log.Warnings.TakeLast(8)));
        Assert.That(run.Relay.Rejected, Is.Empty);
    }
}
