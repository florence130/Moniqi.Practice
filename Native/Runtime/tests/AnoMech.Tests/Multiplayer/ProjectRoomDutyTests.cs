using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public class ProjectRoomDutyTests
{
    [Test]
    public void UnknownDutyAndUnportedGarudaOpeningAreUnavailable()
    {
        Assert.That(ProjectRoomDuty.FromWire(int.MaxValue), Is.Null);
        Assert.That(ProjectRoomDuty.All.Select(entry => entry.Id), Does.Not.Contain("uwu.garuda-opening"));
    }

    [Test]
    public void GarudaRoomStartsTheProjectPracticeAgainAfterReset()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "uwu.garuda-thermal");
        var type = typeof(AnoMech.Scenarios.Uwu.UwuGarudaThermal);
        var starts = new List<object>();
        var run = MultiplayerRun.Play(type, 0, 2026, new PlayerSeat(PartyRole.MeleeDpsA),
            [new PlayerSeat(PartyRole.CasterDps, false)], immortal: true, runs: 2, roomDuty: duty,
            configure: client => client.Game.RunStarted += (parameters, _) => starts.Add(parameters.Scenario));
        Assert.That(run.Failure, Is.Null);
        Assert.That(starts.Select(scenario => scenario.GetType()), Is.All.EqualTo(type));
        Assert.That(starts.Distinct().Count(), Is.EqualTo(4));
    }

    [Test]
    public void DragonsongRoomPlaysEveryPhaseOnOneHostRun()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.full");
        var phases = new List<string>();
        var peerPhases = new List<string>();
        var starts = new List<(SessionMode?, object)>();
        var run = MultiplayerRun.Play(typeof(RoomDragonsongRun), 0, 2026,
            new PlayerSeat(PartyRole.MeleeDpsA, false), [new PlayerSeat(PartyRole.CasterDps, false)],
            timeout: 1650, immortal: true, roomDuty: duty, configure: client =>
            {
                client.Config.DragonsongRealDamage = true;
                client.Game.RunStarted += (p, _) =>
                {
                    starts.Add((client.Game.Mode, p.Scenario));
                    if (client.IsHost && p.Scenario is RoomDragonsongRun dragonsong)
                    {
                        phases.Add(dragonsong.Phase.Name);
                        dragonsong.PhaseReached += phase => phases.Add(phase.Name);
                    }
                };
                if (!client.IsHost) client.Multiplayer.LobbyChanged += () =>
                {
                    if (client.Multiplayer.Session.RoomPhase is { } phase && phase != peerPhases.LastOrDefault()) peerPhases.Add(phase);
                };
            });
        Assert.That(run.Failure, Is.Null, string.Join(", ", phases));
        string[] expected = ["P1", "P1.5", "P2", "P3", "P4", "P4.5", "P5", "P6", "P7"];
        Assert.Multiple(() =>
        {
            Assert.That(starts.Select(s => s.Item1), Is.EquivalentTo(new[] { SessionMode.Host, SessionMode.Peer }));
            Assert.That(starts.Select(s => s.Item2), Is.All.TypeOf<RoomDragonsongRun>());
            Assert.That(((RoomDragonsongRun)starts.Single(s => s.Item1 == SessionMode.Peer).Item2).Phase.Name, Is.EqualTo("P7"));
            Assert.That(phases, Is.EqualTo(expected));
            Assert.That(peerPhases, Is.EqualTo(expected));
            Assert.That(run.Host.Game.Zone, Is.SameAs(DragonsongZone.Instance));
            Assert.That(run.Peers.Single().Game.Zone, Is.SameAs(DragonsongZone.Instance));
        });
    }
}
