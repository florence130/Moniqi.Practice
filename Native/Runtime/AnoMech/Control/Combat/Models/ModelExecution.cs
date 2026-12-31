#nullable enable
using System;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool PressModelPlan(ModelPlan plan)
    {
        if (plan.Manual is { } manual) return manual.Press(plan.Model, plan.Sequence);
        var targets = plan.Targets;
        if (plan.HostileInput is { } metadata)
        {
            if (!transport!.TryBind(plan.Target, out var primary) || primary != targets[0]) return false;
            targets = plan.Model.ReachableHostileTargets(primary!, EncounterAreaTokens(plan.Source, plan.Target, metadata, liveHostileCircle: true), metadata);
            if (targets.Count == 0) return false;
        }
        return plan.Model.Press(plan.Action.Key, plan.Sequence, targets,
            plan.Healing, true, plan.Friends, groundPosition: plan.GroundPosition,
            redMageSwordId: plan.Action.ActionId is >= 45960 and <= 45962 ? plan.Action.ActionId : null);
    }

    private bool BeginModel(SimPartyNpc source, PartyCastPlan plan)
    {
        if (source.ResurrectionActionLocked || !modelPlans.TryGetValue(plan, out var prepared) ||
            prepared.Source != source || !activeModelPlans.TryAdd(source, prepared)) return false;
        try
        {
            if (prepared.Valid?.Invoke() != false && (prepared.ConfirmAtRelease || PressModelPlan(prepared))) return true;
        }
        catch (Exception error)
        {
            ReportNpcGap(source, prepared.Target, plan.ActionId, "Source input stopped without fallback: " + error.Message);
        }
        activeModelPlans.Remove(source);
        return false;
    }

    // Several candidates may be prepared before one starts. Only that exact input can own a release or cancellation.
    private bool IsActivePlan(ModelPlan plan) => activeModelPlans.TryGetValue(plan.Source, out var active) &&
        ReferenceEquals(active, plan);

    private bool ResolveModel(SimPartyNpc source, SimCharacter target, PartyCastPlan plan)
    {
        if (!modelPlans.TryGetValue(plan, out var prepared) || prepared.Source != source || !IsActivePlan(prepared))
            return false;
        if (source.ResurrectionActionLocked || prepared.Target != target)
        {
            CancelModel(source, plan);
            return false;
        }
        modelPlans.Remove(plan);
        activeModelPlans.Remove(source);
        var resolved = false;
        try
        {
            if (prepared.Valid?.Invoke() == false || prepared.ConfirmAtRelease && !PressModelPlan(prepared)) return false;
            resolved = prepared.Model.CompleteInput(prepared.Sequence);
            if (resolved) ConfirmModelRelease(prepared);
            return resolved;
        }
        finally
        {
            prepared.OnResolved?.Invoke(resolved);
        }
    }

    private void ConfirmModelRelease(ModelPlan plan)
    {
        var source = plan.Source;
        var action = plan.Action;
        ConfirmEncounterAbility(source, plan.Target, plan.Model, plan.Sequence, action.ActionId);
        var fight = Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        if (fight is { Phase: "P4", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            plan.Healing && Scenarios.Dragonsong.DragonsongRecovery.IsEyeDirectHeal(action.ActionId))
            fight.ReleasedEyeHeal(source, plan.Target, game.World.Events.Elapsed);
        plan.ConfirmGroupHeal?.Invoke();
        rotationTrace.Add(new(game.World.Events.Elapsed, fight?.Phase ?? "", source.EntityId, source.ClassJob,
            action.ResolvedKey ?? action.Key, action.ActionId, action.Kind, action.Kind != "ability", plan.Healing));
    }

    private void CancelModel(SimPartyNpc source, PartyCastPlan plan)
    {
        if (!modelPlans.TryGetValue(plan, out var prepared) || prepared.Source != source) return;
        modelPlans.Remove(plan);
        try
        {
            if (!IsActivePlan(prepared)) return;
            activeModelPlans.Remove(source);
            if (!prepared.ConfirmAtRelease && !prepared.Model.Faulted) prepared.Model.CancelInput(prepared.Sequence);
        }
        finally
        {
            prepared.OnResolved?.Invoke(false);
        }
    }
}
