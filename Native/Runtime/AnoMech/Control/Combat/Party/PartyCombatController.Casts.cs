#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Control;

public abstract partial class PartyCombatController
{
    internal interface IAssignment
    {
        bool Current(SimWorld world);
        void Confirm(SimPartyNpc source, float now);
    }

    internal readonly record struct InterruptTarget(uint Action, Guid Execution);
    private sealed record Pending(Guid Id, SimCharacter Target, Vector3 Origin, PartyCastPlan Plan, bool Support,
        IAssignment? Required, InterruptTarget? Interrupt, float Started, PlayerRaise? Raise);

    private const float SlidecastSeconds = .5f;
    private static bool MovedBeforeSlidecast(SimWorld world, SimPartyNpc source, Pending cast)
        => cast.Plan.CastSeconds > 0 && !CombatCastMovement.CanWalkDuringCast(source) &&
            world.Events.Elapsed < cast.Started + cast.Plan.CastSeconds - SlidecastSeconds &&
            Vector3.DistanceSquared(source.Position, cast.Origin) > .01f;

    internal void CancelUnavailable(SimWorld world)
    {
        List<(SimPartyNpc Source, Pending Cast)>? invalid = null;
        foreach (var (source, cast) in pending)
        {
            if (CanContinue(world, source, cast) && !MovedBeforeSlidecast(world, source, cast) && !RedundantCure(world, cast)) continue;
            (invalid ??= []).Add((source, cast));
        }
        if (invalid == null) return;
        foreach (var (source, cast) in invalid) Cancel(world, source, cast);
    }

    private static bool RedundantCure(SimWorld world, Pending cast) =>
        cast.Support && NpcHealingPolicy.BasicCure(cast.Plan.ActionId) && cast.Target.Health >= cast.Target.MaxHealth &&
        world.Events.Elapsed < cast.Started + cast.Plan.CastSeconds - SlidecastSeconds;

    private static bool ValidPlan(PartyCastPlan plan) =>
        float.IsFinite(plan.CastSeconds) && plan.CastSeconds >= 0 && float.IsFinite(plan.RecastSeconds) &&
        plan.RecastSeconds > 0 && float.IsFinite(plan.Range) && plan.Range >= 0;

    private static bool CanStartMovingOrStationary(SimWorld world, SimPartyNpc source, PartyCastPlan plan) =>
        plan.CastSeconds == 0 || CombatCastMovement.CanWalkDuringCast(source) ||
        !Moving(source) && source.ReadyForStationaryCast(world.Events.Elapsed, plan.CastSeconds);

    private static bool ValidTarget(SimWorld world, SimCharacter target, PlayerRaise? raise) =>
        target.IsActive && (raise == null ? !target.Dead : raise.Current(world, target)) &&
        target is not SimEnemy { Targetable: false };

    internal bool Begin(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset,
        PartyCastPlan plan, bool support, IAssignment? required = null, InterruptTarget? interruptCast = null, PlayerRaise? raise = null)
    {
        var held = !support && HoldsOffense(world);
        if (held || !ValidTarget(world, target, raise) || !ValidPlan(plan) || !InReach(source, target, plan) ||
            !CanStartMovingOrStationary(world, source, plan) || source.Proxy is not { } proxy || proxy.Mana < plan.ManaCost ||
            !resolver.BeginPrepared(world, source, preset, plan))
        {
            resolver.CancelPrepared(source, plan);
            lastWhy[source] = $"begin {plan.ActionId}: ceaseFire={held} target={target.IsActive}/{target.Dead} " +
                $"reach={InReach(source, target, plan)} range={plan.Range:F2} distance={Vector3.Distance(source.Position, target.Position):F2} " +
                $"hitboxes={source.HitboxRadius:F2}+{target.HitboxRadius:F2} targetId={target.EntityId:X} moving={Moving(source)}";
            return false;
        }
        var cast = new Pending(Guid.NewGuid(), target, source.Position, plan, support, required, interruptCast, world.Events.Elapsed, raise);
        pending[source] = cast;
        lastBegin[source] = world.Events.Elapsed;
        idleLogged.Remove(source);
        completedSourceCasts.Remove(source);
        if (!plan.SourceOwnedCadence)
            readyAt[source] = MathF.Max(readyAt.GetValueOrDefault(source), world.Events.Elapsed + plan.RecastSeconds);
        try
        {
            var timing = Timing(world, preset, plan);
            world.Party.Act(source, new EnemyAction(plan.ActionId != 0 ? plan.ActionId : preset.Action.ActionId)
            {
                // A zero override still adds the cast-bar offset. Confirm native instants
                // inline and leave the input lock, GCD and impact with the job model.
                Cast = new() { CastSecondsOverride = timing.OriginalInstant(preset, plan) ? null : plan.CastSeconds },
                AllowCasterWalk = true,
                CompleteSourceCastAtBarEnd = timing.OriginalCast(preset, plan),
                OnCastMoved = () => Cancel(world, source, cast),
                PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() => Release(world, source, preset, cast)),
            }, target);
            CastStarted(world, source, plan);
        }
        catch
        {
            Cancel(world, source, cast);
            throw;
        }
        return true;
    }

    private protected string LastRefusal(SimPartyNpc source) => lastWhy.GetValueOrDefault(source) ?? "rejected";

    private bool CanContinue(SimWorld world, SimPartyNpc source, Pending cast) =>
        source.IsActive && source.AiEnabled && !source.Dead && !source.ActionsLocked && world.Party.IsBotDriven(source) &&
        world.Party.ContainsMember(source) && !world.Party.IsUsingLimitBreak(source) &&
        (cast.Support || !HoldsOffense(world)) && ValidTarget(world, cast.Target, cast.Raise) &&
        (cast.Interrupt is not { } interrupt || cast.Target is SimEnemy { IsCasting: true } &&
            cast.Target.Casting.ActionId == interrupt.Action && cast.Target.Casting.ActionExecutionId == interrupt.Execution) &&
        cast.Required?.Current(world) != false;

    private EnemyActionResponseDisposition Release(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, Pending cast)
    {
        if (!pending.TryGetValue(source, out var current) || current.Id != cast.Id) return EnemyActionResponseDisposition.Owned;
        pending.Remove(source);
        var plan = cast.Plan;
        if (!CanContinue(world, source, cast) || !InReach(source, cast.Target, plan) ||
            MovedBeforeSlidecast(world, source, cast) ||
            !plan.SourceOwnedMana && !source.TrySpendMana(plan.ManaCost))
        {
            resolver.CancelPrepared(source, plan);
            EndBar(source);
            return EnemyActionResponseDisposition.Owned;
        }
        var resolved = false;
        try
        {
            resolved = cast.Support
                ? resolver.ResolveSupportPrepared(world, source, cast.Target, preset, cast.Id, plan)
                : resolver.ResolvePrepared(world, source, (SimEnemy)cast.Target, preset, cast.Id, plan);
            if (resolved && cast.Raise != null) releasedRaise = cast.Raise.Spell;
            if (resolved && Timing(world, preset, plan).OriginalCast(preset, plan))
                completedSourceCasts[source] = (source.Casting.Revision, plan.ActionId);
            if (resolved) cast.Required?.Confirm(source, world.Events.Elapsed);
            if (resolved && cast.Interrupt is { } interrupted && cast.Target is SimEnemy { IsCasting: true } knight
                && knight.Casting.ActionExecutionId == interrupted.Execution)
                knight.CancelCast(CastCancelReason.Interrupted);
            return resolved ? EnemyActionResponseDisposition.Owned : EnemyActionResponseDisposition.Uncertain;
        }
        finally
        {
            if (!resolved) { resolver.CancelPrepared(source, plan); EndBar(source); }
        }
    }

    // A silent owned response needs an explicit end to release the native cast bar.
    private static void EndBar(SimPartyNpc source)
    {
        if (source.Proxy is { Exists: true, IsCasting: true }) source.Casting.Cancel(CastCancelReason.Interrupted);
    }

    // A bar no one will close: its time is up and no cast of ours is pending on it.
    private readonly Dictionary<SimPartyNpc, float> overdueSince = [];
    private void CloseOverdueBars(SimWorld world, ReadOnlySpan<SimPartyNpc> members, float now)
    {
        foreach (var bot in members)
        {
            if (bot.Proxy is not { Exists: true, IsCasting: true } proxy || pending.ContainsKey(bot) || world.Party.IsUsingLimitBreak(bot)
                || proxy.TotalCastTime <= 0f || proxy.CurrentCastTime < proxy.TotalCastTime - .01f)
            {
                overdueSince.Remove(bot);
                continue;
            }
            if (!overdueSince.TryGetValue(bot, out var since) || since > now) { overdueSince[bot] = now; continue; }
            if (now - since < 1.5f) continue;
            overdueSince.Remove(bot);
            Core.DiagnosticLog.Warn($"[PartyCombat] {bot.Role} job={bot.ClassJob}: bar {proxy.CastActionId} ended {now - since:F1}s ago with no release; cancelled.");
            bot.Casting.Cancel(CastCancelReason.Interrupted);
        }
    }

    private void Cancel(SimWorld world, SimPartyNpc source, Pending cast)
    {
        if (!pending.TryGetValue(source, out var current) || !ReferenceEquals(current, cast)) return;
        pending.Remove(source);
        completedSourceCasts.Remove(source);
        CastCancelled(world, source, cast.Plan, cast.Started, cast.Origin);
        source.CastMovePauseRemaining = 0;
        resolver.CancelPrepared(source, cast.Plan);
        world.Party.CancelAction(source, CastCancelReason.Interrupted);
    }

    private static bool InReach(SimCharacter source, SimCharacter target, PartyCastPlan plan)
    {
        // A self-only action can be prepared while the bot is targeting a distant enemy.
        if (plan.Range <= 0 && plan.ActionId != 0
            && Natives.Data.Action(plan.ActionId) is { ActionCategory: 4 } selfRow && (selfRow is { CanTargetSelf: true, CanTargetParty: false, TargetArea: false } || selfRow.TargetArea)) return true;
        var away = source.Position - target.Position;
        away.Y = 0;
        return away.Length() <= plan.Range + source.HitboxRadius + target.HitboxRadius;
    }

    private static bool Moving(SimCharacter source)
        => source.CastMovePauseRemaining <= 0 && source.MoveDestination is { } destination && Vector3.DistanceSquared(source.Position, destination) > .01f;
}
