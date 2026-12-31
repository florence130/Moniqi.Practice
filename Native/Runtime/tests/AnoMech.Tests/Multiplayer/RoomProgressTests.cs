using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class RoomProgressTests
{
    [TestCase(1.5f, 0f)]
    [TestCase(1.5f, .75f)]
    [TestCase(3.5f, .75f)]
    [TestCase(4.5f, 0f)]
    public void ResentCastKeepsItsHostDeadlineThroughModelLoading(float transit, float loading)
    {
        using var scope = new TestClient.RoomScope();
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        const uint id = 0x40001000;
        try
        {
            replay.Apply(new SpawnNpcPacket(id, DragonsongConstants.BNpcBaseId.DragonKingThordan,
                DragonsongConstants.BNpcNameId.DragonKingThordan, 90, false, EnemyListMode.Always,
                SpawnVisibility.HiddenUntilShown, 0, null, null, true, 0, true, 0, 0, 0, 0, 0, 0, null, null) { Generation = 1 });
            var native = fake.BattleCharas.Find(replay.Enemies.Values.Single().EntityId)!;
            native.IsModelReady = loading == 0;
            game.Events.Advance(20 + transit + .12f);
            var age = replay.ObserveHostTime(20, game.Events.Elapsed - .12f);
            replay.Apply(new CastPacket(id, DragonsongConstants.ActionId.AkhMornsEdge, ActionType.Action,
                4, 1, false, 0, 0, 0, 0, id, 0) { RequiresModel = true }, age);
            // A newer checkpoint must not reset the original receipt time.
            replay.ObserveHostTime(20 + transit, game.Events.Elapsed - .12f);
            game.Events.Advance(loading);
            native.IsModelReady = true;
            replay.Tick();
            replay.Tick();
            var remaining = 4 - transit - loading;
            Assert.That(native.IsCasting, Is.EqualTo(remaining > 0));
            if (remaining > 0) Assert.That(native.TotalCastTime, Is.EqualTo(remaining).Within(.001f));
            Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "cast"), Is.EqualTo(remaining > 0 ? 1 : 0));
            Assert.That(replay.Waiting, Is.Zero);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [Test]
    public void LanRepairThenEdenTransitionAndRetryKeepOneHostTimeline()
    {
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(1079, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 1079, clock, true, 0, (0, 0), true, true);
        var guest = new TestClient("Guest", PartyRole.OffTank, 1079, clock, false, 19, (2, 5), true, true);
        TestClient[] clients = [host, guest];
        var duty = ProjectRoomDuty.All.Single(d => d.Id == "fru.full");
        var h = host.Multiplayer;
        var p = guest.Multiplayer;
        ClientCombatRuntime? runtime = null;
        foreach (var client in clients)
        {
            client.Game.GodMode = true;
            var player = client.Fake.BattleCharas.Player;
            player.Level = 100;
            player.ClassJob = client.IsHost ? (byte)19 : (byte)21;
            player.Mana = player.MaxMana = 10000;
            client.Multiplayer.PrepareCombatJob = (job, ready) => { player.ClassJob = job; ready(null); };
        }
        host.Game.RequestAttackPull = () => Assert.That(h.BeginCountdown(), Is.True);
        guest.Do(() => runtime = new ClientCombatRuntime(guest.Game));
        void Until(Func<bool> ready, string stage)
        {
            for (var i = 0; i < 800; i++)
            {
                if (ready()) return;
                clock.AdvanceTo(clock.Now + .05);
                foreach (var client in clients)
                {
                    client.Frame(.05f);
                    foreach (var enemy in client.Game.World.Children.OfType<SimEnemy>())
                        if (enemy.IsActive && !enemy.PacketSpawnPending && client.Fake.BattleCharas.Find(enemy.EntityId) is { } native)
                            native.IsModelReady = true;
                }
                guest.Do(() => runtime!.Tick());
                Thread.Sleep(2);
            }
            Assert.Fail($"{stage} {h.StartCheckFailureReason} {h.LanSyncDetail} {p.LanSyncDetail}\n" +
                string.Join("\n", clients.SelectMany(c => c.Log.Lines.TakeLast(8))));
        }
        static SimEnemy[] Targets(TestClient c) => c.Game.World.Children.OfType<SimEnemy>()
            .Where(e => e.IsActive && e.SpawnConfig.IsHostile && e.Targetable && e.IsAlive()).ToArray();
        void CheckPhase(EdenPhase stage, EdenActor boss)
        {
            Until(() => p.EdenPlan?.Phase == stage && clients.All(c => Targets(c).Length == 1), $"reach {stage}");
            foreach (var c in clients)
            {
                var scenario = (FruEncounterScenario)c.Game.ActiveScenario!;
                Assert.That(c.Multiplayer.DisplayedEdenPhase(scenario), Is.EqualTo(stage));
                Assert.That(c.Multiplayer.Session.RoomPhase, Is.EqualTo(stage.ToString()));
                Assert.That(Targets(c).Single().BNpcBaseId, Is.EqualTo((uint)boss));
                Assert.That(scenario.StartingPhase, Is.EqualTo(EdenPhase.Fatebreaker));
            }
            Assert.That(p.RoomEnemy(Targets(host).Single().EntityId), Is.SameAs(Targets(guest).Single()));
            guest.Do(() => Assert.That(p.PeerEncounterTime, Is.EqualTo(host.Game.Events.Elapsed).Within(.25f)));
        }
        try
        {
            host.Do(() => Assert.That(h.CreateRoom(Moniqi.Control.Protocol.RoomOptions.LanPrefix + "127.0.0.1", 0), Is.Null));
            Until(() => h.FullInvite != null, "listen");
            host.Do(() => h.ClaimRole(host.Seat));
            Assert.That(LanInvite.TryParse(h.FullInvite!, out var invite), Is.True);
            guest.Do(() => p.JoinLan(invite!));
            Until(() => p.EverHeardFromHost, "join");
            guest.Do(() => p.ClaimRole(guest.Seat));
            Until(() => p.MyClaimedRole == guest.Seat, "seat");
            host.Do(() => h.SelectRoomScenario(duty.Id));
            Until(() => p.Session.ScenarioIndex == duty.WireId && p.OwnAiConfirmed, "select");
            host.Do(() => h.StartScenario(new(h.RoomChoice(duty), 0, 0, 1079, null)));
            Until(() => host.Game.Opening?.Ready == true && guest.Game.Opening != null, "stage");
            var pull = h.Session.PullId;
            host.Do(() => Assert.That(h.BeginCountdown(5), Is.True));
            Until(() => p.PeerOwnsLocalCombat && host.Game.Events.Elapsed >= 1, "countdown");
            var seat = host.Game.World.Party.Get(guest.Seat)!;
            host.Do(() =>
            {
                host.Game.World.Party.RememberRoomSeats(pull, true);
                host.Fake.BattleCharas.Free(seat.Proxy!.Slot);
                host.Fake.BattleCharas.FailDoppels = 7;
            });
            Until(() => clients.All(c => c.Game.RoomClockHeld), "repair barrier");
            var frozen = clients.Select(c => c.Game.Events.Elapsed).ToArray();
            var observed = clock.Now;
            var fired = 0;
            guest.Do(() => guest.Game.Events.Add(.5f, () => ++fired));
            Until(() => clock.Now - observed >= .85, "progress while restoring");
            Assert.That(clients.Select(c => c.Game.Events.Elapsed), Is.EqualTo(frozen));
            Assert.That(fired, Is.Zero);
            Until(() => clients.All(c => !c.Game.RoomClockHeld) && host.Game.Events.Elapsed > 6, "resume");
            Assert.That(fired, Is.EqualTo(1));
            Assert.That(guest.StreamTaken.Select(t => t.Message).OfType<GamePacketsMessage>()
                .Where(m => m.Pull == pull && m.ClockHeld.HasValue).Select(m => m.ClockHeld), Is.EqualTo(new[] { true, false }));
            CheckPhase(EdenPhase.Fatebreaker, EdenActor.Fatebreaker);
            host.Do(() =>
            {
                var boss = ((FruEncounterScenario)host.Game.ActiveScenario!).DamageTargets.Single();
                Assert.That(boss.ApplyDamage(boss.Health, 4243, source: host.Game.Player), Is.Positive);
            });
            var defeat = host.Game.Events.Elapsed;
            Until(() => host.Game.Events.Elapsed >= defeat + 4.05f, "last frames of the P1 handoff");
            Assert.That(h.Session.RoomPhase, Is.EqualTo(nameof(EdenPhase.Fatebreaker)));
            var listener = (LanRoomConnection)typeof(MultiplayerManager)
                .GetField("relay", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(h)!;
            listener.ModerateAsync("kick", guest.PeerId).GetAwaiter().GetResult();
            Until(() => p.IsReconnecting, "interrupt the connection at the phase boundary");
            Until(() => p.IsConnected && !p.IsReconnecting && h.Session.RoomPhase == nameof(EdenPhase.Usurper), "reconnect into P2");
            CheckPhase(EdenPhase.Usurper, EdenActor.Usurper);
            Assert.That(p.Session.PullId, Is.EqualTo(pull));
            host.Do(() => Assert.That(h.ReturnToRoomOpening(), Is.True));
            Until(() => h.Session.PullId != pull && h.Session.PullId == p.Session.PullId &&
                host.Game.Opening?.Ready == true && guest.Game.Opening != null, "retry");
            Assert.That(p.EdenPlan, Is.Null);
            Assert.That(clients.All(c => !c.Game.RoomClockHeld && c.Game.Events.Elapsed == 0), Is.True);
            host.Do(() => Assert.That(h.BeginCountdown(30), Is.True));
            Until(() => p.PeerOwnsLocalCombat && guest.Game.CountingDown && host.Game.Events.Elapsed >= 1, "second countdown");
            host.Do(() => Assert.That(host.Game.PullOnAttack(Targets(host).Single().GameObjectId.Id), Is.True));
            Until(() => !guest.Game.CountingDown && p.EdenPlan?.Preparing == false, "host attack ends countdown");
            Assert.That(host.Game.Events.Elapsed, Is.LessThan(3));
            CheckPhase(EdenPhase.Fatebreaker, EdenActor.Fatebreaker);

            var retry = h.Session.PullId;
            host.Do(() => Assert.That(h.ReturnToRoomOpening(), Is.True));
            Until(() => h.Session.PullId != retry && h.Session.PullId == p.Session.PullId &&
                host.Game.Opening?.Ready == true && p.CanReportSeatChanges && Targets(guest).Length == 1,
                "guest ready before countdown");
            var opening = h.Session.PullId;
            var target = Targets(guest).Single();
            guest.Do(() =>
            {
                p.ReportOpeningAttack(31, target.GameObjectId.Id, 0);
                p.ReportOpeningAttack(31, guest.Game.Player!.GameObjectId.Id, 81);
                p.ReportOpeningAttack(7531, target.GameObjectId.Id, 82);
            });
            var submitted = clock.Now;
            Until(() => clock.Now > submitted + .4, "invalid opening attacks ignored");
            Assert.That(host.Game.Opening?.Ready, Is.True);
            guest.Do(() => p.ReportOpeningAttack(31, target.GameObjectId.Id, 83));
            Assert.That(guest.StreamSent.Select(t => t.Message).OfType<ActedMessage>().Count(a => a.Pull == opening && a.Preparation != null && a.Input is >= 81 and <= 83), Is.EqualTo(1));
            Until(() => host.Game.Opening == null && guest.Game.Opening == null && host.Game.Events.Elapsed > 0 &&
                p.EdenPlan?.Preparing == false, "guest attack starts both clients without countdown");
            Assert.That(h.Session.PullId, Is.EqualTo(opening));
            Assert.That(p.Session.PullId, Is.EqualTo(opening));
            CheckPhase(EdenPhase.Fatebreaker, EdenActor.Fatebreaker);
        }
        finally
        {
            guest.Do(() => runtime?.Dispose());
            guest.Do(p.LeaveSession);
            host.Do(h.LeaveSession);
        }
    }
}
