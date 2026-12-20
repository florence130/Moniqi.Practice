using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private sealed record CadenceStart(double At, uint Action, float Cast);
    private sealed record CadenceDamage(double At, uint Action, ulong Target, uint Amount);
    private sealed record CadenceTrace(CadenceStart[] Gcds, uint[] Releases, CadenceDamage[] NativeDamage, long ActualEnemyHpLost, int Cancelled, string Plan);
    private sealed class RealP6CadenceResolver(ClientCombatRuntime runtime, bool planned) : IDsrNpcCombatResolver
    {
        public bool OwnsRequiredActions => true;
        internal readonly List<CadenceStart> Gcds = [];
        internal int Cancelled;
        private bool Select(SimWorld world, string method, object?[] args)
        {
            var fight = DragonsongFight.Of(world)!;
            var selected = fight.SourceOwnsP6Healing;
            // Baseline disables only planner selection while querying. Both cohorts restore the
            // same selected wrapper/inline cadence before Begin; no source clocks are rewritten.
            try { if (!planned) fight.SourceOwnsP6Healing = false; return (bool)typeof(ClientCombatRuntime).GetMethod(method, Private)!.Invoke(runtime, args)!; }
            finally { fight.SourceOwnsP6Healing = selected; }
        }
        public bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out DsrNpcSupportPlan? plan)
        { object?[] args = [source, preset, null]; var ok = Select(world, "TryPrepareModelSupport", args); plan = (DsrNpcSupportPlan?)args[2]; return ok; }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { object?[] args = [source, target, preset, null]; var ok = Select(world, "TryPrepareModel", args); plan = (DsrNpcCastPlan?)args[3]; return ok; }
        public bool TryPrepareRequiredAction(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcActionIntent intent, out DsrNpcCastPlan? plan)
        { plan = null; return false; }
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        {
            var ok = (bool)typeof(ClientCombatRuntime).GetMethod("BeginModel", Private)!.Invoke(runtime, [source, plan])!;
            if (ok && !plan.SourceOwnedAbility) Gcds.Add(new(DragonsongFight.Of(world)!.LogTime(world)!.Value, plan.ActionId, plan.CastSeconds));
            return ok;
        }
        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan) { Cancelled++; runtime.CancelPrepared(source, plan); }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId) => throw new InvalidOperationException();
        public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
            => (bool)typeof(ClientCombatRuntime).GetMethod("ResolveModel", Private)!.Invoke(runtime, [source, target, plan])!;
        public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
            => (bool)typeof(ClientCombatRuntime).GetMethod("ResolveModel", Private)!.Invoke(runtime, [source, target, plan])!;
    }
    private CadenceTrace MeasureP6Scheduler(string job, bool planned)
    {
        Start(job, sourceRole: job == "WHM" ? PartyRole.RegenHealer : PartyRole.ShieldHealer);
        game.World.Numbers = DragonsongNumbers.For("P6");
        P6Fight.SourceOwnsActions = true; P6Fight.SourceOwnsP6Healing = true;
        P6Fight.BindP6SupportPath(game.World, [Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero]);
        game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.NidhoggP6, Level: 90, Targetable: true));
        fake.Frame(.05f, game.Tick);
        Models().Remove(source); bridge.Dispose();
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        if (job == "SCH") PrepareP6Eos(); // Real original preparation is identical and outside both measured windows.
        SetP6Clock(62);
        var route = new RealP6CadenceResolver(runtime, planned);
        var scheduler = new DragonsongPartyCombat(route);
        var enemies = game.World.Children.OfType<SimEnemy>().Where(e => e.SpawnConfig.IsHostile).ToArray();
        var enemyHealth = enemies.Sum(e => (long)e.Health);
        var enemyIds = enemies.Select(e => (ulong)e.GameObjectId).ToHashSet();
        var damage = new List<CadenceDamage>();
        var cursor = fake.BattleCharas.ActionEffects.Count;
        var damageType = ActionEffectEntry.Damage(1, 5).Type;
        // Follow both cohorts through the Dia refresh and the next hardcasts. Sample
        // Temperance during Wroth, before its original 20 seconds expire.
        var temperanceCovered = false;
        var end = game.World.Events.Elapsed + 30;
        while (game.World.Events.Elapsed < end)
        {
            AdvanceP6Pet(.05);
            scheduler.Update(game.World);
            if (job == "WHM" && planned && P6Fight.LogTime(game.World) is >= 85.9f and <= 86.1f)
                temperanceCovered |= game.World.Party.AllMembers().All(member => member.FindStatus(1873, source.GameObjectId) != null);
            foreach (var emitted in fake.BattleCharas.ActionEffects.Skip(cursor).Where(e => e.Source == source.EntityId))
                foreach (var target in (emitted.Effect.Targets ?? []).Where(t => enemyIds.Contains(t.Id.Id)))
                    foreach (var effect in (target.Effects ?? []).Where(e => e.Type == damageType))
                        damage.Add(new(P6Fight.LogTime(game.World)!.Value, emitted.Effect.ActionId, target.Id.Id,
                            (uint)effect.Value + ((effect.Param4 & 0x40) != 0 ? (uint)effect.Param3 << 16 : 0u)));
            cursor = fake.BattleCharas.ActionEffects.Count;
        }
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        if (job == "WHM" && planned)
            Assert.That(temperanceCovered, Is.True,
                "The selected comparator must deliver actual Temperance party coverage as well as preserve offensive cadence.");
        return new(route.Gcds.ToArray(), fake.BattleCharas.ActionEffects.Where(e => e.Source == source.EntityId).Select(e => e.Effect.ActionId).ToArray(),
            damage.ToArray(), enemyHealth - enemies.Sum(e => (long)e.Health), route.Cancelled, JsonSerializer.Serialize(P6Fight.P6SupportSnapshot));
    }

    [TestCase("WHM")] [TestCase("SCH")]
    public void P6HealerRealSchedulerMustNotLoseOffensiveGcdsToPlannedSupport(string job)
    {
        var baseline = MeasureP6Scheduler(job, false);
        Stop();
        var supported = MeasureP6Scheduler(job, true);
        var paired = supported.Gcds.Zip(baseline.Gcds, (actual, original) => actual.At - original.At).ToArray();
        var maximumLag = paired.Length == 0 ? double.PositiveInfinity : paired.Max();
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Job = job, Baseline = baseline, Planned = supported, MaximumGcdAdmissionLag = maximumLag }));
        Assert.That(baseline.ActualEnemyHpLost, Is.Positive);
        Assert.That(supported.ActualEnemyHpLost, Is.Positive);
        Assert.That(baseline.Gcds.Count(g => g.Cast > 0), Is.GreaterThan(4), "The comparator must include real original hardcasts");
        Assert.That(supported.Gcds.Count(g => g.Cast > 0), Is.GreaterThan(4));
        Assert.That(supported.Releases.Any(a => a is 25862 or 16545), Is.True, "The measured cohort must actually release planned support");
        Assert.Multiple(() =>
        {
            Assert.That(baseline.Cancelled, Is.Zero);
            Assert.That(supported.Cancelled, Is.Zero);
            Assert.That(supported.Gcds.Length, Is.GreaterThanOrEqualTo(baseline.Gcds.Length), "Lost offensive GCDs are a real cadence gap");
            Assert.That(maximumLag, Is.LessThanOrEqualTo(.11), "More than one decision tick of added GCD drift is not lossless weaving");
        });
    }
}
