using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private void StartP1Source(string job, PartyRole sourceRole = PartyRole.MainTank)
    {
        Start(job, sourceRole: sourceRole);
        game.World.Numbers = DragonsongNumbers.For("P1");
        P6Fight.SourceOwnsActions = true;
        P6Fight.SourceOwnsP1Support = true;
        Models().Remove(source); bridge.Dispose();
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        var preset = NpcCombatFixture.Preset(source.ClassJob);
        bridge = runtime.GetOrCreateNpcModel(source, preset)!;
    }

    [TestCase(true)] [TestCase(false)]
    public void SamuraiFollowUpStatusMatchesTheConfirmedIaijutsu(bool midare)
    {
        StartP1Source("SAM", PartyRole.MeleeDpsA);
        owned.TryBind(boss, out var enemy);
        void Use(string key, bool self = false)
        {
            Assert.That(bridge.Press(key, key, [self ? actor : enemy!], self, true), Is.True, key);
            bridge.Advance(1.4);
            Assert.That(bridge.CompleteInput(key), Is.True, key);
            bridge.Advance(1.8);
        }
        Use("MEIKYO_SHISUI", true);
        Use("GEKKO"); Use("KASHA");
        if (midare) Use("YUKIKAZE");
        Use(midare ? "MIDARE_SETSUGEKKA" : "TENKA_GOKEN");
        ushort ready = midare ? (ushort)4216 : (ushort)3852;
        Assert.That(source.FindStatus(ready, source.GameObjectId), Is.Not.Null);
        Assert.That(source.FindStatus(midare ? (ushort)3852 : (ushort)4216, source.GameObjectId), Is.Null);
        var hp = boss.Health;
        Use(midare ? "KAESHI_SETSUGEKKA" : "KAESHI_GOKEN");
        Assert.That(boss.Health, Is.LessThan(hp));
        Assert.That(source.FindStatus(ready, source.GameObjectId), Is.Null);
    }

    [Test]
    public void SamuraiHiganbanaHasIndependentTargetIconsAndHealthTicks()
    {
        StartP1Source("SAM", PartyRole.MeleeDpsA);
        var second = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux,
            Level: 90, Targetable: true))!;
        fake.Frame(.01f, game.Tick);
        owned.TryBind(boss, out var first); owned.TryBind(second, out var other);
        void Use(string key, string sequence, CombatActorToken target, bool self = false)
        {
            Assert.That(bridge.Press(key, sequence, [target], self, true), Is.True, key);
            bridge.Advance(1.4);
            Assert.That(bridge.CompleteInput(sequence), Is.True, key);
            bridge.Advance(1.8);
        }
        Use("MEIKYO_SHISUI", "prepare", actor, true);
        Use("GEKKO", "sen-1", first!); Use("HIGANBANA", "dot-1", first!);
        Assert.That(boss.FindStatus(1228, source.GameObjectId), Is.Not.Null);
        Assert.That(second.FindStatus(1228, source.GameObjectId), Is.Null);
        Use("KASHA", "sen-2", other!); Use("HIGANBANA", "dot-2", other!);
        Assert.That(second.FindStatus(1228, source.GameObjectId), Is.Not.Null);
        var hp1 = boss.Health; var hp2 = second.Health;
        bridge.Advance(3.1);
        Assert.That(boss.Health, Is.LessThan(hp1)); Assert.That(second.Health, Is.LessThan(hp2));
        bridge.Advance(26);
        bridge.Advance(26);
        Assert.That(boss.FindStatus(1228, source.GameObjectId), Is.Null);
        Assert.That(second.FindStatus(1228, source.GameObjectId), Is.Not.Null);
        bridge.Advance(8);
        Assert.That(second.FindStatus(1228, source.GameObjectId), Is.Null);
    }

    [Test]
    public void KeracholeConfirmsMitigationForCasterAndNearbyParty()
    {
        StartP1Source("SGE", PartyRole.ShieldHealer);
        var friend = game.World.Party.Get(PartyRole.MainTank)!;
        var distant = game.World.Party.Get(PartyRole.OffTank)!;
        distant.SetPosition(new Vector3(80, 0, 0));
        owned.TryBind(friend, out var near); owned.TryBind(distant, out var far);
        bridge.SetFriendlyParty([actor, near!, far!]);
        Assert.That(bridge.Press("KERACHOLE", "sage-party", [actor], true, true), Is.True, bridge.Failure);
        Assert.That(bridge.CompleteInput("sage-party"), Is.True);
        bridge.Advance(.1);
        Assert.That(bridge.ConfirmedGrants().Any(g => g.StatusId == 2618), Is.False);
        bridge.Advance(.9);
        var data = CombatJobNativeData.LoadEmbedded();
        owned.SynchronizePartyEffects(actor, bridge.ConfirmedGrants(), data.Action);
        Assert.That(source.FindStatus(2618,source.GameObjectId), Is.Not.Null);
        Assert.That(friend.FindStatus(2618,source.GameObjectId), Is.Not.Null);
        Assert.That(distant.FindStatus(2618,source.GameObjectId), Is.Null);
        bridge.Advance(16);
        owned.SynchronizePartyEffects(actor, bridge.ConfirmedGrants(), data.Action);
        Assert.That(friend.FindStatus(2618,source.GameObjectId), Is.Null);
    }

    [TestCase(16192u)] [TestCase(16196u)]
    public void DancerFinishInP2HitsOnlyKnightsWithinReachOfTheDancer(uint id)
    {
        StartP1Source("DNC", PartyRole.PhysRangedDps);
        game.World.Numbers = DragonsongNumbers.For("P2");
        P6Fight.SourceOwnsActions = true; P6Fight.SourceOwnsP1Support = true;
        var action = CombatJobNativeData.LoadEmbedded().Action(id)!;
        var knight = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.KingThordan, Level: 90, Targetable: true))!;
        fake.Frame(.01f, game.Tick);
        source.SetPosition(Vector3.Zero);
        knight.SetPosition(new Vector3(action.EffectRange, 0, 0));
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, knight, action, 0), Does.Contain(knight));
        knight.SetPosition(new Vector3(action.EffectRange + knight.HitboxRadius + 2, 0, 0));
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, knight, action, 0), Does.Not.Contain(knight));
    }

    [Test]
    public void PictomancerHueSequenceConfirmsEachNativeStatusAndConsumesIt()
    {
        StartP1Source("PCT", PartyRole.CasterDps);
        owned.TryBind(boss, out var target);
        var hues = new[] { ("FIRE_IN_RED", true, false), ("AERO_IN_GREEN", false, true), ("WATER_IN_BLUE", false, false) };
        var index = 0;
        foreach (var (key, first, second) in hues.Concat(hues))
        {
            var sequence = key + index++;
            Assert.That(bridge.Press(key, sequence, [target!], false, true), Is.True);
            bridge.Advance(1.6);
            Assert.That(bridge.CompleteInput(sequence), Is.True);
            bridge.Advance(1.6);
            Assert.That(source.FindStatus(3675, source.GameObjectId) != null, Is.EqualTo(first), key);
            Assert.That(source.FindStatus(3676, source.GameObjectId) != null, Is.EqualTo(second), key);
        }
        Assert.That(bridge.Press("SUBTRACTIVE_PALETTE", "palette", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("palette"), Is.True);
        bridge.Advance(1);
        Assert.That(source.FindStatus(3674, source.GameObjectId)?.Stacks, Is.EqualTo(3));
        Assert.That(source.FindStatus(3691, source.GameObjectId), Is.Not.Null);
        foreach (var (key, left) in new[] { ("BLIZZARD_IN_CYAN", 2), ("STONE_IN_YELLOW", 1), ("THUNDER_IN_MAGENTA", 0) })
        {
            Assert.That(bridge.Press(key, key, [target!], false, true), Is.True);
            bridge.Advance(2.5);
            Assert.That(bridge.CompleteInput(key), Is.True);
            bridge.Advance(2);
            Assert.That(source.FindStatus(3674, source.GameObjectId)?.Stacks ?? 0, Is.EqualTo(left), key);
        }
    }

    [TestCase("P3")]
    [TestCase("P6")]
    [TestCase("P7")]
    public void PictomancerRepaintsSpentWeaponCanvasAndUsesItsOriginalHammer(string phase)
    {
        StartP1Source("PCT", PartyRole.CasterDps);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase));
        owned.TryBind(boss, out var target);
        var data = CombatJobNativeData.LoadEmbedded();
        CombatJobModelAction? Next(bool moving = false) => CombatActionPolicy90.Select(
            CombatActionPolicy90.Profile90, bridge, target!, data.Action, moving: moving);
        // As in the field, combat has begun and one weapon canvas is already available.
        Assert.That(bridge.Press("FIRE_IN_RED", "paint-open", [target!], false, true), Is.True);
        bridge.Advance(1.6); Assert.That(bridge.CompleteInput("paint-open"), Is.True); bridge.Advance(1.6);
        Assert.That(bridge.Press("STRIKING_MUSE", "spend-weapon", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("spend-weapon"), Is.True); bridge.Advance(1);
        var before = boss.Health;
        foreach (var key in new[] { "HAMMER_STAMP", "HAMMER_BRUSH", "POLISHING_HAMMER" })
        {
            Assert.That(Next()?.Key, Is.EqualTo(key));
            Assert.That(bridge.Press(key, key, [target!], false, true), Is.True);
            Assert.That(bridge.CompleteInput(key), Is.True); bridge.Advance(3);
        }
        Assert.That(boss.Health, Is.LessThan(before));
        Assert.That(Next(true)?.Key, Is.Not.EqualTo("HAMMER_MOTIF"));
        Assert.That(Next()?.Key, Is.EqualTo("HAMMER_MOTIF"));
        Assert.That(bridge.Press("HAMMER_MOTIF", "repaint", [actor], true, true), Is.True);
        bridge.Advance(3.2); Assert.That(bridge.CompleteInput("repaint"), Is.True); bridge.Advance(1);
        Assert.That(bridge.Resource("WEAPON_CANVAS"), Is.EqualTo(1));
        Assert.That(bridge.Actions(34674).Any(a => a.Key == "STRIKING_MUSE" && a.Ready), Is.True);
    }

    [Test]
    public void PictomancerUsesLastWhitePaintOnTheRouteThenSwiftcastsARealSpell()
    {
        StartP1Source("PCT", PartyRole.CasterDps);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P6"));
        owned.TryBind(boss, out var target);
        var data = CombatJobNativeData.LoadEmbedded();
        // Isolate a field window with no Muse, hammer or portrait available.
        bool Held(CombatJobModelAction a) => a.Key is not ("FIRE_IN_RED" or "HOLY_IN_WHITE" or "SWIFTCAST");
        CombatJobModelAction? Next(bool moving) => CombatActionPolicy90.Select(
            CombatActionPolicy90.Profile90, bridge, target!, data.Action, Held, moving: moving);
        void Cast(string key)
        {
            Assert.That(bridge.Press(key, key, [target!], false, true), Is.True, key);
            bridge.Advance(1.6);
            Assert.That(bridge.CompleteInput(key), Is.True, key);
            bridge.Advance(1.6);
        }
        Cast("FIRE_IN_RED"); Cast("AERO_IN_GREEN"); Cast("WATER_IN_BLUE");
        Assert.That(bridge.Resource("PAINT"), Is.EqualTo(1));
        Assert.That(Next(false)?.Key, Is.EqualTo("FIRE_IN_RED"));
        Assert.That(Next(true)?.Key, Is.EqualTo("HOLY_IN_WHITE"));
        Cast("HOLY_IN_WHITE");
        Assert.That(Next(true)?.Key, Is.EqualTo("SWIFTCAST"));
        Assert.That(bridge.Press("SWIFTCAST", "moving-swift", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("moving-swift"), Is.True);
        bridge.Advance(1);
        Assert.That(source.FindStatus(167, source.GameObjectId), Is.Not.Null);
        var instant = Next(true);
        Assert.That(instant?.Key, Is.EqualTo("FIRE_IN_RED"));
        Assert.That(instant!.CastSeconds, Is.Zero);
        var hp = boss.Health;
        Assert.That(bridge.Press(instant.Key, "moving-red", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("moving-red"), Is.True);
        bridge.Advance(3);
        Assert.That(boss.Health, Is.LessThan(hp));
        Assert.That(bridge.Resource("SWIFTCAST"), Is.Zero);
        Assert.That(source.FindStatus(167, source.GameObjectId), Is.Null);
        Assert.That(bridge.ActionByKey("SWIFTCAST")?.Ready, Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void PictomancerKeepsSwiftcastDuringRecastWithMovingDamageInReserve(bool hammer)
    {
        StartP1Source("PCT", PartyRole.CasterDps);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P6"));
        owned.TryBind(boss, out var target);
        var data = CombatJobNativeData.LoadEmbedded();
        void Cast(string key, bool self = false)
        {
            Assert.That(bridge.Press(key, key, self ? [actor] : [target!], self, true), Is.True, key);
            bridge.Advance(1.6);
            Assert.That(bridge.CompleteInput(key), Is.True, key);
            bridge.Advance(1.6);
        }
        Cast("FIRE_IN_RED");
        if (hammer)
            Cast("STRIKING_MUSE", true);
        else
        {
            Cast("AERO_IN_GREEN");
            Cast("WATER_IN_BLUE");
        }
        var next = hammer ? "HAMMER_BRUSH" : "HOLY_IN_WHITE";
        var first = hammer ? "HAMMER_STAMP" : "FIRE_IN_RED";
        Assert.That(bridge.Press(first, "before-weave", [target!], false, true), Is.True);
        bridge.Advance(hammer ? .72 : 1.62);
        Assert.That(bridge.CompleteInput("before-weave"), Is.True);
        Assert.That(bridge.Resource(hammer ? "HAMMER_TIME" : "PAINT"), Is.GreaterThan(0));
        CombatJobModelAction? Select() => CombatActionPolicy90.Select(
            CombatActionPolicy90.Profile90, bridge, target!, data.Action,
            a => a.Key != next && a.Key != "SWIFTCAST", moving: true);
        Assert.That(bridge.ActionByKey("SWIFTCAST")?.Ready, Is.True);
        Assert.That(Select(), Is.Null, "Hold Swiftcast while the next instant damage GCD is recovering.");
        bridge.Advance(2);
        Assert.That(Select()?.Key, Is.EqualTo(next));
    }

    [Test]
    public void MovingPictomancerUsesSwiftcastToRefillAnEmptyPaletteBeforeRepainting()
    {
        StartP1Source("PCT", PartyRole.CasterDps);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P6"));
        owned.TryBind(boss, out var target);
        var data = CombatJobNativeData.LoadEmbedded();
        void Cast(string key, bool self)
        {
            Assert.That(bridge.Press(key, key, self ? [actor] : [target!], self, true), Is.True, key);
            bridge.Advance(1.6);
            Assert.That(bridge.CompleteInput(key), Is.True, key);
            bridge.Advance(1.6);
        }
        Cast("FIRE_IN_RED", false);
        Cast("AERO_IN_GREEN", false);
        Cast("POM_MUSE", false);
        Cast("SWIFTCAST", true);
        Assert.That(bridge.Resource("PAINT"), Is.Zero);
        bool Held(CombatJobModelAction a) => a.Key is not ("WING_MOTIF" or "WATER_IN_BLUE" or "HOLY_IN_WHITE");
        CombatJobModelAction? MovingGcd() => CombatActionPolicy90.Select(
            CombatActionPolicy90.Profile90, bridge, target!, data.Action, Held, moving: true);
        Assert.That(bridge.ActionByKey("WING_MOTIF")?.Ready, Is.True);
        Assert.That(MovingGcd()?.Key, Is.EqualTo("WATER_IN_BLUE"));
        var hp = boss.Health;
        Cast("WATER_IN_BLUE", false);
        Assert.That(boss.Health, Is.LessThan(hp));
        Assert.That(bridge.Resource("SWIFTCAST"), Is.Zero);
        Assert.That(bridge.Resource("PAINT"), Is.EqualTo(1));
        Assert.That(MovingGcd()?.Key, Is.EqualTo("HOLY_IN_WHITE"));
    }

    [TestCase("during-cast")]
    [TestCase("during-flight")]
    [TestCase("cancelled")]
    public void PictomancerColorLostTargetPreservesConfirmedPaletteForNextEnemy(string loss)
    {
        StartP1Source("PCT", PartyRole.CasterDps);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P4.5"));
        owned.TryBind(boss, out var original);
        JsonElement Palette() => bridge.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "SUBTRACTIVE_PALETTE");
        Assert.That(source.FindStatus(3674, source.GameObjectId), Is.Null);
        Assert.That(bridge.Press("BLIZZARD_IN_CYAN", "unfunded", [original!], false, true), Is.False);
        for (var i = 0; i < 6; i++)
        {
            var sequence = "build-" + i;
            var color = new[] { "FIRE_IN_RED", "AERO_IN_GREEN", "WATER_IN_BLUE" }[i % 3];
            Assert.That(bridge.Press(color, sequence, [original!], false, true), Is.True);
            bridge.Advance(1.6);
            Assert.That(bridge.CompleteInput(sequence), Is.True);
            bridge.Advance(1.6);
        }
        Assert.That(bridge.Press("SUBTRACTIVE_PALETTE", "palette", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("palette"), Is.True);
        bridge.Advance(1);
        Assert.That(Palette().GetProperty("grant").GetProperty("sequence").GetString(), Is.EqualTo("palette"));
        Assert.That(bridge.Press("BLIZZARD_IN_CYAN", "spear", [original!], false, true), Is.True);
        if (loss == "cancelled") Assert.That(bridge.CancelInput("spear"), Is.True);
        if (loss == "during-flight")
        {
            bridge.Advance(2.3, false);
            Assert.That(bridge.CompleteInput("spear"), Is.True);
        }
        fake.BattleCharas.ActorAt(boss.Proxy!.Slot)!.Health = 0;
        if (loss == "during-cast")
        {
            bridge.Advance(2.3, false);
            Assert.That(bridge.CompleteInput("spear"), Is.True);
        }
        bridge.Advance(4, false);
        Assert.That(bridge.CancelledTargets, Is.EqualTo(loss == "cancelled" ? 0 : 1));
        Assert.That(Palette().GetProperty("value").GetInt32(), Is.EqualTo(3));
        Assert.That(Palette().GetProperty("grant").GetProperty("sequence").GetString(), Is.EqualTo("palette"));
        Assert.That(source.FindStatus(3674, source.GameObjectId)?.Stacks, Is.EqualTo(3));
        Assert.That(source.FindStatus(3675, source.GameObjectId), Is.Null);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P5"));
        var next = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
        fake.Frame(.01f, game.Tick);
        next.SetPosition(source.Position);
        owned.TryBind(next, out var thordan);
        var before = next.Health;
        Assert.That(bridge.Press("BLIZZARD_IN_CYAN", "retry", [thordan!], false, true), Is.True);
        bridge.Advance(2.3, false);
        Assert.That(bridge.CompleteInput("retry"), Is.True);
        bridge.Advance(2, false);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(next.Health, Is.LessThan(before));
        Assert.That(Palette().GetProperty("value").GetInt32(), Is.EqualTo(2));
        Assert.That(source.FindStatus(3674, source.GameObjectId)?.Stacks, Is.EqualTo(2));
        Assert.That(source.FindStatus(3675, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Actions(34654).Single(a => a.Key == "STONE_IN_YELLOW").Ready, Is.True);
    }

    [TestCase(24298u)] [TestCase(24299u)] [TestCase(24302u)]
    public void SageScheduledSupportCanUseTheLastSlotBeforeAnotherDosis(uint action)
    {
        var role = PartyRole.ShieldHealer;
        var support = new DragonsongFight.P1SupportEntry(new("sage", 40, action, role, 20, 25.5f), null, action);
        var filler = new DragonsongFight.P1SupportEntry(new("dosis", 40, 24312, role, 20, 26, ReferenceGcd: 0), null, 24312);
        Assert.That(ClientCombatRuntime.OrderP1Support([filler, support], 0, 24.5f).First(), Is.SameAs(support));
        Assert.That(ClientCombatRuntime.OrderP1Support([filler, support], 0, 20).First(), Is.SameAs(filler));
    }

    [Test]
    public void MachinistHyperchargePublishesOnlyTheRemainingShots()
    {
        StartP1Source("MCH", PartyRole.PhysRangedDps);
        owned.TryBind(boss, out var target);
        P1OriginalInput("HEATED_SPLIT_SHOT", "opener", 2.55);
        P1OriginalInput("BARREL_STABILIZER", "barrel", .8);
        P1OriginalInput("HYPERCHARGE", "heat", .8);
        Assert.That(source.FindStatus(2688, source.GameObjectId)?.Stacks, Is.EqualTo(5));
        for (var remaining = 4; remaining >= 0; remaining--)
        {
            var sequence = "shot-" + remaining;
            var shot = bridge.Actions(36978).Single(a => a.Key == "BLAZING_SHOT");
            var wait = shot.Availability.GetProperty("timeTillAvailable").GetDouble();
            Assert.That(wait, Is.InRange(0d, 2d), shot.Availability.GetRawText());
            if (wait > 0) bridge.Advance(wait + .01);
            Assert.That(bridge.Press("BLAZING_SHOT", sequence, [target!], false, true), Is.True,
                $"{remaining}: {bridge.Actions(36978).Single(a => a.Key == "BLAZING_SHOT").Availability.GetRawText()} {bridge.UnsupportedActionReason} {bridge.Failure}");
            Assert.That(bridge.CompleteInput(sequence), Is.True);
            bridge.Advance(1.51);
            Assert.That(source.FindStatus(2688, source.GameObjectId)?.Stacks ?? 0, Is.EqualTo(remaining));
        }
    }

    [TestCase(0, 50)]
    [TestCase(1, 30)]
    [TestCase(2, 15)]
    [TestCase(3, 0)]
    public void RedMageStartsWithEnoughOfBothColoursForAllThreeHits(int swordplay, int cost)
    {
        Assert.That(CombatJobActionPolicy.CanFundRedMageCombo(cost, cost, swordplay), Is.True);
        if (cost == 0) return;
        Assert.That(CombatJobActionPolicy.CanFundRedMageCombo(cost - 1, 100, swordplay), Is.False);
        Assert.That(CombatJobActionPolicy.CanFundRedMageCombo(100, cost - 1, swordplay), Is.False);
    }

    [Test]
    public void RedMageDualcastMakesOneLongSpellInstantAndClears()
    {
        StartP1Source("RDM", PartyRole.CasterDps);
        owned.TryBind(boss, out var target);
        var jolt = bridge.Actions(37004).Single(a => a.ActionId == 37004);
        Assert.That(bridge.Press(jolt.Key, "short", [target!], false, true), Is.True);
        bridge.Advance(2.6);
        Assert.That(bridge.CompleteInput("short"), Is.True);
        Assert.That(source.FindStatus(1249, source.GameObjectId), Is.Not.Null);
        var spell = bridge.Actions(25855).Single(a => a.ActionId == 25855);
        Assert.That(spell.Availability.GetProperty("instantCast").GetBoolean(), Is.True);
        Assert.That(bridge.Press(spell.Key, "long", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("long"), Is.True);
        bridge.Advance(.1);
        Assert.That(source.FindStatus(1249, source.GameObjectId), Is.Null);
    }

    [Test]
    public void MachinistWildfireDetonatesOnceAfterTheOriginalTenSecondWindow()
    {
        StartP1Source("MCH", PartyRole.PhysRangedDps);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3"));
        owned.TryBind(boss, out var target);
        Assert.That(bridge.Press("WILDFIRE", "wildfire", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("wildfire"), Is.True);
        bridge.Advance(1);
        Assert.That(bridge.Press("HEATED_SPLIT_SHOT", "heated", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("heated"), Is.True);
        bridge.Advance(7);
        var hp = boss.Health;
        var hits = bridge.SettledDirectHits;
        bridge.Advance(2.2);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(boss.Health, Is.LessThan(hp));
        Assert.That(bridge.SettledDirectHits, Is.EqualTo(hits + 1));
        Assert.That(bridge.Resource("WILDFIRE_HITS"), Is.Zero);
    }

    [TestCase(1, 1)]
    [TestCase(12, 9)]
    [TestCase(13, 13)]
    [TestCase(123, 57)]
    [TestCase(321, 27)]
    [TestCase(0, 0)]
    [TestCase(14, 0)]
    public void NinjaMudraPreservesTheOrderOfConfirmedSigns(int tracker, int expected)
        => Assert.That(OwnedWorldCombatTransport.MudraStatusParameter(tracker), Is.EqualTo(expected));

    [Test]
    public void NinjaMudraStatusEnablesAndClearsAfterSuiton()
    {
        StartP1Source("NIN", PartyRole.MeleeDpsA);
        owned.TryBind(boss, out var target);
        foreach (var (sign, stacks) in new[] { ("TEN", 1), ("CHI", 9), ("JIN", 57) })
        {
            Assert.That(bridge.Press(sign, sign, [actor], true, true), Is.True, sign);
            Assert.That(bridge.CompleteInput(sign), Is.True);
            bridge.Advance(.65);
            Assert.That(source.FindStatus(496, source.GameObjectId)?.Stacks, Is.EqualTo(stacks), sign);
        }
        Assert.That(bridge.Press("SUITON", "water", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("water"), Is.True);
        bridge.Advance(1);
        Assert.That(source.FindStatus(496, source.GameObjectId), Is.Null);
    }

    [Test]
    public void PostKnightsLucidUsesAFreeWeaveAndRespectsNativeAdmission()
    {
        StartP1Source("WHM");
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3"));
        owned.TryBind(boss, out var target);
        var data = CombatJobNativeData.LoadEmbedded();
        CombatJobModelAction? Select(bool holdLucid = false) => CombatActionPolicy90.Select(
            CombatActionPolicy90.Profile90, bridge, target!, data.Action,
            action => action.Key != "DIA" && (action.Key != "LUCID_DREAMING" || holdLucid));

        Assert.That(Select()?.Key, Is.EqualTo("DIA"));
        PreparePreflightLucidMana();
        Assert.That(Select()?.Key, Is.EqualTo("DIA"));
        P1OriginalInput("DIA", "mana-weave", .8);
        Assert.That(Select(true), Is.Null);
        Assert.That(Select()?.ActionId, Is.EqualTo(7562));
        bridge.Advance(1.4);
        Assert.That(Select(), Is.Null);
    }

    [Test]
    public void ReaperMaintainsDeathsDesignPerTargetAndReleasesSoulReaver()
    {
        StartP1Source("RPR", PartyRole.MeleeDpsA);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3"));
        owned.TryBind(boss, out var target);
        Assert.That(bridge.Press("SHADOW_OF_DEATH", "mark", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("mark"), Is.True);
        bridge.Advance(3);
        Assert.That(bridge.HostileEffectRemaining("DEATHS_DESIGN", target!), Is.GreaterThan(20));
        var data = CombatJobNativeData.LoadEmbedded();
        var next = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90, bridge, target!, data.Action,
            action => action.Key is not ("SHADOW_OF_DEATH" or "SLICE"));
        Assert.That(next?.Key, Is.EqualTo("SLICE"));
        Assert.That(bridge.Press("SOUL_SLICE", "soul", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("soul"), Is.True);
        bridge.Advance(3);
        Assert.That(bridge.Press("GLUTTONY", "gluttony", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("gluttony"), Is.True);
        bridge.Advance(1.2);
        Assert.That(source.FindStatus(2587, source.GameObjectId)?.Stacks, Is.EqualTo(2));
        Assert.That(bridge.Press("GIBBET", "gibbet", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("gibbet"), Is.True);
        bridge.Advance(3);
        Assert.That(source.FindStatus(2587, source.GameObjectId)?.Stacks, Is.EqualTo(1));
    }

    [Test]
    public void TargetCenteredGravityHitsTheSecondKnightBeyondCastRange()
    {
        StartP1Source("AST", PartyRole.RegenHealer);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase:"P1"));
        var other = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
        fake.Frame(.01f, game.Tick);
        source.SetPosition(Vector3.Zero);
        boss.SetPosition(new Vector3(25, 0, 0));
        other.SetPosition(new Vector3(25 + other.HitboxRadius + source.HitboxRadius + 1, 0, 0));
        owned.TryBind(boss, out var primary); owned.TryBind(other, out var secondary);
        var hp = other.Health;
        Assert.That(bridge.Press("GRAVITY_II", "splash", [primary!, secondary!], false, true), Is.True);
        bridge.Advance(1.6);
        Assert.That(bridge.CompleteInput("splash"), Is.True);
        bridge.Advance(2);
        Assert.That(other.Health, Is.LessThan(hp));
    }

    [TestCase(PartyRole.MainTank, 99f)]
    [TestCase(PartyRole.OffTank, 93f)]
    public void P1PaladinRampartFollowsTheOpeningSeat(PartyRole role, float clock)
    {
        StartP1Source("PLD", role);
        SetP6Clock(clock);
        var entry = P6Fight.PlannedP1Support(game.World, source, out _).Single(e => e.Step.Key == "p1-after-flame-rampart");
        Assert.That(entry.Action, Is.EqualTo(7531u));
        Assert.That(entry.Owner?.Actor, Is.SameAs(source));
        Assert.That((entry.Step.From, entry.Step.Until), Is.EqualTo(role == PartyRole.MainTank ? (95f, 102f) : (90.75f, 93.5f)));
    }

    [TestCase("GNB", 16152u)]
    [TestCase("DRK", 3638u)]
    public void AlternateMainTankGetsItsOwnInvulnerabilityForShieldBash(string job, uint expected)
    {
        StartP1Source(job, PartyRole.MainTank);
        SetP6Clock(21);
        Assert.That(DragonsongFight.P1BashTank(game.World), Is.EqualTo(PartyRole.MainTank));
        var entry = P6Fight.PlannedP1Support(game.World, source, out _).Single(e => e.Step.Key == "p1-bash-holmgang");
        Assert.That(entry.Action, Is.EqualTo(expected));
        Assert.That(entry.Owner?.Actor, Is.SameAs(source));
    }

    [TestCase(false)] [TestCase(true)]
    public void SelectedDsrShakeConfirmsOriginalShieldHealingAndHot(bool consumeBuff)
    {
        StartP1Source("WAR");
        Assert.That(bridge.DsrShakeProfile,Is.EqualTo(CombatShieldDefinitions.DsrShakeProfile));
        owned.TryBind(source,out var actor);
        fake.BattleCharas.ActorAt(source.Proxy!.Slot)!.Health=source.MaxHealth/2;
        if(consumeBuff)
        {
            Assert.That(bridge.Press("VENGEANCE","shake-vengeance",[actor!],true,true),Is.True);
            Assert.That(bridge.CompleteInput("shake-vengeance"),Is.True);AdvanceP6Pet(1);
        }
        var before=source.Health;
        bridge.SetFriendlyParty([actor!]);
        Assert.That(bridge.Press("SHAKE_IT_OFF","selected-shake",[actor!],true,true),Is.True);
        Assert.That(bridge.CompleteInput("selected-shake"),Is.True);
        AdvanceP6Pet(1);
        Assert.That(bridge.Faulted,Is.False,bridge.Failure);
        Assert.That(source.Health,Is.GreaterThan(before),"Actual direct healing must reach the native actor");
        Assert.That(source.FindStatus(1457,source.GameObjectId),Is.Not.Null);
        Assert.That(bridge.Resource("VENGEANCE"),Is.Zero,"The original consumed buff cannot remain active");
        Assert.That(owned.ExactShieldHp(actor!),Is.EqualTo(source.MaxHealth*(consumeBuff?17u:15u)/100));
        Assert.That(source.FindStatus(2108,source.GameObjectId),Is.Not.Null);
        Assert.That(bridge.AppliedBarriers,Is.EqualTo(1));
        var directHealth=source.Health;AdvanceP6Pet(6);
        Assert.That(source.Health,Is.GreaterThan(directHealth),"The original HoT must heal after the direct receipt");
        Assert.That(bridge.AppliedBarriers,Is.EqualTo(1),"HoT ticks must not regrant the barrier");
        Assert.That(bridge.Actions(7388).Single().Ready,Is.False);
        Assert.That(bridge.Faulted,Is.False,bridge.Failure);
    }

    [TestCase("WAR", "HEAVY_SWING", false)]
    [TestCase("PLD", "FAST_BLADE", false)]
    [TestCase("WAR", "HEAVY_SWING", true)]
    [TestCase("PLD", "FAST_BLADE", true)]
    [TestCase("WAR", "HEAVY_SWING", true, "P1")]
    [TestCase("WAR", "HEAVY_SWING", true, "P2")]
    [TestCase("WAR", "HEAVY_SWING", true, "P3")]
    [TestCase("WAR", "HEAVY_SWING", true, "P4")]
    [TestCase("WAR", "HEAVY_SWING", true, "P4.5")]
    [TestCase("WAR", "HEAVY_SWING", true, "P5")]
    [TestCase("WAR", "HEAVY_SWING", true, "P6")]
    public void SelectedP7ProductionDirectSnapshotSurvivesMovement(string job, string key, bool lateCancellation, string phase="P7")
    {
        StartP1Source(job);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase));
        owned.TryBind(boss, out var enemy);
        var before = boss.Health;
        var action = bridge.Actions().Single(a => a.Key == key);
        TestContext.Out.WriteLine(System.Text.Json.JsonSerializer.Serialize(action));
        Assert.That(bridge.Press(key, "production-move", [enemy!], false, true), Is.True);
        TestContext.Out.WriteLine("snapshots=" + System.Text.Json.JsonSerializer.Serialize(
            typeof(CombatJobModelBridge).GetField("directTargetSnapshots", Private)!.GetValue(bridge)));
        source.SetPosition(new Vector3(100, 0, 100));
        if (lateCancellation)
        {
            Assert.That(bridge.CancelInput("production-move"), Is.True);
            Assert.That(bridge.LateCancellationConfirmations, Is.EqualTo(1));
        }
        else Assert.That(bridge.CompleteInput("production-move"), Is.True);
        bridge.Advance(3, false);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(boss.Health, Is.LessThan(before));
        Assert.That(bridge.CancelledTargets, Is.Zero);
    }

    [TestCase(true, 80u, true)]
    [TestCase(false, 80u, false)]
    [TestCase(true, 10u, false)]
    [TestCase(true, 70u, true)]
    [TestCase(true, 16u, true)]
    [TestCase(true, 15u, false)]
    public void P1SelectedMeleeUsesReachableKnightWithoutConsumingTheFinishReserve(bool selected, uint percent, bool nearby)
    {
        StartP1Source("SAM");
        P6Fight.SourceOwnsP1Support = selected;
        boss.SetTargetable(false);
        var near = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
        var far = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerAdelphel, Level: 90, Targetable: true))!;
        fake.Frame(.05f, game.Tick);
        source.SetPosition(Vector3.Zero); near.SetPosition(Vector3.Zero); far.SetPosition(new Vector3(25, 0, 0));
        fake.BattleCharas.ActorAt(near.Proxy!.Slot)!.Health = near.MaxHealth * percent / 100;
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(nearby ? near : far));
    }

    [TestCase("SAM",15f)][TestCase("BLM",20f)]
    public void SelectedP1KeepsAnAvailableAttackTargetWhenTheFullestKnightIsOutOfRange(string job,float distance)
    {
        StartP1Source(job);boss.SetTargetable(false);
        var near=game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux,Level:90,Targetable:true))!;
        var far=game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerAdelphel,Level:90,Targetable:true))!;
        fake.Frame(.05f,game.Tick);source.SetPosition(Vector3.Zero);near.SetPosition(new Vector3(distance,0,0));far.SetPosition(new Vector3(40,0,0));
        fake.BattleCharas.ActorAt(near.Proxy!.Slot)!.Health=near.MaxHealth/2;
        Assert.That(DragonsongPartyCombat.Target(game.World,source),Is.SameAs(near));
        far.SetPosition(Vector3.Zero);
        Assert.That(DragonsongPartyCombat.Target(game.World,source),Is.SameAs(far),"A returned high-HP knight resumes normal health balancing.");
    }

    [TestCase("SAM")]
    [TestCase("BRD")]
    public void KnightsBeforeDepartureReserveGrinnauxForForcedUptime(string job)
    {
        StartP1Source(job);
        boss.SetTargetable(false);
        var axe = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux,
            Level: 90, Targetable: true, MaxHealth: 3337516))!;
        var sword = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerAdelphel,
            Level: 90, Targetable: true, MaxHealth: 3337516))!;
        fake.Frame(.05f, game.Tick);
        source.SetPosition(Vector3.Zero);
        sword.SetPosition(Vector3.Zero);
        axe.SetPosition(Vector3.Zero);
        var swordProxy = fake.BattleCharas.ActorAt(sword.Proxy!.Slot)!;
        var axeProxy = fake.BattleCharas.ActorAt(axe.Proxy!.Slot)!;
        swordProxy.Health = 2150000;
        axeProxy.Health = 2660000;
        SetP6Clock(8);
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(axe));
        SetP6Clock(23);
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(sword));
        sword.SetPosition(new Vector3(40, 0, 0));
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(axe));
        sword.SetPosition(Vector3.Zero);
        swordProxy.Health = 1500000;
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(axe));
        swordProxy.Health = 2150000;
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(sword));
        SetP6Clock(38.4f);
        sword.SetTargetable(false);
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(axe));
        SetP6Clock(72);
        sword.SetTargetable(true);
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(axe));
    }

    [Test]
    public void KnightsNearSteelSwitchFocusBeforeOneReachesTheFloor()
    {
        StartP1Source("SAM");
        boss.SetTargetable(false);
        var axe = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux,
            Level: 90, Targetable: true, MaxHealth: 3337516))!;
        var sword = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerAdelphel,
            Level: 90, Targetable: true, MaxHealth: 3337516))!;
        fake.Frame(.05f, game.Tick);
        source.SetPosition(Vector3.Zero);
        axe.SetPosition(Vector3.Zero);
        sword.SetPosition(Vector3.Zero);
        var axeProxy = fake.BattleCharas.ActorAt(axe.Proxy!.Slot)!;
        axeProxy.Health = 42351;
        fake.BattleCharas.ActorAt(sword.Proxy!.Slot)!.Health = 35363;
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(axe));
        axeProxy.Health = 3643;
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(sword));
    }

    [TestCase("SAM")] [TestCase("BLM")]
    public void SelectedP1TargetRemainsStableUntilMeaningfulHealthOrRangeChange(string job)
    {
        StartP1Source(job);boss.SetTargetable(false);
        var first=game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux,Level:90,Targetable:true))!;
        var second=game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerAdelphel,Level:90,Targetable:true))!;
        fake.Frame(.05f,game.Tick);source.SetPosition(Vector3.Zero);first.SetPosition(Vector3.Zero);second.SetPosition(Vector3.Zero);
        var a=fake.BattleCharas.ActorAt(first.Proxy!.Slot)!;var b=fake.BattleCharas.ActorAt(second.Proxy!.Slot)!;
        b.Health=second.MaxHealth*99/100;
        Assert.That(DragonsongPartyCombat.Target(game.World,source),Is.SameAs(first));
        a.Health=first.MaxHealth*98/100;
        Assert.That(DragonsongPartyCombat.Target(game.World,source),Is.SameAs(first),"One hit must not reverse the selected target");
        a.Health=first.MaxHealth*80/100;
        Assert.That(DragonsongPartyCombat.Target(game.World,source),Is.SameAs(second),"Health balancing must eventually switch");
        second.SetTargetable(false);
        Assert.That(DragonsongPartyCombat.Target(game.World,source),Is.SameAs(first),"Untargetable memory cannot stall actions");
    }

    [Test]
    public void SelectedP1ConfirmedPreparationShieldsPreventRedundantRecoveryButNotEmergencyHealing()
    {
        StartP1ReferenceHealer("SCH");SetP6Clock(56);
        foreach(var member in game.World.Party.AllMembers())
        {
            Assert.That(member.ConfirmedShieldHp,Is.GreaterThan(0),"Use original confirmed preparation barriers");
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health=member.MaxHealth-Math.Min(member.ConfirmedShieldHp,member.MaxHealth/5);
            Assert.That(DragonsongFight.P1RecoveryRatio(member),Is.EqualTo(1));
        }
        Assert.That(P6Fight.P1ReferenceRecoveryRequired(game.World,source,bridge),Is.False);
        fake.BattleCharas.ActorAt(source.Proxy!.Slot)!.Health=source.MaxHealth/4;
        Assert.That(P6Fight.P1ReferenceRecoveryRequired(game.World,source,bridge),Is.True,"A barrier never excuses critical raw HP");
    }

    [TestCase(81f, true, false, 186)]
    [TestCase(81f, true, true, 0)]
    [TestCase(85.5f, true, false, 0)]
    [TestCase(87f, true, false, 0)]
    [TestCase(96f, true, false, 186)]
    [TestCase(96f, true, true, 0)]
    [TestCase(53.4f, true, false, 186)]
    [TestCase(53.4f, true, true, 0)]
    [TestCase(53.4f, false, false, 0)]
    [TestCase(50f, true, false, 0)]
    public void P1PreparationScholarUsesTheStandingGcdAfterSlashToShieldForHoly(float now, bool injured, bool departing, int expected)
    {
        StartP1Source("SCH");
        foreach (var member in game.World.Party.AllMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = injured ? member.MaxHealth / 3 : member.MaxHealth;
        source.PlannedDepartureAt = departing ? game.World.Events.Elapsed + .5f : null;
        var getMeta = typeof(ClientCombatRuntime).GetMethod("NpcModelActionMetadata", Private)!;
        CombatJobActionMetadata? Metadata(uint id) => (CombatJobActionMetadata?)getMeta.Invoke(runtime,[source,id]);
        var recovery = (CombatJobModelAction?)typeof(ClientCombatRuntime).GetMethod("P1RecoveryBeforeImpact", Private)!
            .Invoke(runtime,[source,bridge,(Func<uint,CombatJobActionMetadata?>)Metadata,now,false]);
        Assert.That(recovery?.ActionId ?? 0u, Is.EqualTo((uint)expected));
    }

    [TestCase("SCH")]
    [TestCase("WHM")]
    public void LateHoliestGroupRecoveryWinsOverAnInjuredTank(string job)
    {
        StartP1Source(job);
        SetP6Clock(117);
        foreach (var member in game.World.Party.AllMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 4;
        object?[] args = [source, bridge, null];
        var method = typeof(ClientCombatRuntime).GetMethod("TryRecoverP1KnightTank", Private)!;
        Assert.That(method.Invoke(runtime, args), Is.True);
        var support = (PartySupportPlan)args[2]!;
        Assert.That(support.Target, Is.SameAs(source));
        Assert.That(support.Cast.ActionId, job == "SCH" ? Is.EqualTo(186u) : Is.AnyOf(16534u, 124u));
    }

    [TestCase("WHM")] [TestCase("SCH")]
    public void ThirdHoliestRecoveryProtectsTheWoundedDragoonBetweenGroupHeals(string job)
    {
        StartP1Source(job);
        SetP6Clock(97f);
        var player = game.World.Party.Player!;
        player.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(player.Proxy!.Slot)!.Health = 43507;
        object?[] args = [source, bridge, null];
        Assert.That(typeof(ClientCombatRuntime).GetMethod("TryRecoverP1KnightTank", Private)!.Invoke(runtime, args), Is.True);
        var support = (PartySupportPlan)args[2]!;
        Assert.That(support.Target, Is.SameAs(player));
        Assert.That(BeginP6Support(support) && ReleaseP6Support(support), Is.True);
        bridge.Advance(2.5, false);
        Assert.That(player.Health + player.ConfirmedShieldHp, Is.GreaterThan(53103));
    }

    [Test]
    public void P1AsylumRecoversTheNextLegalWeaveAfterOpenerDrift()
    {
        StartP1Source("WHM");PrimeP6Weave();SetP6Clock(10.5f);
        var support=PrepareP6Support();
        Assert.That(support?.Cast.ActionId,Is.EqualTo(3569));
        Assert.That(BeginP6Support(support!),Is.True);
        Assert.That(ReleaseP6Support(support!),Is.True);
        Assert.That(bridge.Snapshot.GetProperty("groundFields").GetArrayLength(),Is.GreaterThan(0));
        Assert.That(bridge.Actions(3569).Single(a=>a.Key=="ASYLUM").Ready,Is.False,"The original cooldown must be spent");
    }

    [TestCase("WHM", 825u)] [TestCase("SCH", 1689u)]
    public void SecondHolyRescueFindsTheActualCriticalMemberAndKeepsHealthyGcds(string job, uint hp)
    {
        StartP1Source(job);
        var world = game.World;
        var player = world.Party.Player!;
        player.SetPosition(source.Position);
        Assert.That(DragonsongFight.HolyTwoRescueTarget(world, source, 30), Is.Null);
        fake.BattleCharas.ActorAt(player.Proxy!.Slot)!.Health = hp;
        Assert.That(DragonsongFight.HolyTwoRescueTarget(world, source, 30), Is.SameAs(player));
        player.SetExactShieldDisplay(this, () => 70000);
        Assert.That(DragonsongFight.HolyTwoRescueTarget(world, source, 30), Is.Null);
    }

    [Test]
    public void SecondHolyLastWeaveProtectsTheWhiteMageAfterPartialRecovery()
    {
        StartP1Source("SCH");
        var world = game.World;
        var patient = world.Party.Player!;
        patient.SetPosition(source.Position);
        var actor = fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!;
        actor.MaxHealth = 53183;
        actor.Health = 31993;
        SetP6Clock(55f);
        Assert.That(DragonsongFight.HolyTwoRescueTarget(world, source, 30), Is.Null);
        SetP6Clock(58.8f);
        Assert.That(DragonsongFight.HolyTwoRescueTarget(world, source, 30), Is.SameAs(patient));
        patient.SetExactShieldDisplay(this, () => 70000);
        Assert.That(DragonsongFight.HolyTwoRescueTarget(world, source, 30), Is.Null);
    }

    [Test]
    public void HolyTwoAquaveilFollowsTheExposedMemberAndKeepsTheReservedTarget()
    {
        StartP1Source("WHM");
        SetP6Clock(56);
        var world = game.World;
        var entry = P6Fight.PlannedP1Support(world, source, out _).Single(e => e.Step.Key == "p1-holy2-aquaveil");
        var scholar = world.Party.Get(PartyRole.ShieldHealer)!;
        var melee = world.Party.Get(PartyRole.MeleeDpsB)!;
        fake.BattleCharas.ActorAt(scholar.Proxy!.Slot)!.Health = 22713;
        fake.BattleCharas.ActorAt(melee.Proxy!.Slot)!.Health = 36287;
        Assert.That(DragonsongFight.HolyTwoAquaveilTarget(world, source, 30), Is.SameAs(scholar));
        var ticket = P6Fight.ReserveP1Support(world, entry, () => true, scholar);
        Assert.That(ticket, Is.Not.Null);
        scholar.SetExactShieldDisplay(this, () => 30000);
        Assert.That(DragonsongFight.HolyTwoAquaveilTarget(world, source, 30), Is.SameAs(melee));
        Assert.That(entry.ReservedRecipient!.Actor, Is.SameAs(scholar));
    }

    [TestCase(0d, 1.005f, true)] [TestCase(.35d, 2.5f, true)]
    [TestCase(0d, 2.51f, false)] [TestCase(0d, -.01f, false)]
    public void ExpedientBeforeHeavensflameSharesTheLastLegalSlotWithBothControllers(double gcd, float remaining, bool urgent)
    {
        var role = PartyRole.ShieldHealer;
        var expedient = new DragonsongFight.P1SupportEntry(new("p1-ref-expedient", 28, 25868, role, 81.5f, 84f), null, 25868);
        var broil = new DragonsongFight.P1SupportEntry(new("broil", 28, 25865, role, 80, 85, ReferenceGcd: 31), null, 25865);
        Assert.That(ClientCombatRuntime.CanFinishP1PreventiveWeave(25868, gcd, remaining), Is.EqualTo(urgent));
        Assert.That(ClientCombatRuntime.OrderP1Support([broil, expedient], gcd, 84f - remaining).First(), Is.SameAs(urgent ? expedient : broil));
    }

    [Test]
    public void PostHolySheltronKeepsOneActualInterventionChargeForHeavensflame()
    {
        StartP1Source("PLD", PartyRole.OffTank);
        SetP6Clock(61);
        var entry = P6Fight.PlannedP1Support(game.World, source, out var now).Single(e => e.Step.Key == "p1-post-holy-sheltron");
        Assert.That(bridge.Resource("OATH_GAUGE"), Is.EqualTo(100));
        Assert.That(P6Fight.EvaluateP1Support(game.World, source, bridge, entry, now, out _), Is.EqualTo(DragonsongFight.P1SupportReadiness.Ready));
        Assert.That(bridge.Press("HOLY_SHELTRON", "spend-one-charge", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("spend-one-charge"), Is.True);
        Assert.That(P6Fight.EvaluateP1Support(game.World, source, bridge, entry, now, out _), Is.EqualTo(DragonsongFight.P1SupportReadiness.Waiting));
        SetP6Clock(83);
        var intervention = P6Fight.PlannedP1Support(game.World, source, out now).Single(e => e.Step.Key == "p1-heavensflame-intervention");
        Assert.That(P6Fight.EvaluateP1Support(game.World, source, bridge, intervention, now, out _), Is.EqualTo(DragonsongFight.P1SupportReadiness.Ready));
        Assert.That(bridge.Resource("OATH_GAUGE"), Is.EqualTo(50));
    }

    [TestCase(7548u,0d,1.286f,true)] [TestCase(7559u,0d,2.51f,false)]
    [TestCase(7548u,0d,1f,true)] [TestCase(7559u,.4,1f,true)]
    [TestCase(7548u,.4,2f,false)] [TestCase(7436u,.4,1f,false)]
    [TestCase(7548u,-1d,1f,false)] [TestCase(7548u,.4,-1f,false)]
    public void P1ExpiringResistanceMayClipOnlyItsBoundedOriginalOpportunity(uint action,double gcd,float deadline,bool expected)
        =>Assert.That(ClientCombatRuntime.CanFinishP1ResistanceWeave(action,gcd,deadline),Is.EqualTo(expected));

    [TestCase(16546u,.4,1f,true)] [TestCase(188u,.4,1f,true)] [TestCase(3569u,.4,1f,true)]
    [TestCase(16546u,0d,1f,false)] [TestCase(16546u,.4,2f,false)] [TestCase(7436u,.4,1f,false)]
    public void P1ExpiringFieldWeaveCannotReplaceAReadyGcdOrClipAnEarlyWindow(uint action,double gcd,float deadline,bool expected)
        =>Assert.That(ClientCombatRuntime.CanFinishP1FieldWeave(action,gcd,deadline),Is.EqualTo(expected));

    [TestCase(25862u, .4, 1f, true)]
    [TestCase(16546u, .3, 2f, true)]
    [TestCase(25862u, 0, 1f, false)]
    [TestCase(25862u, .4, 3f, false)]
    [TestCase(7436u, .4, 1f, false)]
    public void P1RecoveryWeaveOnlyClipsAnExpiringHealingOpportunity(uint action, double gcd, float deadline, bool expected)
        => Assert.That(ClientCombatRuntime.CanFinishP1RecoveryWeave(action, gcd, deadline), Is.EqualTo(expected));

    [TestCase(25862u, .150, 1.803f, true)] [TestCase(25862u, 0d, 2.51f, false)]
    [TestCase(16536u, 0d, 1f, true)] [TestCase(25862u, .3, 1f, true)]
    [TestCase(16545u, .3, 1f, true)] [TestCase(16546u, 0d, 1f, true)]
    [TestCase(16536u, 0d, 2f, false)] [TestCase(3571u, 0d, 1f, false)]
    [TestCase(16536u, -1d, 1f, false)] [TestCase(16536u, double.NaN, 1f, false)]
    public void P1PreventiveWeaveOnlyRescuesAnExpiringMitigation(uint action, double gcd, float deadline, bool expected)
        => Assert.That(ClientCombatRuntime.CanFinishP1PreventiveWeave(action, gcd, deadline), Is.EqualTo(expected));

    [TestCase(136u, 0d, 2f, true)] [TestCase(136u, .4, 2f, true)]
    [TestCase(136u, 0d, 3f, false)] [TestCase(85u, 0d, 1f, false)]
    [TestCase(3571u, 0d, .555f, true)] [TestCase(3571u, .054, .002f, true)]
    [TestCase(3571u, 0d, 1.3f, false)] [TestCase(3571u, double.NaN, 1f, false)]
    [TestCase(3571u, -1d, 1f, false)] [TestCase(3571u, 0d, -1f, false)]
    public void P1BurstWeaveRescuesOnlyExpiringPresenceOfMindOrAssize(uint action, double gcd, float deadline, bool expected)
        => Assert.That(ClientCombatRuntime.CanFinishP1BurstWeave(action, gcd, deadline), Is.EqualTo(expected));

    [Test]
    public void P1PresenceOfMindUsesItsLastOpportunityBeforeStartingAnotherHardcast()
    {
        StartP1Source("WHM"); SetP6Clock(3.9f);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(136));
        Assert.That(BeginP6Support(support!), Is.True);
        Assert.That(ReleaseP6Support(support!), Is.True);
        Assert.That(bridge.Actions(136).Single(a => a.Key == "PRESENCE_OF_MIND").Ready, Is.False);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(5.05f)] [TestCase(47.5f)] [TestCase(91.89f)] [TestCase(93.5f)] [TestCase(94.6f)]
    public void P1AssizeUsesItsExpiringOpportunityBeforeAnotherReadyGcd(float now)
    {
        StartP1Source("WHM"); SetP6Clock(now);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(3571));
        Assert.That(BeginP6Support(support!), Is.True);
        Assert.That(ReleaseP6Support(support!), Is.True);
        Assert.That(bridge.Actions(3571).Single(a => a.Key == "ASSIZE").Ready, Is.False,
            "The original cooldown must be consumed, not a synthetic extra damage event.");
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(39.7f)]
    [TestCase(43f)]
    public void P1FullHealthStillUsesExpiringTemperanceBeforeTheIncomingHit(float at)
    {
        StartP1Source("WHM");
        // The early opportunity uses an open weave. The expiring one can preempt a ready GCD.
        if (at < 40) PrimeP6Weave();
        SetP6Clock(at);
        Assert.That(game.World.Party.AllMembers().All(m => m.Health == m.MaxHealth), Is.True);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(16536));
        Assert.That(BeginP6Support(support!), Is.True);
        Assert.That(ReleaseP6Support(support!), Is.True);
        Assert.That(bridge.Actions(16536).Single(a => a.Key == "TEMPERANCE").Ready, Is.False);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(44.56f, 52, true)]
    [TestCase(44.56f, 100, false)]
    [TestCase(44.95f, 52, false)]
    public void P1SecondAssizeCanPrecedeSlashAfterBellWhenAPartyMemberIsLow(float time, int percent, bool expected)
    {
        StartP1Source("WHM");
        SetP6Clock(43.76f);
        var patient = game.World.Party.Get(PartyRole.CasterDps)!;
        fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth * (uint)percent / 100;
        var bell = PrepareP6Support();
        Assert.That(bell?.Cast.ActionId, Is.EqualTo(25862));
        Assert.That(BeginP6Support(bell!), Is.True);
        Assert.That(ReleaseP6Support(bell!), Is.True);
        AdvanceP6Pet(.8);
        SetP6Clock(time);
        var next = PrepareP6Support();
        Assert.That(next?.Cast.ActionId == 3571, Is.EqualTo(expected));
        if (!expected) return;
        Assert.That(BeginP6Support(next!), Is.True);
        Assert.That(ReleaseP6Support(next!), Is.True);
        Assert.That(bridge.Actions(3571).Single(a => a.Key == "ASSIZE").Ready, Is.False);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [Test]
    public void P1BellCanUseTheRemainingWeaveAfterAnOriginalHealingCast()
    {
        StartP1Source("WHM");
        PrimeP6Weave();
        AdvanceP6Pet(1.2);
        SetP6Clock(44);
        foreach (var member in game.World.Party.AllMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 2;
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(25862));
        Assert.That(BeginP6Support(support!), Is.True);
        Assert.That(ReleaseP6Support(support!), Is.True);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(true)] [TestCase(false)]
    public void SelectedDsrDowntimeSpendsActualLiliesToEarnMisery(bool selected)
    {
        Start("WHM");
        game.World.Numbers = DragonsongNumbers.For("P2");
        P6Fight.SourceOwnsActions = selected;
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("DIA", "lily-combat", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("lily-combat"), Is.True);
        AdvanceP6Pet(61);
        boss.SetTargetable(false);
        Assert.That(bridge.Resource("LILLIES"), Is.EqualTo(3));
        for (var spent = 0; spent < 3; spent++)
        {
            var support = PrepareP6Support();
            if (!selected)
            {
                Assert.That(support?.Cast.ActionId, Is.Not.EqualTo(16534u));
                Assert.That(bridge.Resource("LILLIES"), Is.EqualTo(3));
                return;
            }
            Assert.That(support?.Cast.ActionId, Is.EqualTo(16534u));
            Assert.That(BeginP6Support(support!), Is.True);
            Assert.That(ReleaseP6Support(support!), Is.True);
            AdvanceP6Pet(3);
            Assert.That(bridge.Resource("LILLIES"), Is.EqualTo(2 - spent));
        }
        Assert.That(bridge.Actions(16535).Single(a => a.Key == "AFFLATUS_MISERY").Ready, Is.True);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(56.5f, 25751u, 2678)]
    [TestCase(80f, 44u, 89)]
    [TestCase(86f, 25751u, 2678)]
    [TestCase(95f, 40u, 87)]
    [TestCase(120f, 25751u, 2678)]
    [TestCase(112f, 7531u, 1191)]
    public void P1TankMaintenanceUsesOriginalAbilityAndCooldown(float at, uint action, int status)
    {
        StartP1Source("WAR");
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("HEAVY_SWING", "maintenance-gcd", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("maintenance-gcd"), Is.True);
        AdvanceP6Pet(.8);
        SetP6Clock(at);
        var support = PrepareP6Support();
        if (support?.Cast.ActionId is 7548 or 7535)
        {
            Assert.That(BeginP6Support(support), Is.True);
            Assert.That(ReleaseP6Support(support), Is.True);
            AdvanceP6Pet(.8);
            support = PrepareP6Support();
        }
        Assert.That(support?.Cast.ActionId, Is.EqualTo(action));
        Assert.That(BeginP6Support(support!), Is.True);
        Assert.That(ReleaseP6Support(support!), Is.True);
        AdvanceP6Pet(1);
        Assert.That(source.FindStatus((ushort)status, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Actions(action).Any(a => a.Ready), Is.False);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [Test]
    public void SelectedPresetWeaponConfirmsAnActualSwingUsingTheConfiguredModelsHitStats()
    {
        StartP1Source("WAR");
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        Assert.That(bridge.AutoProfileId, Is.EqualTo(CombatAutoSettlement.Level90));
        Assert.That(bridge.AutoApplicationProfile, Is.EqualTo(CombatJobModelBridge.AutoApplication90));
        source.SetPosition(boss.Position);
        Assert.That(bridge.Press("HEAVY_SWING", "weapon-engage", [target!]), Is.True);
        bridge.SetAutoTarget(target);
        bridge.Advance(5, true);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(bridge.SettledAutoHits, Is.GreaterThan(0));
        Assert.That(bridge.ConfirmedAutoApplications, Is.EqualTo(bridge.SettledAutoHits));
    }

    [TestCase("player")]
    [TestCase("npc:ShieldHealer")]
    public void SelectedDsrPeriodicDamageUsesItsOwnStreamForPresetSeats(string seat)
    {
        Assert.That(NpcCombatPresets.TryGet(28, out var preset), Is.True);
        var player = seat == "player";
        var job = CombatSyncedJob.Preset90(preset!, [28], player);
        var random = new Rng(1079).Fork(seat);
        var context = job.Settlement(random.Fork);
        Assert.That(context.PeriodicProfileId, Is.EqualTo(CombatPeriodicSettlement.Level90));
        Assert.That(context.PeriodicDamageRoll, Is.Not.Null);
        Assert.That(context.PeriodicHealingRoll != null, Is.EqualTo(player));
        Assert.That(context.HealingProfileId, Is.EqualTo(player ? CombatHealingSettlement.Level90 : null));
        Assert.That(context.AutoProfileId, Is.EqualTo(player ? CombatAutoSettlement.Level90 : null));
        var ticks = random.Fork("ticks");
        for (var i = 0; i < 3; i++)
        {
            context.Roll();
            context.PeriodicHealingRoll?.Invoke();
            Assert.That(context.PeriodicDamageRoll!(), Is.EqualTo(CombatHitRolls.Draw(ticks.NextDouble)));
        }
    }

    [TestCase(2f, false)]
    [TestCase(4f, true)]
    [TestCase(100f, false)]
    [TestCase(165f, true)]
    public void MonkCanWeaveThordanMedicineInEitherRecordedWindow(float clock, bool expected)
    {
        Assert.That(ClientCombatRuntime.DsrMedicineWindow("P2", 20, clock, (0, float.MaxValue), true), Is.EqualTo(expected));
    }

    [Test]
    public void SelectedDsrMedicineBaselineIsProvisionedBeforeTheFirstNpcSchedulerTick()
    {
        Start("WAR");
        game.World.Numbers = DragonsongNumbers.For("P1");
        P6Fight.SourceOwnsActions = false;
        Assert.That(owned.TryBind(game.Player!, out var player), Is.True);
        Assert.That(NpcCombatPresets.TryGet(22, out var preset), Is.True);
        CombatJobModelBridge Player(bool selected) => runtime.CreatePlayerModel(player!, CombatJobCatalog.Find(22)!,
            preset!, preset!.Profile, actual: null, mnk100: null, selectedDsr90: runtime.UsesSynchronized90(90, selected));
        var direct = typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!;
        direct.SetValue(runtime, true);
        using (var selected = Player(true))
        {
            Assert.That(P6Fight.SourceOwnsActions, Is.False);
            Assert.That(selected.QuickMedicineItem, Is.EqualTo(39727u));
            Assert.That(selected.PeriodicProfileId, Is.EqualTo(CombatPeriodicSettlement.Level90));
        }
        using (var directOnly = Player(false))
        {
            Assert.That(directOnly.NumericProfileId, Is.EqualTo(CombatHitSettlement.Level90));
            Assert.That(directOnly.PeriodicProfileId, Is.Null);
            Assert.That(directOnly.QuickMedicineItem, Is.Zero);
        }
        direct.SetValue(runtime, false);
        using var unselected = Player(false);
        Assert.That(unselected.NumericProfileId, Is.Null);
        Assert.That(unselected.QuickMedicineItem, Is.Zero);
    }

    [TestCase(22u, false)]
    [TestCase(34u, false)]
    [TestCase(23u, false)]
    [TestCase(25u, false)]
    [TestCase(21u, true)]
    [TestCase(28u, true)]
    public void DsrMedicineReservesDamageSeatsForThordan(uint job, bool useDuringRescue)
    {
        Assert.That(ClientCombatRuntime.DsrMedicineWindow("P4.5", job, 21, (14, float.MaxValue)), Is.EqualTo(useDuringRescue));
        Assert.That(ClientCombatRuntime.DsrMedicineWindow("P5", job, 2, (0, 5)), Is.True);
        Assert.That(ClientCombatRuntime.DsrMedicineWindow("P5", job, 45, (0, 15)), Is.False);
        Assert.That(ClientCombatRuntime.DsrMedicineWindow("P5", job, 58, (0, 2)), Is.True);
        Assert.That(ClientCombatRuntime.DsrMedicineWindow("P2", job, 2, (0, 5)), Is.False);
    }

    [Test]
    public void FinalMedicineBecomesUsableAfterLandingDoseEvenWhenTheLastBuffHasExpired()
    {
        StartP1Source("WAR");
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P6"));
        Assert.That(bridge.TryUseDsrMedicine(), Is.True);
        for (var i = 0; i < 8; i++) bridge.Advance(30, false);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7"));
        bool Window(bool last) => ClientCombatRuntime.DsrMedicineWindow("P7", 21, 196, (0, float.MaxValue), true, last);
        Assert.That(Window(false), Is.False);
        Assert.That(Window(true), Is.True);
        Assert.That(bridge.TryUseDsrMedicine(), Is.False);
        bridge.Advance(30, false);
        Assert.That(Window(true) && bridge.TryUseDsrMedicine(), Is.True);
        bridge.Advance(1, false);
        Assert.That(bridge.Resource("TINCTURE"), Is.EqualTo(1));
        Assert.That(bridge.TryUseDsrMedicine(), Is.False);
    }

    [Test]
    public void SelectedDsrMedicineUsesOriginalDurationAndCooldownAcrossPhaseChanges()
    {
        StartP1Source("WAR");bridge.BossModWindow=DragonsongCombatWindows.Apply(new(Phase:"P1"));
        Assert.That(bridge.TryUseDsrMedicine(),Is.True);
        Assert.That(bridge.TryUseDsrMedicine(),Is.False,"Repeated scheduler ticks must not consume another potion");
        bridge.Advance(1,false);Assert.That(bridge.Resource("TINCTURE"),Is.EqualTo(1));
        var ordinary=bridge.Actions().Single(a=>a.Key=="HEAVY_SWING");
        Assert.That(ordinary.Ready,Is.True,"Medicine must release the original action lock");
        owned.TryBind(boss,out var enemy);var before=boss.Health;
        Assert.That(bridge.Press("HEAVY_SWING","medicine-hit",[enemy!],false,true),Is.True);
        Assert.That(bridge.CompleteInput("medicine-hit"),Is.True);
        bridge.Advance(2,false);
        Assert.That(boss.Health,Is.LessThan(before));Assert.That(bridge.SettledDirectHits,Is.GreaterThan(0));
        Assert.That(bridge.Faulted,Is.False,bridge.Failure);
        bridge.Advance(28,false);Assert.That(bridge.Resource("TINCTURE"),Is.Zero);
        bridge.BossModWindow=DragonsongCombatWindows.Apply(new(Phase:"P2"));Assert.That(bridge.TryUseDsrMedicine(),Is.False);
        for(var i=0;i<8;i++)bridge.Advance(30,false);Assert.That(bridge.TryUseDsrMedicine(),Is.True);
        Assert.That(bridge.Faulted,Is.False,bridge.Failure);
    }

    [Test]
    public void SelectedDsrLimitBreakDoesNotOwnOrdinarySourceJobState()
    {
        StartP1Source("DRG");
        var actions=bridge.Actions();
        var lb=actions.First(a=>a.Kind=="limitbreak");
        Assert.That(ClientCombatRuntime.SourceOwnsPlayerAction(lb,true),Is.False);
        Assert.That(ClientCombatRuntime.SourceOwnsPlayerAction(lb,false),Is.True);
        Assert.That(actions.Where(a=>a.Kind!="limitbreak").All(a=>ClientCombatRuntime.SourceOwnsPlayerAction(a,true)),Is.True);
        bridge.Advance(10,false);
        Assert.That(bridge.Actions().Single(a=>a.Key=="TRUE_THRUST").Ready,Is.True);
    }

    [Test]
    public void P1IncomingHitOverridesReferenceDamageGcdForLivingInjuredParty()
    {
        StartP1Source("WHM", PartyRole.RegenHealer);SetP6Clock(18);
        foreach(var member in game.World.Party.AllMembers())
        {
            var proxy = fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            Assert.That(NpcCombatPresets.TryGet(proxy.ClassJob, out var preset), Is.True);
            proxy.MaxHealth = preset!.MaxHealth;
            proxy.Health = proxy.MaxHealth * 70 / 100;
        }
        Assert.That(P6Fight.P1ReferenceRecoveryRequired(game.World,source,bridge),Is.True);
        var support=PrepareP6Support();
        Assert.That(support,Is.Not.Null);
        Assert.That(support!.Cast.ActionId, Is.EqualTo(124), "Keep both scheduled Raptures for the stack.");
        var action=bridge.Actions(support!.Cast.ActionId).Single(a=>a.ActionId==support.Cast.ActionId);
        Assert.That(action.HealingPotency>0||action.AbsoluteHealing||action.OverTime.EnumerateArray().Any(e=>e.GetProperty("healing").GetBoolean()),Is.True,action.Key);
        var patients = game.World.Party.AllMembers().Where(member => !DamageCheck.IsTank(member))
            .Select(member => (Member: member, Before: member.Health)).ToArray();
        Assert.That(BeginP6Support(support), Is.True);
        AdvanceP6Pet(support.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(support), Is.True);
        AdvanceP6Pet(1);
        foreach (var patient in patients)
            Assert.That(patient.Member.Health, Is.GreaterThan(patient.Before), $"Medica missed {patient.Member.EntityId}");
    }

    [TestCase(0, false, false)]
    [TestCase(2, false, false)]
    [TestCase(3, true, false)]
    [TestCase(3, false, true)]
    public void P1IncomingHitPreservesAttackWithoutThreeReachableUncoveredPatients(int injured, bool distant, bool shielded)
    {
        StartP1Source("WHM", PartyRole.RegenHealer);
        SetP6Clock(18);
        var nonTanks = game.World.Party.AllMembers().Where(member => !DamageCheck.IsTank(member))
            .OrderByDescending(member => ReferenceEquals(member, source)).Take(injured).ToArray();
        foreach (var member in game.World.Party.AllMembers())
        {
            var proxy = fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            Assert.That(NpcCombatPresets.TryGet(proxy.ClassJob, out var preset), Is.True);
            proxy.MaxHealth = preset!.MaxHealth;
            proxy.Health = nonTanks.Contains(member) ? proxy.MaxHealth * 70 / 100 : proxy.MaxHealth;
        }
        if (distant) nonTanks[^1].SetPosition(source.Position + Vector3.UnitX * 40f);
        if (shielded) nonTanks[^1].SetExactShieldDisplay(this, () => nonTanks[^1].MaxHealth / 2);
        var metadata = typeof(ClientCombatRuntime).GetMethod("NpcModelActionMetadata", Private)!;
        CombatJobActionMetadata? Metadata(uint id) => (CombatJobActionMetadata?)metadata.Invoke(runtime, [source, id]);
        var recovery = typeof(ClientCombatRuntime).GetMethod("P1RecoveryBeforeImpact", Private)!
            .Invoke(runtime, [source, bridge, (Func<uint, CombatJobActionMetadata?>)Metadata, 18f, false]);
        Assert.That(recovery, Is.Null);
    }

    [TestCase("WHM")] [TestCase("SCH")]
    public void P1SecondHolyRecoveryStartsAfterActualGroupDamageBeforeTheLastSixSeconds(string job)
    {
        StartP1Source(job);SetP6Clock(52.2f);
        foreach(var member in game.World.Party.AllMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health=member.MaxHealth*60/100;
        Assert.That(P6Fight.P1NextSupportHit(game.World),Is.GreaterThan(6));
        Assert.That(P6Fight.P1ReferenceRecoveryRequired(game.World,source,bridge),Is.True);
        foreach(var member in game.World.Party.AllMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health=member.MaxHealth;
        Assert.That(P6Fight.P1ReferenceRecoveryRequired(game.World,source,bridge),Is.False);
    }

    [TestCase("WAR", "HEAVY_SWING", 21f, 43u, 409)]
    [TestCase("PLD", "FAST_BLADE", 65f, 30u, 82)]
    public void P1PlannedTankInvulnerabilityUsesOriginalGcdCooldownAndActualIncomingHp(string job, string gcd, float time, uint action, int status)
    {
        var role = job == "WAR" ? PartyRole.MainTank : PartyRole.OffTank;
        StartP1Source(job, role);
        Assert.That(role, Is.EqualTo(time < 30f ? DragonsongFight.P1BashTank(game.World) : DragonsongFight.P1ExecutionTank(game.World)));
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press(gcd, "p1-tank-gcd", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("p1-tank-gcd"), Is.True);
        AdvanceP6Pet(.8);
        SetP6Clock(time);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(action));
        Assert.That(BeginP6Support(support!), Is.True);
        Assert.That(ReleaseP6Support(support!), Is.True);
        AdvanceP6Pet(1);
        Assert.That(source.FindStatus((ushort)status, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Actions(action).Any(a => a.Ready), Is.False, "The original long recast must be consumed");
        game.GodMode = false;
        source.SetPosition(new Vector3(11, 0, -5.5f));
        var before = source.Health;
        Assert.That(time < 30f ? boss.TryResolveAndReleaseNow(DragonsongP1Actions.HolyShieldBash, source)
            : boss.TryResolveAndReleaseNow(DragonsongP1Actions.Execution, source.Position), Is.True);
        AdvanceP6Pet(1.5);
        Assert.That(source.IsAlive(), Is.True);
        Assert.That(source.Health, job == "WAR" ? Is.EqualTo(1u) : Is.EqualTo(before));
        TestContext.Out.WriteLine(JsonSerializer.Serialize(P6Fight.P1SupportSnapshot));
    }

    [Test]
    public void P1PlannedBellNeedsOriginalWeaveAndConfirmedInputBeforeHealing()
    {
        StartP1Source("WHM", PartyRole.RegenHealer);
        SetP6Clock(42.45f);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(25862), "The planned Bell must leave a ready offensive GCD available");
        PrimeP6Weave();
        SetP6Clock(43.8f);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(25862));
        Assert.That(BeginP6Support(support!), Is.True);
        runtime.CancelPrepared(source, support!.Cast);
        AdvanceP6Pet(1);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 25862), Is.False);
        var entries = JsonSerializer.SerializeToElement(P6Fight.P1SupportSnapshot).GetProperty("Entries").EnumerateArray();
        Assert.That(entries.Single(e => e.GetProperty("Key").GetString() == "p1-ref-bell").GetProperty("State").GetString(), Is.Not.EqualTo("CommandConfirmed"));
    }

    [Test]
    public void P1PendingSupportCannotReplayAfterOriginalActorDies()
    {
        StartP1Source("WHM"); PrimeP6Weave(); SetP6Clock(44);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(25862));
        Assert.That(BeginP6Support(support!), Is.True);
        source.OnKilled(false);
        Assert.That(ReleaseP6Support(support!), Is.False);
        Assert.That(P6Fight.PlannedP1Support(game.World, source, out _), Is.Empty);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 25862), Is.False);
    }

    [TestCase(.0, false)] [TestCase(.7, false)] [TestCase(.71, true)] [TestCase(1.2, true)]
    public void P1SupportRequiresRoomForTheOriginalAbilityLock(double gcd, bool expected)
        => Assert.That(ClientCombatRuntime.CanWeaveP1Support(gcd), Is.EqualTo(expected));

    [Test]
    public void PlannedModelInputIsDiscardedWhenItsTargetMovesOutOfRange()
    {
        StartP1Source("PLD");
        source.SetPosition(Vector3.Zero);
        boss.SetPosition(new Vector3(2, 0, 0));
        var action = bridge.Actions(9).Single(a => a.Key == "FAST_BLADE");
        Assert.That(runtime.BuildModelPlan(source, boss, bridge, action, false, out var cast), Is.True);
        source.SetPosition(new Vector3(-10, 0, 0));
        var attempt = new PartySupportPlan(boss, cast!);
        Assert.That(BeginP6Support(attempt), Is.False);
        runtime.CancelPrepared(source, cast!);
        Assert.That(runtime.RotationTrace, Is.Empty);
        source.SetPosition(Vector3.Zero);
        Assert.That(runtime.BuildModelPlan(source, boss, bridge, action, false, out var retry), Is.True);
        var current = new PartySupportPlan(boss, retry!);
        Assert.That(BeginP6Support(current) && ReleaseP6Support(current), Is.True);
        AdvanceP6Pet(2);
        Assert.That(runtime.RotationTrace.Single().ActionId, Is.EqualTo(9));
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(false)] [TestCase(true)]
    public void P1AreaDeliveryUsesActualCircleMembershipAndOriginalSecondaryDamage(bool outside)
    {
        StartP1Source("WHM");
        boss.SetPosition(new Vector3(4, 0, 0));
        var second = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
        fake.Frame(.01f, game.Tick);
        second.SetPosition(new Vector3(outside ? 40 : -4, 0, 0));
        var before = new[] { boss.Health, second.Health };
        var skill = bridge.Actions(3571).Single(a => a.Key == "ASSIZE");
        Assert.That(runtime.BuildModelPlan(source, boss, bridge, skill, false, out var cast), Is.True);
        var plan = cast!;
        // DragonsongPartyCombat releases self-centred dual effects on the
        // caster. The enemies below remain the damage recipients.
        Assert.That(plan.PreparedTarget, Is.SameAs(source));
        var support = new PartySupportPlan(plan.PreparedTarget!, plan);
        Assert.That(BeginP6Support(support), Is.True);
        Assert.That(ReleaseP6Support(support), Is.True);
        AdvanceP6Pet(2);
        Assert.That(boss.Health, Is.LessThan(before[0]));
        Assert.That(second.Health, outside ? Is.EqualTo(before[1]) : Is.LessThan(before[1]));
        var hits = fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == 3571)
            .SelectMany(e => e.Effect.Targets ?? []).Where(t => t.Id == boss.GameObjectId || t.Id == second.GameObjectId).Select(t => t.Id).ToArray();
        Assert.That(hits.Distinct().Count(), Is.EqualTo(outside ? 1 : 2));
        Assert.That(hits.First(), Is.EqualTo(boss.GameObjectId));
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(25781u)]
    [TestCase(25782u)]
    public void P1NamikiriHitsBothKnightsOnlyInsideItsForwardSector(uint action)
    {
        StartP1Source("DRG");
        source.SetPosition(Vector3.Zero);
        boss.SetPosition(new Vector3(5, 0, 0));
        var second = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
        fake.Frame(.01f, game.Tick);
        var cone = new CombatJobActionMetadata(action, 8, 1, CastType: 3, EffectRange: 8);
        foreach (var offset in new[] { new Vector3(4, 0, 4), new Vector3(8 + second.HitboxRadius * .5f, 0, 0) })
        {
            second.SetPosition(offset);
            Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, cone, 0), Is.EqualTo(new[] { boss, second }));
        }
        foreach (var offset in new[] { new Vector3(-8, 0, 0), new Vector3(0, 0, 12), new Vector3(9 + second.HitboxRadius, 0, 0) })
        {
            second.SetPosition(offset);
            Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, cone, 0), Is.EqualTo(new[] { boss }));
        }
    }

    [Test]
    public void P1AreaMembershipKeepsPrimaryFirstAndExcludesWrongSideOrUnavailableKnight()
    {
        StartP1Source("DRG");
        boss.SetPosition(new Vector3(8, 0, 0));
        var second = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
        fake.Frame(.01f, game.Tick);
        var line = new CombatJobActionMetadata(3555, 15, 1, CastType: 4, EffectRange: 15);
        second.SetPosition(new Vector3(12, 0, 1));
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, line, 4), Is.EqualTo(new[] { boss, second }));
        second.SetPosition(new Vector3(-5, 0, 0));
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, line, 4), Is.EqualTo(new[] { boss }));
        second.SetPosition(new Vector3(12, 0, 8));
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, line, 4), Is.EqualTo(new[] { boss }));
        var original = source.Position;
        source.SetPosition(boss.Position + new Vector3(0, 0, line.EffectRange + boss.HitboxRadius + 1));
        second.SetTargetable(false);
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, line, 4), Is.Empty);
        source.SetPosition(original);
        second.SetPosition(new Vector3(12, 0, 0)); second.SetTargetable(false);
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, line, 4), Is.EqualTo(new[] { boss }));
        P6Fight.SourceOwnsP1Support = false;
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, line, 4), Is.Empty);
    }
}
