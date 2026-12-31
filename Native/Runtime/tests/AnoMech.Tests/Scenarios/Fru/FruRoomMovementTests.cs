using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;

namespace AnoMech.Tests;

public sealed class FruRoomMovementTests
{
    [Test]
    public void RemoteLaserBaiterHoldsThroughSnapshotAndClearsTheSweepAtHighLatency()
    {
        const PartyRole guest = PartyRole.MeleeDpsA;
        const double relativity = FruPartyProfile.OraclePreparationMs / 1000d + 7.36;
        var first = relativity + FruP3UltimateRelativityState.LaserHitAt(0, 0);
        var secondSweep = relativity + FruP3UltimateRelativityState.LaserHitAt(0, 2);
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.p3");
        // Both directions cross two relay legs. The whole round trip is 1.2 seconds.
        var link = TestRelay.Perfect with { HostFps = 32, PeerFps = 36, UploadLatency = .3, DownloadLatency = .3, DownloadJitter = .005 };
        var runtimes = new Dictionary<TestClient, ClientCombatRuntime>();
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (int side = 0; side < 2; side++)
        {
            for (int i = 1; i < 1480; i++) inputs.Add((i * .05, side, c => runtimes[c].Tick()));
            inputs.Add((74, side, c => runtimes[c].Dispose()));
        }
        inputs.Add((first + .3, 0, c =>
        {
            var baiter = c.Game.World.Party.Get(guest)!;
            Assert.That(c.Multiplayer.RemoteCombatSeat(baiter), Is.True);
            var firstHits = c.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == FruConstants.ActionId.SinboundMeltdownFirst);
            Assert.That(firstHits.Count(e => e.Effect.Targets?.Any(t => t.Id.Id == baiter.GameObjectId.Id) == true), Is.EqualTo(1));
        }));
        inputs.Add((secondSweep + .5, 0, c =>
        {
            var baiter = c.Game.World.Party.Get(guest)!;
            var sweeps = c.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == FruConstants.ActionId.SinboundMeltdownRest).ToArray();
            Assert.That(sweeps, Is.Not.Empty);
            Assert.That(sweeps.Any(e => e.Effect.Targets?.Any(t => t.Id.Id == baiter.GameObjectId.Id) == true), Is.False);
            Assert.That(c.Game.LastRun!.Issues, Is.Empty);
        }));
        inputs.Add((74.5, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 1079, new PlayerSeat(PartyRole.CasterDps),
            [new PlayerSeat(guest)], hostLink: link, peerLink: link, roomDuty: duty, immortal: true, publishDuty: true,
            inputs: inputs, configure: c =>
            {
                var player = c.Fake.BattleCharas.Player;
                player.Level = 100;
                player.ClassJob = c.IsHost ? (byte)35 : (byte)30;
                c.Game.GodMode = true;
                c.Multiplayer.PrepareCombatJob = (job, ready) => { if (job != 0) player.ClassJob = job; ready(null); };
                c.Do(() => runtimes.Add(c, new ClientCombatRuntime(c.Game)));
            });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [Test]
    public void OracleGuestSeesAllFourEruptionsAtTheHostsActualReturnPoints()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.p3");
        const PartyRole guest = PartyRole.MeleeDpsA;
        var expected = new Dictionary<PartyRole, Vector3>();
        var positions = new Dictionary<PartyRole, Vector3>();
        const double relativity = FruPartyProfile.OraclePreparationMs / 1000d + 7.36;
        const double final = relativity + FruP3UltimateRelativityState.FinalAt;
        var connection = TestRelay.Perfect with { HostFps = 25, PeerFps = 30, DownloadLatency = .04 };
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 1079, new PlayerSeat(PartyRole.CasterDps),
            [new PlayerSeat(guest)], hostLink: connection, peerLink: connection, roomDuty: duty,
            immortal: true, publishDuty: true, configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)35 : (byte)30;
                c.Game.GodMode = true;
            }, inputs:
            [
                (relativity + FruP3UltimateRelativityState.ReturnAt(true) + .3, 0, c =>
                {
                    foreach (var (role, member) in c.Game.World.Party.FilledSlots())
                        if (member.HasStatus(FruConstants.StatusId.DarkEruptionWaiting) && member.HasStatus(FruConstants.StatusId.Return))
                            positions.Add(role, member.Position);
                }),
                (final + 1.2, 0, c => ReadEruptions(c, expected)),
                (final + 1.7, 1, c =>
                {
                    var actual = new Dictionary<PartyRole, Vector3>();
                    ReadEruptions(c, actual);
                    Assert.That(actual.Keys, Is.EquivalentTo(expected.Keys));
                    Assert.That(positions.Keys, Is.EquivalentTo(expected.Keys));
                    foreach (var (role, point) in expected)
                    {
                        Assert.That(point.Length(), Is.GreaterThan(8), role.ToString());
                        Assert.That(Vector3.Distance(point, positions[role]), Is.LessThan(.2f), role.ToString());
                        Assert.That(Vector3.Distance(point, actual[role]), Is.LessThan(.1f), role.ToString());
                    }
                    var carries = c.StreamTaken.Select(e => e.Message).OfType<CarryMessage>()
                        .Where(m => m.Role == guest && m.EdenRewindPull == c.Multiplayer.Session.PullId).ToArray();
                    Assert.That(carries, Has.Length.EqualTo(1));
                }),
                (final + 2.2, 0, c => c.Game.Reset())
            ]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);

        static void ReadEruptions(TestClient client, Dictionary<PartyRole, Vector3> effects)
        {
            var world = client.Game.World;
            var packets = client.Fake.BattleCharas.ActionEffects.Select(entry => entry.Effect)
                .Where(effect => effect.ActionId == FruConstants.ActionId.DarkEruption).ToArray();
            Assert.That(packets, Has.Length.EqualTo(4));
            foreach (var packet in packets)
            {
                var holder = world.Party.FilledSlots().Single(s => s.member.GameObjectId.Id == packet.AnimationTarget?.Id);
                Assert.That(packet.Targets, Has.Count.EqualTo(1), holder.role.ToString());
                effects.Add(holder.role, world.Coordinates.ToLocal(packet.Position));
            }
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HostResolvesProtectedGuestsPlatformFallOnce(bool jobProtection)
    {
        const PartyRole role = PartyRole.PhysRangedDps;
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.full");
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 1079, new PlayerSeat(PartyRole.MainTank, false),
            [new PlayerSeat(role, false)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)31;
            }, inputs:
            [
                (2.1, 0, c =>
                {
                    var guest = c.Game.World.Party.Get(role)!;
                    if (jobProtection) guest.AddStatus(82, 10, sourceObject: guest.GameObjectId);
                }),
                (2.5, 1, c => c.Game.Player!.SetPosition(new Vector3(0, -10, 0))),
                (3.5, 0, c => Assert.That(c.Game.World.Party.Get(role)!.Dead, Is.EqualTo(!jobProtection))),
                (3.6, 1, c => Assert.That(c.Game.Player!.Dead, Is.EqualTo(!jobProtection))),
                (3.9, 0, c => c.Game.Reset())
            ]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Sends.Count(row => row.Message is PeerPlatformFallMessage), Is.EqualTo(1));
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void RequiredPushSurvivesTheRoomAndRespectsPullIdentity(bool protectedPeer, bool radial)
    {
        const PartyRole role = PartyRole.PhysRangedDps;
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.full");
        var start = Vector3.Zero;
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 1079, new PlayerSeat(PartyRole.MainTank, false),
            [new PlayerSeat(role, false)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)31;
                if (!c.IsHost) c.Game.GodMode = protectedPeer;
            }, inputs:
            [
                (2.05, 1, c =>
                {
                    start = c.Game.Player!.Position;
                    var receive = typeof(MultiplayerManager).GetMethod("OnPushReceived", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var ordinary = new PushMessage(role, -MathF.PI / 2, 9, 0, .3f);
                    receive.Invoke(c.Multiplayer, [ordinary with { PracticePull = Guid.NewGuid() }]);
                    if (protectedPeer) receive.Invoke(c.Multiplayer, [ordinary]);
                }),
                (2.9, 1, c => Assert.That(Vector3.Distance(c.Game.Player!.Position, start), Is.LessThan(.1f))),
                (3.05, 0, c =>
                {
                    var member = c.Game.World.Party.Get(role)!;
                    if (radial) member.Push(member.Position - Vector3.UnitX, 10, 1f / 3f);
                    else member.Push(MathF.PI / 2, 15, .5f);
                }),
                (4.3, 1, c =>
                {
                    var push = c.StreamTaken.Select(entry => entry.Message).OfType<PushMessage>().Single(m => m.Role == role);
                    Assert.That(push.PracticePull, Is.Not.EqualTo(Guid.Empty));
                    Assert.That(push.PracticePull, Is.EqualTo(c.Multiplayer.Session.PullId));
                    var expected = start + (radial ? 10 : 15) * Vector3.UnitX;
                    Assert.That(Vector3.Distance(c.Game.Player!.Position, expected), Is.LessThan(.15f));
                }),
                (4.5, 0, c => c.Game.World.Party.Get(role)!.Knockback(Vector3.Zero, FruConstants.KnockbackId.DarkestDance, true)),
                (5.5, 1, c =>
                {
                    var row = c.StreamTaken.Select(entry => entry.Message).OfType<KnockbackMessage>().Single(m => m.Role == role);
                    Assert.That(row.PracticePull, Is.EqualTo(c.Multiplayer.Session.PullId));
                    Assert.That(row.Row, Is.EqualTo(FruConstants.KnockbackId.DarkestDance));
                }),
                (5.8, 0, c => c.Game.Reset())
            ]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }
}
