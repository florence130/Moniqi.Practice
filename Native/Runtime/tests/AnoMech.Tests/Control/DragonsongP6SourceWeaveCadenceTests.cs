using System.Collections;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

// Uses the existing installed-CN fixture and the actual embedded WHM/SCH sources.
// No copied cast/GCD formula, synthetic cooldown reset, or private scheduler clock is used.
public sealed partial class DragonsongSourcePlannedActionsTests
{
    private sealed class P6WeaveResolver(DragonsongSourcePlannedActionsTests fixture, string[] keys, string supportKey) : IDsrNpcCombatResolver
    {
        public bool OwnsRequiredActions => true;
        public double SupportAt;
        public int Completed, Cancelled;
        public readonly List<string> Cancellations = [];
        public readonly List<(string Key, double WorldTime, double SourceTime, DsrNpcCastPlan Plan)> Began = [];
        public readonly List<(string Key, double WorldTime, double GcdBefore, double GcdAfter, double AnimationLock, double Cooldown)> Released = [];
        private readonly Dictionary<DsrNpcCastPlan, string> prepared = [];

        private bool Prepare(SimWorld world, SimPartyNpc source, SimCharacter target, bool support, out DsrNpcCastPlan? plan)
        {
            plan = null;
            if (Began.Count >= keys.Length || (keys[Began.Count] == supportKey) != support ||
                support && world.Events.Elapsed + 1e-6 < SupportAt || !CombatDragonsong90ActionPolicy.SourceCanAct(fixture.bridge)) return false;
            var action = fixture.bridge.Actions().Single(a => a.Key == keys[Began.Count]);
            if (!action.Ready || !action.ComboReady) return false;
            if (!fixture.runtime.BuildModelPlan(source, target, fixture.bridge, action, support, out plan) || plan == null) return false;
            if (support)
            {
                Assert.That(action.Kind, Is.EqualTo("ability"));
                Assert.That(action.CooldownKey, Is.Not.EqualTo("cd_GCD"));
                Assert.That(action.SecondaryCooldownKey, Is.Not.EqualTo("cd_GCD"));
                Assert.That(plan.SourceOwnedAbility, Is.True, "BuildModelPlan must carry the original ability contract.");
                var plans = (IDictionary)typeof(ClientCombatRuntime).GetField("modelPlans", Private)!.GetValue(fixture.runtime)!;
                var modelPlan = plans[plan]!;
                modelPlan.GetType().GetProperty("ConfirmAtRelease")!.SetValue(modelPlan, true);
            }
            else Assert.That(plan.SourceOwnedAbility, Is.False, "An offensive spell remains a GCD, even when instant.");
            prepared[plan] = action.Key;
            return true;
        }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
            => Prepare(world, source, target, false, out plan);
        public bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out DsrNpcSupportPlan? plan)
        {
            plan = null;
            if (!Prepare(world, source, source, true, out var cast)) return false;
            plan = new(source, cast!);
            return true;
        }
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        {
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("BeginModel", Private)!.Invoke(fixture.runtime, [source, plan])!;
            if (accepted) Began.Add((prepared[plan], world.Events.Elapsed, fixture.bridge.Snapshot.GetProperty("time").GetDouble(), plan));
            return accepted;
        }
        private bool Release(SimWorld world, SimPartyNpc source, SimCharacter target, DsrNpcCastPlan plan)
        {
            var key = prepared[plan];
            var before = P6WeaveCooldown(fixture.bridge.Snapshot, "cd_GCD");
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("ResolveModel", Private)!.Invoke(fixture.runtime, [source, target, plan])!;
            if (accepted)
            {
                Completed++;
                var action = fixture.bridge.Actions().Single(a => a.Key == key);
                Released.Add((key, world.Events.Elapsed, before, P6WeaveCooldown(fixture.bridge.Snapshot, "cd_GCD"),
                    P6WeaveInputLock(fixture.bridge),
                    P6WeaveCooldown(fixture.bridge.Snapshot, action.CooldownKey!)));
            }
            return accepted;
        }
        public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
            => Release(world, source, target, plan);
        public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
            => Release(world, source, target, plan);
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
            => throw new InvalidOperationException("The exact source input owns this release.");
        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan)
        {
            Cancelled++;
            Cancellations.Add($"t={fixture.game.Events.Elapsed:F3} key={prepared.GetValueOrDefault(plan)} begun={Began.Any(b => ReferenceEquals(b.Plan, plan))} " +
                $"gcd={P6WeaveCooldown(fixture.bridge.Snapshot, "cd_GCD"):F3} " +
                $"nativeCast={source.Casting.IsBusy} move={source.MoveDestination} mana={source.Proxy?.Mana}/{plan.ManaCost} failure={fixture.bridge.Failure}");
            fixture.runtime.CancelPrepared(source, plan);
        }
    }

    private static double P6WeaveCooldown(JsonElement state, string key)
    {
        var cd = state.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == key);
        return cd.GetProperty("stacks").GetInt32() > 0 ? 0 : cd.GetProperty("nextStack").GetDouble();
    }
    private static double P6WeaveInputLock(CombatJobModelBridge model)
    {
        // An unused ability reports the original shared input lock without a cooldown constraint.
        // The source's private lock trackers are not part of the exported resource catalog.
        var probe = model.Actions(3).Single(a => a.Key == "SPRINT");
        Assert.That(probe.CooldownKey, Is.EqualTo("cd_SPRINT"));
        Assert.That(P6WeaveCooldown(model.Snapshot, probe.CooldownKey!), Is.Zero);
        return probe.Availability.GetProperty("timeTillAvailable").GetDouble();
    }
    private object StartP6WeaveSource(string job, bool selected = true)
    {
        Start(job);
        game.World.Numbers = DragonsongNumbers.For("P6");
        DragonsongFight.Of(game.World)!.SourceOwnsActions = true;
        DragonsongFight.Of(game.World)!.SourceOwnsP6Healing = selected;
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        // Match the real NPC's speed attributes, rather than this fixture's ordinary default stats.
        var stats = new { procMode = "Never", skillSpeed = preset!.SkillSpeed, spellSpeed = preset.SpellSpeed,
            determination = preset.Profile.Determination, criticalHit = preset.CriticalHit, directHit = preset.DirectHit };
        Models().Remove(source);
        bridge.Dispose();
        var metadata = typeof(ClientCombatRuntime).GetMethod("NpcModelActionMetadata", Private)!;
        bridge = new(engine.Dispatch, owned, id => (CombatJobActionMetadata?)metadata.Invoke(runtime, [source, id]), _ => { },
            "p6-weave", job, actor, preset.Profile, preset.Action.Formula, stats, CombatJobNativeData.LoadEmbedded());
        bridge.SetFriendlyParty(game.World.Party.AllMembers().Select(m => { owned.TryBind(m, out var token); return token!; }).ToArray());
        Models().Add(source, bridge);
        return stats;
    }
    private sealed record P6WeaveTrace(double GcdAt, double SourceGcdAt, string[] Damage, double AbilityAt, double AbilityReleaseAt,
        double GcdBefore, double GcdAfter, double OriginalLock, double AbilityCooldown, double HardcastWindow);

    private P6WeaveTrace RunP6WeaveTrace(string job, string firstGcd, string support, string nextGcd, bool includeSupport)
    {
        var stats = StartP6WeaveSource(job);
        var keys = includeSupport ? new[] { firstGcd, support, nextGcd } : new[] { firstGcd, nextGcd };
        var flow = new P6WeaveResolver(this, keys, support);
        combat = new(flow);
        combat.Update(game.World);
        Assert.That(flow.Began.Count, Is.EqualTo(1));
        var start = flow.Began[0].WorldTime;
        var gcd = P6WeaveCooldown(bridge.Snapshot, "cd_GCD");
        flow.SupportAt = start + gcd - .85; // a legal near-deadline weave after an instant offensive GCD
        engine.Dispatch(new { op = "create", id = "p6-weave-reference", job, level = 90, stats });
        Assert.That(engine.Dispatch(new { op = "press", id = "p6-weave-reference", action = firstGcd, sequence = "first" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        double sourceReadyAt = double.NaN;
        for (var i = 0; i < 650; i++)
        {
            fake.Frame(.01f, game.Tick);
            bridge.Advance(.01);
            var reference = engine.Dispatch(new { op = "advance", id = "p6-weave-reference", seconds = .01 });
            if (double.IsNaN(sourceReadyAt) && P6WeaveCooldown(reference, "cd_GCD") == 0 && reference.GetProperty("sourceCanAct").GetBoolean())
                sourceReadyAt = reference.GetProperty("time").GetDouble();
            combat.Update(game.World);
        }
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(flow.Began.Select(e => e.Key), Is.EqualTo(keys));
        Assert.That(flow.Completed, Is.EqualTo(keys.Length));
        Assert.That(flow.Cancelled, Is.Zero, string.Join(Environment.NewLine, flow.Cancellations));
        var second = flow.Began.Last();
        var ability = flow.Began.FirstOrDefault(e => e.Key == support);
        var release = flow.Released.FirstOrDefault(e => e.Key == support);
        var damageType = ActionEffectEntry.Damage(1, 5).Type;
        var offensiveIds = flow.Began.Where(e => e.Key != support).Select(e => e.Plan.ActionId).ToHashSet();
        var damage = fake.BattleCharas.ActionEffects.Where(e => e.Source == source.EntityId && offensiveIds.Contains(e.Effect.ActionId))
            .SelectMany(e => (e.Effect.Targets ?? []).Where(t => t.Id == boss.GameObjectId)
                .SelectMany(t => (t.Effects ?? []).Where(effect => effect.Type == damageType)
                    .Select(effect => e.Effect.ActionId + ":" + JsonSerializer.Serialize(effect)))).Order().ToArray();
        Assert.That(damage, Is.Not.Empty);
        if (includeSupport)
        {
            Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == ability.Plan.ActionId), Is.EqualTo(1));
            Assert.That(release.WorldTime, Is.EqualTo(ability.WorldTime).Within(.00001), "The original instant ability must confirm in its own calling frame.");
            Assert.That(release.GcdAfter, Is.EqualTo(release.GcdBefore).Within(.00001), "An oGCD must not reset or spend cd_GCD.");
            Assert.That(release.AnimationLock, Is.EqualTo(.7).Within(.00001), "Preserve the original source lock, not the plan's nominal .65 recast.");
            Assert.That(release.Cooldown, Is.EqualTo(120).Within(.00001));
        }
        TestContext.Out.WriteLine($"{job}/{firstGcd}: originalGcd={sourceReadyAt:F3}, nextGcd={second.WorldTime - start:F3}, " +
            $"support={ability.WorldTime - start:F3}, release={release.WorldTime - start:F3}, firstCast={flow.Began[0].Plan.CastSeconds:F3}");
        return new(second.WorldTime - start, sourceReadyAt, damage, ability.WorldTime - start, release.WorldTime - start,
            release.GcdBefore, release.GcdAfter, release.AnimationLock, release.Cooldown, gcd - flow.Began[0].Plan.CastSeconds);
    }

    [TestCase("WHM", "DIA", "TEMPERANCE", "GLARE_III")]
    [TestCase("SCH", "BIOLYSIS", "EXPEDIENT", "BROIL_IV")]
    public void P6OriginalOgcdWeavePreservesOffensiveGcdTimesDamageAndCooldowns(string job, string firstGcd, string support, string nextGcd)
    {
        var baseline = RunP6WeaveTrace(job, firstGcd, support, nextGcd, false);
        Stop();
        var woven = RunP6WeaveTrace(job, firstGcd, support, nextGcd, true);
        Assert.That(woven.GcdAt, Is.EqualTo(baseline.GcdAt).Within(.11), "Only the existing 100ms ordinary-decision sampling tolerance is allowed.");
        Assert.That(woven.GcdAt, Is.InRange(woven.SourceGcdAt - .011, woven.SourceGcdAt + .11));
        Assert.That(woven.Damage, Is.EqualTo(baseline.Damage), "Adding original mitigation must preserve offensive damage payloads.");
    }

    [TestCase("WHM", "GLARE_III", "TEMPERANCE")]
    [TestCase("SCH", "BROIL_IV", "EXPEDIENT")]
    public void P6HardcastWeaveStillHonorsOriginalLockWhenItsRemainingWindowIsTooShort(string job, string gcd, string support)
    {
        var trace = RunP6WeaveTrace(job, gcd, support, gcd, true);
        Assert.That(trace.GcdAt + .011, Is.GreaterThanOrEqualTo(Math.Max(trace.SourceGcdAt, trace.AbilityAt + trace.OriginalLock)));
        Assert.That(trace.GcdAt, Is.LessThanOrEqualTo(Math.Max(trace.SourceGcdAt, trace.AbilityAt + trace.OriginalLock) + .11));
        TestContext.Out.WriteLine($"{job}: full bar leaves {trace.HardcastWindow:F3}s before the GCD; original caster tax and native bar completion still constrain the legal weave.");
    }

    [TestCase("NIN", "SPINNING_EDGE")]
    [TestCase("DRG", "TRUE_THRUST")]
    public void OriginalInstantWeaponskillConfirmsInFrameAndKeepsTheModelGcd(string job, string key)
    {
        StartP6WeaveSource(job);
        var flow = new P6WeaveResolver(this, [key], "no-support");
        combat = new(flow);
        combat.Update(game.World);
        var input = flow.Began.Single();
        Assert.That(input.Plan.SourceOwnedInstantWeaponskill, Is.True);
        Assert.That(input.Plan.SourceOwnedAbility, Is.False);
        Assert.That(flow.Completed, Is.EqualTo(1));
        var release = flow.Released.Single();
        Assert.That(release.WorldTime, Is.EqualTo(input.WorldTime));
        Assert.That(release.GcdAfter, Is.GreaterThan(0));
        Assert.That(release.GcdBefore, Is.EqualTo(release.GcdAfter).Within(.00001));
        Assert.That(release.AnimationLock, Is.GreaterThan(0));
        Assert.That(source.Proxy!.IsCasting, Is.False);
        fake.Frame(.35f, game.Tick);
        bridge.Advance(.35);
        Assert.That(flow.Completed, Is.EqualTo(1));
        Assert.That(flow.Cancelled, Is.Zero);
    }

    [TestCase(false)] [TestCase(true)]
    public void P6OriginalInstantAndSwiftcastSpellsKeepTheirGcdWrapper(bool swiftcast)
    {
        StartP6WeaveSource("WHM");
        if (swiftcast)
        {
            Assert.That(bridge.Press("SWIFTCAST", "weave-swift", [actor], true, true), Is.True);
            Assert.That(bridge.CompleteInput("weave-swift"), Is.True);
            fake.Frame(.8f, game.Tick);
            bridge.Advance(.8);
        }
        var key = swiftcast ? "GLARE_III" : "DIA";
        var flow = new P6WeaveResolver(this, [key], "no-support");
        combat = new(flow);
        combat.Update(game.World);
        Assert.That(flow.Began.Count, Is.EqualTo(1));
        Assert.That(flow.Began[0].Plan.CastSeconds, Is.Zero);
        Assert.That(flow.Began[0].Plan.SourceOwnedAbility, Is.False);
        Assert.That(flow.Completed, Is.Zero);
        Assert.That(source.Proxy!.IsCasting, Is.False, "The original nonzero sheet cast must not be restored after Swiftcast.");
        fake.Frame(.29f, game.Tick);
        bridge.Advance(.29);
        Assert.That(flow.Completed, Is.Zero);
        fake.Frame(.02f, game.Tick);
        bridge.Advance(.02);
        Assert.That(flow.Completed, Is.EqualTo(1));
        Assert.That(P6WeaveCooldown(bridge.Snapshot, "cd_GCD"), Is.GreaterThan(0));
    }

    [TestCase("WHM", "TEMPERANCE")]
    [TestCase("SCH", "EXPEDIENT")]
    public void P6InlineSourceAbilityWithNoNativeReceiptNeverConfirmsOrFallsBack(string job, string ability)
    {
        StartP6WeaveSource(job);
        var flow = new P6WeaveResolver(this, [ability], ability);
        combat = new(flow);
        ((FakeBattleChara)source.Proxy!).ActionEffectReceiptOverride = _ => 0u;
        combat.Update(game.World);
        Assert.That(flow.Began.Count, Is.EqualTo(1));
        Assert.That(flow.Completed, Is.Zero);
        Assert.That(flow.Cancelled, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId), Is.False);
        fake.Frame(.5f, game.Tick);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId), Is.False);
    }

    [TestCase("WHM", "GLARE_III", "TEMPERANCE", false)]
    [TestCase("WHM", "GLARE_III", "TEMPERANCE", true)]
    [TestCase("SCH", "BROIL_IV", "EXPEDIENT", false)]
    [TestCase("SCH", "BROIL_IV", "EXPEDIENT", true)]
    public void P6SourceCastCompletionPreservesFullNativeBarAndIndependentOriginalApplication(string job, string spell, string ability, bool holdNativeBar)
    {
        var stats = StartP6WeaveSource(job);
        var native = fake.BattleCharas.Find(source.EntityId)!;
        native.HoldCastUntilResponse = holdNativeBar;
        var spellId = bridge.Actions().Single(a => a.Key == spell).ActionId;
        var flow = new P6WeaveResolver(this, [spell, ability], ability);
        combat = new(flow);
        var start = game.World.Events.Elapsed;
        engine.Dispatch(new { op = "create", id = "bar-end-reference", job, level = 90, stats });
        Assert.That(engine.Dispatch(new { op = "press", id = "bar-end-reference", action = spell, sequence = "original" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        combat.Update(game.World);
        var bar = flow.Began.Single().Plan.CastSeconds;
        Assert.That(bar, Is.GreaterThan(0));
        Assert.That(native.IsCasting, Is.True); Assert.That(native.TotalCastTime, Is.EqualTo(bar));
        double? originalApplication = null, actualEffectAt = null;
        var heldAfterComplete = false;
        for (var i = 0; i < 450; i++)
        {
            fake.Frame(.01f, game.Tick);
            bridge.Advance(.01);
            var reference = engine.Dispatch(new { op = "advance", id = "bar-end-reference", seconds = .01 });
            foreach (var emitted in reference.GetProperty("events").EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "damage" &&
                e.GetProperty("args")[0].GetProperty("skill").GetString() == spell))
                originalApplication = emitted.GetProperty("args")[0].GetProperty("applicationTime").GetDouble();
            if (actualEffectAt == null && fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == spellId))
                actualEffectAt = game.World.Events.Elapsed - start;
            if (flow.Completed > 0 && actualEffectAt == null && native.IsCasting) heldAfterComplete = true;
            combat.Update(game.World);
        }
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(flow.Cancelled, Is.Zero, string.Join(Environment.NewLine, flow.Cancellations));
        Assert.That(flow.Began.Select(e => e.Key), Is.EqualTo(new[] { spell, ability }));
        var completion = flow.Released.Single(e => e.Key == spell).WorldTime - start;
        var abilityAt = flow.Began.Single(e => e.Key == ability).WorldTime - start;
        Assert.That(completion, Is.EqualTo(bar).Within(.011), "Only wrapper completion moves; retain the complete original displayed bar.");
        Assert.That(originalApplication, Is.Not.Null); Assert.That(actualEffectAt, Is.Not.Null);
        Assert.That(actualEffectAt!.Value, Is.EqualTo(originalApplication!.Value).Within(.012), "The independent pinned source owns the actual effect application time.");
        Assert.That(actualEffectAt.Value, Is.GreaterThan(completion));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == spellId), Is.EqualTo(1));
        Assert.That(heldAfterComplete, Is.EqualTo(holdNativeBar));
        if (holdNativeBar) Assert.That(abilityAt, Is.GreaterThanOrEqualTo(actualEffectAt.Value - .001), "A still-native-busy actor must not be forced to weave.");
        else Assert.That(abilityAt, Is.LessThan(actualEffectAt.Value), "Original source caster tax permits this ability before the spell's delayed hit.");
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { job, spell, holdNativeBar, bar, completion, originalApplication, actualEffectAt, abilityAt, heldAfterComplete }));
    }

    [TestCase(70)] [TestCase(80)] [TestCase(90)] [TestCase(100)]
    public void P6SourceCastCompletionHasAnExplicitSelectedNinetyContract(int level)
    {
        StartP6WeaveSource("WHM");
        NpcCombatPresets.TryGet(24, out var original);
        var preset = original! with { Profile = original.Profile with { Level = level } };
        var plan = new DsrNpcCastPlan(1.438f, 2.4f, 400, 25, 25859, SourceOwnedMana: true, SourceOwnedCadence: true);
        var method = typeof(DragonsongPartyCombat).GetMethod("UsesOriginalSourceCast", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        bool Uses(DsrNpcCastPlan selected) => (bool)method.Invoke(null, [game.World, preset, selected])!;
        Assert.That(Uses(plan), Is.EqualTo(level == 90));
        foreach (var otherJob in new uint[] { 19, 25, 33, 40 })
            Assert.That((bool)method.Invoke(null, [game.World, preset with { JobId = otherJob }, plan])!, Is.False);
        Assert.That(Uses(plan with { SourceOwnedMana = false }), Is.False);
        Assert.That(Uses(plan with { SourceOwnedCadence = false }), Is.False);
        Assert.That(Uses(plan with { SourceOwnedAbility = true }), Is.False);
        Assert.That(Uses(plan with { CastSeconds = 0 }), Is.False, "Swiftcast must never restore the original positive sheet cast.");
        DragonsongFight.Of(game.World)!.SourceOwnsP6Healing = false;
        Assert.That(Uses(plan), Is.EqualTo(level == 90), "Selected WHM casts also use the shared source action path.");
        DragonsongFight.Of(game.World)!.SourceOwnsActions = false;
        Assert.That(Uses(plan), Is.False);
    }

    [TestCase("WHM", "GLARE_III")] [TestCase("SCH", "BROIL_IV")]
    public void P6MovementBeforeOriginalCastConfirmationCancelsWithoutAnyFallbackEffect(string job, string spell)
    {
        StartP6WeaveSource(job);
        var flow = new P6WeaveResolver(this, [spell], "no-support"); combat = new(flow); combat.Update(game.World);
        var action = flow.Began.Single().Plan.ActionId;
        fake.Frame(.1f, game.Tick); bridge.Advance(.1);
        source.SetPosition(source.Position + new System.Numerics.Vector3(1, 0, 0));
        combat.CancelUnavailable(game.World);
        for (var i = 0; i < 350; i++) { fake.Frame(.01f, game.Tick); bridge.Advance(.01); }
        Assert.That(flow.Cancelled, Is.EqualTo(1)); Assert.That(flow.Completed, Is.Zero);
        Assert.That(source.Proxy!.IsCasting, Is.False);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == action), Is.False);
    }
}
