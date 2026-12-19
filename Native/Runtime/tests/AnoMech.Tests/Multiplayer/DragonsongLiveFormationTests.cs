using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class DragonsongLiveFormationTests
{
    private const PartyRole Guest = PartyRole.PhysRangedDps;

    [TestCase(40, 24292u, 2609)]
    [TestCase(28, 3585u, 297)]
    public void AutomaticGuestPreparesItsOwnPartyBarrierAndTheCountdownStillEnds(int job, uint action, int barrier)
    {
        const PartyRole healer = PartyRole.ShieldHealer;
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == "dragonsong.combat90");
        DragonsongP1KnightsScenario? opening = null;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (var i = 0; i < 152; i++)
            inputs.Add((.2 + i * .1, 1, c => c.Multiplayer.PeerCombatRuntime!.Tick()));
        inputs.Add((14.8, 0, c =>
        {
            var member = (SimPartyNpc)c.Game.World.Party.Get(healer)!;
            Assert.That(c.Multiplayer.RemoteCombatSeat(member), Is.True);
            Assert.That(member.AiEnabled, Is.False);
            var releases = c.StreamTaken.Select(t => t.Message).OfType<ActedMessage>()
                .Where(m => m.OwnerSettled && m.Step == AnoMech.Core.Native.Interfaces.PlayerActionStep.Resolved).ToArray();
            Assert.That(releases.Count(m => m.ActionId == action), Is.EqualTo(1),
                $"Observed actions: {string.Join(",", releases.Select(m => m.ActionId))}. Waiting for formation: {opening!.PreparationPending}");
            var ledger = (OwnedWorldCombatTransport)c.Game.World.PrepareEnemyDamageAbsorption!.Target!;
            var layers = ledger.RoomShields(member).Where(l => l.Status == barrier).ToArray();
            Assert.That(layers.Select(l => l.Target).Distinct().Count(), Is.EqualTo(8));
            Assert.That(layers.All(l => l.RemainingHp > 0 && l.Source == healer), Is.True);
        }));
        inputs.Add((15.45, 1, c => c.Multiplayer.PeerCombatRuntime!.Dispose()));
        inputs.Add((15.6, 0, c =>
        {
            Assert.That(opening!.StartedAt, Is.InRange(15f, 15.15f));
            Assert.That(opening.PreparationFailed, Is.False);
            c.Game.Reset();
        }));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, true), [new PlayerSeat(healer, true)], roomDuty: duty,
            immortal: true, publishDuty: true, configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (!c.IsHost) { c.Do(() => _ = new ClientCombatRuntime(c.Game)); return; }
                c.Multiplayer.AssistedDragonsongInput = (_, _, _) => throw new InvalidOperationException("Guest button reached host admission.");
                c.Game.RunStarting += (parameters, _) =>
                {
                    opening = (DragonsongP1KnightsScenario)((RoomDragonsongCombatRun)parameters.Scenario).Opening;
                    // Keep the readiness check pending to exercise an all-automatic room at the pull deadline.
                    opening.ConfigurePreparation(_ => false, prepareFormation: true);
                };
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : job), inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(8)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void SeatCanLeaveRejoinAndReleaseFormationBeforePull(bool hostSeat, bool shieldConfirmed)
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == "dragonsong.combat90");
        var owner = hostSeat ? 0 : 1;
        var role = hostSeat ? PartyRole.MainTank : Guest;
        var otherRole = hostSeat ? Guest : PartyRole.MainTank;
        var away = new Vector3(10, 0, -9);
        var target = hostSeat ? new Vector3(4.5f, 0, -2.5f) : new Vector3(-5, 0, 7);
        DragonsongP1KnightsScenario opening = null!;
        SimCharacter seat = null!, other = null!;
        Vector3 otherStart = default;
        int checks = 0, beforeRelease = 0;

        void Release(TestClient c) => Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.True);
        void CheckManual(TestClient c)
        {
            var party = c.Game.World.Party;
            Assert.That(party.Get(role), Is.SameAs(seat));
            Assert.That(party.IsBotDriven(seat), Is.False);
            Assert.That(seat.MoveDestination, Is.Null);
            Assert.That(Vector3.Distance(seat.Position, away), Is.LessThan(.2f));
            Assert.That(party.Get(otherRole), Is.SameAs(other));
            Assert.That(party.IsBotDriven(other), Is.True);
            Assert.That(Vector3.Distance(other.Position, otherStart), Is.LessThan(.2f));
            Assert.That(opening.StartedAt, Is.Null);
        }

        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, true), [new PlayerSeat(Guest, true)],
            roomDuty: duty, immortal: true, publishDuty: true, configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (!c.IsHost) return;
                c.Multiplayer.AssistedDragonsongInput = (_, _, _) => throw new InvalidOperationException("Unexpected combat input.");
                c.Game.RunStarting += (parameters, _) =>
                {
                    opening = (DragonsongP1KnightsScenario)((RoomDragonsongCombatRun)parameters.Scenario).Opening;
                    // Exercise both the real readiness poll and the remaining countdown after it retires.
                    opening.ConfigurePreparation(_ => { checks++; return shieldConfirmed; }, prepareFormation: true);
                };
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 31), inputs: [
                (4.5, 0, c =>
                {
                    seat = c.Game.World.Party.Get(role)!;
                    other = c.Game.World.Party.Get(otherRole)!;
                    otherStart = other.Position;
                    Assert.That(checks, Is.Positive);
                    Assert.That(Vector3.Distance(seat.Position, target), Is.LessThan(.2f));
                }),
                (5, owner, Release),
                (5.5, owner, c => c.Game.Player!.SetPosition(away)),
                (6, 0, c => { CheckManual(c); beforeRelease = checks; }),
                (6.5, 0, c =>
                {
                    CheckManual(c);
                    if (shieldConfirmed) Assert.That(checks, Is.EqualTo(1));
                    else Assert.That(checks, Is.GreaterThan(beforeRelease));
                }),
                (7, owner, c => Assert.That(c.Multiplayer.SetDebugBotControlled(true), Is.True)),
                (7.6, 0, c =>
                {
                    Assert.That(c.Game.World.Party.IsBotDriven(seat), Is.True);
                    Assert.That(seat.MoveDestination, Is.EqualTo(target));
                    Assert.That(Vector3.Distance(seat.Position, away), Is.InRange(.2f, 5f), "Walk back without teleporting.");
                }),
                (11.5, 0, c =>
                {
                    Assert.That(c.Game.World.Party.Get(role), Is.SameAs(seat));
                    Assert.That(seat.MoveDestination, Is.Null);
                    Assert.That(Vector3.Distance(seat.Position, target), Is.LessThan(.2f));
                    Assert.That(opening.StartedAt, Is.Null);
                }),
                (12, owner, Release),
                (12.5, owner, c => c.Game.Player!.SetPosition(away)),
                (14, 0, CheckManual),
                (15.5, 0, c =>
                {
                    Assert.That(opening.StartedAt, Is.InRange(15f, 15.15f), "A manual seat must not stall the shared countdown.");
                    Assert.That(opening.PreparationFailed, Is.False);
                    if (shieldConfirmed) Assert.That(checks, Is.EqualTo(1));
                    c.Game.Reset();
                })]);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Host.Log.Warnings.TakeLast(10)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }
}
