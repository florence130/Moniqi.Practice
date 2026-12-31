using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Tea;

namespace AnoMech.Tests;

public sealed class TeaRoomMovementTests
{
    [Test]
    public void LegacyPushAndPracticeMarchRoundTrip()
    {
        const string json = """{"t":"push","Role":0,"Heading":1,"Distance":12,"Speed":0,"DurationSeconds":4}""";
        var legacy = (PushMessage)JsonSerializer.Deserialize<MpMessage>(json)!;
        Assert.That(legacy.March, Is.False);
        var wire = JsonSerializer.Serialize<MpMessage>(legacy);
        Assert.That(wire, Does.Not.Contain("\"March\""));
        Assert.That(JsonSerializer.Deserialize<MpMessage>(wire), Is.EqualTo(legacy));
        var march = legacy with { PracticePull = Guid.NewGuid(), March = true };
        Assert.That(JsonSerializer.Deserialize<MpMessage>(JsonSerializer.Serialize<MpMessage>(march)), Is.EqualTo(march));
    }

    [Test]
    public void RemoteMarchTravelsAtConstantSpeedInTheCurrentPull()
    {
        const PartyRole role = PartyRole.MeleeDpsB;
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "tea." + TeaControlDuty.P4);
        var start = Vector3.Zero;
        var run = MultiplayerRun.Play(typeof(TeaP4OpeningScenario), 0, 2, new PlayerSeat(PartyRole.MainTank, false),
            [new PlayerSeat(role, false)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 80;
                c.Multiplayer.PrepareCombatJob = (selected, ready) =>
                {
                    c.Fake.BattleCharas.Player.ClassJob = selected;
                    ready(null);
                };
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 21 : 34), inputs:
            [
                (2.05, 1, c => start = c.Game.Player!.Position),
                (3.05, 0, c =>
                {
                    var member = c.Game.World.Party.Get(role)!;
                    member.ForceMarchTo(member.Position + 12 * Vector3.UnitX, 4);
                }),
                (5.1, 1, c => Assert.That(Vector3.Distance(c.Game.Player!.Position, start + 6 * Vector3.UnitX), Is.LessThan(.5f))),
                (7.5, 1, c =>
                {
                    var push = c.StreamTaken.Select(entry => entry.Message).OfType<PushMessage>().Single(m => m.Role == role && m.March);
                    Assert.That(push.PracticePull, Is.Not.EqualTo(Guid.Empty));
                    Assert.That(push.PracticePull, Is.EqualTo(c.Multiplayer.Session.PullId));
                    Assert.That(Vector3.Distance(c.Game.Player!.Position, start + 12 * Vector3.UnitX), Is.LessThan(.15f));
                }),
                (7.8, 0, c => c.Game.Reset())
            ]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }
}
