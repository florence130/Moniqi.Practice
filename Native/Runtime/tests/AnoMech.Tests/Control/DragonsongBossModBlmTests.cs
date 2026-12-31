using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dsr;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong;
using System.Numerics;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void SurrenderedBlackMageCarriesLegalSelfRecoveryIntoTheDragonOpener(bool selected, bool startInIce)
    {
        var run = new DragonsongRun([new DragonsongP5DeathOfTheHeavensScenario(),
            new DragonsongP6WyrmsbreathScenario()]);
        Start("BLM", scenarioOverride: run, sourceRole: PartyRole.CasterDps, numericalBarriers: true);
        P6Fight.SourceOwnsActions = true;
        P6Fight.SourceOwnsP1Support = selected;
        owned.EncounterTargetEffectPolicy = target => DragonsongFight.Of(game.World)!.EncounterTargetEffects(target);
        owned.DamageAdmissionPolicy = (attacker, target, action, category) =>
            DragonsongFight.QuoteOutgoingDamage(game.World, attacker, target, category, action);
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        Models().Remove(source);
        bridge.Dispose();
        var preset = NpcCombatFixture.Preset(source.ClassJob);
        bridge = runtime.GetOrCreateNpcModel(source, preset)!;
        boss = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.KingThordanP5);
        source.SetPosition(boss.Position);
        Assert.That(owned.TryBind(boss, out var king), Is.True);
        Assert.That(bridge.Press("FIRE_III", "before-surrender", [king!]), Is.True);
        AdvanceP6Pet(4);
        Assert.That(bridge.Press("FIRE_IV", "spent-mana", [king!]), Is.True);
        AdvanceP6Pet(3.5);
        if (startInIce)
        {
            Assert.That(bridge.Press("TRANSPOSE", "enter-ice", [actor], healing: true), Is.True);
            AdvanceP6Pet(1);
        }
        var startingMana = bridge.Resource("MANA");
        Assert.That(startingMana, Is.LessThan(10000));
        boss.ApplyDamage(boss.Health - boss.MaxHealth / 40, 7, source: game.Player);
        AdvanceP6Pet(.1);
        Assert.That(DragonsongPartyCombat.CeaseFire(game.World), Is.True);
        var hpAtSurrender = boss.Health;
        var received = new List<uint>();
        for (var i = 0; i < 100 && DragonsongPartyCombat.CeaseFire(game.World); i++)
        {
            Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.Null);
            if (PrepareP6Support() is { } action)
            {
                Assert.That(action.Target, Is.SameAs(source));
                Assert.That(BeginP6Support(action) && ReleaseP6Support(action), Is.True);
                received.Add(action.Cast.ActionId);
            }
            if (boss.Proxy is { Exists: true }) Assert.That(boss.Health, Is.EqualTo(hpAtSurrender));
            AdvanceP6Pet(.2);
        }
        Assert.That(P6Fight.Phase, Is.EqualTo("P6"));
        if (!selected)
        {
            Assert.That(received, Is.Empty);
            Assert.That(bridge.Resource("MANA"), Is.EqualTo(startingMana));
            return;
        }
        Assert.That(received, Is.EqualTo(startInIce ? new uint[] { 16506, 16506, 16506 } : new uint[] { 149, 16506, 16506, 16506 }));
        Assert.That(bridge.Resource("MANA"), Is.EqualTo(10000));
        Assert.That(bridge.Resource("UMBRAL_HEART"), Is.EqualTo(3));
        AdvanceP6Pet(2.6);
        var dragon = DragonsongPartyCombat.Target(game.World, source)!;
        Assert.That(dragon, Is.Not.Null);
        source.SetPosition(dragon.Position);
        Assert.That(owned.TryBind(dragon, out var enemy), Is.True);
        var dragonHp = dragon.Health;
        var route = new P1ScenarioResolver(runtime);
        var scheduler = new DragonsongPartyCombat(route);
        for (var tick = 0; tick < 120; tick++)
        {
            scheduler.Update(game.World);
            AdvanceP6Pet(.1);
        }
        Assert.That(route.Admissions.Any(a => a.Job == 25 && a.Action == 3577), Is.True, "Fire IV should return on the first fire cycle.");
        Assert.That(dragon.Health, Is.LessThan(dragonHp));
    }

    private sealed record BossModInput(double At, string Key, uint Action, float Cast, float Recast, decimal Mana,
        decimal Fire, decimal Ice, decimal Hearts, decimal Polyglot, decimal Paradox, Vector3 Position);

    [TestCase("P7", true, false)]
    [TestCase("P7", true, true)]
    [TestCase("P7", false, false)]
    [TestCase("P6", true, false)]
    [TestCase("P1", true, false)]
    [TestCase("P4.5", true, false)]
    [TestCase("P1", true, true)]
    [TestCase("P1", false, false)]
    [TestCase("training", true, false)]
    public void SelectedP7BlackMageRecoversMovementIdleWithOriginalInstantCast(string phase, bool moving, bool hold)
    {
        StartP1Source("BLM");
        owned.TryBind(boss, out var target);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase, MaxCastTime: moving ? 0 : float.MaxValue));
        var before = bridge.Snapshot.GetRawText();
        var chosen = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90,
            bridge, target!, bridge.NativeMetadata, a => hold && a.Key is "TRIPLECAST" or "SWIFTCAST", moving: moving);
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before), "Choosing must not mutate resources or clocks.");
        if (phase != "training" && moving && !hold)
        {
            Assert.That(chosen?.Key, Is.EqualTo("TRIPLECAST"));
            Assert.That(bridge.Press(chosen!.Key, "movement-preparation", [actor], healing: true), Is.True);
            bridge.Advance(.85);
            Assert.That(bridge.Resource("TRIPLECAST"), Is.EqualTo(3));
            chosen = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90,
                bridge, target!, bridge.NativeMetadata, moving: true);
            Assert.That(chosen?.Key, Is.EqualTo("FIRE_III"));
            Assert.That(chosen!.CastSeconds, Is.Zero);
        }
        else Assert.That(chosen?.Key, Is.Not.AnyOf("TRIPLECAST", "SWIFTCAST"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NidhoggInstantSpendsPolyglotWhenTheNextFireCannotFinish(bool hold)
    {
        StartP1Source("BLM");
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        Assert.That(bridge.Press("FIRE_III", "movement-fire", [target!]), Is.True);
        bridge.Advance(4, false);
        Assert.That(bridge.Press("AMPLIFIER", "movement-gauge", [actor], healing: true), Is.True);
        bridge.Advance(1, false);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3", MaxCastTime: .4f));
        var before = bridge.Snapshot.GetRawText();
        var next = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, bridge, target!, bridge.NativeMetadata,
            action => hold && action.Key == "XENOGLOSSY");
        Assert.That(next?.Key == "XENOGLOSSY", Is.EqualTo(!hold));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void NidhoggSpendsIceParadoxBeforeGeneratingTheNextProc()
    {
        StartP1Source("BLM");
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        foreach (var key in new[] { "FIRE_III", "BLIZZARD_III", "BLIZZARD_IV" })
        {
            Assert.That(bridge.Press(key, "ice-" + key, [target!]), Is.True);
            bridge.Advance(4, false);
        }
        Assert.That(bridge.Resource("UMBRAL_ICE"), Is.EqualTo(3));
        Assert.That(bridge.Resource("UMBRAL_HEART"), Is.EqualTo(3));
        Assert.That(bridge.Resource("PARADOX"), Is.EqualTo(1));
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3", MaxCastTime: 0));
        var instant = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, bridge, target!, bridge.NativeMetadata, moving: true);
        Assert.That(instant?.Key, Is.EqualTo("PARADOX"));
        Assert.That(bridge.Press(instant!.Key, "ice-paradox", [target!]), Is.True);
        bridge.Advance(.9, false);
        Assert.That(bridge.Resource("PARADOX"), Is.Zero);
        Assert.That(bridge.Press("TRANSPOSE", "ice-to-fire", [actor], healing: true), Is.True);
        bridge.Advance(1, false);
        Assert.That(bridge.Resource("PARADOX"), Is.EqualTo(1));
    }

    [Test]
    public void EncounterBlackMageFitsFireBeforeTheLastPolyglotWithoutIgnoringMovement()
    {
        StartP1Source("BLM");
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        Assert.That(bridge.Press("FIRE_III", "closing-fire", [target!]), Is.True);
        bridge.Advance(4, false);
        Assert.That(bridge.Press("AMPLIFIER", "closing-poly", [actor], healing: true), Is.True);
        bridge.Advance(1, false);
        string? Select(float seconds, float stop = 5, float? second = null, bool denyFire = false)
        {
            bridge.BossModWindow = new(HasMovementPlan: true, MaxCastTime: stop, DowntimeIn: seconds,
                SecondTargetIn: second);
            return CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, bridge, target!,
                bridge.NativeMetadata, a => denyFire && a.Key == "FIRE_IV", moving: stop == 0)?.Key;
        }
        var before = bridge.Snapshot.GetRawText();
        Assert.That(Select(4.5f), Is.EqualTo("FIRE_IV"));
        Assert.That(Select(4.5f, stop: 0), Is.EqualTo("XENOGLOSSY"));
        Assert.That(Select(4.5f, stop: .3f), Is.EqualTo("XENOGLOSSY"));
        Assert.That(Select(4.5f, second: 0), Is.EqualTo("XENOGLOSSY"));
        Assert.That(Select(4.5f, denyFire: true), Is.EqualTo("XENOGLOSSY"));
        Assert.That(Select(2), Is.EqualTo("XENOGLOSSY"));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void NidhoggCasterReserveCarriesTheLastPolyglotFromStationaryCastsIntoTheDive()
    {
        StartP1Source("BLM");
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        Assert.That(bridge.Press("FIRE_III", "reserve-fire", [target!]), Is.True);
        bridge.Advance(4, false);
        Assert.That(bridge.Press("AMPLIFIER", "reserve-poly", [actor], healing: true), Is.True);
        bridge.Advance(1, false);
        var before = bridge.Snapshot.GetRawText();
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3", Now: 449, PhaseElapsed: 44, MaxCastTime: 5));
        bool Reserved(CombatJobModelAction a) => a.Kind == "ability" || a.Key == "THUNDER_III";
        var stationary = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, bridge, target!, bridge.NativeMetadata, Reserved);
        Assert.That(stationary, Is.Not.Null);
        Assert.That(stationary!.Key, Is.Not.AnyOf("XENOGLOSSY", "SCATHE"));
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3", Now: 456, PhaseElapsed: 51, MaxCastTime: 0));
        var travelling = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, bridge, target!, bridge.NativeMetadata, Reserved, moving: true);
        Assert.That(travelling?.Key, Is.EqualTo("XENOGLOSSY"));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [TestCase("P6", false)]
    [TestCase("P7", true)]
    public void BlackMageConsumesFirestarterAfterTransposingWithThreeHearts(string phase, bool moving)
    {
        StartLaterPhaseSource("BLM", phase, PartyRole.CasterDps, numerical: true);
        Assert.That(bridge.DsrLeyLinesProfile, Is.EqualTo(CombatDsrLeyLinesRules.Profile90));
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        void Use(string key, double seconds, bool self = false)
        {
            Assert.That(bridge.Press(key, key, [self ? actor : target!], healing: self), Is.True, key);
            AdvanceP6Pet(seconds);
        }
        Use("FIRE_III", 4.5);
        Use("MANAFONT", 1, true);
        Use("PARADOX", 3);
        Use("BLIZZARD_III", 4);
        Use("BLIZZARD_IV", 4);
        Use("TRANSPOSE", 1, true);
        Use("THUNDER_III", 3);
        Assert.That(bridge.Resource("THUNDERHEAD"), Is.Zero);
        Assert.That(bridge.ActionByKey("FIRE_III") is { Ready: true, ComboReady: true, CastSeconds: 0 }, Is.True);
        Assert.That(bridge.Resource("ASTRAL_FIRE"), Is.EqualTo(1));
        Assert.That(bridge.Resource("UMBRAL_HEART"), Is.EqualTo(3));
        Assert.That(bridge.Resource("FIRESTARTER"), Is.EqualTo(1));
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase, Now: 55, MaxCastTime: moving ? 0 : 5));
        var decision = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, bridge, target!, bridge.NativeMetadata, moving: moving);
        Assert.That(decision?.Key, Is.EqualTo("FIRE_III"));
        Assert.That(decision!.CastSeconds, Is.Zero);
        Assert.That(bridge.Press(decision.Key, "firestarter-recovery", [target!]), Is.True);
        AdvanceP6Pet(3);
        Assert.That(bridge.Resource("ASTRAL_FIRE"), Is.EqualTo(3));
        Assert.That(bridge.Resource("FIRESTARTER"), Is.Zero);
    }

    [Test]
    public void SelectedP7BlackMageCarriesAnInstantGcdIntoForecastMovement()
    {
        StartP1Source("BLM"); owned.TryBind(boss, out var target);
        Assert.That(bridge.Press("FIRE_III", "reserve-fire", [target!]), Is.True);
        bridge.Advance(4, false);
        Assert.That(bridge.Press("AMPLIFIER", "reserve-poly", [actor], healing:true), Is.True);
        bridge.Advance(1, false);
        Assert.That(bridge.Resource("POLYGLOT"), Is.EqualTo(1));
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase:"P7", MaxCastTime:10, Now:30));
        var before = bridge.Snapshot.GetRawText();
        var stationary = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90,
            bridge, target!, bridge.NativeMetadata, a => a.Kind == "ability");
        Assert.That(stationary, Is.Not.Null);
        Assert.That(stationary!.Key, Is.Not.AnyOf("XENOGLOSSY", "SCATHE"));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase:"P7", MaxCastTime:0, Now:30));
        var moving = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90,
            bridge, target!, bridge.NativeMetadata, a => a.Kind == "ability" || a.Key == "THUNDER_III", moving:true);
        Assert.That(moving?.Key, Is.EqualTo("XENOGLOSSY"));
        Assert.That(moving!.CastSeconds, Is.Zero);
    }

    [Test]
    public void BossModBlackMageDummyProductionSchedulerSettlesHeldNativeCastsAndGroundInputs()
    {
        var previousBotControl = DebugBotControl.Enabled;
        DebugBotControl.Enabled = true;
        StartP1Source("BLM");
        fake.BattleCharas.Find(boss.EntityId)!.Health = fake.BattleCharas.Find(boss.EntityId)!.MaxHealth = 10_000_000;
        fake.BattleCharas.Find(source.EntityId)!.HoldCastUntilResponse = true;
        var initialHp = boss.Health;
        var route = new P1ScenarioResolver(runtime);
        var scheduler = new DragonsongPartyCombat(route);
        var began = bridge.Snapshot.GetProperty("time").GetDouble();
        var frames = new List<object>();
        var seenLeyLines = false;
        Exception? failure = null;
        try
        {
            for (var tick = 0; tick < 950; tick++)
            {
                var now = bridge.Snapshot.GetProperty("time").GetDouble() - began;
                bridge.BossModWindow = new(Countdown: now < 5 ? (float)(5 - now) : null, Dummy: true);
                scheduler.Update(game.World);
                seenLeyLines |= source.FindStatus(738, source.GameObjectId) is { IsActive: true };
                if (tick % 5 == 0) frames.Add(new { At = now - 5, source.Casting.IsBusy,
                    NativeCast = source.Proxy!.IsCasting, source.Proxy.CastActionId, source.Proxy.CurrentCastTime,
                    source.Proxy.TotalCastTime, SourceCanAct = bridge.SourceCanAct,
                    Gcd = CombatJobActionPolicy.GcdRemaining(bridge), Mana = bridge.Resource("MANA") });
                AdvanceP6Pet(.1);
            }
        }
        catch (Exception error) { failure = error; }
        finally { DebugBotControl.Enabled = previousBotControl; }
        var folder = Environment.GetEnvironmentVariable("MONIQI_ROTATION_REPORT_DIR") ?? TestContext.CurrentContext.WorkDirectory;
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "bossmod-blm-production-scheduler.json");
        File.WriteAllText(file, JsonSerializer.Serialize(new { Frames = frames, route.Admissions, route.Cancelled,
            Damage = initialHp - boss.Health, SeenLeyLines = seenLeyLines, Failure = failure?.ToString(),
            bridge.Faulted, ModelFailure = bridge.Failure }));
        TestContext.AddTestAttachment(file);
        Assert.That(failure, Is.Null, failure?.ToString());
        var inputs = route.Admissions.Where(a => a.Actor == source.EntityId).ToArray();
        Assert.That(inputs.First().Action, Is.EqualTo(152));
        Assert.That(inputs.Count(a => a.Action == 3577), Is.GreaterThan(12));
        Assert.That(inputs.Count(a => a.Action == 16505), Is.GreaterThanOrEqualTo(2));
        Assert.That(inputs.Any(a => a.Action == 153), Is.True);
        Assert.That(inputs.Last().World - inputs.First().World, Is.GreaterThan(85));
        Assert.That(initialHp - boss.Health, Is.GreaterThan(600_000));
        Assert.That(seenLeyLines, Is.True);
        Assert.That(route.Cancelled, Is.Empty);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(false)] [TestCase(true)]
    public void BossModBlackMageDummyRunsOriginalOpenerLeyLinesAndCompleteCycles(bool movement)
    {
        StartP1Source("BLM");
        var targetProxy = fake.BattleCharas.Find(boss.EntityId)!;
        targetProxy.Health = targetProxy.MaxHealth = 10_000_000;
        owned.TryBind(boss, out var target);
        var inputs = new List<BossModInput>();
        var fields = new List<object>();
        var decisions = new List<object>();
        var cancelled = new List<string>();
        var initialHp = boss.Health;
        var began = bridge.Snapshot.GetProperty("time").GetDouble();
        const double pullAt = 5, duration = 365, frame = .1;
        (string Origin, double Release)? pending = null;
        int sequence = 0;
        bool leftField = false, returnedField = false;
        double readyIdle = 0, longestIdle = 0;
        bool NativeProc(ushort status) => source.FindStatus(status, source.GameObjectId) is { IsActive: true } &&
            source.Proxy is ICombatStatusReadback read && read.ReadCombatStatuses()?.Any(s =>
                s.StatusId == status && s.SourceEntityId == source.EntityId) == true;
        bool NativeProcAdmission(CombatJobModelAction action) =>
            (action.Key != "THUNDER_III" || NativeProc(3870)) &&
            (action.Kind == "ability" || action.CastSeconds > 0 || action.Availability.GetProperty("castTime").GetSingle() == 0 ||
                NativeProc(167) || NativeProc(1211) || action.Key == "FIRE_III" && NativeProc(165));
        Exception? failure = null;
        try
        {
            for (var tick = 0; tick < duration / frame; tick++)
            {
                var now = bridge.Snapshot.GetProperty("time").GetDouble() - began;
                if (pending is { } cast && now + .00001 >= cast.Release)
                { Assert.That(bridge.CompleteInput(cast.Origin), Is.True, cast.Origin); pending = null; }
                if (movement && tick == 160) source.MovePreciselyTo(new Vector3(8, 0, 0), 6.5f);
                if (movement && tick == 220) source.MovePreciselyTo(Vector3.Zero, 6.5f);
                if (movement && tick == 1800) source.MovePreciselyTo(new Vector3(0, 0, 8), 6.5f);
                if (movement && tick == 1860) source.MovePreciselyTo(Vector3.Zero, 6.5f);
                var combatTime = now - pullAt;
                var noTarget = combatTime is >= 120 and < 126;
                boss.SetTargetable(!noTarget);
                var moving = source.MoveDestination is { } to && Vector3.DistanceSquared(source.Position, to) > .01f;
                if (pending is { } interrupted && moving && now < interrupted.Release - .5)
                {
                    Assert.That(bridge.CancelInput(interrupted.Origin), Is.True);
                    cancelled.Add(interrupted.Origin);
                    pending = null;
                }
                var nextMove = !movement ? float.MaxValue : now < 16 ? 16 : now < 22 ? 22 : now < 180 ? 180 : now < 186 ? 186 : float.MaxValue;
                var castBudget = moving ? 0 : (float)Math.Max(0, nextMove - now);
                bridge.BossModWindow = new(Countdown: now < pullAt ? (float)(pullAt - now) : null,
                    MaxCastTime: castBudget, DowntimeIn: combatTime < 120 ? (float)(120 - combatTime) : float.MaxValue, Dummy: true);
                var selected = pending == null ? CombatBossModBlm90.Select(CombatBossModBlm90.Profile90, bridge,
                    noTarget ? null : target, bridge.NativeMetadata,
                    a => NativeProcAdmission(a) && (!moving || a.CastSeconds == 0) &&
                        (a.ActionId == 3573 || a.CastSeconds == 0 || castBudget >= a.CastSeconds - .5f), moving: moving) : null;
                if (selected != null)
                {
                    if (selected.Key == "FIRE_IV") Assert.That(bridge.Resource("ASTRAL_FIRE"), Is.EqualTo(3), "Fire IV must use full Astral Fire.");
                    if (selected.Kind != "ability")
                        Assert.That(CombatBossModBlm90.Snapshot(bridge)!.Value.GetProperty("Selected").GetProperty("CastTime").GetSingle(),
                            Is.EqualTo(Math.Max(0, selected.CastSeconds - .5f)).Within(.00001), selected.Key + " original slidecast forecast");
                    inputs.Add(new(now - pullAt, selected.Key, selected.ActionId, selected.CastSeconds, selected.RecastSeconds,
                        bridge.Resource("MANA"), bridge.Resource("ASTRAL_FIRE"), bridge.Resource("UMBRAL_ICE"),
                        bridge.Resource("UMBRAL_HEART"), bridge.Resource("POLYGLOT"), bridge.Resource("PARADOX"), source.Position));
                    var native = bridge.NativeMetadata(selected.ActionId)!;
                    var self = native.CanTargetSelf || selected.ActionId == 3573;
                    var origin = "bossmod-dummy-" + ++sequence;
                    Assert.That(bridge.Press(selected.Key, origin, [self ? actor : target!], self, true, [actor],
                        groundPosition: selected.ActionId == 3573 ? source.Proxy!.Position : null), Is.True, selected.Key);
                    if (selected.CastSeconds == 0) Assert.That(bridge.CompleteInput(origin), Is.True);
                    else pending = (origin, now + selected.CastSeconds);
                    decisions.Add(new { At = now - pullAt, Decision = CombatBossModBlm90.Snapshot(bridge) });
                    readyIdle = 0;
                }
                else if (now >= pullAt && !noTarget && pending == null && bridge.SourceCanAct &&
                    bridge.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_GCD").GetProperty("stacks").GetInt32() > 0)
                { readyIdle += frame; longestIdle = Math.Max(longestIdle, readyIdle); }
                else readyIdle = 0;
                var field = source.FindStatus(737, source.GameObjectId);
                var haste = source.FindStatus(738, source.GameObjectId);
                if (now is >= 17.5 and < 22 && field is { IsActive: true } && haste == null) leftField = true;
                if (leftField && now is >= 23.5 and < 28 && field is { IsActive: true } && haste is { IsActive: true }) returnedField = true;
                if (tick % 5 == 0) fields.Add(new { At = now - pullAt, source.Position, Moving = moving,
                    Field = field?.RemainingTime, Haste = haste?.RemainingTime, Source = bridge.DsrLeyLinesSnapshot });
                AdvanceP6Pet(frame);
            }
        }
        catch (Exception error) { failure = error; }
        var report = new { Profile = CombatBossModBlm90.Profile90, Movement = movement,
            Scope = "Pinned original BossMod KageBLM/KageShared/ActionQueue, configured numerical90 actor, real model inputs and fake native receipts; no live acceptance.",
            Inputs = inputs, Fields = fields, Decisions = decisions, Cancelled = cancelled, Damage = initialHp - boss.Health,
            LongestReadyIdle = longestIdle, LeftField = leftField, ReturnedField = returnedField,
            StateAtEnd = bridge.Snapshot,
            NativeStatusesAtEnd = (source.Proxy as ICombatStatusReadback)?.ReadCombatStatuses(),
            LogicalStatusesAtEnd = source.ActiveStatuses.Select(s => new { s.StatusId, s.SourceObject.Id, s.RemainingTime }).ToArray(),
            Failure = failure?.ToString(), bridge.Faulted, ModelFailure = bridge.Failure };
        var folder = Environment.GetEnvironmentVariable("MONIQI_ROTATION_REPORT_DIR") ?? TestContext.CurrentContext.WorkDirectory;
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "bossmod-blm-" + (movement ? "movement" : "stationary") + ".json");
        File.WriteAllText(file, JsonSerializer.Serialize(report, new JsonSerializerOptions { IncludeFields = true }));
        TestContext.AddTestAttachment(file);
        Assert.That(failure, Is.Null, failure?.ToString());
        Assert.That(cancelled, Is.Empty, "Forecast movement must not cancel an admitted original cast.");
        Assert.That(inputs.First().Key, Is.EqualTo("FIRE_III"));
        Assert.That(inputs.First().At, Is.InRange(-4, -3.5));
        Assert.That(inputs.Count(i => i.Key == "LEY_LINES"), Is.GreaterThanOrEqualTo(3));
        Assert.That(inputs.Count(i => i.Key == "FIRE_IV"), Is.GreaterThan(65));
        Assert.That(inputs.Count(i => i.Key == "DESPAIR"), Is.GreaterThan(5));
        Assert.That(inputs.Count(i => i.Key == "MANAFONT"), Is.GreaterThanOrEqualTo(3));
        Assert.That(inputs.Count(i => i.Key == "THUNDER_III"), Is.GreaterThanOrEqualTo(10));
        Assert.That(inputs.First(i => i.Key == "THUNDER_III").At, Is.LessThan(3));
        Assert.That(inputs.First(i => i.Key == "LEY_LINES").At, Is.LessThan(10));
        Assert.That(inputs.Any(i => i.Key is "FLARE_STAR" or "HIGH_THUNDER"), Is.False);
        Assert.That(inputs.Any(i => i.At >= 121 && i.At < 126 && i.Key is "UMBRAL_SOUL" or "TRANSPOSE"), Is.True);
        Assert.That(initialHp - boss.Health, Is.GreaterThan(1_000_000));
        Assert.That(longestIdle, Is.LessThan(1), "A ready GCD cannot remain idle on the reachable dummy.");
        if (movement) { Assert.That(leftField, Is.True); Assert.That(returnedField, Is.True); }
    }

    [Test]
    public void BossModBlackMageDummyActualMovementOverridesAnOpenCastForecast()
    {
        StartP1Source("BLM");
        owned.TryBind(boss, out var target);
        bridge.BossModWindow = new(Dummy: true);
        var selected = CombatBossModBlm90.Select(CombatBossModBlm90.Profile90, bridge, target,
            bridge.NativeMetadata, _ => true, moving: true);
        Assert.That(selected == null || selected.CastSeconds == 0, Is.True,
            "A default or stale forecast cannot admit a hard cast while the actor is already moving: " + selected?.Key);
    }

    [Test]
    public void BossModBlackMageDummyFutureMovementKeepsTheRemainingStationaryCastWindow()
    {
        StartP1Source("BLM");
        owned.TryBind(boss, out var target);
        bridge.BossModWindow = new(MaxCastTime: 4, Dummy: true);
        var selected = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90,
            bridge, target!, bridge.NativeMetadata, movementRequired: true, moving: false);
        Assert.That(selected?.Key, Is.EqualTo("FIRE_III"));
        Assert.That(selected!.CastSeconds, Is.InRange(.1f, 4f));
    }

    [TestCase(0f, 12f)]
    [TestCase(9f, 50f)]
    public void BossModOriginalModuleReceivesConfirmedAndUpcomingRaidBuffTimes(float left, float next)
    {
        StartP1Source("BLM");
        owned.TryBind(boss, out var target);
        bridge.BossModWindow = new(RaidBuffsLeft: left, RaidBuffsIn: next);
        CombatBossModBlm90.Select(CombatBossModBlm90.Profile90, bridge, target, bridge.NativeMetadata, _ => true);
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var table = (System.Collections.IEnumerable)typeof(CombatBossModBlm90).GetField("sessions", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
        var pair = table.Cast<object>().Single(p => ReferenceEquals(p.GetType().GetProperty("Key")!.GetValue(p), bridge));
        var session = pair.GetType().GetProperty("Value")!.GetValue(pair)!;
        var engine = session.GetType().GetField("Engine", fields)!.GetValue(session)!;
        var adapter = engine.GetType().GetField("session", fields)!.GetValue(engine)!;
        var module = adapter.GetType().GetField("module", fields)!.GetValue(adapter)!;
        Assert.That(module.GetType().GetField("RaidBuffsLeft", fields)!.GetValue(module), Is.EqualTo(left));
        Assert.That(module.GetType().GetField("RaidBuffsIn", fields)!.GetValue(module), Is.EqualTo(next));
    }

    [Test]
    public void BossModOriginalBlackMageModuleSelectsItsOriginalFireThreeOpener()
    {
        StartP1Source("BLM");
        owned.TryBind(boss, out var target);
        bridge.BossModWindow = new(Countdown: 5, Dummy: true);
        var selected = CombatBossModBlm90.Select(CombatBossModBlm90.Profile90, bridge, target,
            bridge.NativeMetadata, _ => true);
        Assert.That(selected, Is.Null);
        AdvanceP6Pet(1.1);
        bridge.BossModWindow = new(Countdown: 3.9f, Dummy: true);
        selected = CombatBossModBlm90.Select(CombatBossModBlm90.Profile90, bridge, target,
            bridge.NativeMetadata, _ => true);
        Assert.That(selected?.Key, Is.EqualTo("FIRE_III"));
        var report = CombatBossModBlm90.Snapshot(bridge);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(report));
        Assert.That(report!.Value.GetProperty("Candidates").GetArrayLength(), Is.GreaterThan(0));
        Assert.That(bridge.Resource("MANA"), Is.EqualTo(10000));
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }
}
