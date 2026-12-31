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
    private readonly Dictionary<SimPartyNpc, float> decisionAt = [];
    private int ordinaryCursor;

    private bool CanDecideAfterConfirmedCast(DecisionFrame frame, SimPartyNpc source)
        => frame.Rules.SourceCadence &&
            source.ClassJob is 24 or 28 && resolver.GcdRemaining(source) is >= .75 and <= 1 &&
            completedSourceCasts.TryGetValue(source, out var completed) &&
            source.Casting.Revision == completed.Revision && source.Casting.ActionId == completed.Action &&
            (!source.Casting.IsCasting || source.Casting.Progress >= 1) && !pending.ContainsKey(source);

    private bool Available(DecisionFrame frame, SimPartyNpc source) =>
        !frame.Pressed.Contains(source) && frame.World.Party.IsBotDriven(source) && source.AiEnabled &&
        !source.Dead && !source.ActionsLocked && (!source.Casting.IsBusy || CanDecideAfterConfirmedCast(frame, source)) &&
        !frame.World.Party.IsUsingLimitBreak(source) && !pending.ContainsKey(source) && readyAt.GetValueOrDefault(source) <= frame.Now;

    private bool DueForOrdinary(DecisionFrame frame, SimPartyNpc source) =>
        decisionAt.GetValueOrDefault(source) <= frame.Now && (!frame.Rules.SourceCadence || resolver.CanQueryOrdinaryActions(source));

    private void PressPriorityActions(DecisionFrame frame, ReadOnlySpan<SimPartyNpc> members)
    {
        var world = frame.World;
        if (frame.Rules.AssignedLimitBreaks && world.Party.LimitBreakEncounter is { } encounter)
        {
            foreach (var member in members)
            {
                if (!Available(frame, member) || encounter.AssignedLimitBreak(member) is not { } aim) continue;
                frame.Pressed.Add(member);
                if (resolver.CanQueryOrdinaryActions(member)) world.Party.TryAssignedLimitBreak(member, aim);
            }
        }
        if (!budget.Limited || !frame.Rules.CheckInterrupts) return;
        foreach (var source in members)
        {
            if (Available(frame, source) && NpcCombatPresets.TryGet(source.ClassJob, out var preset) &&
                preset != null && TryInterrupt(world, source, preset)) frame.Pressed.Add(source);
        }
    }

    private void DecideOrdinaryActions(DecisionFrame frame, ReadOnlySpan<SimPartyNpc> members, bool requested)
    {
        stats.Frames++;
        var allowance = budget.Accrue(frame.Now);
        if (!requested && !budget.MustRun && !HasDueSeat(frame, members, readyGcdOnly: true))
        {
            stats.Skipped++;
            return;
        }

        Span<PartyDecisionSeat> order = members.Length <= 8
            ? stackalloc PartyDecisionSeat[members.Length] : new PartyDecisionSeat[members.Length];
        var count = SnapshotDecisionOrder(frame, members, order);
        var decisions = 0;
        foreach (var seat in order[..count])
        {
            if (decisions >= allowance) break;
            var source = members[seat.Index];
            if (!Available(frame, source) || !NpcCombatPresets.TryGet(source.ClassJob, out var preset) || preset == null) continue;
            // Unlimited runs process interrupts and eligibility live, in roster order.
            if (!budget.Limited && (frame.Rules.CheckInterrupts && TryInterrupt(frame.World, source, preset) || !DueForOrdinary(frame, source))) continue;
            decisions++;
            stats.Decisions++;
            ordinaryCursor = (seat.Index + 1) % members.Length;
            decisionAt[source] = frame.Now + .1f;
            if (TryOrdinaryAction(frame, source, preset, budget.Limited ? seat.Gcd : null)) stats.Begun++;
        }
        budget.Spend(allowance);
        if (decisions >= allowance && HasDueSeat(frame, members, readyGcdOnly: false)) stats.Starved++;
    }

    private bool HasDueSeat(DecisionFrame frame, ReadOnlySpan<SimPartyNpc> members, bool readyGcdOnly)
    {
        if (readyGcdOnly && (!budget.Limited || !frame.Rules.SourceCadence)) return false;
        foreach (var source in members)
            if (Available(frame, source) && DueForOrdinary(frame, source) &&
                (!readyGcdOnly || resolver.GcdRemaining(source) is <= .0001)) return true;
        return false;
    }

    private int SnapshotDecisionOrder(DecisionFrame frame, ReadOnlySpan<SimPartyNpc> members, Span<PartyDecisionSeat> order)
    {
        if (!budget.Limited)
        {
            for (var i = 0; i < members.Length; i++) order[i] = new(i, false, 0, 0, 0);
            return members.Length;
        }

        // Snapshot deadlines before a decision can change another seat. Recheck availability at dispatch.
        var count = 0;
        for (var i = 0; i < members.Length; i++)
        {
            var index = (ordinaryCursor + i) % members.Length;
            var source = members[index];
            if (!Available(frame, source) || !DueForOrdinary(frame, source)) continue;
            var gcd = resolver.GcdRemaining(source) ?? 0;
            var urgent = UrgentSupport(frame.World, source, frame.Rules.Preparing);
            var seat = new PartyDecisionSeat(index, urgent, DecisionRank(frame, source, gcd), decisionAt.GetValueOrDefault(source), gcd);
            seat.Insert(order, count++);
        }
        return count;
    }

    private double DecisionRank(DecisionFrame frame, SimPartyNpc source, double gcd)
    {
        if (gcd <= .05) return 0;
        if (CanDecideAfterConfirmedCast(frame, source) && gcd <= 1) return .5;
        if (!frame.Rules.PrioritizeWeaves) return gcd;
        return gcd >= .75 ? 1 : 2;
    }

    private bool TryOrdinaryAction(DecisionFrame frame, SimPartyNpc source, NpcCombatPreset preset, double? gcd)
    {
        var world = frame.World;
        if (!frame.Rules.Preparing && PartyHealerRaise.RaiseId(source) != 0 &&
            TryRaisePlayer(world, source, preset)) return true;
        if (swiftRaise?.Spell.Caster == source) return false;
        if (resolver.TryPrepareSupport(world, source, preset, out var support) && support != null)
        {
            if (Begin(world, source, support.Target, preset, support.Cast, true)) return true;
            // Begin cancelled the rejected plan. Only a ready healer may fall back to its rotation.
            if (!frame.Rules.SourceCadence || frame.Rules.Preparing || !support.Cast.SourceOwnedCadence ||
                CombatHealerJobs.Find(source.ClassJob) == null || !Available(frame, source) ||
                !resolver.CanQueryOrdinaryActions(source)) return false;
        }
        var boss = SelectTarget(world, source);
        if (boss == null)
        {
            lastWhy[source] = "no boss this source may damage";
            return false;
        }
        if (world.Party.AutoStop.HeldBoss(world) == boss) return false;
        if (!resolver.TryPrepare(world, source, boss, preset, out var plan))
        {
            stats.Declined++;
            ScheduleRetry(frame, source, gcd);
            lastWhy[source] = $"source model declined {boss.DisplayName} at {Vector3.Distance(source.Position, boss.Position):F1}y (hitboxes {source.HitboxRadius:F1}+{boss.HitboxRadius:F1})";
            return false;
        }
        if (plan == null)
        {
            lastWhy[source] = "prepared no plan";
            return false;
        }
        var target = plan.PreparedTarget ?? boss;
        return Begin(world, source, target, preset, plan, target is not SimEnemy);
    }

    private void ScheduleRetry(DecisionFrame frame, SimPartyNpc source, double? gcd)
    {
        if (gcd is > 0)
            decisionAt[source] = frame.Now + (float)RetryDelay(frame, source, gcd.Value);
        if (CanDecideAfterConfirmedCast(frame, source)) decisionAt[source] = frame.Now + .02f;
    }

    private double RetryDelay(DecisionFrame frame, SimPartyNpc source, double gcd)
    {
        var healer = CombatJobCatalog.Find(source.ClassJob)?.Role == "healer";
        if (!healer && frame.Rules.PrioritizeWeaves && gcd < .75) return gcd;
        if (gcd <= 1) return Math.Clamp(gcd, .01, .1);
        // A transient animation lock is not a cooldown. Keep polling weave windows and healer support.
        if (healer || resolver.NextAbilityReady(source) is not (> 0 and var ability)) return Math.Min(.3, gcd - .9);
        var slot = NextPlanOpen(frame.World, source);
        return Math.Max(.01, Math.Min(gcd, Math.Min(ability, slot)));
    }
}
