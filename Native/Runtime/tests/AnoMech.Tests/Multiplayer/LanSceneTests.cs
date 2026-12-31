using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class LanSceneTests
{
    private static void CreateLocalRoom(TestClient host) => host.Do(() =>
        Assert.That(host.Multiplayer.CreateRoom(Moniqi.Control.Protocol.RoomOptions.LanPrefix + "127.0.0.1", 0), Is.Null));

    private static void JoinWithKey(TestClient guest, string? key) => guest.Do(() =>
    {
        Assert.That(key, Does.StartWith(Moniqi.Control.Protocol.RoomOptions.LanKeyPrefix));
        Assert.That(LanInvite.TryParse(key, out var invite), Is.True);
        guest.Multiplayer.JoinLan(invite!);
    });

    private const uint Actor = 0x40001000;
    private static readonly SpawnNpcPacket Boss = new(Actor, DragonsongConstants.BNpcBaseId.KingThordan,
        DragonsongConstants.BNpcNameId.KingThordan, 90, true, EnemyListMode.Always,
        SpawnVisibility.Visible, 0, null, null, false, 0, true, 0, 0, 0, 0, 0, 0, null, null) { Generation = 1 };
    private static readonly SpawnObjPacket Prop = new(Actor + 1, DragonsongConstants.EObjId.Twister,
        0, 0, false, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0) { Generation = 2 };
    private static RoomScenePacket Scene(long revision, params SpawnNpcPacket[] actors) =>
        new(revision, true, actors.Select(n => new RoomActorFrame(n, null, [], null, null, 0)).ToArray(), []);
    private static LanRoomConnection Listener(MultiplayerManager manager) => (LanRoomConnection)typeof(MultiplayerManager)
        .GetField("relay", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager)!;

    private static void LoadOpeningModels(TestClient client)
    {
        if (client.Game.Opening == null) return;
        foreach (var actor in client.Game.World.Children.OfType<SimEnemy>())
            if (actor.IsActive && actor.SpawnConfig.IsHostile && !actor.PacketSpawnPending &&
                client.Fake.BattleCharas.Find(actor.EntityId) is { } native)
                native.IsModelReady = true;
    }

    private static void Replay(Action<FakeGame, PacketReplay> test)
    {
        using var scope = new TestClient.RoomScope();
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try { test(fake, replay); }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [Test]
    public void PeriodicTextUsesOnePresentationAndNeverWritesHp() => Replay((fake, replay) =>
    {
        replay.Apply(Boss);
        replay.Tick();
        var copy = replay.Enemies[(int)Actor];
        var hp = copy.Health;
        Assert.That(PacketRules.Controls[0x17].Delivery, Is.EqualTo(Delivery.Everyone));
        Assert.That(PacketRules.Controls[0x17].OwnPlayer, Is.False);
        foreach (var kind in new uint[] { 3, 4, 5 })
            replay.Apply(new ControlPacket(Actor, 0x17, [0, kind, 3456, 0, 0, 0, 0, 0]));
        replay.Apply(new ControlPacket(Actor, 0x17, [0, 4, 1000, 0, 0, 0, 0, 0], ArgIndex: 2));
        replay.Apply(new ControlPacket(Actor, 0x17, [0, 4, uint.MaxValue, 0, 0, 0, 0, 0]));
        replay.Tick();
        Assert.That(fake.Timeline.Rows.Count(r => r["kind"] == "ac" && r["id"] == "0x17"), Is.EqualTo(2));
        Assert.That(copy.Health, Is.EqualTo(hp));
    });

    [Test]
    public void IdempotentSpawnRepairsOnlyTheLostCopyAndRejectsOldScenes() => Replay((fake, replay) =>
    {
        fake.BattleCharas.PreloadedActors.Add(Boss.BNpcBaseId);
        var other = Boss with { Actor = Actor + 1, Generation = 2 };
        replay.Apply(Boss);
        replay.Apply(Boss);
        replay.Apply(Scene(1, Boss, other));
        replay.Tick();
        var first = replay.Enemies[(int)Actor];
        var kept = replay.Enemies[(int)Actor + 1];
        Assert.That(fake.BattleCharas.Live, Is.EqualTo(2));
        Assert.That(replay.OpeningArrived, Is.True);
        fake.BattleCharas.Free((int)(first.EntityId - 0x4000FE00u));
        Assert.That(replay.OpeningArrived, Is.False);
        replay.Apply(Scene(2, Boss, other));
        replay.Tick();
        Assert.That(replay.Enemies[(int)Actor], Is.Not.SameAs(first));
        Assert.That(replay.Enemies[(int)Actor + 1], Is.SameAs(kept));
        Assert.That(fake.BattleCharas.Live, Is.EqualTo(2));
        replay.Apply(Scene(3, other));
        replay.Apply(Scene(2, Boss, other));
        Assert.That(fake.BattleCharas.Live, Is.EqualTo(1));
        replay.Clear();
        replay.Apply(Scene(1, Boss));
        Assert.That(replay.OpeningArrived, Is.True);
        Assert.That(fake.BattleCharas.Live, Is.EqualTo(1));
    });

    [Test]
    public void InvalidCheckpointCannotReplaceGoodActorsOrAdvanceTheScene() => Replay((fake, replay) =>
    {
        var second = Boss with { Actor = Actor + 1, Generation = 2 };
        replay.Apply(Scene(1, Boss, second));
        var original = replay.Enemies[(int)Actor];
        replay.Apply(Scene(2, Boss with { Generation = 3, MaxHealth = 10, InitialHealth = 11 }));
        replay.Apply(Scene(2, Boss with { Generation = 3, X = float.NaN }));
        var invalidControl = Scene(2, second);
        invalidControl.Actors[0] = invalidControl.Actors[0] with { Controls = [null!] };
        replay.Apply(invalidControl);
        Assert.That(replay.Enemies[(int)Actor], Is.SameAs(original));
        Assert.That(fake.BattleCharas.Live, Is.EqualTo(2));
        replay.Apply(Scene(2, Boss));
        Assert.That(fake.BattleCharas.Live, Is.EqualTo(1));
        Assert.That(replay.Enemies[(int)Actor], Is.SameAs(original));
    });

    [Test]
    public void MissingDrawObjectGetsOneBoundedRepairWhileLoading() => Replay((fake, replay) =>
    {
        var scene = Scene(1, Boss);
        scene.Actors[0] = scene.Actors[0] with { HostDrawn = true };
        replay.Apply(scene);
        var first = replay.Enemies[(int)Actor];
        fake.BattleCharas.Find(first.EntityId)!.HasDrawObject = false;
        for (var i = 2; i <= 5; ++i) replay.Apply(scene with { Revision = i });
        var repaired = replay.Enemies[(int)Actor];
        Assert.That(repaired, Is.Not.SameAs(first));
        fake.BattleCharas.Find(repaired.EntityId)!.HasDrawObject = false;
        for (var i = 6; i <= 16; ++i) replay.Apply(scene with { Revision = i });
        Assert.That(replay.Enemies[(int)Actor], Is.SameAs(repaired));
        Assert.That(fake.BattleCharas.Live, Is.EqualTo(1));
    });

    [Test]
    public void OpeningWaitsForTheStreamedTargetNotTheCameraAndKeepsItsIdentity() => Replay((fake, replay) =>
    {
        Assert.That(replay.OpeningArrived, Is.False);
        var scene = Scene(1, Boss);
        replay.Apply(scene);
        var first = replay.Enemies[(int)Actor];
        var native = fake.BattleCharas.Find(first.EntityId)!;
        Assert.That(replay.OpeningWaitReason, Does.Contain("模型加载"));
        native.IsModelReady = true;
        native.IsDrawObjectVisible = false;
        native.TargetableStatus = 0xFB;
        Assert.That(replay.OpeningArrived, Is.True);
        scene.Actors[0] = scene.Actors[0] with { HostDrawn = true };
        for (var revision = 2; revision <= 10; ++revision) replay.Apply(scene with { Revision = revision });
        Assert.That(replay.Enemies[(int)Actor], Is.SameAs(first));
        Assert.That(fake.BattleCharas.Live, Is.EqualTo(1));
        native.TargetableStatus = 0xF9;
        Assert.That(replay.OpeningWaitReason, Does.Contain("选中"));
        native.TargetableStatus = 0xFB;
        native.HasDrawObject = false;
        Assert.That(replay.OpeningArrived, Is.False);
        native.HasDrawObject = true;
        replay.Apply(Boss with { Generation = 2 });
        Assert.That(replay.OpeningArrived, Is.False, "An unrelated generation cannot satisfy an older opening.");
    });

    [Test]
    public void UnloadedTargetGetsOneRepairButRealWarpsAndHelpersAreLeftAlone() => Replay((fake, replay) =>
    {
        var hidden = Boss with { Actor = Actor + 1, Generation = 2, Visibility = SpawnVisibility.InvisibleHelper, Targetable = false };
        fake.BattleCharas.PreloadedActors.Add(Boss.BNpcBaseId);
        var scene = Scene(1, Boss, hidden);
        scene.Actors[0] = scene.Actors[0] with { HostDrawn = true };
        replay.Apply(scene);
        var first = replay.Enemies[(int)Actor];
        var helper = replay.Enemies[(int)Actor + 1];
        var actor = fake.BattleCharas.Find(first.EntityId)!;
        actor.IsDrawObjectVisible = false;
        actor.IsModelReady = false;
        for (var revision = 2; revision <= 4; ++revision) replay.Apply(scene with { Revision = revision });
        Assert.That(replay.Enemies[(int)Actor], Is.SameAs(first));
        replay.Apply(scene with { Revision = 5 });
        Assert.That(replay.Enemies[(int)Actor], Is.Not.SameAs(first));
        Assert.That(replay.OpeningArrived, Is.True);
        var replacement = replay.Enemies[(int)Actor];
        var warp = new ControlPacket(Actor, 0x197, [ActionTimelineId.WarpStart, 0, 0, 0, 0, 0, 0, 0]);
        replay.Apply(warp);
        scene.Actors[0] = scene.Actors[0] with { Controls = [warp] };
        fake.BattleCharas.Find(replacement.EntityId)!.IsModelReady = false;
        for (var revision = 6; revision <= 12; ++revision) replay.Apply(scene with { Revision = revision });
        Assert.That(replay.Enemies[(int)Actor], Is.SameAs(replacement));
        Assert.That(fake.BattleCharas.Find(replacement.EntityId)!.IsDrawObjectVisible, Is.False);
        Assert.That(replay.Enemies[(int)Actor + 1], Is.SameAs(helper));
        Assert.That(fake.BattleCharas.Live, Is.EqualTo(2));
    });

    [Test]
    public void GroundFieldAndArenaRecoverWithoutRestartingTheTimeline() => Replay((fake, replay) =>
    {
        var field = new GroundFieldPacket(1, 194, 5, 0, 3);
        fake.GroundVfx.Unavailable = true;
        replay.Apply(field);
        fake.GroundVfx.Unavailable = false;
        var slots = new ushort[NetGuard.MaxMapEffectSlots];
        slots[4] = 3;
        var scene = Scene(1) with { Arena = slots, Fields = [field] };
        fake.MapEffects.Loaded = false;
        replay.Apply(scene);
        replay.Tick();
        Assert.That(replay.Waiting, Is.EqualTo(1));
        fake.MapEffects.Loaded = true;
        replay.Tick();
        replay.Apply(scene with { Revision = 2 });
        replay.Apply(new MapEffectPacket(0x80004, 4));
        slots[4] = 4;
        replay.Apply(scene with { Revision = 3, Fields = [] });
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "map_effect_snapshot"), Is.EqualTo(1));
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "map_effect"), Is.EqualTo(1));
        Assert.That(fake.GroundVfx.Instances.Single().Releases, Is.EqualTo(1));
        Assert.That(replay.Waiting, Is.Zero);
    });

    [Test]
    public void TemporaryNativeFailurePreservesOneEffectAndCancelsRetiredObjects() => Replay((fake, replay) =>
    {
        fake.BattleCharas.FailNextPacketSpawns = 2;
        fake.EventObjects.FailNextSpawns = 1;
        replay.Apply(Boss);
        replay.Apply(Prop);
        replay.Apply(new EffectPacket(Actor, DragonsongActions.HeavyImpactFirst.ActionId,
            DragonsongActions.HeavyImpactFirst.ActionId, ActionType.Action, .6f, 31, 0, 0, 0, 0, 0, 0, Actor, [], 0));
        replay.Tick();
        Assert.That(fake.EventObjects.Live, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects, Is.Empty);
        replay.Tick();
        replay.Tick();
        Assert.That(fake.BattleCharas.ActionEffects, Has.Count.EqualTo(1));
        Assert.That(replay.Waiting, Is.Zero);
        replay.Apply(new DespawnPacket(Prop.Actor));
        fake.EventObjects.FailNextSpawns = 1;
        replay.Apply(Prop with { Generation = 3 });
        replay.Apply(new DespawnPacket(Prop.Actor));
        replay.Tick();
        Assert.That(fake.EventObjects.Live, Is.Zero);
    });

    [TestCase("dragonsong.p2")]
    [TestCase("dragonsong.combat90")]
    [TestCase("dragonsong.full")]
    [TestCase("fru.full")]
    [TestCase("fru.p2")]
    public void RealLanSeatsCountdownThenReturnWithOneCopyPerBoss(string dutyId)
    {
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(633, _ => TestRelay.Perfect);
        var duty = ProjectRoomDuty.All.Single(d => d.Id == dutyId);
        var host = new TestClient("Host", PartyRole.MainTank, 633, clock, true, 0, (0, 0), true, true);
        var guest = new TestClient("Guest", PartyRole.OffTank, 633, clock, false, 19, (2, 5), true, true);
        var h = host.Multiplayer;
        var p = guest.Multiplayer;
        ClientCombatRuntime? runtime = null;
        foreach (var c in new[] { host, guest })
        {
            c.Game.GodMode = true;
            c.Fake.BattleCharas.Player.Level = dutyId.StartsWith("fru.") ? (byte)100 : (byte)90;
            c.Fake.BattleCharas.Player.ClassJob = c == host ? (byte)19 : (byte)21;
            c.Fake.BattleCharas.Look = PartyAppearanceTests.Look(c.Fake.BattleCharas.Player.ClassJob, c == host ? (byte)25 : (byte)72);
            c.Config.AiModel = c == host ? 2 : 1;
            c.Config.MuteAiVoices = c == guest;
            if (dutyId == "dragonsong.p2") c.Fake.BattleCharas.FailDoppels = 2;
            c.Fake.BattleCharas.Player.Mana = c.Fake.BattleCharas.Player.MaxMana = 10000;
            c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
        }
        guest.Do(() => runtime = new ClientCombatRuntime(guest.Game));
        void Until(Func<bool> done, string stage, int limit = 450)
        {
            for (var i = 0; i < limit; ++i)
            {
                if (done()) return;
                clock.AdvanceTo(clock.Now + .05);
                host.Frame(.05f);
                guest.Frame(.05f);
                LoadOpeningModels(host);
                LoadOpeningModels(guest);
                guest.Do(() => runtime!.Tick());
                Thread.Sleep(2);
            }
            Assert.Fail($"{stage} {h.StartCheckFailureReason} {h.ConnectionError} {p.ConnectionError} {p.SessionEndReason}\n" +
                string.Join("\n", host.Log.Lines.TakeLast(10).Concat(guest.Log.Lines.TakeLast(10))));
        }
        static SimEnemy[] Targets(TestClient c) => c.Game.World.Children.OfType<SimEnemy>()
            .Where(e => e.IsActive && e.SpawnConfig.IsHostile && e.Targetable && e.IsAlive()).ToArray();
        void Agree(int? stagedGuestModel = null)
        {
            foreach (var c in new[] { host, guest })
            {
                var other = c == host ? guest : host;
                var actor = c.Game.World.Party.Get(other.Seat)!;
                var npc = c.Game.World.Party.Get(PartyRole.RegenHealer)!;
                var nativeParty = c.Fake.BattleCharas;
                Assert.That(nativeParty.Outfits[actor.EntityId].Appearance, Is.EqualTo(other.Fake.BattleCharas.Look));
                Assert.That(nativeParty.Outfits[actor.EntityId].ClassJob, Is.EqualTo(other.Fake.BattleCharas.Player.ClassJob));
                var model = c == guest ? stagedGuestModel ?? c.Config.AiModel : c.Config.AiModel;
                Assert.That(nativeParty.Outfits[npc.EntityId].BotModel, Is.EqualTo(model));
                Assert.That(nativeParty.Outfits[npc.EntityId].Appearance, Is.EqualTo(model == 2 ? nativeParty.Look : null));
                Assert.That(nativeParty.Muted.Contains(actor.EntityId), Is.False);
                Assert.That(nativeParty.Muted.Contains(npc.EntityId), Is.EqualTo(c.Config.MuteAiVoices));
            }
            var theirs = Targets(guest);
            var ours = Targets(host);
            Assert.That(ours, Is.Not.Empty, "The host needs a target at this point.");
            Assert.That(theirs.Select(e => e.BNpcBaseId), Is.EquivalentTo(ours.Select(e => e.BNpcBaseId)));
            Assert.That(theirs.Select(e => guest.NameAt(e.EntityId, clock.Now)),
                Is.EquivalentTo(ours.Select(e => host.NameAt(e.EntityId, clock.Now))));
            foreach (var enemy in theirs)
            {
                var native = guest.Fake.BattleCharas.Find(enemy.EntityId);
                Assert.That(native?.IsDrawObjectVisible, Is.True);
                Assert.That(native!.TargetableStatus & 2, Is.Not.Zero);
            }
            if (dutyId == "dragonsong.p2")
                Assert.That(theirs.Count(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.KingThordan), Is.EqualTo(1));
        }
        try
        {
            CreateLocalRoom(host);
            Until(() => h.FullInvite != null, "listen", 1500);
            host.Do(() => h.ClaimRole(host.Seat));
            JoinWithKey(guest, h.FullInvite);
            Until(() => p.EverHeardFromHost, "join");
            guest.Do(() => p.ClaimRole(guest.Seat));
            Until(() => p.MyClaimedRole == guest.Seat, "seat");
            guest.RequestProtection();
            Until(() => guest.ProtectionConfirmedBy(host), "guest protection");
            host.Do(() => h.SelectRoomScenario(dutyId));
            Until(() => p.Session.ScenarioIndex == duty.WireId && p.OwnAiConfirmed, "scenario");
            if (!dutyId.StartsWith("fru."))
            {
                host.Do(() => h.SelectRoomJob(19));
                guest.Do(() => p.SelectRoomJob(21));
                Until(() => h.Session.JobOf(guest.PeerId) == 21, "job");
            }
            host.Do(() => h.StartScenario(new(h.RoomChoice(duty), 0, 0, 633, null)));
            Until(() => host.Game.Opening?.Ready == true && guest.Game.Opening != null, "enter");
            Agree();
            var opening = Targets(guest);
            var pull = h.Session.PullId;
            host.Do(() => Assert.That(h.CanReturnToOpening, Is.False));
            if (dutyId == "dragonsong.p2")
            {
                var hostMirror = guest.Game.World.Party.Get(host.Seat)!;
                Assert.That(hostMirror.Proxy, Is.InstanceOf<PeerProxy>());
                Assert.That(((PeerProxy)hostMirror.Proxy!).Seat, Is.EqualTo(PeerSeat.Remote));
                var hostDestination = host.Game.Player!.Position + Vector3.UnitZ * 5;
                host.Do(() => host.Game.Player!.SetPosition(hostDestination));
                Until(() => Vector3.Distance(guest.Game.World.Coordinates.ToLocal(hostMirror.Proxy!.Position),
                    hostDestination) < .05f, "the guest's native mirror follows the host before countdown");
                var frame = typeof(MultiplayerManager).GetField("sentPoseFrame", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var sent = (long)frame.GetValue(p)!;
                var start = guest.Game.Player!.Position;
                const float dt = .01f;
                for (var i = 1; i <= 60; ++i)
                {
                    clock.AdvanceTo(clock.Now + dt);
                    guest.Do(() => guest.Game.Player!.SetPosition(start + Vector3.UnitX * (.04f * i)));
                    guest.Frame(dt);
                    host.Frame(dt);
                    guest.Do(() => runtime!.Tick());
                }
                // A 100 Hz renderer should not produce 100 network samples per second.
                var moving = (long)frame.GetValue(p)!;
                Assert.That(moving - sent, Is.InRange(16L, 25L));
                clock.AdvanceTo(clock.Now + dt);
                guest.Frame(dt);
                Assert.That((long)frame.GetValue(p)!, Is.EqualTo(moving + 1), "A stop is immediate.");
                Until(() => Vector3.Distance(host.Game.World.Party.Get(guest.Seat)!.Position,
                    start + Vector3.UnitX * 2.4f) < .02f, "movement during preparation");
                guest.Config.AiModel = 2;
            }
            host.Do(() => Assert.That(h.BeginCountdown(5), Is.True));
            Until(() => guest.Game.ActiveScenario != null && guest.Game.Events.Elapsed >= 8 &&
                (dutyId == "dragonsong.full" || p.PeerOwnsLocalCombat), "pull", 800);
            Agree(1);
            guest.Config.AiModel = 1;
            if (dutyId == "dragonsong.full")
            {
                Assert.That(p.PeerOwnsLocalCombat || h.OwnerCombat(guest.PeerId), Is.False);
                var copy = Targets(guest).First();
                var original = Targets(host).Single(b => b.BNpcBaseId == copy.BNpcBaseId);
                var target = host.Game.World.Party.Get(guest.Seat)!;
                guest.Do(() =>
                {
                    p.ReportAppliedEnemyStatus([copy], 1193, 15, 0);
                    p.ReportAppliedRoleStatus([guest.Seat], 1191, 20, 0);
                });
                Until(() => original.HasStatus(1193) && target.HasStatus(1191), "mechanics-only mitigation");
                var debuff = host.StreamTaken.Select(t => t.Message).OfType<PeerAppliedEnemyStatusMessage>()
                    .Last(m => m.PeerId == guest.PeerId && m.StatusId == 1193);
                var buff = host.StreamTaken.Select(t => t.Message).OfType<PeerAppliedRoleStatusMessage>()
                    .Last(m => m.PeerId == guest.PeerId && m.StatusId == 1191);
                Assert.That(debuff.Spawns!.Single(), Is.Positive);
                Assert.That(buff.TargetLives!.Single(), Is.EqualTo(target.LifeRevision));
                host.Do(() => { original.RemoveStatus(1193); target.RemoveStatus(1191); });
                var send = typeof(MultiplayerManager).GetMethod("Send", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var before = host.StreamTaken.Count;
                guest.Do(() =>
                {
                    void Relay(MpMessage message) => send.Invoke(p, [message]);
                    Relay(debuff with { Pull = Guid.NewGuid() });
                    Relay(debuff with { Spawns = [debuff.Spawns!.Single() + 1] });
                    Relay(debuff with { Spawns = [] });
                    Relay(buff with { Life = buff.Life + 1 });
                    Relay(buff with { TargetLives = [target.LifeRevision + 1] });
                    Relay(buff with { Pull = Guid.NewGuid() });
                });
                Until(() => host.StreamTaken.Skip(before).Count(t => t.Message is
                    PeerAppliedEnemyStatusMessage or PeerAppliedRoleStatusMessage) >= 6, "stale mitigation packets");
                Assert.That(original.HasStatus(1193) || target.HasStatus(1191), Is.False);
            }
            if (dutyId == "fru.p2")
            {
                host.Do(() => h.SetRoomAiBonuses(new()
                    { damagePercent = 2, healingPercent = 15, healingPriority = 4, autoStop = true, model = 2 }));
                Until(() => p.Session.AiBonuses is { healingPriority: 4, autoStop: true }, "in-combat AI settings");
                var boss = Targets(host).Single();
                host.Do(() => Assert.That(boss.ApplyDamage(boss.Health - (boss.MaxHealth - 1) / 5,
                    4243, source: host.Game.Player), Is.Positive));
                var held = false;
                Until(() =>
                {
                    guest.Do(() => held = guest.Game.World.Party.AutoStop.HeldBoss(guest.Game.World) == Targets(guest).Single());
                    return held;
                }, "hold at the host's phase threshold");
                host.Do(() => h.SetRoomAiBonuses(new() { damagePercent = 2, healingPercent = 15, model = 2 }));
                Until(() => p.Session.AiBonuses is { healingPriority: 0, autoStop: false }, "disable hold in combat");
                guest.Do(() => Assert.That(guest.Game.World.Party.AutoStop.Holding(guest.Game.World), Is.False));
            }
            if (dutyId == "dragonsong.p2")
            {
                Assert.That(Targets(guest).Single(), Is.SameAs(opening.Single()));
                var owner = host.Game.World.Party.Get(guest.Seat)!;
                var moved = owner.Position + Vector3.UnitX * 2;
                host.Do(() => owner.TeleportTo(new(moved, 0)));
                Until(() => guest.StreamTaken.Any(p => p.Message is TeleportMessage msg && msg.MovePull == pull &&
                    msg.MoveRevision > 0 && msg.Role == guest.Seat && msg.MoveLife == owner.LifeRevision) &&
                    Vector3.Distance(guest.Game.Player!.Position, moved) < .05f, "apply host teleport");
                var manual = moved - Vector3.UnitX;
                guest.Do(() => guest.Game.Player!.SetPosition(manual));
                Until(() => Vector3.Distance(owner.Position, manual) < .05f, "owner resumes movement after acknowledging teleport");
                var bound = owner.Proxy!;
                var expected = owner.EntityId;
                host.Do(() =>
                {
                    var actor = host.Fake.BattleCharas.Find(expected)!;
                    actor.Health = actor.MaxHealth / 2;
                    actor.Mana = 6789;
                    host.Game.World.Party.RememberRoomSeats(pull, true);
                    host.Fake.BattleCharas.Free(bound.Slot);
                    host.Fake.BattleCharas.FailDoppels = 1;
                });
                Until(() => host.Game.World.Party.RoomSeatsPresent, "recover a host combat seat");
                Assert.That(owner.Proxy, Is.SameAs(bound));
                Assert.That(owner.EntityId, Is.EqualTo(expected));
                Assert.That(owner.Health, Is.EqualTo(owner.MaxHealth / 2));
                Assert.That(owner.Proxy!.Mana, Is.EqualTo(6789));
                Assert.That(h.Session.PullId, Is.EqualTo(pull));
                var seat = guest.Game.World.Party.Get(host.Seat)!;
                var life = seat.LifeRevision;
                var lostSlot = seat.Proxy!.Slot;
                guest.Do(() =>
                {
                    var actor = guest.Fake.BattleCharas.Find(seat.EntityId)!;
                    actor.Health = actor.MaxHealth / 2;
                    actor.Mana = 4555;
                    guest.Game.World.Party.RememberRoomSeats(pull, false);
                    guest.Fake.BattleCharas.Free(lostSlot);
                });
                Until(() => guest.Game.World.Party.RoomSeatsPresent, "repair a missing remote player");
                Assert.That(guest.Game.World.Party.Get(host.Seat), Is.SameAs(seat));
                Assert.That(seat.LifeRevision, Is.EqualTo(life));
                Assert.That(seat.Proxy!.Exists, Is.True);
                guest.Frame(.05f);
                Assert.That(((PeerProxy)seat.Proxy!).Seat, Is.EqualTo(PeerSeat.Remote));
                var restored = guest.Fake.BattleCharas.Outfits[seat.EntityId].Restore;
                Assert.That(restored?.Health, Is.EqualTo(restored?.Maximum / 2));
                Assert.That(restored?.Mana, Is.EqualTo(4555));
                Agree();
            }
            if (dutyId is "dragonsong.p2" or "fru.full")
            {
                var current = Targets(guest).First();
                var shared = Targets(host).Single(e => e.BNpcBaseId == current.BNpcBaseId);
                var originalModel = runtime!.RoomPlayerModel ?? guest.Game.PartyCombat?.ExistingPlayerModel(guest.Game.Player!);
                Assert.That(originalModel, Is.Not.Null);
                guest.Do(() =>
                {
                    guest.Game.Player!.SetPosition(current.Position);
                    guest.Game.World.PrepareEnemyDamageAbsorption = null;
                });
                var lost = clock.Now;
                Until(() => clock.Now >= lost + .3 && p.PeerOwnsLocalCombat &&
                    guest.Game.World.PrepareEnemyDamageAbsorption != null, "restore local combat");
                Assert.That(h.OwnerCombat(guest.PeerId), Is.True);
                var listener = Listener(h);
                var before = guest.StreamTaken.Count;
                listener.ModerateAsync("kick", guest.PeerId).GetAwaiter().GetResult();
                Until(() => p.IsReconnecting, "network interruption");
                guest.Do(() => guest.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 31,
                    current.GameObjectId.Id, 0, 46)));
                Until(() => p.IsConnected && !p.IsReconnecting && p.PeerOwnsLocalCombat &&
                    guest.StreamTaken.Skip(before).Any(t => t.Message is GamePacketsMessage batch &&
                        batch.Packets.Any(packet => packet is RoomScenePacket)) &&
                    host.StreamTaken.Any(t => t.Message is PeerCombatResultMessage { Input: 46, ActionId: 31 }), "resume and hit");
                var receipt = host.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                    .Single(m => m.Input == 46 && m.ActionId == 31);
                var hit = receipt.Results.Single();
                Assert.That(hit.Target, Is.EqualTo(shared.EntityId));
                Assert.That(hit.TargetSpawn, Is.Positive);
                Assert.That(hit.AppliedDelta, Is.Positive);
                Assert.That(host.Game.World.SimEvents.Meter.Act.Read(null, 0)!.hits
                    .Count(r => r.seat == (int)guest.Seat && r.action == 31 && r.amount == hit.AppliedDelta), Is.EqualTo(1));
                Assert.That(runtime.RoomPlayerModel ?? guest.Game.PartyCombat?.ExistingPlayerModel(guest.Game.Player!), Is.SameAs(originalModel));
                Assert.That(p.Session.PullId, Is.EqualTo(pull));
                Assert.That(Targets(guest), Does.Contain(current));
                host.Do(() =>
                {
                    var apply = typeof(MultiplayerManager).GetMethod("ApplyPeerCombatResult",
                        BindingFlags.NonPublic | BindingFlags.Instance)!;
                    var hp = shared.Health;
                    var next = hit with { ExecutionId = Guid.NewGuid(), PartyAction = null,
                        Amount = 1, AppliedDelta = 1, HealthBefore = hp, HealthAfter = hp - 1 };
                    void Deliver(long spawn) => apply.Invoke(h, [receipt with { Results = [next with { TargetSpawn = spawn }] }]);
                    Deliver(0);
                    Deliver(hit.TargetSpawn + 1);
                    Assert.That(shared.Health, Is.EqualTo(hp), "An old native occupant cannot take damage for its replacement.");
                    Deliver(hit.TargetSpawn);
                    Deliver(hit.TargetSpawn);
                    Assert.That(shared.Health, Is.EqualTo(hp - 1), "Only the matching generation consumes a receipt, exactly once.");
                });
                const ushort reprisal = 1193;
                var source = host.Game.World.Party.Get(guest.Seat)!.GameObjectId;
                guest.Do(() => p.ReportPeerLocalCombatStatus(current,
                    new(current, reprisal, 10f, 0, guest.Game.Player!.GameObjectId, -1, false), 0, false, true));
                Until(() => shared.FindStatus(reprisal, source) != null, "apply a guest status to the live boss");
                var applied = host.StreamTaken.Select(t => t.Message).OfType<PeerStatusResultMessage>()
                    .SelectMany(m => m.Changes).Last(c => c.StatusId == reprisal && c.Active && c.Target == hit.Target);
                Assert.That(applied.TargetSpawn, Is.EqualTo(hit.TargetSpawn));
                host.Do(() =>
                {
                    var receive = typeof(MultiplayerManager).GetMethod("ReceivePeerStatuses",
                        BindingFlags.NonPublic | BindingFlags.Instance)!;
                    void Remove(long spawn) => receive.Invoke(h, [new PeerStatusResultMessage(guest.PeerId, pull,
                        [applied with { TargetSpawn = spawn, Active = false, RemainingTime = 0 }])]);
                    Remove(0);
                    Remove(hit.TargetSpawn + 1);
                    Assert.That(shared.FindStatus(reprisal, source), Is.Not.Null);
                    Remove(hit.TargetSpawn);
                    Assert.That(shared.FindStatus(reprisal, source), Is.Null);
                });
                Agree();
            }
            if (dutyId == "fru.full")
            {
                var patient = host.Game.World.Party.Get(guest.Seat)!;
                host.Do(() =>
                {
                    using var exposure = host.ExposeToHit(patient);
                    Assert.That(host.Game.Kill((ISimPartyMember)patient, "LAN raise during reconnect"), Is.True);
                });
                var death = patient.LifeRevision;
                ResurrectionOfferMessage[] Offers() => guest.StreamTaken.Select(t => t.Message).OfType<ResurrectionOfferMessage>()
                    .Where(m => m.Pull == pull && m.Role == guest.Seat && m.Seconds > 0).ToArray();
                Until(() => Offers().Length != 0, "AI raises the guest");
                var offer = Offers().Single();
                Assert.That(offer.Death, Is.EqualTo(death));
                Assert.That(guest.Game.Player!.LifeRevision, Is.EqualTo(death));
                Listener(h).ModerateAsync("kick", guest.PeerId).GetAwaiter().GetResult();
                Until(() => p.IsReconnecting, "connection lost with raise prompt open");
                guest.Do(() =>
                {
                    Assert.That(p.DecideLocalResurrection(offer.Id, true), Is.True);
                    Assert.That(p.DecideLocalResurrection(offer.Id, false), Is.False);
                });
                Until(() => p.IsConnected && !p.IsReconnecting && patient.IsAlive() &&
                    guest.Game.Player!.IsAlive(), "apply the pending answer after reconnect");
                Assert.That(Offers(), Has.Length.EqualTo(1));
                Assert.That(patient.LifeRevision, Is.EqualTo(death + 1));
                Assert.That(guest.Game.Player!.LifeRevision, Is.EqualTo(death + 1));
                Assert.That(host.StreamTaken.Count(t => t.Message is ClaimRoleMessage { AcceptResurrection: true } reply &&
                    reply.ResurrectionId == offer.Id), Is.EqualTo(1));
            }
            guest.Config.AiModel = 2;
            guest.Config.MuteAiVoices = false;
            if (dutyId == "dragonsong.p2") guest.Do(() => Assert.That(p.RequestReset(), Is.True));
            else host.Do(() => Assert.That(h.ReturnToRoomOpening(), Is.True));
            Until(() => h.Session.PullId != pull && h.Session.PullId == p.Session.PullId &&
                host.Game.Opening?.Ready == true && guest.Game.Opening != null, "return");
            Agree();
            if (dutyId == "dragonsong.p2")
            {
                var next = h.Session.PullId;
                var instance = host.Game.Zone;
                var code = h.FullInvite;
                guest.Do(() => Assert.That(p.ReopenSetup(), Is.False));
                host.Do(() => Assert.That(h.ReopenSetup(), Is.True));
                Until(() => !h.LobbyLocked && !p.LobbyLocked && !p.IsRunning &&
                    guest.Game.Opening == null && host.Game.Opening == null, "edit party in the same zone");
                Assert.That(host.Game.Zone, Is.SameAs(instance));
                Assert.That(guest.Game.Zone, Is.SameAs(instance));
                Assert.That(h.FullInvite, Is.EqualTo(code));
                guest.Do(() =>
                {
                    p.SetRoomAlias("青叶");
                    p.SelectRoomJob(32);
                });
                Until(() => h.Session.JobOf(guest.PeerId) == 32 && h.Session.NameOf(guest.PeerId) == "青叶" &&
                    p.Session.JobOf(guest.PeerId) == 32 && p.Session.NameOf(guest.PeerId) == "青叶", "change job and display name");
                host.Do(() => h.StartScenario(new(h.RoomChoice(duty), 0, 0, 634, null)));
                Until(() => h.Session.PullId != next && h.Session.PullId == p.Session.PullId &&
                    host.Game.Opening?.Ready == true && guest.Game.Opening != null, "restage without returning to the inn");
                Assert.That(host.Game.Zone, Is.SameAs(instance));
                Assert.That(guest.Game.Zone, Is.SameAs(instance));
                Assert.That(host.Game.World.Party.Get(guest.Seat)!.Proxy!.ClassJob, Is.EqualTo(32));
                Assert.That(guest.Game.Player!.Proxy!.ClassJob, Is.EqualTo(32));
                Agree();
                var staged = h.Session.PullId;
                host.Do(() => Assert.That(h.BeginCountdown(10), Is.True));
                Until(() => guest.Game.Opening?.Requested == true || guest.Game.ActiveScenario != null, "countdown");
                guest.Do(() => Assert.That(p.RequestReset(), Is.True));
                Until(() => h.Session.PullId != staged && h.Session.PullId == p.Session.PullId &&
                    host.Game.Opening?.Ready == true && guest.Game.Opening != null, "cancel from guest");
                Assert.That(h.FullInvite, Is.EqualTo(code));
                Assert.That(guest.Game.Zone, Is.SameAs(instance));
                Agree();
            }
        }
        finally
        {
            guest.Do(() => runtime?.Dispose());
            guest.Do(p.LeaveSession);
            host.Do(h.LeaveSession);
        }
    }

    [TestCase("dragonsong.combat90", 90)]
    [TestCase("fru.full", 100)]
    public void SeatedScholarShowsOneFairyToHostAndObserverBeforeAndAfterPull(string dutyId, int level)
    {
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(224, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MeleeDpsA, 224, clock, true, 0, (2, 5), true, true);
        var guest = new TestClient("Scholar", PartyRole.ShieldHealer, 224, clock, false, 12, (2, 5), true, true);
        var observer = new TestClient("Observer", PartyRole.MainTank, 224, clock, false, 24, (3, 6), true, true);
        TestClient[] clients = [host, guest, observer];
        var duty = ProjectRoomDuty.All.Single(d => d.Id == dutyId);
        var h = host.Multiplayer;
        void Until(Func<bool> done, string stage, int limit = 500)
        {
            for (var i = 0; i < limit; ++i)
            {
                if (done()) return;
                clock.AdvanceTo(clock.Now + .05);
                foreach (var client in clients)
                {
                    client.Frame(.05f);
                    LoadOpeningModels(client);
                    client.Do(() => client.Multiplayer.PeerCombatRuntime!.Tick());
                }
                Thread.Sleep(2);
            }
            Assert.Fail($"{stage} {h.StartCheckFailureReason}\n" + string.Join("\n", clients.Select(c =>
                $"{c.Name} {c.Multiplayer.LanSyncDetail} {c.Multiplayer.ConnectionError} {c.Multiplayer.SessionEndReason} " +
                string.Join(" / ", c.Log.Lines.TakeLast(4)))));
        }
        static uint LocalId(TestClient client, TestClient subject)
        {
            uint id = 0;
            client.Do(() => id = client.Game.World.Party.Get(subject.Seat)!.EntityId);
            return id;
        }
        static ulong TargetId(TestClient client, TestClient subject)
        {
            ulong id = 0;
            client.Do(() => id = client.Game.World.Party.Get(subject.Seat)!.GameObjectId.Id);
            return id;
        }
        (uint Hp, uint Max) Vitals(TestClient client, TestClient subject)
        {
            var local = client.Fake.BattleCharas.Find(LocalId(client, subject))!;
            return (local.Health, local.MaxHealth);
        }
        CombatPetIdentity[] Pets(TestClient c) =>
            [.. c.Fake.BattleCharas.ReadOwnedPets(LocalId(c, guest))!];
        void WaitSeconds(double seconds)
        {
            var until = clock.Now + seconds;
            Until(() => clock.Now >= until, "advance seated player timers", (int)(seconds * 20) + 10);
        }
        void CheckEntrance()
        {
            foreach (var client in clients)
            foreach (var remote in clients.Where(c => c != client))
            {
                var id = LocalId(client, remote).ToString("X8");
                var first = client.Fake.Timeline.Rows.First(r => r["kind"] == "spawn_doppel" && r["actor"] == id);
                var point = client.Game.Zone!.DutyInitData.EntranceBarrier.Position;
                Assert.That(new[] { first["x"], first["y"], first["z"] },
                    Is.EqualTo(new[] { SimTimeline.F(point.X), SimTimeline.F(point.Y), SimTimeline.F(point.Z) }),
                    $"{client.Name} must initially spawn {remote.Name} at the entrance before receiving a pose");
            }
        }
        int Shown(TestClient client, uint action, string kind) =>
            client.Fake.Timeline.Rows.Count(row => row["kind"] == kind && row["id"] == action.ToString() &&
                row["actor"] == LocalId(client, guest).ToString("X8"));
        void StartSpell(PlayerAction action) => guest.Do(() =>
        {
            guest.Multiplayer.PeerCombatRuntime!.ObserveAccepted(action);
            guest.Fake.UserActions.Act(action);
        });
        void EndSpell(PlayerAction action, bool interrupted = false) => guest.Do(() =>
        {
            var owner = guest.Multiplayer.PeerCombatRuntime!;
            var end = action with { Step = interrupted ? PlayerActionStep.Interrupted : PlayerActionStep.Resolved, CastSeconds = 0 };
            if (interrupted) owner.ObserveInterrupted(end);
            guest.Fake.UserActions.Act(end);
            if (!interrupted)
            {
                var response = owner.Prepare(end);
                Assert.That(response?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned), $"release {action.ActionId}");
                Assert.That(response!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            }
        });
        RoomShieldLayer? Adlo(TestClient client, TestClient target)
        {
            RoomShieldLayer? shield = null;
            client.Do(() =>
            {
                var transport = client.Game.World.PrepareEnemyDamageAbsorption?.Target as OwnedWorldCombatTransport;
                shield = transport?.RoomShields().SingleOrDefault(l => l.Status == 297 && l.Source == guest.Seat && l.Target == target.Seat);
            });
            return shield;
        }
        void CheckShield(TestClient target, RoomShieldLayer layer)
        {
            foreach (var client in clients)
            {
                var seen = Adlo(client, target);
                Assert.That(seen?.Barrier, Is.EqualTo(layer.Barrier), client.Name);
                Assert.That(seen?.RemainingHp, Is.EqualTo(layer.RemainingHp), client.Name);
                client.Do(() =>
                {
                    var recipient = client.Game.World.Party.Get(target.Seat)!;
                    var caster = client.Game.World.Party.Get(guest.Seat)!;
                    Assert.That(recipient.FindStatus(297, caster.GameObjectId), Is.Not.Null, client.Name);
                    Assert.That(recipient.ConfirmedShieldHp, Is.GreaterThanOrEqualTo(layer.RemainingHp), client.Name);
                    Assert.That(client.Fake.BattleCharas.Find(recipient.EntityId)!.ShieldPercent,
                        Is.EqualTo(SimCharacter.ExactShieldDisplayPercent(recipient.ConfirmedShieldHp, recipient.MaxHealth)), client.Name);
                });
            }
        }
        RoomShieldLayer CheckPreparation()
        {
            var viewers = new[] { host, observer };
            var physick = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 190, TargetId(guest, host), 1.5f, 46);
            StartSpell(physick);
            Until(() => viewers.All(c => Shown(c, 190, "cast") == 1), "guest's Physick bar before countdown", 25);
            EndSpell(physick, interrupted: true);
            Until(() => viewers.All(c => !c.Fake.BattleCharas.Find(LocalId(c, guest))!.IsCasting), "interrupted guest bar", 20);
            Assert.That(viewers.All(c => Shown(c, 190, "ability") == 0), Is.True);
            WaitSeconds(3);
            physick = physick with { SourceSequence = 47 };
            var initial = host.Fake.BattleCharas.Player.Health;
            host.Do(() =>
            {
                // Leave room for a real Physick after the fairy's automatic Embrace.
                host.Fake.BattleCharas.Player.Health -= level == 90 ? 9000u : 14000u;
                host.Game.Player!.StatusListChanged();
            });
            // SimPlayer.Proxy resolves against whichever test client is active.
            // Read each client's native copy, including the host's own player.
            Until(() => clients.All(c => Vitals(c, host) is var v && v.Hp > 0 && v.Hp < v.Max),
                "all three clients see the host's missing health", 40);
            var hurt = host.Fake.BattleCharas.Player.Health;
            StartSpell(physick);
            WaitSeconds(1.6);
            EndSpell(physick);
            Until(() => viewers.All(c => Shown(c, 190, "ability") == 1), "one confirmed Physick on both viewers");
            Until(() => host.Fake.BattleCharas.Player.Health > hurt, "confirmed healing reaches the host", 60);
            Assert.That(host.Fake.BattleCharas.Player.Health, Is.LessThanOrEqualTo(initial));
            Until(() => clients.All(c => Vitals(c, host) is var v && v.Hp == v.Max),
                "the room sees the host recover from the same Physick", 60);
            Assert.That(host.StreamTaken.Select(row => row.Message).OfType<PeerCombatResultMessage>()
                .Where(m => m.ActionId == 190).SelectMany(m => m.Results).Single().Healing, Is.True);
            WaitSeconds(2);
            var recitation = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 16542, TargetId(guest, guest), 0, 48);
            guest.Do(() => guest.Multiplayer.PeerCombatRuntime!.ObserveAccepted(recitation));
            EndSpell(recitation);
            bool HasBuff(TestClient c)
            {
                var hasBuff = false;
                c.Do(() =>
                {
                    var member = c.Game.World.Party.Get(guest.Seat)!;
                    hasBuff = member.FindStatus(1896, member.GameObjectId) != null;
                });
                return hasBuff;
            }
            Until(() => clients.All(HasBuff) && viewers.All(c => Shown(c, 16542, "ability") == 1), "seated Recitation", 40);
            WaitSeconds(1);
            var adlo = physick with { ActionId = 185, SourceSequence = 49 };
            StartSpell(adlo);
            WaitSeconds(2.1);
            EndSpell(adlo);
            Until(() => clients.All(c => Adlo(c, host) != null), "Adloquium on the host before countdown", 100);
            var layer = Adlo(guest, host)!;
            Assert.That(layer.RemainingHp, Is.Positive);
            CheckShield(host, layer);
            Until(() => clients.All(c => !HasBuff(c)), "Adloquium consumed Recitation on all three clients", 32);
            Assert.That(viewers.All(c => Shown(c, 185, "ability") == 1), Is.True);
            Assert.That(host.StreamTaken.Count(row => row.Message is ActedMessage
                { ActionId: 185, Step: PlayerActionStep.Resolved, Preparation: not null }), Is.EqualTo(1));
            var release = host.StreamTaken.Select(row => row.Message).OfType<ActedMessage>()
                .Single(m => m is { ActionId: 185, Step: PlayerActionStep.Resolved });
            var receive = typeof(MultiplayerManager).GetMethod("OnPeerActed", BindingFlags.Instance | BindingFlags.NonPublic)!;
            host.Do(() =>
            {
                var next = release.Preparation! with { Revision = release.Preparation!.Revision + 100 };
                receive.Invoke(h, [release]);
                receive.Invoke(h, [release with { Preparation = next, Pull = Guid.NewGuid() }]);
                receive.Invoke(h, [release with { Preparation = next with { SourceLife = next.SourceLife + 1 } }]);
                receive.Invoke(h, [release with { Preparation = next with { TargetLife = next.TargetLife + 1 } }]);
                receive.Invoke(h, [release with { Preparation = next, ActionId = 163 }]);
            });
            WaitSeconds(1);
            Assert.That(viewers.All(c => Shown(c, 185, "ability") == 1 && Shown(c, 163, "ability") == 0), Is.True);
            var deploy = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 3585, TargetId(guest, host), 0, 50);
            guest.Do(() => guest.Multiplayer.PeerCombatRuntime!.ObserveAccepted(deploy));
            EndSpell(deploy);
            Until(() => clients.All(c => Adlo(c, guest)?.Barrier == layer.Barrier) &&
                viewers.All(c => Shown(c, 3585, "ability") == 1), "Deploy the host's Galvanize to the nearby scholar", 60);
            CheckShield(guest, layer);
            Assert.That(Adlo(guest, guest)!.ExpiresAt, Is.LessThan(layer.ExpiresAt - .5),
                "Deployment cannot restore the time already spent at the entrance.");
            var clockBeforeRefresh = host.Game.World.Events.CombatElapsed;
            WaitSeconds(10);
            Assert.That(host.Game.World.Events.CombatElapsed - clockBeforeRefresh, Is.InRange(9.99, 10.06));
            Assert.That(host.Game.World.Events.Elapsed, Is.Zero);
            var previous = observer.StreamTaken.Select(row => row.Message).OfType<RoomShieldStateMessage>().Last().Revision;
            host.Do(() => typeof(MultiplayerManager).GetMethod("RefreshLanState", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(h, null));
            Until(() => observer.StreamTaken.Any(row => row.Message is RoomShieldStateMessage m && m.Revision > previous),
                "rejoin balance for an existing shield");
            var repeated = observer.StreamTaken.Select(row => row.Message).OfType<RoomShieldStateMessage>().Last()
                .Layers.Single(l => l.Barrier == layer.Barrier && l.Status == 297 && l.Target == host.Seat);
            Assert.That(repeated.ExpiresAt, Is.LessThan(layer.ExpiresAt - 9), "a rejoin cannot restart a thirty-second timer");
            CheckShield(host, layer);
            WaitSeconds(20.5);
            Until(() => clients.All(c => Adlo(c, host) == null && Adlo(c, guest) == null),
                "both the original and deployed grants expire while the encounter clock is still at zero", 30);
            foreach (var c in clients)
                Assert.That(c.Fake.BattleCharas.Find(LocalId(c, host))!.ShieldPercent, Is.Zero, c.Name);
            adlo = adlo with { SourceSequence = 51 };
            StartSpell(adlo);
            WaitSeconds(2.1);
            EndSpell(adlo);
            Until(() => clients.All(c => Adlo(c, host) != null), "a new grant after expiry", 100);
            var refreshed = Adlo(guest, host)!;
            Assert.That(refreshed.Barrier, Is.Not.EqualTo(layer.Barrier));
            CheckShield(host, refreshed);
            WaitSeconds(1);
            var self = adlo with { TargetId = TargetId(guest, guest), SourceSequence = 52 };
            StartSpell(self);
            WaitSeconds(2.1);
            EndSpell(self);
            Until(() => clients.All(c => Adlo(c, guest) != null), "guest shield on their own seat", 100);
            CheckShield(guest, Adlo(guest, guest)!);
            Assert.That(viewers.All(c => Shown(c, 185, "ability") == 3), Is.True);
            Assert.That(clients.All(c => c.Game.ActiveScenario == null && c.Game.Events.Elapsed == 0), Is.True);
            return refreshed;
        }
        void CheckEmotes()
        {
            var ninja = host.Fake.BattleCharas;
            var scholar = guest.Fake.BattleCharas;
            var watcher = observer.Fake.BattleCharas;
            ninja.Emotes = new(new(0, 0, 0, 5), TargetId(host, guest), 0);
            scholar.Emotes = new(new(0, 0, 69, 7), TargetId(guest, host), 0);
            Until(() => ninja.ShownEmotes.Count == 1 && scholar.ShownEmotes.Count == 1 && watcher.ShownEmotes.Count == 2,
                "host bow and guest clap with expression");
            foreach (var c in clients)
            {
                var played = c.Fake.BattleCharas.ShownEmotes;
                Assert.That(played.Any(e => e.Actor == LocalId(c, c)), Is.False);
                if (c != guest) Assert.That(played.Single(e => e.Actor == LocalId(c, guest)),
                    Is.EqualTo((LocalId(c, guest), default(RoomEmotes), new RoomEmotes(0, 0, 69, 7), TargetId(c, host))));
                if (c != host) Assert.That(played.Single(e => e.Actor == LocalId(c, host)).Target, Is.EqualTo(TargetId(c, guest)));
            }
            ninja.Emotes = ninja.Emotes with { GestureTime = 1.25f };
            scholar.Emotes = new(new(101, 0, 69, 0), 0, -1);
            Until(() => ninja.ShownEmotes.Last().State.Loop == 101 && watcher.ShownEmotes.Last().State.Loop == 101,
                "persistent dance");
            var held = clock.Now + 4.25;
            Until(() => clock.Now >= held, "held emotes refresh");
            Assert.That(ninja.ShownEmotes, Has.Count.EqualTo(2));
            Assert.That(scholar.ShownEmotes, Has.Count.EqualTo(1));
            Assert.That(watcher.ShownEmotes, Has.Count.EqualTo(3));
            ninja.Emotes = ninja.Emotes with { GestureTime = 0 };
            Until(() => scholar.ShownEmotes.Count == 2 && watcher.ShownEmotes.Count == 4, "intentional repeat of the same bow");
            ninja.Emotes = default;
            var receive = typeof(MultiplayerManager).GetMethod("ReceiveRoomEmotes", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var change = new EmoteFrame(guest.Game.Player!.LifeRevision, 1, new(0, 0, 0, 5));
            host.Do(() =>
            {
                void Deliver(Guid pull, EmoteFrame frame) => receive.Invoke(h, [pull, guest.Seat, frame]);
                Deliver(h.Session.PullId, change);
                var invalid = change with { Revision = 999 };
                Deliver(Guid.NewGuid(), invalid);
                Deliver(h.Session.PullId, invalid with { Life = invalid.Life + 1 });
                Deliver(h.Session.PullId, invalid with { Emotes = new(0, 0, 0, ushort.MaxValue) });
                Deliver(h.Session.PullId, invalid with { Target = host.Seat, TargetLife = host.Game.Player!.LifeRevision + 1 });
            });
            var missing = observer.Game.World.Party.Get(guest.Seat)!;
            observer.Do(() => watcher.Free(missing.Proxy!.Slot));
            Until(() => watcher.ShownEmotes.Count == 5 && watcher.ShownEmotes.Last().State == new RoomEmotes(101, 0, 69, 0),
                "only the held rows return with the repaired doppel");
            Assert.That(ninja.ShownEmotes, Has.Count.EqualTo(2), "stale or invalid gestures cannot replace a valid loop");
            scholar.Emotes = new(new(52, 97, 0, 0), 0, -1);
            Until(() => ninja.ShownEmotes.Last().State.Pose == 97 && watcher.ShownEmotes.Last().State.Pose == 97, "seated pose");
            scholar.Emotes = default;
            Until(() => ninja.ShownEmotes.Last().State == default && watcher.ShownEmotes.Last().State == default, "stand up");
            Assert.That(ninja.ShownEmotes.Last().Previous, Is.EqualTo(new RoomEmotes(52, 97, 0, 0)));
            watcher.BlockEmotes = true;
            scholar.Emotes = new(new(0, 0, 0, 7), 0, .1f);
            var after = watcher.ShownEmotes.Count;
            Until(() => ninja.ShownEmotes.Last().State.Gesture == 7, "clap during observer load");
            scholar.Emotes = default;
            held = clock.Now + 1.25;
            Until(() => clock.Now >= held, "gesture expiry");
            watcher.BlockEmotes = false;
            held = clock.Now + .25;
            Until(() => clock.Now >= held, "no stale cue after loading");
            Assert.That(watcher.ShownEmotes, Has.Count.EqualTo(after));
            ninja.Emotes = new(new(0, 0, 69, 5, WeaponDrawn: true), 0, 0);
            Until(() => scholar.ShownEmotes.Last().State.WeaponDrawn && watcher.ShownEmotes.Last().State.WeaponDrawn,
                "draw with simultaneous gesture and facial expression");
            var observed = watcher.ShownEmotes.Count;
            watcher.ActiveEmotes.Clear();
            Until(() => watcher.ShownEmotes.Count > observed, "repair interrupted stance and face on a healthy model");
            Assert.That(watcher.ShownEmotes.Last().State, Is.EqualTo(new RoomEmotes(0, 0, 69, 0, WeaponDrawn: true)));
            Assert.That(scholar.ShownEmotes.Last().State.Gesture, Is.EqualTo(5), "healthy model does not repeat the held state");
            ninja.Emotes = default;
            Until(() => scholar.ShownEmotes.Last().State == default && watcher.ShownEmotes.Last().State == default,
                "sheathe and clear the expression");
        }
        try
        {
            foreach (var c in clients)
            {
                var player = c.Fake.BattleCharas.Player;
                player.Level = (byte)level;
                player.ClassJob = (byte)(c == guest ? 28 : c == host ? 30 : 19);
                player.Mana = player.MaxMana = 10000;
                c.Game.GodMode = true;
                c.Multiplayer.PrepareCombatJob = (job, ready) =>
                {
                    player.ClassJob = job;
                    if (job != 0 && level == 90)
                    {
                        var slots = new LobbyPartyProvider(c.Multiplayer, c != host).Roster(job);
                        var jobs = LobbyPartyProvider.Jobs(slots, job);
                        Assert.That(NpcCombatPresets.TryGet(job, out var preset), Is.True);
                        var attributes = CombatConfiguredPartyAttributes.ComposeNpc(preset!, jobs);
                        player.MaxHealth = player.Health = CombatConfiguredPartyAttributes.FedPartyMaxHealth(preset!, attributes);
                    }
                    ready(null);
                };
                if (c == host && level == 90)
                {
                    // This host has a fake job override and no native player model. Supply its
                    // readiness so the real preparation clock ages the room's shield ledger.
                    c.Game.PreparingPlayer += _ =>
                    {
                        if (c.Game.Opening is { } opening) opening.PlayerModelReady = true;
                    };
                }
                c.Do(() => _ = new ClientCombatRuntime(c.Game));
            }
            CreateLocalRoom(host);
            Until(() => h.FullInvite != null, "listen", 1500);
            host.Do(() => h.ClaimRole(host.Seat));
            foreach (var c in clients.Skip(1)) JoinWithKey(c, h.FullInvite);
            Until(() => clients.Skip(1).All(c => c.Multiplayer.EverHeardFromHost), "join");
            foreach (var c in clients.Skip(1)) c.Do(() => c.Multiplayer.ClaimRole(c.Seat));
            Until(() => clients.All(c => c.Multiplayer.MyClaimedRole == c.Seat), "seats");
            foreach (var peer in clients.Skip(1)) peer.RequestProtection();
            Until(() => clients.Skip(1).All(peer => peer.ProtectionConfirmedBy(host)), "guest protection");
            host.Do(() => h.SelectRoomScenario(dutyId));
            Until(() => clients.All(c => c.Multiplayer.Session.ScenarioIndex == duty.WireId &&
                c.Multiplayer.OwnAiConfirmed), "select");
            host.Do(() => h.StartScenario(new(h.RoomChoice(duty), 0, 0, 224, null)));
            Until(() => host.Game.Opening?.Ready == true && clients.All(c => c.Game.Opening != null), "enter");
            CheckEntrance();
            if (level == 90)
            {
                uint[] jobs = [];
                host.Do(() => jobs = host.Game.World.Party.AllMembers().Select(member => (uint)member.Proxy!.ClassJob).ToArray());
                foreach (var c in clients)
                    c.Do(() =>
                    {
                        Assert.That(c.Game.World.Party.AllMembers().Select(member => (uint)member.Proxy!.ClassJob), Is.EqualTo(jobs));
                        foreach (var member in c.Game.World.Party.AllMembers())
                        {
                            Assert.That(NpcCombatPresets.TryGet(member.Proxy!.ClassJob, out var preset), Is.True);
                            var expected = CombatConfiguredPartyAttributes.FedPartyMaxHealth(preset!,
                                CombatConfiguredPartyAttributes.ComposeNpc(preset!, jobs));
                            Assert.That(member.MaxHealth, Is.EqualTo(expected), "All room copies start with the same i605 maximum.");
                        }
                    });
            }
            foreach (var owner in clients)
                foreach (var viewer in clients)
                    Assert.That(Vitals(viewer, owner), Is.EqualTo(Vitals(owner, owner)),
                        $"{viewer.Name} and {owner.Name} agree on current and maximum health at entry.");
            var bots = Enum.GetValues<PartyRole>().Except(clients.Select(c => c.Seat)).ToArray();
            Until(() => clients.Skip(1).All(c => bots.All(role => Vector3.Distance(
                c.Game.World.Party.Get(role)!.Proxy!.Position, host.Game.World.Party.Get(role)!.Proxy!.Position) < .05f)),
                "only unclaimed bots copy the host's entrance ring");
            var point = new Vector3(3, 0, 15);
            host.Do(() => host.Game.Player!.SetPosition(point));
            Until(() => clients.Skip(1).All(c => Vector3.Distance(point, c.Game.World.Coordinates.ToLocal(
                c.Game.World.Party.Get(host.Seat)!.Proxy!.Position)) < .05f), "native host position before countdown");
            var stuck = guest.Game.World.Party.Get(host.Seat)!;
            var oldPoint = guest.Game.World.Coordinates.ToGlobal(point - Vector3.UnitX * 8);
            guest.Fake.BattleCharas.Find(stuck.EntityId)!.Teleport(oldPoint, 1.5f);
            Assert.That(stuck.Position, Is.EqualTo(point));
            Until(() => Vector3.Distance(point, guest.Game.World.Coordinates.ToLocal(stuck.Proxy!.Position)) < .05f,
                "a stopped native catches up even with no new owner movement", 100);
            var scholarPosition = point + Vector3.UnitX;
            guest.Do(() => guest.Game.Player!.SetPosition(scholarPosition));
            Until(() => new[] { host, observer }.All(c => Vector3.Distance(scholarPosition, c.Game.World.Coordinates.ToLocal(
                c.Game.World.Party.Get(guest.Seat)!.Proxy!.Position)) < .05f), "scholar beside the host on every client");
            if (level == 90)
            {
                CheckEmotes();
                observer.Do(() => Assert.That(observer.Multiplayer.SetDebugBotControlled(true), Is.True));
                Until(() => observer.Multiplayer.OwnAiConfirmed && h.Session.DebugBots.Contains(observer.PeerId), "delegate observer");
                var delegated = point - Vector3.UnitX;
                observer.Do(() => observer.Game.Player!.SetPosition(delegated));
                Until(() => clients.Take(2).All(c => Vector3.Distance(delegated, c.Game.World.Coordinates.ToLocal(
                    c.Game.World.Party.Get(observer.Seat)!.Proxy!.Position)) < .05f), "delegated player walks before the pull");
            }
            var cast = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 17215,
                TargetId(guest, guest), 1.5f, 45);
            guest.Do(() => guest.Multiplayer.PeerCombatRuntime!.ObserveAccepted(cast));
            var due = clock.Now + 2;
            Until(() => clock.Now >= due, "cast");
            guest.Do(() => Assert.That(guest.Multiplayer.PeerCombatRuntime!.Prepare(
                cast with { Step = PlayerActionStep.Resolved, CastSeconds = 0 })?.Commit(),
                Is.EqualTo(PlayerActionResponseDisposition.Owned)));
            Until(() => clients.All(c => Pets(c).Length == 1), "exactly one fairy on each client before countdown", 180);
            var original = clients.Select(c => Pets(c).Single().EntityId).ToArray();
            var first = host.StreamTaken.Select(t => t.Message).OfType<PeerStatusResultMessage>()
                .First(m => m.Views?.Summon?.PetRow == 6);
            Assert.That(first.Changes, Is.Empty);
            Assert.That(first.ShieldChanges, Is.Null);
            Assert.That(first.Views!.PetAction, Is.Zero);
            var invalid = first.Views with { Revision = first.Views.Revision + 20, Summon = null };
            var receive = typeof(MultiplayerManager).GetMethod("ReceivePeerStatuses", BindingFlags.NonPublic | BindingFlags.Instance)!;
            host.Do(() =>
            {
                receive.Invoke(h, [first with { Pull = Guid.NewGuid(), Views = invalid }]);
                receive.Invoke(h, [first with { Views = invalid with { Life = invalid.Life + 1 } }]);
                receive.Invoke(h, [first with { Views = invalid, ShieldRevision = 1 }]);
                receive.Invoke(h, [first with { Views = invalid with { PetAction = 802 } }]);
            });
            due = clock.Now + 4.5;
            Until(() => clock.Now >= due, "two more scene checkpoints");
            Assert.That(clients.Select(c => Pets(c).Single().EntityId), Is.EqualTo(original));
            Assert.That(clients.All(c => c.Game.ActiveScenario == null), Is.True);
            if (level == 90)
            {
                var oldOwner = LocalId(observer, guest);
                observer.Do(() =>
                {
                    observer.Fake.BattleCharas.SlotOffset = 65;
                    observer.Fake.BattleCharas.Free(observer.Game.World.Party.Get(guest.Seat)!.Proxy!.Slot);
                });
                Until(() => LocalId(observer, guest) != 0 && LocalId(observer, guest) != oldOwner &&
                    Pets(observer).Length == 1, "the observer's fairy follows the scholar to a replacement native slot", 180);
                Assert.That(observer.Fake.BattleCharas.ReadOwnedPets(oldOwner), Is.Empty);
                Assert.That(Pets(host).Single().EntityId, Is.EqualTo(original[0]));
                Assert.That(Pets(guest).Single().EntityId, Is.EqualTo(original[1]));
                var lost = host.Game.World.Children.OfType<SimEnemy>().Single(e => e.EntityId == original[0]);
                host.Fake.BattleCharas.SlotOffset = 50;
                host.Fake.BattleCharas.Free(lost.Proxy!.Slot);
                host.Fake.BattleCharas.FailNextPacketSpawns = 1;
                Until(() => Pets(host).Length == 1 && Pets(observer).Length == 1 &&
                    Pets(host).Single().EntityId != original[0], "repair the missing host pet under a new native identity");
                var checkpoint = clock.Now + 2.5;
                Until(() => clock.Now >= checkpoint, "no ghost on the next scene");
                Assert.That(clients.Select(c => Pets(c).Length), Is.EqualTo(new[] { 1, 1, 1 }));
                Assert.That(Pets(guest).Single().EntityId, Is.EqualTo(original[1]), "the owner's actual pet survives the repair");
                original = clients.Select(c => Pets(c).Single().EntityId).ToArray();
            }
            var prepared = CheckPreparation();
            host.Do(() => Assert.That(h.BeginCountdown(5), Is.True));
            Until(() => host.Game.ActiveScenario != null, "host adopted the opening");
            Assert.That(Vector3.Distance(host.Game.World.Party.Get(guest.Seat)!.Position, scholarPosition), Is.LessThan(.05f),
                "Adopting a switchable player must not put them back on the spawn ring.");
            Until(() => clients.All(c => c.Game.ActiveScenario != null && c.Game.Events.Elapsed > 2), "start");
            CheckShield(host, prepared);
            Assert.That(clients.Select(c => Pets(c).Single().EntityId), Is.EqualTo(original));
            host.Do(() => Assert.That(h.ReturnToRoomOpening(), Is.True));
            Until(() => host.Game.Opening?.Ready == true && clients.All(c => c.Game.Opening != null), "return");
            Assert.That(clients.All(c => Pets(c).Length == 0), Is.True, "The previous pull must not leak a companion.");
            Assert.That(clients.All(c => Adlo(c, host) == null), Is.True, "A new pull has no previous grants.");
        }
        finally
        {
            foreach (var c in clients.Reverse())
                c.Do(() => { c.Multiplayer.PeerCombatRuntime?.Dispose(); c.Multiplayer.Dispose(); c.Game.Dispose(); });
        }
    }

    [TestCase("leave")]
    [TestCase("kick")]
    [TestCase("crash")]
    public void LobbyReleasesASlotWithoutResurrectingADepartedGuest(string reason)
    {
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(311, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 311, clock, true, 0, (0, 0), true, true);
        var guest = new TestClient("Guest", PartyRole.OffTank, 311, clock, false, 0, (0, 0), true, true);
        var h = host.Multiplayer;
        var p = guest.Multiplayer;
        var crashed = false;
        void Until(Func<bool> done)
        {
            for (var frame = 0; frame < 1200 && !done(); frame++)
            {
                clock.AdvanceTo(clock.Now + .025);
                host.Frame(.025f);
                if (!crashed) guest.Frame(.025f);
                Thread.Sleep(2);
            }
            Assert.That(done(), Is.True, $"{reason} {h.ConnectionError} {p.ConnectionError} {p.SessionEndReason}");
        }
        try
        {
            CreateLocalRoom(host);
            Until(() => h.FullInvite != null);
            JoinWithKey(guest, h.FullInvite);
            Until(() => p.EverHeardFromHost);
            guest.Do(() => p.ClaimRole(guest.Seat));
            Until(() => p.MyClaimedRole == guest.Seat);
            var id = guest.PeerId;
            var left = clock.Now;
            if (reason == "crash")
            {
                crashed = true;
                Listener(p).Dispose();
                Until(() => clock.Now > left + 4);
                Assert.That(h.Session.RoleOf(id), Is.EqualTo(guest.Seat));
            }
            else if (reason == "kick") host.Do(() => h.KickPeer(id));
            else guest.Do(p.LeaveSession);
            Until(() => !h.Session.Names.ContainsKey(id) && (crashed || !p.InSession));
            if (!crashed) Assert.That(clock.Now - left, Is.LessThan(3));
            if (reason == "kick") Assert.That(p.SessionEndReason, Does.Contain("移出房间"));
            Until(() => clock.Now > left + 11);
            Assert.That(h.IsConnected, Is.True);
            Assert.That(h.Session.RoleOf(id), Is.Null);
            Assert.That(h.Session.Names, Has.Count.EqualTo(1));
        }
        finally
        {
            guest.Do(() => { p.Dispose(); guest.Game.Dispose(); });
            host.Do(() => { h.Dispose(); host.Game.Dispose(); });
        }
    }

    [Test, NonParallelizable]
    public void EightSeatsKeepTheSameSevenGuestJobsAndBossWhenThreeDropTogether()
    {
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(937, _ => TestRelay.Perfect);
        var duty = ProjectRoomDuty.All.Single(d => d.Id == "fru.full");
        byte[] jobs = [19, 21, 24, 40, 22, 39, 31, 42];
        var clients = Enumerable.Range(0, 8).Select(i => new TestClient($"Seat{i}", (PartyRole)i, 937,
            clock, i == 0, 7 * i, (0, i % 4), manualPulls: true, useRoomSockets: true)).ToArray();
        var host = clients[0];
        var h = host.Multiplayer;
        var guests = clients.Skip(1).ToArray();
        var interrupted = guests.Where((_, i) => i % 3 == 0).ToArray();
        void Until(Func<bool> done, string stage, int frames = 500)
        {
            for (var i = 0; i < frames; ++i)
            {
                if (done()) return;
                clock.AdvanceTo(clock.Now + .05);
                foreach (var c in clients)
                {
                    c.Frame(.05f);
                    LoadOpeningModels(c);
                    c.Do(() => c.Multiplayer.PeerCombatRuntime!.Tick());
                }
                Thread.Sleep(2);
            }
            Assert.Fail($"{stage} {h.StartCheckFailureReason}\n" + string.Join("\n", clients.Select(c =>
                $"{c.Name} {c.Multiplayer.ConnectionError} {c.Multiplayer.SessionEndReason} {c.Multiplayer.LanSyncDetail} " +
                string.Join(" / ", c.Log.Lines.TakeLast(3)))));
        }
        static SimEnemy[] Bosses(TestClient c) => c.Game.World.Children.OfType<SimEnemy>()
            .Where(e => e.IsActive && e.SpawnConfig.IsHostile && e.Targetable && e.IsAlive()).ToArray();
        try
        {
            foreach (var c in clients)
            {
                // Multiple instances launched with the very same on-disk configuration.
                c.Config.PeerSecret = new string('F', 64);
                var player = c.Fake.BattleCharas.Player;
                player.ClassJob = jobs[(int)c.Seat];
                player.Level = 100;
                player.Mana = player.MaxMana = 10000;
                c.Game.GodMode = true;
                c.Multiplayer.PrepareCombatJob = (job, ready) => { player.ClassJob = job; ready(null); };
                c.Do(() => _ = new ClientCombatRuntime(c.Game));
            }
            CreateLocalRoom(host);
            Until(() => h.FullInvite != null, "listen", 1500);
            host.Do(() => h.ClaimRole(host.Seat));
            foreach (var c in guests) JoinWithKey(c, h.FullInvite);
            Until(() => guests.All(c => c.Multiplayer.EverHeardFromHost), "join");
            Assert.That(guests.Select(c => c.Multiplayer.MyPeerId).Distinct().Count(), Is.EqualTo(7));
            foreach (var c in guests) c.Do(() => c.Multiplayer.ClaimRole(c.Seat));
            Until(() => guests.All(c => c.Multiplayer.MyClaimedRole == c.Seat), "roles");
            foreach (var peer in guests) peer.RequestProtection();
            Until(() => guests.All(peer => peer.ProtectionConfirmedBy(host)), "guest protection");
            host.Do(() => h.SelectRoomScenario(duty.Id));
            Until(() => guests.All(c => c.Multiplayer.Session.ScenarioIndex == duty.WireId && c.Multiplayer.OwnAiConfirmed), "ready");
            host.Do(() => h.StartScenario(new(h.RoomChoice(duty), 0, 0, 937, null)));
            Until(() => host.Game.Opening?.Ready == true && guests.All(c => c.Game.Opening != null), "enter");
            var pull = h.Session.PullId;
            host.Do(() => Assert.That(h.BeginCountdown(5), Is.True));
            Until(() => guests.All(c => c.Game.ActiveScenario != null && c.Game.Events.Elapsed >= 2 &&
                c.Multiplayer.PeerOwnsLocalCombat && h.OwnerCombat(c.PeerId)), "start");
            var models = guests.Select(c => c.Game.PartyCombat!.ExistingPlayerModel(c.Game.Player!)).ToArray();
            Assert.That(models, Has.None.Null);
            Assert.That(models.Distinct().Count(), Is.EqualTo(7));
            host.Do(() =>
            {
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var latency = (Dictionary<Guid, float>)typeof(MultiplayerManager).GetField("peerLatencyMs", flags)!.GetValue(h)!;
                var id = interrupted[0].PeerId;
                var saved = latency.GetValueOrDefault(id);
                latency[id] = 1800;
                typeof(MultiplayerManager).GetMethod("RefreshRoomBatchInterval", flags)!.Invoke(h, null);
                Assert.That(typeof(MultiplayerManager).GetField("roomBatchMs", flags)!.GetValue(h), Is.EqualTo(0),
                    "One slow socket must not throttle the six other guests.");
                latency[id] = saved;
            });
            var bosses = guests.Select(Bosses).ToArray();
            Assert.That(Bosses(host), Is.Not.Empty);
            var before = interrupted.ToDictionary(c => c, c => c.StreamTaken.Count);
            var listener = Listener(h);
            Task.WhenAll(interrupted.Select(c => listener.ModerateAsync("kick", c.PeerId))).GetAwaiter().GetResult();
            Until(() => interrupted.All(c => c.Multiplayer.IsReconnecting), "drop");
            Until(() => interrupted.All(c => c.Multiplayer.IsConnected && !c.Multiplayer.IsReconnecting &&
                c.StreamTaken.Skip(before[c]).Any(t => t.Message is GamePacketsMessage batch &&
                    batch.Packets.Any(p => p is RoomScenePacket))), "resume");
            Until(() => guests.All(c => c.Game.Events.Elapsed >= 8), "advance");
            for (var i = 0; i < guests.Length; ++i)
            {
                var c = guests[i];
                Assert.That(c.Multiplayer.Session.PullId, Is.EqualTo(pull));
                Assert.That(c.Multiplayer.Session.ClaimedBy.Count, Is.EqualTo(8));
                Assert.That(c.Multiplayer.PeerOwnsLocalCombat && h.OwnerCombat(c.PeerId), Is.True);
                Assert.That(c.Game.PartyCombat!.ExistingPlayerModel(c.Game.Player!), Is.SameAs(models[i]));
                Assert.That(models[i]!.Faulted, Is.False);
                Assert.That(Bosses(c), Is.EquivalentTo(bosses[i]));
                Assert.That(Bosses(c).Select(b => b.BNpcBaseId), Is.EquivalentTo(Bosses(host).Select(b => b.BNpcBaseId)));
                Assert.That(Bosses(c).All(b => c.Fake.BattleCharas.Find(b.EntityId)?.IsDrawObjectVisible == true), Is.True);
            }
        }
        finally
        {
            foreach (var c in clients.Reverse())
                c.Do(() => { c.Multiplayer.PeerCombatRuntime?.Dispose(); c.Multiplayer.Dispose(); c.Game.Dispose(); });
        }
    }
}
