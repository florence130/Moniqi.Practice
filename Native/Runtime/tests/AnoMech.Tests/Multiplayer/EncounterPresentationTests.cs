using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class EncounterPresentationTests
{
    [Test]
    public void BossFeintReplayChangesFromNpcToHostInTheSameSlot()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            const PartyRole npc = PartyRole.MeleeDpsA, host = PartyRole.MeleeDpsB;
            var roster = new PartySlot?[8];
            roster[(int)npc] = new PuppetSlot(new("Monk", 20, 0, 0, 0, 0, 0));
            roster[(int)host] = new PuppetSlot(new("Samurai", 34, 0, 0, 0, 0, 0));
            game.World.Party.Apply(roster, game.World);
            for (var i = 0; i < 8; ++i) { fake.BattleCharas.Tick(.05f); game.World.Party.Tick(.05f); }
            replay.Apply(HiddenBoss with { Visibility = SpawnVisibility.Visible, Targetable = true });
            var boss = fake.BattleCharas.Find(replay.Enemies.Values.Single().EntityId)!;
            void Apply(PartyRole source, float remaining)
            {
                replay.Apply(new StatusListPacket(Actor, [new(0, 1195, 0, remaining, PacketActor.Seat(source))],
                    boss.MaxHealth, boss.MaxHealth, 0, 0));
                replay.Tick();
                var status = boss.Statuses.Values.Single(s => s.StatusId == 1195);
                Assert.That(status.SourceEntityId, Is.EqualTo(game.World.Party.Get(source)!.EntityId));
                Assert.That(status.RemainingTime, Is.EqualTo(remaining).Within(.01f));
            }
            Apply(npc, 3);
            Apply(host, 10);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OpeningSpawnAndStartInEitherOrderKeepOneAddressableBoss(bool spawnFirst)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        var packet = HiddenBoss with { Visibility = SpawnVisibility.Visible, Targetable = true, Engaged = false };
        try
        {
            for (var pull = 0; pull < 2; pull++)
            {
                PeerNatives.StageOpening(game.World, new(packet.BNpcBaseId, packet.NameId, packet.Level, Targetable: true));
                if (!spawnFirst) game.World.ClearStagedEnemies();
                replay.Apply(packet);
                game.World.ClearStagedEnemies();
                replay.Tick();
                var boss = replay.Enemies[(int)Actor];
                Assert.That(fake.BattleCharas.Live, Is.EqualTo(1));
                Assert.That(boss.IsActive && boss.Targetable, Is.True);
                Assert.That(replay.HostActorOfObject(boss.GameObjectId.Id), Is.EqualTo(Actor));
                replay.Apply(packet with { Actor = Actor + 1 });
                Assert.That(fake.BattleCharas.Live, Is.EqualTo(2), "A separate host life can share a BNpcBase.");
                replay.Clear();
                Assert.That(fake.BattleCharas.Live, Is.Zero);
            }
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [Test]
    public void DragonsongHeavyImpactReplaysTheCentreAndAllFourOuterRings()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            replay.Apply(HiddenBoss with { Visibility = SpawnVisibility.InvisibleHelper });
            var ids = DragonsongActions.HeavyImpactRings.Prepend(DragonsongActions.HeavyImpactFirst).Select(a => a.ActionId).ToArray();
            foreach (var id in ids)
            {
                Assert.That(SimAssets.IsKnown(SimAssetKind.Action, id), Is.True, $"Action {id}");
                replay.Apply(new EffectPacket(Actor, id, id, ActionType.Action, .6f, (ushort)id, 0, 0, 0, 0, 0, 0,
                    Actor, [], 0));
            }
            replay.Tick();
            Assert.That(fake.BattleCharas.ActionEffects.Select(a => a.Effect.ActionId), Is.EqualTo(ids));
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [Test]
    public void LegacyBunshinDotsDoNotStartASecondDisplayOrQueueWork()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            foreach (var owner in new[] { PacketActor.Self, Actor })
                foreach (var stacks in new[] { 5, 4, 0 }) replay.Apply(new ShadowChargesPacket(owner, stacks));
            replay.Tick();
            Assert.That(replay.Waiting, Is.Zero);
            Assert.That(fake.GroundVfx.Instances, Is.Empty);
            Assert.That(fake.BattleCharas.ActionEffects, Is.Empty);
            Assert.That(SimAssets.AllowAction(CombatMedicineProfile.PresentationActionId, "practice medicine"), Is.True);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [Test]
    public void DragonsongGroundObjectsAreRegisteredForReplay()
    {
        foreach (var id in new[] { DragonsongConstants.EObjId.Twister, DragonsongConstants.EObjId.LiquidHeaven,
            DragonsongConstants.EObjId.WingsOfSalvation, DragonsongConstants.EObjId.MeteorVisual,
            DragonsongConstants.EObjId.AkhMorn, DragonsongConstants.EObjId.Fire, DragonsongConstants.EObjId.Ice })
            Assert.That(SimAssets.IsKnown(SimAssetKind.EObj, id), Is.True, $"EObj {id}");
        Assert.That(SimAssets.IsKnown(SimAssetKind.EObj, uint.MaxValue), Is.False);
    }

    [Test]
    public void DragonsongP3CountedTowersAreRegisteredForReplay()
    {
        var ids = DragonsongActions.DarkdragonDiveFor.Select(a => a.ActionId).ToArray();
        Assert.That(ids, Is.EqualTo(new uint[] { 26391, 26392, 26393, 26394 }));
        foreach (var id in ids)
            Assert.That(SimAssets.IsKnown(SimAssetKind.Action, id), Is.True, $"Action {id}");
    }

    private const uint Actor = 0x40001000;
    private static readonly SpawnNpcPacket HiddenBoss = new(Actor, DragonsongConstants.BNpcBaseId.DragonKingThordan,
        DragonsongConstants.BNpcNameId.DragonKingThordan, 90, false, EnemyListMode.Always,
        SpawnVisibility.HiddenUntilShown, 0, null, null, true, 0, true, 0, 0, 0, 0, 0, 0, null, null);

    private static ControlPacket Timeline(uint timeline) =>
        new(Actor, 0x197, [timeline, 0, 0, 0, 0, 0, 0, 0]) { RequiresModel = true };

    private static CastPacket BossCast => new(Actor, DragonsongConstants.ActionId.AkhMornsEdge, ActionType.Action,
        4, 1, false, 0, 0, 0, 0, Actor, 0) { RequiresModel = true };

    [Test]
    public void LateCollapseStartsAtItsCurrentRadiusAndClearsWithTheActor()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            replay.Apply(HiddenBoss with { BNpcBaseId = DragonsongConstants.BNpcBaseId.Helper, Visibility = SpawnVisibility.InvisibleHelper });
            replay.Apply(BossCast with
            {
                ActionId = DragonsongConstants.ActionId.DimensionalCollapseAoe, CastTime = 4.35f,
                X = 109, Z = 100, OmenDelay = 0, RequiresModel = false
            });
            var omen = fake.GroundVfx.Omens.Single();
            Assert.That(omen.Position, Is.EqualTo(new Vector3(109, 0, 100)));
            for (var frame = 0; frame < 30; frame++) fake.Frame(1f / 60, game.World.Tick);
            Assert.That(omen.Radii, Is.EqualTo(new float[] { 6 }));
            for (var frame = 0; frame < 30; frame++) fake.Frame(1f / 60, game.World.Tick);
            Assert.That(omen.Radii, Is.EqualTo(new float[] { 6, 7 }));
            replay.Apply(new DespawnPacket(Actor));
            Assert.That(omen.Releases, Is.EqualTo(1));
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [Test]
    public void LateOrbModelReceivesOnlyItsLatestGrowthAndNeverScalesASeat()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            replay.Apply(HiddenBoss with { BNpcBaseId = DragonsongConstants.BNpcBaseId.AzurePrice });
            var orb = fake.BattleCharas.Find(replay.Enemies.Values.Single().EntityId)!;
            var model = (IActorModelScale)replay.Enemies.Values.Single().Proxy!;
            replay.Apply(new ModelScalePacket(Actor, .5f) { RequiresModel = true });
            replay.Apply(new ModelScalePacket(Actor, 1.5f) { RequiresModel = true });
            replay.Apply(new ModelScalePacket(PacketActor.Self, 2));
            Assert.That(model.ModelScale, Is.EqualTo(1));
            orb.IsModelReady = true;
            replay.Tick();
            Assert.That(model.ModelScale, Is.EqualTo(1.5f));
            Assert.That(((IActorModelScale)natives.RealCharas.LocalPlayer).ModelScale, Is.EqualTo(1));
            Assert.That(replay.Waiting, Is.Zero);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [Test]
    public void AConfirmedMarkerIsDeliveredBeforeItsResultEvenWhenTheModelIsLate()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            replay.Apply(HiddenBoss);
            var native = fake.BattleCharas.Find(replay.Enemies.Values.Single().EntityId)!;
            replay.Apply(new EffectPacket(Actor, 23, 26416, ActionType.Action, .6f, 0, 0, 0, 0, 0, 0, 0,
                PacketActor.Self, [new(PacketActor.Self, [ActionEffectEntry.ActionMarker(26416)])], 0) { RequiresModel = true });
            Assert.That(fake.BattleCharas.ActionEffects, Is.Empty);
            replay.Apply(new EffectResultPacket(PacketActor.Self, 23, 0, 99000, 100000));
            Assert.That(fake.BattleCharas.Player.Health, Is.EqualTo(99000));
            native.IsModelReady = true;
            replay.Tick();
            Assert.That(fake.BattleCharas.ActionEffects, Has.Count.EqualTo(1));
            Assert.That(replay.Waiting, Is.Zero);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [TestCase("arrives")]
    [TestCase("despawn")]
    [TestCase("replaced")]
    [TestCase("wrong-job")]
    public void ADelayedPetWaitsForTheOriginalPartySeat(string outcome)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        const PartyRole seat = PartyRole.CasterDps;
        var roster = new PartySlot?[8];
        roster[(int)seat] = new PuppetSlot(new("Caster", outcome == "wrong-job" ? (byte)25 : (byte)27, 0, 0, 0, 0, 0));
        var rule = CombatJobModelBridge.SummonIdentities.First(r => r.PetRow == 23);
        var pet = new SpawnNpcPacket(Actor, rule.BNpcBaseId, rule.NameId, 100, false, EnemyListMode.Never,
            SpawnVisibility.Visible, rule.ModelCharaId, null, null, false, 0, false, 0, 0, 0, 0, 0, 0, null, null,
            PacketActor.Seat(seat), rule.PetRow);
        try
        {
            fake.BattleCharas.PacketSpawnFrames = (4, 4);
            game.World.Party.Apply(roster, game.World);
            fake.BattleCharas.PacketSpawnFrames = (0, 0);
            Assert.That(game.World.Party.Get(seat)!.Proxy?.Exists, Is.Not.True);
            replay.Apply(pet);
            replay.Apply(new SetPosPacket(Actor, 4, 0, 8, 0));
            Assert.That(replay.Enemies, Is.Empty);
            if (outcome == "despawn") replay.Apply(new DespawnPacket(Actor));
            if (outcome == "replaced")
            {
                roster[(int)seat] = new PuppetSlot(new("New caster", 27, 0, 0, 0, 0, 0));
                game.World.Party.Apply(roster, game.World);
            }
            for (int i = 0; i < 8; i++) { fake.BattleCharas.Tick(.05f); game.World.Party.Tick(.05f); replay.Tick(); }
            var owner = game.World.Party.Get(seat)!.Proxy!;
            Assert.That(owner.Exists, Is.True);
            if (outcome == "arrives")
            {
                var copy = replay.Enemies.Values.Single();
                Assert.That(copy.SpawnConfig.PetOwnership?.OwnerEntityId, Is.EqualTo(owner.EntityId));
                Assert.That(fake.BattleCharas.Find(copy.EntityId)!.Position, Is.EqualTo(new Vector3(4, 0, 8)));
                Assert.That(fake.BattleCharas.ReadOwnedPets(owner.EntityId), Has.Count.EqualTo(1));
            }
            else Assert.That(replay.Enemies, Is.Empty);
            Assert.That(replay.Waiting, Is.Zero);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [TestCase(.8f, 30)]
    [TestCase(1.2f, 30)]
    [TestCase(1.4f, 240)]
    public void LateModelKeepsItsEntranceAndRemainingCastWithoutHoldingCombatState(float delay, int fps)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            replay.Apply(HiddenBoss);
            var boss = replay.Enemies.Values.Single();
            var native = fake.BattleCharas.Find(boss.EntityId)!;
            replay.Apply(Timeline(ActionTimelineId.WarpEnd));
            replay.Apply(new ControlPacket(Actor, 0x24, new uint[8]) { RequiresModel = true });
            replay.Apply(BossCast);
            replay.Apply(new ControlPacket(Actor, 0x36, [1, 0, 0, 0, 0, 0, 0, 0]));
            replay.Apply(new StatusListPacket(Actor, [], 1234, native.MaxHealth, 0, 0));
            for (var i = 0; i < (int)MathF.Round(delay * fps); ++i)
            {
                game.Events.Advance(1f / fps);
                replay.Tick();
            }
            Assert.Multiple(() =>
            {
                Assert.That(boss.Targetable, Is.True);
                Assert.That(native.Health, Is.EqualTo(1234));
                Assert.That(native.IsCasting, Is.False);
                Assert.That(native.IsDrawObjectVisible, Is.False);
            });
            native.IsModelReady = true;
            replay.Tick();
            replay.Tick();
            Assert.That(native.IsDrawObjectVisible, Is.True);
            Assert.That(native.TotalCastTime, Is.EqualTo(4 - delay).Within(.002f));
            Assert.That(fake.Timeline.Rows.Count(r => r["kind"] == "ac" && r["id"] == "0x197"), Is.EqualTo(1));
            Assert.That(fake.Timeline.Rows.Count(r => r["kind"] == "cast"), Is.EqualTo(1));
            Assert.That(replay.Waiting, Is.Zero);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [TestCase(1.25f)]
    [TestCase(4.25f)]
    public void AnAlreadyVisibleBossDoesNotRestartItsBarAfterWaitingForTheTarget(float delay)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            const PartyRole seat = PartyRole.CasterDps;
            var roster = new PartySlot?[8];
            roster[(int)seat] = new PuppetSlot(new("Caster", 27, 0, 0, 0, 0, 0));
            fake.BattleCharas.PacketSpawnFrames = (4, 4);
            game.World.Party.Apply(roster, game.World);
            fake.BattleCharas.PacketSpawnFrames = (0, 0);
            replay.Apply(HiddenBoss);
            var boss = fake.BattleCharas.Find(replay.Enemies.Values.Single().EntityId)!;
            boss.IsModelReady = true;
            replay.Apply(BossCast with { Target = PacketActor.Seat(seat) });
            Assert.That(replay.Waiting, Is.EqualTo(1));
            game.Events.Advance(delay);
            for (var i = 0; i < 8; ++i) { fake.BattleCharas.Tick(.05f); game.World.Party.Tick(.05f); }
            replay.Tick();
            Assert.That(replay.Waiting, Is.Zero);
            Assert.That(boss.IsCasting, Is.EqualTo(delay < BossCast.CastTime));
            if (boss.IsCasting) Assert.That(boss.TotalCastTime, Is.EqualTo(BossCast.CastTime - delay).Within(.001f));
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [Test]
    public void UnloadedModelDoesNotDelayHitsOrReplayAnEndedCastOrAnOldOccupant()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            replay.Apply(HiddenBoss);
            var native = fake.BattleCharas.Find(replay.Enemies.Values.Single().EntityId)!;
            replay.Apply(BossCast);
            var hit = new EffectPacket(Actor, 17, BossCast.ActionId, ActionType.Action, .6f, 0, 0, 0, 0, 0, 0, 0,
                PacketActor.Self, [new(PacketActor.Self, [ActionEffectEntry.Damage(100, 5)])], 0) { RequiresModel = true };
            replay.Apply(hit);
            replay.Apply(new EffectResultPacket(PacketActor.Self, 17, 0, 99900, 100000));
            Assert.That(fake.BattleCharas.Player.Health, Is.EqualTo(99900));
            replay.Apply(hit with { Sequence = 18, ActionId = 26416, AnimationTarget = Actor,
                Targets = [new(Actor, [ActionEffectEntry.ActionMarker(26416)])] });
            Assert.That(fake.BattleCharas.ActionEffects, Has.Count.EqualTo(1));
            game.Events.Advance(1.2f);
            replay.Tick();
            Assert.That(fake.BattleCharas.ActionEffects, Has.Count.EqualTo(1));
            native.IsModelReady = true;
            replay.Tick();
            replay.Tick();
            Assert.That(native.IsCasting, Is.False);
            Assert.That(fake.BattleCharas.ActionEffects.Select(a => a.Effect.ActionId), Is.EqualTo(new[] { hit.ActionId, 26416u }));
            native.IsModelReady = false;
            replay.Apply(Timeline(ActionTimelineId.WarpEnd));
            replay.Apply(BossCast);
            replay.Apply(new DespawnPacket(Actor));
            replay.Apply(HiddenBoss);
            var replacement = fake.BattleCharas.Find(replay.Enemies.Values.Single().EntityId)!;
            replacement.IsModelReady = true;
            replay.Tick();
            Assert.That(replacement.IsDrawObjectVisible || replacement.IsCasting, Is.False);
            Assert.That(replay.Waiting, Is.Zero);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

    [Test]
    public void LateMotionFollowsTheLatestPoseAndCannotOverrideNewPlacement()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var natives = PeerNatives.Install();
        var replay = new PacketReplay(natives, game.World, PartyRole.MainTank);
        try
        {
            replay.Apply(HiddenBoss);
            var boss = replay.Enemies.Values.Single();
            var model = fake.BattleCharas.Find(boss.EntityId)!;
            var step = new MovePacket(Actor, 1, 0, 0, 0, ActorMoveFlags.None, 5) { RequiresModel = true };
            replay.Apply(step);
            replay.Apply(step with { X = 10 });
            Assert.That(game.World.Coordinates.ToGlobal(boss.Position), Is.EqualTo(new Vector3(10, 0, 0)));
            Assert.That(fake.Timeline.Rows.Any(r => r["kind"] == "move"), Is.False);
            game.Events.Advance(.4f);
            model.IsModelReady = true;
            replay.Tick();
            Assert.That(fake.Timeline.Rows.Count(r => r["kind"] == "move"), Is.EqualTo(1));
            Assert.That(model.Position.X, Is.EqualTo(2f).Within(.01f), "Resume the remaining distance at the original speed.");
            model.IsModelReady = false;
            replay.Apply(step);
            replay.Apply(new SetPosPacket(Actor, 7, 0, 0, 2));
            replay.Apply(BossCast);
            replay.Apply(new ControlPacket(Actor, 0x0F, new uint[8]));
            model.IsModelReady = true;
            replay.Tick();
            Assert.That(model.Position, Is.EqualTo(new Vector3(7, 0, 0)));
            Assert.That(model.IsCasting, Is.False);
            Assert.That(replay.Waiting, Is.Zero);
            model.IsModelReady = false;
            replay.Apply(step with { X = 8 });
            game.Events.Advance(.6f);
            model.IsModelReady = true;
            replay.Tick();
            Assert.That(model.Position, Is.EqualTo(new Vector3(8, 0, 0)));
            Assert.That(fake.Timeline.Rows.Count(r => r["kind"] == "move"), Is.EqualTo(1));

            model.IsModelReady = false;
            var placements = fake.Timeline.Rows.Count(r => r["kind"] == "set_pos");
            replay.Apply(step with { X = 8, Speed = 0, Rotation = -3 });
            game.Events.Advance(1.2f);
            replay.Tick();
            Assert.That(fake.Timeline.Rows.Count(r => r["kind"] == "move"), Is.EqualTo(1));
            model.IsModelReady = true;
            replay.Tick();
            replay.Tick();
            var moves = fake.Timeline.Rows.Where(r => r["kind"] == "move").ToArray();
            Assert.That(moves, Has.Length.EqualTo(2));
            Assert.That(moves[^1]["rot"], Is.EqualTo("-3.00"));
            Assert.That(moves[^1]["detail"], Is.EqualTo("flags=None speed=0.00"));
            Assert.That(fake.Timeline.Rows.Count(r => r["kind"] == "set_pos"), Is.EqualTo(placements));
            Assert.That(replay.Waiting, Is.Zero);
        }
        finally { replay.Clear(); natives.Uninstall(); }
    }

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
    [TestCase("p6", 60)]
    [TestCase("p7", 60)]
    public void DragonsongDeliversTheAuthoredOpening(string phase, int fps)
        => CheckDragonsongOpening(phase, fps, slowPeer: false);

    [TestCase("p3")]
    [TestCase("p45")]
    [TestCase("p6")]
    [TestCase("p7")]
    public void DragonsongKeepsItsOpeningOnALatePeer(string phase)
        => CheckDragonsongOpening(phase, 30, slowPeer: true);

    private static void CheckDragonsongOpening(string phase, int fps, bool slowPeer)
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == "dragonsong." + phase);
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        var spawns = new Dictionary<(bool Host, uint Id), double>();
        EnemySpawnConfig? hostAlly = null, peerAlly = null;
        var duration = phase switch { "p6" => 105, "p3" => 79, _ => 50 };
        for (var frame = 0; frame < duration * 30; ++frame)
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
                        if (c.IsHost || at - spawns[key] >= (slowPeer ? 1.2 : .1)) model.IsModelReady = true;
                        if (!actor.SpawnConfig.ProtectWithParty) continue;
                        if (c.IsHost) hostAlly = actor.SpawnConfig;
                        else peerAlly = actor.SpawnConfig;
                    }
                }));
        }
        inputs.Add((duration, 0, c => c.Game.Reset()));
        var link = TestRelay.Perfect with { PeerFps = fps };
        if (slowPeer) link = link with { DownloadLatency = .06, DownloadJitter = .025 };
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, false)],
            peerLink: link, roomDuty: duty, publishDuty: true, immortal: true, timeout: duration + 10,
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
        if (!slowPeer)
        {
            var gaps = ClientParity.Compare(run, peer);
            Assert.That(gaps, Is.Empty, string.Join("\n", gaps.Take(12)));
        }
        var rows = peer.Fake.Timeline.Rows;
        int Count(string kind, string id) => rows.Count(r => r["kind"] == kind && r["id"] == id);
        if (slowPeer)
        {
            // A late bar has less remaining time. Match the authored actions, not the original full duration.
            var host = run.Host.Fake.Timeline.Rows;
            foreach (var (kind, id) in host.Where(r => r["kind"] is "ability" or "cast" &&
                r["id"] is "26376" or "26416" or "27974" or "27975" or "28051" or "28052" or "28053")
                .Select(r => (r["kind"], r["id"])).Distinct())
                Assert.That(Count(kind, id), Is.EqualTo(host.Count(r => r["kind"] == kind && r["id"] == id)), $"{kind} {id}");
        }
        switch (phase)
        {
            case "combat90":
                Assert.That(rows.Any(r => r["kind"] == "voice"), Is.True);
                Assert.That(rows.Count(r => r["kind"] == "yell_balloon"), Is.GreaterThanOrEqualTo(3));
                break;
            case "p3":
                Assert.That(rows.TakeWhile(r => r["kind"] != "cast" || r["id"] is not ("26386" or "26387"))
                    .Count(r => r["kind"] == "ability" && r["id"] == "26416"), Is.EqualTo(3));
                var hostCombos = NidhoggCombos(run.Host);
                Assert.That(NidhoggCombos(peer), Is.EqualTo(hostCombos));
                var towerBars = run.Host.Fake.Timeline.Rows.Where(r => r["kind"] == "cast" &&
                    r["id"] is "26391" or "26392" or "26393" or "26394").Select(r => r["id"]).ToArray();
                Assert.That(towerBars, Has.Length.EqualTo(4));
                foreach (var id in towerBars.Distinct())
                {
                    Assert.That(Count("cast", id), Is.EqualTo(towerBars.Count(t => t == id)), $"Tower cast {id}");
                    Assert.That(Count("ability", id), Is.EqualTo(run.Host.Fake.Timeline.Rows.Count(r =>
                        r["kind"] == "ability" && r["id"] == id)), $"Tower release {id}");
                }
                break;
            case "p45":
                Assert.That(hostAlly, Is.Not.Null);
                Assert.That(peerAlly?.BNpcBaseId, Is.EqualTo(hostAlly?.BNpcBaseId));
                Assert.That(peerAlly?.NameId, Is.EqualTo(hostAlly?.NameId));
                Assert.That(peerAlly?.ModelCharaId, Is.EqualTo(hostAlly?.ModelCharaId));
                Assert.That(peerAlly?.BattalionOverride, Is.EqualTo(hostAlly?.BattalionOverride));
                Assert.That(peerAlly?.IsHostile, Is.False);
                Assert.That(peerAlly?.MaxHealth, Is.EqualTo(hostAlly?.MaxHealth));
                Assert.That(Count("eobj_spawn", "2012801"), Is.EqualTo(1));
                Assert.That(Count("ac", "0x23"), Is.GreaterThanOrEqualTo(8));
                break;
            case "p6":
                Assert.That(Count("cast", "27974"), Is.EqualTo(1));
                Assert.That(Count("ability", "27974"), Is.EqualTo(1));
                // Pool helpers use the same follow-up action for players still standing inside.
                var dragon = peer.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 27974).Source;
                var hits = peer.Fake.BattleCharas.ActionEffects.Where(e => e.Source == dragon &&
                    e.Effect.ActionId is 27974 or 27975).ToArray();
                Assert.That(hits.Select(h => h.Effect.ActionId), Is.EqualTo(new uint[] { 27974, 27975, 27975, 27975 }));
                Assert.That(hits.All(h => h.Effect.Targets?.Count > 0), Is.True);
                var pools = rows.Where(r => r["kind"] == "eobj_spawn" &&
                    r["id"] == DragonsongConstants.EObjId.AkhMorn.ToString()).Select(r => r["actor"]).ToArray();
                Assert.That(pools.Distinct().Count(), Is.EqualTo(4));
                foreach (var pool in pools)
                {
                    Assert.That(rows.Count(r => r["actor"] == pool && r["kind"] == "ac" && r["id"] == "0x199"), Is.EqualTo(1));
                    Assert.That(rows.Count(r => r["actor"] == pool && r["kind"] == "despawn"), Is.EqualTo(1));
                }
                break;
            case "p7":
                Assert.That(rows.Any(r => r["kind"] == "ac" && r["id"] == "0x197" &&
                    r["p"] == SimTimeline.Params(ActionTimelineId.WarpEnd)), Is.True);
                Assert.That(Count("cast", "28051"), Is.EqualTo(1));
                Assert.That(Count("ability", "28052"), Is.EqualTo(3));
                Assert.That(Count("ability", "28053"), Is.EqualTo(1));
                break;
        }
    }

    private static uint[] NidhoggCombos(TestClient client)
    {
        var effects = client.Fake.BattleCharas.ActionEffects;
        var boss = effects.Single(e => e.Effect.ActionId == 26376).Source;
        var bars = client.Fake.Timeline.Rows.Where(r => r["kind"] == "cast" && r["id"] is "26386" or "26387").ToArray();
        Assert.That(bars, Has.Length.EqualTo(2), client.Name);
        Assert.That(bars.Select(r => r["actor"]), Is.All.EqualTo(boss.ToString("X8")), client.Name);
        var actions = effects.Where(e => e.Effect.ActionId is >= 26386 and <= 26390).ToArray();
        Assert.That(actions.Select(e => e.Source), Is.All.EqualTo(boss), client.Name);
        var ids = actions.Select(e => e.Effect.ActionId).ToArray();
        var expected = bars.SelectMany(r => r["id"] == "26387"
            ? new uint[] { 26387, 26388, 26390, 26389 } : new uint[] { 26386, 26388, 26389, 26390 });
        Assert.That(ids, Is.EqualTo(expected), client.Name);
        foreach (var (_, wheel) in actions.Where(e => e.Effect.ActionId is 26389 or 26390))
        {
            Assert.That(wheel.AnimationTarget?.ObjectId, Is.EqualTo(boss), client.Name);
            Assert.That(wheel.Targets!.Count(t => t.Id.ObjectId == boss), Is.EqualTo(1), client.Name);
        }
        return ids;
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
                // The joint actors are already visible. Only Pandora is waiting for its local model.
                c.Fake.BattleCharas.PreloadedActors.UnionWith([(uint)EdenActor.JointOracle, (uint)EdenActor.JointUsurper]);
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
