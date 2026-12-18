using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class DragonsongLiveFormationTests
{
    private const PartyRole Guest = PartyRole.PhysRangedDps;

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
