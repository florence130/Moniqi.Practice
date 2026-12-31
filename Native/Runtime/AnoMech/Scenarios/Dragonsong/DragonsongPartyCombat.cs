#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongPartyCombat(IPartyCombatResolver owner, int ordinaryDecisionBudget = int.MaxValue)
    : PartyCombatController(owner, ordinaryDecisionBudget)
{
    private protected override bool HoldsOffense(SimWorld world) => CeaseFire(world);
    private protected override bool? HasSharedTarget(SimWorld world) => Target(world) != null;
    private protected override SimEnemy? SelectTarget(SimWorld world, SimPartyNpc source) =>
        Target(world, source, resolver.RequiresMeleeTarget(source));

    private protected override RaiseScope? CurrentRaiseScope(SimWorld world)
    {
        var fight = DragonsongFight.Of(world);
        return fight == null ? null : new(fight, fight.PhaseGeneration, null,
            fight.SourceOwnsActions && !fight.OpeningPrecast && DragonsongCombatWindows.Supports(fight.Phase));
    }

    private protected override DecisionRules PrepareFrame(SimWorld world)
    {
        var fight = DragonsongFight.Of(world);
        if (fight == null) return default;
        fight.SourceOwnsActions = resolver.OwnsRequiredActions;
        if (Plugin.Multiplayer is not { InSession: true, IsHost: false }) fight.UpdateAutoStop(world);
        var sourceCadence = fight is { SourceOwnsActions: true } && DragonsongCombatWindows.Supports(fight.Phase);
        var prioritizeWeaves = fight is { SourceOwnsActions: true, HasFinalRaidPlan90: true } or
            { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true, P2Preparing: false, OpeningPrecast: false } or
            { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } or
            { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true, MeteorStrategy: null };
        // Before the first hostile target exists, spend the first available decision on
        // the jobs that can actually complete preparation. Keep normal admission and GCDs.
        var preparing = fight is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            (fight is { Phase: "P1", P1Preparing: true, WaitingForOpeningFormation: false } or { Phase: "P2", P2Preparing: true });
        return new(sourceCadence, prioritizeWeaves, preparing, fight.MeteorStrategy != null, fight.Phase == "P1");
    }

    private protected override bool UrgentSupport(SimWorld world, SimPartyNpc source, bool preparing) =>
        DragonsongFight.Of(world)?.HasUrgentP1Support(world, source) == true || preparing && source.ClassJob is 28 or 40 or 27;

    private protected override double NextPlanOpen(SimWorld world, SimPartyNpc source) =>
        DragonsongFight.Of(world)?.PartyPlanNextOpen(world, source) ?? double.MaxValue;

    private protected override void CastStarted(SimWorld world, SimPartyNpc source, PartyCastPlan plan) =>
        DragonsongFight.Of(world)?.OpeningCastStarted(world, source, plan.ActionId, plan.CastSeconds);

    private protected override void CastCancelled(SimWorld world, SimPartyNpc source, PartyCastPlan plan, float started, Vector3 origin)
    {
        if (DragonsongFight.Of(world)?.Phase != "P7" || plan.CastSeconds <= 0) return;
        Core.DiagnosticLog.Info($"[CastCancelled] job={source.ClassJob} action={plan.ActionId} age={world.Events.Elapsed - started:F3} " +
            $"cast={plan.CastSeconds:F3} moved={Vector3.Distance(source.Position, origin):F3} remainingPause={source.CastMovePauseRemaining:F3}.");
    }

    private protected override PartyCastTiming Timing(SimWorld world, NpcCombatPreset preset, PartyCastPlan plan) =>
        PhaseTiming(DragonsongFight.Of(world), preset, plan);

    internal static PartyCastTiming PhaseTiming(DragonsongFight? fight, NpcCombatPreset preset, PartyCastPlan plan)
    {
        if (PartyCastTiming.ForEncounter(plan) == PartyCastTiming.All) return PartyCastTiming.All;
        if (fight is not { SourceOwnsActions: true }) return default;
        var selected = DragonsongCombatWindows.Supports(fight.Phase);
        if (selected && plan.SourceOwnedPhaseTiming) return PartyCastTiming.All;
        var final = fight is { Phase: "P7", HasFinalRaidPlan90: true };
        var ability = final || fight is { Phase: "P6", SourceOwnsP6Healing: true } or { Phase: "P1", SourceOwnsP1Support: true } ||
            plan.SourceOwnedFixedRotation && preset.JobId == 22 && fight is { Phase: "P1.5", SourceOwnsP1Support: true };
        return new(false, ability, final || selected && preset.JobId is 24 or 28, final);
    }
}
