using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

// SourceOwnedAbility is opt-in proof of an original instant ability with no primary or secondary GCD cooldown.
public sealed record DsrNpcCastPlan(float CastSeconds, float RecastSeconds, uint ManaCost, float Range, uint ActionId = 0,
    NpcOrdinaryPlan? NumericPlan = null, bool SourceOwnedMana = false, bool SourceOwnedCadence = false, bool SourceOwnedAbility = false, bool SourceOwnedP1DragoonPlan = false, bool SourceOwnedDsrTiming90 = false)
{
    public SimCharacter? PreparedTarget { get; init; }
    internal CombatJobSync EncounterSync { get; init; }
    internal bool SourceOwnedInstantWeaponskill { get; init; }
}
public sealed record DsrNpcSupportPlan(SimCharacter Target, DsrNpcCastPlan Cast);
public enum DsrNpcActionKind { Explicit, UniversalMitigation }
public sealed record DsrNpcActionIntent(uint ActionId, SimCharacter Target, string Reason, DsrNpcActionKind Kind = DsrNpcActionKind.Explicit);

public interface IDsrNpcCombatResolver
{
    bool OwnsRequiredActions => false;
    void ConfigurePartyAtStart(SimWorld world) { }
    bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan);
    bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId);
    bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out DsrNpcSupportPlan? plan)
    { plan = null; return false; }
    bool TryPrepareRequiredAction(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcActionIntent intent, out DsrNpcCastPlan? plan)
    { plan = null; return false; }
    // Why the last TryPrepareRequiredAction returned false (diagnostics only).
    string? RequiredRefusal => null;
    // Seconds until the bot's job model can start its next weaponskill/spell, or null without a live model.
    // Scheduling only: DragonsongPartyCombat spends its decision budget on the bots nearest their GCD.
    double? GcdRemaining(SimPartyNpc source) => null;
    bool CanQueryOrdinaryActions(SimPartyNpc source) => true;
    bool RequiresMeleeTarget(SimPartyNpc source) => false;
    // Seconds until the bot's next ability is ready: 0 when one is ready now (declined for its weave fit, a plan hold
    // or range), else the soonest cooldown, or null when none is cooling down or there is no live model. Scheduling only.
    double? NextAbilityReady(SimPartyNpc source) => null;
    // Diagnostic: the source model's state and ready keys, for an idle report (null without a model).
    string? DescribeModel(SimPartyNpc source) => null;
    bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
        => false;
    bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan) => true;
    void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan) { }
    bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
        => Resolve(world, source, target, preset, executionId);
}

internal sealed class DsrNpcCombat(IDsrNpcCombatResolver resolver, Action<SimCharacter, SimCharacter, uint>? actionSucceeded = null)
{
    private readonly Dictionary<SimPartyNpc, float> readyAt = new();
    private readonly Dictionary<SimPartyNpc, PendingCast> pending = new();
    private readonly Dictionary<int, Vector3> combatGoals = new();
    internal IReadOnlyDictionary<int, Vector3> CombatGoals => combatGoals;
    private sealed record PendingCast(Guid Id, SimCharacter Target, Vector3 Origin, DsrNpcCastPlan Plan, DsrNpcActionIntent? Required);

    internal static string? SelectTarget(Rules.DsrEncounter encounter, int slot)
    {
        var candidates = encounter.Actors.Where(a => a.Targetable && a.HP > 0 && a.Key != "Haurchefant" &&
            !(a.Key == "BossP5" && encounter.Surrendered)).ToArray();
        var meteors = candidates.Where(a => a.Key.StartsWith("Meteor")).OrderBy(a => a.Key).ToArray();
        if (meteors.Length > 0) return meteors[slot % meteors.Length].Key;
        if (encounter.Phase == Rules.Phase.P4Rescue)
            return candidates.FirstOrDefault(a => a.Key == "Spear")?.Key ?? candidates.FirstOrDefault(a => a.Key == "SerCharibert")?.Key;
        if (candidates.Length == 0) return null;
        var high = candidates.Max(a => a.HP);
        var balanced = candidates.Where(a => high - a.HP <= 2).OrderBy(a => a.Key).ToArray();
        return balanced[slot % balanced.Length].Key;
    }

    internal static string? RequiredProvokeTarget(Rules.DsrEncounter encounter, int slot)
    {
        if (slot is < 0 or > 1 || !encounter.Party[slot].Alive || encounter.Party[slot].HeavenlyHeelVulnerable) return null;
        var key = encounter.Phase == Rules.Phase.P2Thordan ? "BossP2" : encounter.Phase == Rules.Phase.P5Thordan ? "BossP5" : null;
        var actor = key == null ? null : encounter.FindActor(key);
        return actor is { Targetable: true, HP: > 0, TargetSlot: >= 0 and < 2 } && actor.TargetSlot != slot &&
            encounter.Party[actor.TargetSlot].HeavenlyHeelVulnerable ? key : null;
    }

    private static DsrNpcActionIntent? RequiredAction(Rules.DsrEncounter encounter, SimPartyNpc source, int slot, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        if (source.ClassJob is 19 or 21 or 32 or 37 && RequiredProvokeTarget(encounter, slot) is { } key && actors.TryGetValue(key, out var boss))
            return new(7533, boss, "Heavenly Heel requires a tank swap");
        var interrupt = source.ClassJob switch { 19 or 21 or 32 or 37 => 7538u, 23 or 31 or 38 => 7551u, _ => 0u };
        if (interrupt != 0 && encounter.CurrentCast("SerAdelphel") is { Interruptible: true } &&
            actors.TryGetValue("SerAdelphel", out var knight) && knight.Targetable && !knight.Dead)
            return new(interrupt, knight, "Interrupt Holiest Hallowing");
        if (slot is >= 0 and < 2 && source.ClassJob is 19 or 21 or 32 or 37 &&
            encounter.Hazards.Where(h => !h.Resolved && h.TargetSlot == slot && h.Label.Contains("坦克") &&
                h.Resolve >= encounter.Time && h.Resolve <= encounter.Time + 3).OrderBy(h => h.Resolve).FirstOrDefault() is { } buster &&
            encounter.Party[slot].MitigationUntil < buster.Resolve && !source.ActiveStatuses.Any(status =>
                Mitigation.ByStatusId.TryGetValue(status.StatusId, out var effect) && effect.Damage > 0 &&
                (status.RemainingTime == 0 || status.RemainingTime > buster.Resolve - encounter.Time)))
            return new(0, source, "Mitigate " + buster.Label, DsrNpcActionKind.UniversalMitigation);
        return null;
    }

    internal void Update(Rules.DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        var now = world.Events.Elapsed;
        combatGoals.Clear();
        foreach (var (source, cast) in pending.ToArray())
            if (!source.AiEnabled || source.Dead || source.ActionsLocked || ElementActionBlocked(encounter, (int)source.Role) || encounter.Paused ||
                !cast.Target.IsActive || cast.Target.Dead ||
                cast.Plan.CastSeconds > 0 && Vector3.DistanceSquared(source.Position, cast.Origin) > .01f)
            {
                pending.Remove(source);
                resolver.CancelPrepared(source, cast.Plan);
                world.Party.CancelAction(source, CastCancelReason.Interrupted);
            }
        if (encounter.Paused || encounter.Cleared) return;
        for (var slot = 0; slot < 8; slot++)
        {
            if (world.Party.Get(slot) is not SimPartyNpc source || !source.AiEnabled || source.Dead || source.ActionsLocked || ElementActionBlocked(encounter, slot) ||
                source.Casting.IsBusy || world.Party.IsUsingLimitBreak(source) || pending.ContainsKey(source) ||
                !NpcCombatPresets.TryGet(source.ClassJob, out var preset) || preset == null) continue;
            string? targetKey = null;
            var sourceSlot = slot;
            SimCharacter target;
            DsrNpcCastPlan? plan;
            var required = resolver.OwnsRequiredActions ? RequiredAction(encounter, source, slot, actors) : null;
            var support = false;
            if (required != null)
            {
                if (pending.Values.Any(cast => cast.Required != null && ReferenceEquals(cast.Target, required.Target) &&
                    (cast.Required.ActionId == required.ActionId || cast.Required.ActionId is 7538 or 7551 && required.ActionId is 7538 or 7551))) continue;
                target = required.Target;
                support = required.Kind == DsrNpcActionKind.UniversalMitigation;
                targetKey = actors.FirstOrDefault(pair => ReferenceEquals(pair.Value, target)).Key;
                if (!resolver.TryPrepareRequiredAction(world, source, preset, required, out plan)) continue;
            }
            else
            {
                if (readyAt.GetValueOrDefault(source) > now) continue;
                support = resolver.TryPrepareSupport(world, source, preset, out var supportPlan) && supportPlan != null;
                if (support) { target = supportPlan!.Target; plan = supportPlan.Cast; }
                else
                {
                    targetKey = SelectTarget(encounter, slot);
                    if (targetKey == null || !actors.TryGetValue(targetKey, out var enemy) ||
                        !resolver.TryPrepare(world, source, enemy, preset, out plan)) continue;
                    target = plan?.PreparedTarget ?? enemy;
                    support = target is not SimEnemy;
                }
            }
            if (!target.IsActive || target.Dead || plan == null ||
                required != null && ((required.Kind == DsrNpcActionKind.UniversalMitigation ? plan.ActionId == 0 : plan.ActionId != required.ActionId) || !plan.SourceOwnedMana) ||
                support && !IsSupportTarget(world, actors, target) ||
                !float.IsFinite(plan.CastSeconds) || plan.CastSeconds < 0 || !float.IsFinite(plan.RecastSeconds) || plan.RecastSeconds <= 0 ||
                !float.IsFinite(plan.Range) || plan.Range < 0) continue;
            var reach = plan.Range + source.HitboxRadius + target.HitboxRadius;
            var away = source.Position - target.Position; away.Y = 0;
            if (away.Length() > reach)
            {
                combatGoals[slot] = target.Position + Vector3.Normalize(away) * MathF.Max(0, reach - .5f);
                continue;
            }
            if (
                plan.CastSeconds > 0 && source.MoveDestination is { } destination && Vector3.DistanceSquared(source.Position, destination) > .01f ||
                source.Proxy is not { } proxy || proxy.Mana < plan.ManaCost) continue;
            var cast = new PendingCast(Guid.NewGuid(), target, source.Position, plan, required);
            if (!resolver.BeginPrepared(world, source, preset, plan)) continue;
            pending[source] = cast; readyAt[source] = now + (source.ClassJob == 23 && plan.NumericPlan != null ? .6f : plan.RecastSeconds);
            world.Party.Act(source, new EnemyAction(plan.ActionId != 0 ? plan.ActionId : preset.Action.ActionId)
            {
                Cast = new() { CastSecondsOverride = plan.CastSeconds },
                PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() =>
                {
                    if (!pending.TryGetValue(source, out var current) || current.Id != cast.Id)
                        return EnemyActionResponseDisposition.Owned;
                    pending.Remove(source);
                    var currentRequired = required == null ? null : RequiredAction(encounter, source, sourceSlot, actors);
                    if (
                        !source.AiEnabled || source.Dead || source.ActionsLocked || ElementActionBlocked(encounter, sourceSlot) || !target.IsActive || target.Dead ||
                        required != null && (currentRequired == null || currentRequired.Kind != required.Kind || currentRequired.ActionId != required.ActionId || !ReferenceEquals(currentRequired.Target, target)) ||
                        encounter.Paused || (support
                            ? !IsSupportTarget(world, actors, target)
                            : !encounter.Actors.Any(a => a.Key == targetKey && a.Targetable && a.HP > 0) ||
                              targetKey == "BossP5" && encounter.Surrendered) ||
                        Vector3.Distance(source.Position, target.Position) > plan.Range + source.HitboxRadius + target.HitboxRadius ||
                        plan.CastSeconds > 0 && Vector3.DistanceSquared(source.Position, cast.Origin) > .01f ||
                        !plan.SourceOwnedMana && !source.TrySpendMana(plan.ManaCost))
                    {
                        resolver.CancelPrepared(source, plan);
                        var action = plan.ActionId != 0 ? plan.ActionId : preset.Action.ActionId;
                        if (plan.CastSeconds > 0 && source.Proxy is { Exists: true, IsCasting: true } native && native.CastActionId == action)
                            source.Casting.Cancel(CastCancelReason.Interrupted);
                        return EnemyActionResponseDisposition.Owned;
                    }
                    var resolved = false;
                    try
                    {
                        resolved = support
                            ? resolver.ResolveSupportPrepared(world, source, target, preset, cast.Id, plan)
                            : resolver.ResolvePrepared(world, source, (SimEnemy)target, preset, cast.Id, plan);
                        if (resolved) actionSucceeded?.Invoke(source, target, plan.ActionId != 0 ? plan.ActionId : preset.Action.ActionId);
                        return resolved ? EnemyActionResponseDisposition.Owned : EnemyActionResponseDisposition.Uncertain;
                    }
                    finally
                    {
                        if (!resolved) resolver.CancelPrepared(source, plan);
                    }
                })
            }, target);
        }
    }

    private static bool ElementActionBlocked(Rules.DsrEncounter encounter, int slot)
        => encounter.Party[slot].PyreticUntil > encounter.Time || encounter.Party[slot].StatusStacks.ContainsKey(3480);

    private static bool IsSupportTarget(SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors, SimCharacter target)
        => world.Party.AllMembers().Any(member => ReferenceEquals(member, target)) ||
           target is SimEnemy { SpawnConfig.IsHostile: false, Targetable: true, IsActive: true, Dead: false, Proxy.Exists: true } ally &&
           actors.Values.Any(actor => ReferenceEquals(actor, ally));

}
