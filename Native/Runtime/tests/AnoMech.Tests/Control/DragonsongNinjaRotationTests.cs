using System.Collections;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private sealed class NinjaRotationResolver(DragonsongSourcePlannedActionsTests fixture) : IPartyCombatResolver
    {
        public bool OwnsRequiredActions => true;
        public readonly List<(float Time, string Key, uint Id, decimal Mudra, decimal Ninki, decimal Kaze, bool Moving, double ModelTime)> Began = [];
        public int Completed;

        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out PartyCastPlan? plan)
        {
            object?[] args = [source, target, preset, null];
            var result = (bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModel", Private)!.Invoke(fixture.runtime, args)!;
            plan = (PartyCastPlan?)args[3];
            return result;
        }
        public bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out PartySupportPlan? plan)
        {
            object?[] args = [source, preset, null];
            var result = (bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(fixture.runtime, args)!;
            plan = (PartySupportPlan?)args[2];
            return result;
        }
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, PartyCastPlan plan)
        {
            var plans = (IDictionary)typeof(ClientCombatRuntime).GetField("modelPlans", Private)!.GetValue(fixture.runtime)!;
            var prepared = plans[plan]!;
            var action = (CombatJobModelAction)prepared.GetType().GetProperty("Action")!.GetValue(prepared)!;
            var mudra = fixture.bridge.Resource("MUDRA");
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("BeginModel", Private)!.Invoke(fixture.runtime, [source, plan])!;
            if (accepted) Began.Add((world.Events.Elapsed, action.Key, action.ActionId, mudra,
                fixture.bridge.Resource("NINKI"), fixture.bridge.Resource("KAZEMATOI"),
                source.MoveDestination is { } destination && Vector3.DistanceSquared(source.Position, destination) > .01f,
                fixture.bridge.Snapshot.GetProperty("time").GetDouble()));
            return accepted;
        }
        public void CancelPrepared(SimPartyNpc source, PartyCastPlan plan) => fixture.runtime.CancelPrepared(source, plan);
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
            => throw new InvalidOperationException();
        public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, PartyCastPlan plan)
            => Release(source, target, plan);
        public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, PartyCastPlan plan)
            => Release(source, target, plan);
        private bool Release(SimPartyNpc source, SimCharacter target, PartyCastPlan plan)
        {
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("ResolveModel", Private)!.Invoke(fixture.runtime, [source, target, plan])!;
            if (accepted) Completed++;
            return accepted;
        }
    }

    private NinjaRotationResolver StartNinjaRotation()
    {
        Start("NIN");
        Assert.That(DragonsongFight.Of(game.World), Is.Not.Null);
        var rotation = new NinjaRotationResolver(this);
        combat = new DragonsongPartyCombat(rotation);
        combat.Update(game.World);
        return rotation;
    }

    [Test]
    public void NinjaP3PreservesTheSecondSignAndReleasesFumaIfItStaysUnavailable()
    {
        Start("NIN");
        Assert.That(owned.TryBind(boss, out var enemy), Is.True);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3"));
        Assert.That(bridge.Press("TEN", "first-sign", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("first-sign"), Is.True);
        CombatJobModelAction? Choose(bool blockChi) => CombatNinja90Rotation.Select(CombatNinja90Rotation.Profile90,
            bridge, enemy!, bridge.NativeMetadata, a => blockChi && a.Key == "CHI");
        bridge.Advance(.8);
        Assert.That(Choose(false)?.Key, Is.EqualTo("CHI"));
        Assert.That(Choose(true), Is.Null);
        bridge.Advance(1.6);
        Assert.That(Choose(false)?.Key, Is.EqualTo("CHI"));
        Assert.That(Choose(true)?.Key, Is.EqualTo("FUMA_SHURIKEN"));
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7"));
        Assert.That(Choose(true), Is.Null);
    }

    [TestCase("SCH", false)] [TestCase("SCH", true)]
    [TestCase("WHM", false)] [TestCase("WHM", true)]
    public void SelectedP7CasterForecastAvoidsHardcastsBeforeImmediateMovement(string job, bool shortWindow)
    {
        Start(job); owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press(job == "SCH" ? "BIOLYSIS" : "DIA", "dot", [enemy!]), Is.True);
        bridge.Advance(3);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7", MaxCastTime: shortWindow ? .2f : 5f));
        var choice = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90,
            bridge, enemy!, bridge.NativeMetadata, a => a.Kind == "ability" || a.Key == "AFFLATUS_MISERY");
        Assert.That(choice?.Key, Is.EqualTo(shortWindow ? job == "SCH" ? "RUIN_II" : null : job == "SCH" ? "BROIL_IV" : "GLARE_III"));
    }

    [TestCase("P1", 20f, "ENPI")]
[TestCase("P1", 2f, "HAKAZE")]
[TestCase("P1.5", 20f, "ENPI")]
[TestCase("P1.5", 2f, "HAKAZE")]
[TestCase("P2", 20f, "ENPI")]
[TestCase("P2", 2f, "HAKAZE")]
[TestCase("P3", 20f, "ENPI")]
[TestCase("P3", 2f, "HAKAZE")]
[TestCase("P4", 20f, "ENPI")]
[TestCase("P4", 2f, "HAKAZE")]
[TestCase("P4.5", 20f, "ENPI")]
[TestCase("P4.5", 2f, "HAKAZE")]
[TestCase("P5", 20f, "ENPI")]
[TestCase("P5", 2f, "HAKAZE")]
[TestCase("P6", 20f, "ENPI")]
[TestCase("P6", 2f, "HAKAZE")]
[TestCase("P7", 20f, "ENPI")]
[TestCase("P7", 2f, "HAKAZE")]
    public void SelectedDsrSamuraiUsesEnpiOnlyOutsideActualMeleeReach(string phase,float distance, string expected)
    {
        Start("SAM");
        source.SetPosition(System.Numerics.Vector3.Zero);
        boss.SetPosition(new System.Numerics.Vector3(distance, 0, 0));
        owned.TryBind(boss, out var enemy);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase));
        var choice = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90,
            bridge, enemy!, bridge.NativeMetadata, a => a.Kind == "ability");
        Assert.That(choice?.Key, Is.EqualTo(expected));
        Assert.That(bridge.Press(choice!.Key, "range-filler", [enemy!]), Is.True);
        bridge.Advance(3);
        Assert.That(bridge.Faulted, Is.False);
    }

    [TestCase(.79f, false)] [TestCase(.81f, true)]
    public void SelectedSamuraiCastForecastHonorsItsOriginalSlideWindow(float stationary, bool fits)
    {
        Start("SAM"); owned.TryBind(boss, out var enemy);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7"));
        Assert.That(bridge.Press("MEIKYO_SHISUI", "prepare", [actor], healing: true), Is.True);
        bridge.Advance(.8);
        Assert.That(bridge.Press("GEKKO", "getsuforDot", [enemy!]), Is.True);
        bridge.Advance(3);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7", MaxCastTime: stationary));
        var choice = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90,
            bridge, enemy!, bridge.NativeMetadata);
        Assert.That(choice?.Key == "HIGANBANA", Is.EqualTo(fits));
    }

    [Test]
    public void SelectedSamuraiKeepsOneSenForItsDotWhileMovementPreventsTheCast()
    {
        Start("SAM"); owned.TryBind(boss, out var enemy);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7"));
        Assert.That(bridge.Press("MEIKYO_SHISUI", "prepare", [actor], healing: true), Is.True);
        bridge.Advance(.8);
        Assert.That(bridge.Press("GEKKO", "getsuforDot", [enemy!]), Is.True);
        bridge.Advance(3);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7", MaxCastTime: 0));
        var choice = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90,
            bridge, enemy!, bridge.NativeMetadata);
        Assert.That(choice?.Key, Is.Not.AnyOf("GEKKO", "KASHA", "YUKIKAZE", "HIGANBANA", "HAKAZE", "JINPU", "SHIFU"));
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7"));
        choice = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90,
            bridge, enemy!, bridge.NativeMetadata);
        Assert.That(choice?.Key, Is.EqualTo("HIGANBANA"));
    }

    [TestCase("P2")] [TestCase("P7")]
    public void SelectedSamuraiPreparesMeikyoBeforeItsUnbuffedOpeningCombo(string phase)
    {
        Start("SAM"); owned.TryBind(boss, out var enemy);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase));
        var choice = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90,
            bridge, enemy!, bridge.NativeMetadata);
        Assert.That(choice?.Key, Is.EqualTo("MEIKYO_SHISUI"));
        Assert.That(bridge.Press(choice!.Key, "opening", [actor], healing: true), Is.True);
        bridge.Advance(.8);
        choice = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90,
            bridge, enemy!, bridge.NativeMetadata);
        Assert.That(choice?.Key, Is.EqualTo("GEKKO"));
    }

    [TestCase("P2")]
    [TestCase("P7")]
    public void SelectedSamuraiMeikyoBuildsDistinctSenInsteadOfOverwritingOne(string phase)
    {
        Start("SAM"); owned.TryBind(boss, out var enemy);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase));
        Assert.That(bridge.Press("MEIKYO_SHISUI", "prepare", [actor], healing: true), Is.True);
        bridge.Advance(.8);
        foreach (var key in new[] { "GEKKO", "KASHA", "YUKIKAZE", "MIDARE_SETSUGEKKA" })
        {
            var choice = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90,
                bridge, enemy!, bridge.NativeMetadata, a => a.Key is "HIGANBANA" or "OGI_NAMIKIRI");
            Assert.That(choice?.Key, Is.EqualTo(key));
            Assert.That(bridge.Press(key, key, [enemy!]), Is.True);
            bridge.Advance(3);
        }
        Assert.That(bridge.Resource("GETSU") + bridge.Resource("KA_SEN") + bridge.Resource("SETSU"), Is.Zero);
    }

    [TestCase(0.0, false)]
    [TestCase(0.7, true)]
    [TestCase(1.7, false)]
    public void P7NinjaWeavesOnlyInsideTheRemainingGcdBudget(double afterGcd, bool ability)
    {
        Start("NIN");
        owned.TryBind(boss, out var enemy);
        for (var i = 0; i < 10; i++)
        {
            Assert.That(bridge.Press("SPINNING_EDGE", "prepare" + i, [enemy!]), Is.True);
            bridge.Advance(3);
        }
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7"));
        if (afterGcd > 0)
        {
            Assert.That(bridge.Press("SPINNING_EDGE", "budget", [enemy!]), Is.True);
            bridge.Advance(afterGcd);
        }
        var choice = CombatNinja90Rotation.Select(CombatNinja90Rotation.Profile90, bridge, enemy!, bridge.NativeMetadata, a => a.Key == "DOKUMORI");
        Assert.That(choice?.Kind == "ability", Is.EqualTo(ability), choice?.Key);
        if (ability) Assert.That(choice!.Key, Is.EqualTo("BUNSHIN"));
        Assert.That(bridge.Resource("BUNSHIN"), Is.Zero, "Selection must not spend resources.");
    }

    [TestCase("DRG", "BATTLE_LITANY", true)]
    [TestCase("DRG", "BATTLE_LITANY", false)]
    [TestCase("NIN", "DOKUMORI", false)]
    public void P7SharedRaidWindowIncludesPlayersAndSeparatesDuplicateLitany(string job, string key, bool player)
    {
        Start(job);
        var fight = DragonsongFight.Of(game.World)!.EnterPhase("P7", [], []);
        fight.SetFinalOutputDeadline(210);
        typeof(DragonsongFight).GetField("finalRaidWindows", Private)!.SetValue(fight, new float[] { 2.5f, 122.5f });
        var action = bridge.Actions().Single(a => a.Key == key);
        var caster = player ? (SimCharacter)game.World.Party.Player! : source;
        var jobId = (byte)(job == "DRG" ? 22 : 30);
        DragonsongFight.Clock(game.World, 0); game.Events.Tick(0);
        Assert.That(fight.PartyPlanHolds(game.World, caster, jobId, action, bridge), Is.True);
        DragonsongFight.Clock(game.World, 3); game.Events.Tick(0);
        var duplicate = player && job == "DRG";
        Assert.That(fight.PartyPlanHolds(game.World, caster, jobId, action, bridge), Is.EqualTo(duplicate));
        if (duplicate)
        {
            DragonsongFight.Clock(game.World, 23); game.Events.Tick(0);
            Assert.That(fight.PartyPlanHolds(game.World, caster, jobId, action, bridge), Is.False);
            caster.AddStatus(786, 20, sourceObject: source.GameObjectId);
            Assert.That(fight.PartyPlanHolds(game.World, caster, jobId, action, bridge), Is.True);
            caster.RemoveStatus(786, source.GameObjectId);
            Assert.That(fight.PartyPlanHolds(game.World, caster, jobId, action, bridge), Is.False);
        }
        Assert.That(bridge.Actions().Single(a => a.Key == key).Ready, Is.True);
    }

    [TestCase(false)][TestCase(true)]
    public void SelectedNinja90RotationUsesRealMudrasBurstResourcesAndBothComboFinishers(bool moving)
    {
        var rotation = StartNinjaRotation();
        for (var i = 0; i < 180; i++)
        {
            if (moving) source.MoveTo(new Vector3(source.Position.X >= 0 ? -1 : 1, 0, 0), .05f);
            Step(.5);
            Assert.That(bridge.Resource("BUNNY"), Is.Zero, string.Join(" ", rotation.Began.Select(r => r.Key)));
        }
        var keys = rotation.Began.Select(row => row.Key).ToArray();
        Assert.That(keys.Take(4), Is.EqualTo(new[] { "TEN", "CHI", "JIN", "SUITON" }));
        foreach (var key in new[] { "TRICK_ATTACK", "DOKUMORI", "BUNSHIN", "KASSATSU", "HYOSHO_RANRYU",
                     "RAITON", "TEN_CHI_JIN", "FUMA_SHURIKEN_TEN", "RAITON_CHI", "SUITON_JIN", "MEISUI",
                     "FLEETING_RAIJU", "BHAVACAKRA", "ARMOR_CRUSH", "AEOLIAN_EDGE" })
            Assert.That(keys, Does.Contain(key), key + ": " + string.Join(" ", keys));
        Assert.That(keys, Does.Not.Contain("RABBIT_MEDIUM"));
        Assert.That(keys, Does.Not.Contain("DOTON"));
        if (moving)
        {
            var tcj = rotation.Began.Where(row => row.Key is "TEN_CHI_JIN" or "FUMA_SHURIKEN_TEN" or "RAITON_CHI" or "SUITON_JIN").ToArray();
            Assert.That(tcj.Length, Is.GreaterThanOrEqualTo(4));
            Assert.That(tcj.Length % 4, Is.Zero);
            foreach (var sequence in tcj.Chunk(4))
                Assert.That(sequence.Select(row => row.Key), Is.EqualTo(new[] { "TEN_CHI_JIN", "FUMA_SHURIKEN_TEN", "RAITON_CHI", "SUITON_JIN" }));
            var activations = tcj.Where(row => row.Key == "TEN_CHI_JIN").ToArray();
            for (var i = 1; i < activations.Length; i++)
                Assert.That(activations[i].ModelTime - activations[i - 1].ModelTime, Is.GreaterThanOrEqualTo(120 - .001));
            Assert.That(tcj.All(row => row.Moving), Is.True);
        }
        foreach (var row in rotation.Began.Where(row => row.Mudra > 0))
            Assert.That(new[] { "TEN", "CHI", "JIN", "SUITON", "RAITON", "HYOSHO_RANRYU" }, Does.Contain(row.Key));
        Assert.That(rotation.Completed, Is.GreaterThan(40));
        foreach (var row in rotation.Began.Where(row => row.Key is "SUITON" or "HYOSHO_RANRYU" or "RAITON" or "FLEETING_RAIJU"))
            Assert.That(fake.BattleCharas.ActionEffects.Any(effect => effect.Source == source.EntityId
                && effect.Effect.ActionId == row.Id && effect.Effect.Targets?.Any(t => t.Id == boss.GameObjectId) == true), Is.True, row.Key);
        TestContext.Progress.WriteLine(string.Join("; ", rotation.Began.Select(r => $"{r.Key}@{r.Time:F2}")));
    }

    [Test]
    public void NinjaSupportCannotBypassTheSameObservedDutyHoldUsedByOffense()
    {
        Start("NIN");
        DragonsongFight.Clock(game.World, 110);
        game.Events.Tick(0);
        var rotation = new NinjaRotationResolver(this);
        combat = new DragonsongPartyCombat(rotation);
        Step(30);
        Assert.That(rotation.Began.Select(row => row.Key), Does.Contain("TRICK_ATTACK"));
        Assert.That(rotation.Began.Select(row => row.Key), Does.Not.Contain("DOKUMORI"));
        var held = bridge.Actions().Single(a => a.Key == "DOKUMORI");
        var cooldown = bridge.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(cd => cd.GetProperty("key").GetString() == held.CooldownKey);
        Assert.That(cooldown.GetProperty("stacks").GetInt32(), Is.EqualTo(1));
        Assert.That(cooldown.GetProperty("nextStack").GetDouble(), Is.Zero);
    }

    [TestCase(false)][TestCase(true)]
    public void Ninja90UsesTrickFromEitherSideWithoutSpendingTrueNorth(bool rear)
    {
        var rotation = StartNinjaRotation();
        source.SetPosition(boss.Position + new Vector3(2, 0, 0));
        for (var i = 0; i < 400 && !rotation.Began.Any(row => row.Key == "ARMOR_CRUSH"); i++) Step(.05);
        Assert.That(rotation.Began.Select(row => row.Key), Does.Contain("ARMOR_CRUSH"));
        Assert.That(rotation.Began.Select(row => row.Key), Does.Not.Contain("TRUE_NORTH"));
        source.SetPosition(boss.Position + new Vector3(0, 0, rear ? -2 : 2));
        for (var i = 0; i < 200 && !rotation.Began.Any(row => row.Key == "TRICK_ATTACK"); i++) Step(.05);
        Assert.That(rotation.Began.Select(row => row.Key), Does.Contain("TRICK_ATTACK"));
        Assert.That(rotation.Began.Count(row => row.Key == "TRUE_NORTH"), Is.Zero);
    }

    [Test]
    public void ATrickDebuffOnOneBossCannotBeBorrowedByAnotherTarget()
    {
        var rotation = StartNinjaRotation();
        for (var i = 0; i < 150 && !rotation.Began.Any(row => row.Key == "TRICK_ATTACK"); i++) Step(.1);
        Step(1);
        Assert.That(owned.TryBind(boss, out var original), Is.True);
        var other = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.Nidhogg, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        Assert.That(owned.TryBind(other, out var next), Is.True);
        Assert.That(bridge.HostileEffectRemaining("TRICK_ATTACK", original!), Is.GreaterThan(0));
        Assert.That(bridge.HostileEffectRemaining("TRICK_ATTACK", next!), Is.Zero);
    }

    [Test]
    public void RotationPreparationDoesNotPressMudraOrSpendACharge()
    {
        Start("NIN");
        owned.TryBind(boss, out var enemy);
        var before = bridge.Snapshot.GetRawText();
        for (var i = 0; i < 3; i++)
            Assert.That(CombatNinja90Rotation.Select(CombatNinja90Rotation.Profile90, bridge, enemy!, bridge.NativeMetadata)!.Key, Is.EqualTo("TEN"));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(bridge.Resource("MUDRA_TRACKER"), Is.Zero);
        Assert.Throws<InvalidOperationException>(() => CombatNinja90Rotation.Select("unselected", bridge, enemy!, bridge.NativeMetadata));
    }

    [TestCase(70)][TestCase(80)][TestCase(100)]
    public void Ninja90RotationRejectsOtherLevelsWithoutChangingTheirPolicy(int level)
    {
        Start("NIN");
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        using var other = new CombatJobModelBridge(engine.Dispatch, owned, bridge.NativeMetadata, _ => { },
            "rotation-level-" + level, "NIN", actor, preset!.Profile with { Level = level }, preset.Action.Formula);
        owned.TryBind(boss, out var enemy);
        Assert.Throws<InvalidOperationException>(() => CombatNinja90Rotation.Select(CombatNinja90Rotation.Profile90, other, enemy!, other.NativeMetadata));
        Assert.That(CombatJobActionPolicy.Select("NIN", other, enemy!, other.NativeMetadata)!.Key, Is.Not.EqualTo("TEN"));
    }

    [Test]
    public void TheOrdinaryNinjaPolicyIsRetainedOutsideSelectedDragonsong()
    {
        Start("NIN");
        game.World.Numbers = null;
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        owned.TryBind(boss, out var enemy);
        var action = (CombatJobModelAction?)typeof(ClientCombatRuntime).GetMethod("SelectNpcOffense", Private)!
            .Invoke(runtime, [source, preset, bridge, enemy, true]);
        Assert.That(action!.Key, Is.EqualTo(CombatJobActionPolicy.Select("NIN", bridge, enemy!, bridge.NativeMetadata)!.Key));
        Assert.That(action.Key, Is.Not.EqualTo("TEN"));
    }
}
