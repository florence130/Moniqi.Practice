using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public class RoomCombatTests
{
    [TestCase(23, 16495u)] // Bard, Burst Shot
    [TestCase(21, 31u)] // Warrior, Heavy Swing
    public void SelectedGuestInstantAttackDamagesHostTarget(int job, uint action)
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        long before = 0, after = 0, damage = 0;
        SimEnemy? hostBoss = null;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, false)], roomDuty: duty, immortal: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : job), inputs: [
                (23, 0, c => { hostBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null); before = hostBoss.Health; }),
                (23, 1, c => c.Game.Player!.SetPosition(c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null).Position)),
                (24, 1, c => { var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
                    c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, action, (ulong)boss.GameObjectId, SourceSequence: 11)); }),
                (28, 0, c => { after = hostBoss!.Health; damage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows.Where(row => row.job == job && row.role == (int)PartyRole.MeleeDpsA).Sum(row => row.damage); }),
                (29, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(damage, Is.Positive, string.Join("\n", run.Host.Log.Warnings.TakeLast(15)));
        Assert.That(before - after, Is.EqualTo(damage));
        TestContext.Out.WriteLine($"Job {job}, action {action}, host HP {before} -> {after}, guest damage {damage}.");
    }

    [Test]
    public void SelectedGuestJobHitsTheHostBossAndBothMetersAgree()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        var applied = new List<int>();
        long hostDamage = 0, peerDamage = 0, beforeCancelled = 0;
        SimEnemy? hostBoss = null;
        long healthBefore = 0, healthAfter = 0, autos = 0, afterStop = 0;
        static long Damage(TestClient c) => c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows.Where(r => r.role == (int)PartyRole.CasterDps).Sum(r => r.damage);
        static void Press(TestClient client, PlayerActionStep step, ushort input)
        {
            var boss = client.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            client.Fake.UserActions.Act(new(step, ActionType.Action, 25859, (ulong)boss.GameObjectId, step == PlayerActionStep.CastStarted ? 1.5f : 0, input));
        }
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.CasterDps, false)], roomDuty: duty, immortal: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (job, ready) =>
            {
                c.Fake.BattleCharas.Player.ClassJob = job;
                applied.Add(job);
                ready(null);
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 24), inputs: [
                (23.9, 0, c => { hostBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null); healthBefore = hostBoss.Health; }),
                (24, 1, c => Press(c, PlayerActionStep.CastStarted, 7)),
                (25.55, 1, c => Press(c, PlayerActionStep.Resolved, 7)),
                (29, 0, c => { healthAfter = hostBoss!.Health; beforeCancelled = Damage(c); }),
                (30, 1, c => Press(c, PlayerActionStep.CastStarted, 8)),
                (30.5, 1, c => Press(c, PlayerActionStep.Interrupted, 8)),
                (32, 1, c => Press(c, PlayerActionStep.Resolved, 8)),
                (33, 1, c => Press(c, PlayerActionStep.Resolved, 7)),
                (36, 0, c => hostDamage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows.Where(r => r.job == 24 && r.role == (int)PartyRole.CasterDps).Sum(r => r.damage)),
                (36, 1, c => peerDamage = c.Multiplayer.PeerMeter?.rows.Where(r => r.job == 24 && r.player).Sum(r => r.damage) ?? 0),
                (36.5, 1, c => {
                    var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
                    c.Game.Player!.SetPosition(boss.Position);
                    c.Fake.PlayerInput.AutoAttackTargetId = (ulong)boss.GameObjectId;
                }),
                (42, 1, c => c.Fake.PlayerInput.AutoAttackTargetId = 0),
                (44, 0, c => autos = Damage(c)),
                (48, 0, c => afterStop = Damage(c)),
                (49, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(applied, Is.EquivalentTo(new[]{19, 24}));
        Assert.That(hostDamage, Is.Positive, string.Join("\n", run.Host.Log.Warnings.TakeLast(15)));
        Assert.That(hostDamage, Is.EqualTo(beforeCancelled), "Cancelled and repeated inputs must not deal damage.");
        TestContext.Out.WriteLine($"Boss HP {healthBefore} -> {healthAfter}; guest spell {hostDamage}; after auto {autos}; after stop {afterStop}.");
        Assert.That(healthBefore - healthAfter, Is.EqualTo(hostDamage));
        Assert.That(peerDamage, Is.EqualTo(hostDamage));
        Assert.That(autos, Is.GreaterThan(hostDamage));
        Assert.That(afterStop, Is.EqualTo(autos));
    }
}
