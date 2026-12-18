using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class EncounterPresentationTests
{
    [Test]
    public void StalledMotionCorrectsOnlyTheLatestEndpointAndRetiresWithTheActor()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        const uint actor = 0x40001000;
        var spawn = new SpawnNpcPacket(actor, DragonsongConstants.BNpcBaseId.Nidhogg, DragonsongConstants.BNpcNameId.Nidhogg,
            90, false, EnemyListMode.Always, SpawnVisibility.Visible, 0, null, null, true, 0, true,
            0, 0, 0, 0, 0, 0, null, null);
        void Step(float seconds) { game.Events.Advance(seconds); replay.Tick(); }
        try
        {
            replay.Apply(spawn);
            var boss = replay.Enemies.Values.Single();
            var model = fake.BattleCharas.Find(boss.EntityId)!;
            replay.Apply(new ControlPacket(actor, 0x36, [1, 0, 0, 0, 0, 0, 0, 0]));
            Assert.That(boss.Targetable, Is.True);
            replay.Apply(new MovePacket(actor, 2, 0, 0, 1, ActorMoveFlags.None, 20));
            model.IsModelReady = true;
            replay.Apply(new MovePacket(actor, 4, 0, 0, 2, ActorMoveFlags.None, 20));
            model.Teleport(Vector3.Zero, 0); // both movement packets reached a stalled model
            Step(.6f);
            Assert.That(model.Position, Is.EqualTo(Vector3.Zero));
            Step(.2f);
            Assert.That(model.Position, Is.EqualTo(new Vector3(4, 0, 0)));
            Assert.That(model.Rotation, Is.EqualTo(2));
            replay.Apply(new MovePacket(actor, 8, 0, 0, 0, ActorMoveFlags.None, 20));
            replay.Apply(new DespawnPacket(actor));
            replay.Apply(spawn);
            var replacement = fake.BattleCharas.Find(replay.Enemies.Values.Single().EntityId)!;
            replacement.IsModelReady = true;
            Step(.6f);
            Step(.2f);
            Assert.That(replacement.Position, Is.EqualTo(Vector3.Zero));
            Assert.That(fake.Timeline.Rows.Count(r => r["kind"] == "set_pos"), Is.EqualTo(1));
            Assert.That(fake.BattleCharas.ActionEffects, Is.Empty);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [TestCase("combat90", 30)]
    [TestCase("p3", 60)]
    [TestCase("p45", 30)]
    [TestCase("p7", 60)]
    public void DragonsongDeliversTheAuthoredOpening(string phase, int fps)
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == "dragonsong." + phase);
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        var spawns = new Dictionary<(bool Host, uint Id), double>();
        EnemySpawnConfig? hostAlly = null, peerAlly = null;
        for (var frame = 0; frame < 50 * 30; ++frame)
        {
            var at = frame / 30d;
            for (var index = 0; index < 2; ++index)
                inputs.Add((at, index, c =>
                {
                    foreach (var actor in c.Game.World.Children.OfType<SimEnemy>())
                    {
                        if (actor.Proxy is not { Exists: true } || c.Fake.BattleCharas.Find(actor.EntityId) is not { } model) continue;
                        var key = (c.IsHost, actor.EntityId);
                        spawns.TryAdd(key, at);
                        if (c.IsHost || at - spawns[key] >= .1) model.IsModelReady = true;
                        if (!actor.SpawnConfig.ProtectWithParty) continue;
                        if (c.IsHost) hostAlly = actor.SpawnConfig;
                        else peerAlly = actor.SpawnConfig;
                    }
                }));
        }
        inputs.Add((50, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, false)],
            peerLink: TestRelay.Perfect with { PeerFps = fps }, roomDuty: duty, publishDuty: true, immortal: true, timeout: 60,
            configure: c => c.Multiplayer.PrepareCombatJob = (selected, ready) =>
            {
                c.Fake.BattleCharas.Player.ClassJob = selected;
                ready(null);
            },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 22), inputs: inputs);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        var peer = run.Peers.Single();
        var gaps = ClientParity.Compare(run, peer);
        Assert.That(gaps, Is.Empty, string.Join("\n", gaps.Take(12)));
        var rows = peer.Fake.Timeline.Rows;
        int Count(string kind, string id) => rows.Count(r => r["kind"] == kind && r["id"] == id);
        switch (phase)
        {
            case "combat90":
                Assert.That(rows.Any(r => r["kind"] == "voice"), Is.True);
                Assert.That(rows.Count(r => r["kind"] == "yell_balloon"), Is.GreaterThanOrEqualTo(3));
                break;
            case "p3":
                Assert.That(Count("ability", "26416"), Is.EqualTo(3));
                break;
            case "p45":
                Assert.That(hostAlly, Is.Not.Null);
                Assert.That(peerAlly?.BNpcBaseId, Is.EqualTo(hostAlly?.BNpcBaseId));
                Assert.That(peerAlly?.MaxHealth, Is.EqualTo(hostAlly?.MaxHealth));
                Assert.That(Count("eobj_spawn", "2012801"), Is.EqualTo(1));
                Assert.That(Count("ac", "0x23"), Is.GreaterThanOrEqualTo(8));
                break;
            case "p7":
                Assert.That(Count("ability", "28052"), Is.EqualTo(3));
                Assert.That(Count("ability", "28053"), Is.EqualTo(1));
                break;
        }
    }

    [Test]
    public void FusionWaitsForTheLocalModelThenSubmitsAllTracksInOneFrame()
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == "fru.p4");
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        var kills = 0;
        double[] found = [-1, -1];
        bool[] ready = [false, false];
        static bool Track(Dictionary<string, string> row, uint id) =>
            row["kind"] == "ac" && row["id"] == "0x197" && row["p"] == SimTimeline.Params(id);
        for (var frame = 0; frame < 1800; ++frame)
        {
            var at = frame / 30d;
            for (int i = 0; i < 2; ++i)
            {
                int index = i;
                inputs.Add((at, index, c =>
                {
                    if (c.IsHost && at < .5)
                        foreach (var bot in c.Game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
                    if (c.IsHost && kills < 2 && c.Game.ActiveScenario is FruEncounterScenario scenario)
                    {
                        var oracle = scenario.DamageTargets.FirstOrDefault(a => a.BNpcBaseId == (uint)EdenActor.JointOracle);
                        var usurper = scenario.DamageTargets.FirstOrDefault(a => a.BNpcBaseId == (uint)EdenActor.JointUsurper);
                        if (kills == 0 && oracle != null && usurper != null && oracle.ApplyDamage(oracle.Health, 4243, source: c.Game.Player) > 0) kills++;
                        else if (kills == 1 && usurper != null && usurper.ApplyDamage(usurper.Health, 4243, source: c.Game.Player) > 0) kills++;
                    }
                    if (ready[index] || kills < 2) return;
                    var actor = c.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(a =>
                        a.BNpcBaseId == (uint)EdenActor.Pandora && a.Proxy is { Exists: true });
                    if (actor == null || c.Fake.BattleCharas.Find(actor.EntityId) is not { } model) return;
                    if (found[index] < 0) found[index] = at;
                    if (at - found[index] < (c.IsHost ? .05 : .65)) return;
                    Assert.That(c.Fake.Timeline.Rows.Any(r => Track(r, 4561)), Is.False);
                    ready[index] = model.IsModelReady = true;
                }));
            }
        }
        inputs.Add((60.3, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 1079,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.PhysRangedDps, false)],
            roomDuty: duty, publishDuty: true, immortal: true, timeout: 65, configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)31;
                if (!c.IsHost) c.Fake.BattleCharas.PacketSpawnFrames = (24, 24);
            }, inputs: inputs);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(ready, Is.All.True);
        var peer = run.Peers.Single();
        var rows = peer.Fake.Timeline.Rows;
        var tracks = new uint[] { 4578, 4573, 4561 }.Select(id => rows.Single(r => Track(r, id))).ToArray();
        Assert.That(tracks.Select(r => r["t"]).Distinct().Count(), Is.EqualTo(1));
        var line = rows.First(r => r["kind"] == "director" && r["id"] == "0x80000027" &&
            Convert.ToUInt32(r["p"].Split(',')[1], 16) == 55);
        Assert.That(Convert.ToUInt32(line["p"].Split(',')[4], 16), Is.EqualTo(Convert.ToUInt32(tracks[0]["actor"], 16)));
    }
}
