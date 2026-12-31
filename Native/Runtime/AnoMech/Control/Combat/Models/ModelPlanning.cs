#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal bool BuildModelPlan(SimPartyNpc source, SimCharacter target, CombatJobModelBridge model,
        CombatJobModelAction action, bool healing, out PartyCastPlan? plan, Vector3? groundPosition = null,
        bool reservedP1Support = false, bool observedGroupRecovery = false, bool rescueDeficit = false)
    {
        plan = null;
        if (transport == null || activeModelPlans.ContainsKey(source)) return false;
        if (healing && (LocalEncounter90 != null || DragonsongFight) &&
            !AdmitModelHeal(source, target, model, action, rescueDeficit)) return false;
        var row = source.ClassJob == 35 && action.ActionId is >= 45960 and <= 45962
            ? model.NativeMetadata(action.ActionId) : NpcModelActionMetadata(source, action.ActionId);
        if (row == null) return false;

        var level = model.Level;
        var fight = Fight.Of(game.World);
        Fight.GroupHealReservation? reservation = null;
        if (level == 90 && fight != null && !fight.AllowsSupport(game.World, source, target, model, transport,
            action, row, reservedP1Support, observedGroupRecovery, out reservation)) return false;
        if (reservation is { CheckRecovery: true } &&
            (!PartyRecovery.Fits(action, source, game.World.Events.Elapsed, float.PositiveInfinity) ||
             !UsefulPlannedGroupSpell(source, action, row))) return false;

        var aim = ResolveModelAim(source, target, model, action, row, healing, groundPosition, level);
        if (aim == null) return false;
        target = aim.Value.Target;
        if (target != source && LocalEncounter90?.HoldsFacing(source,
            action.CastSeconds + Core.EnemyActions.CastSpec.ActionEffectOffset) == true) return false;
        if (!transport.TryBind(target, out var to) || !transport.TryBind(source, out var from)) return false;
        var party = ModelParty();
        if (party.Count == 0) return false;
        model.SetFriendlyParty(party);
        var recipients = SelectModelRecipients(source, model, action, row, aim.Value, from!, to!, party, fight, level);
        if (recipients is not { } resolved) return false;

        plan = CreateModelCast(target, model, action, row, resolved.Offensive, level, fight);
        PruneUnstartedPlans();
        modelPlans.Add(plan, new(source, target, model, action, Guid.NewGuid().ToString("N"),
            resolved.Healing, resolved.Targets, resolved.Friends, ConfirmAtRelease: action.Key == "CLOSED_POSITION",
            GroundPosition: aim.Value.Ground, ConfirmGroupHeal: reservation is { } slot ? slot.Confirm : null,
            HostileInput: resolved.HostileInput));
        return BindFixedDragoonNpcPlan(source, model, action, plan);
    }

    private bool AdmitModelHeal(SimPartyNpc source, SimCharacter target, CombatJobModelBridge model,
        CombatJobModelAction action, bool rescueDeficit)
    {
        if (source.ClassJob == 28 && !model.HasReadyCommandPet(action)) return false;
        if (rescueDeficit || !NpcHealingPolicy.BasicCure(action.ActionId)) return true;
        foreach (var other in activeModelPlans.Values)
            if (other.Target == target && other.Source != source && other.Source.IsAlive() && NpcHealingPolicy.BasicCure(other.Action.ActionId))
                return NpcHealingPolicy.NeedsCure(target.Health, target.MaxHealth, true);
        return NpcHealingPolicy.NeedsCure(target.Health, target.MaxHealth, false);
    }

    private PartyCastPlan CreateModelCast(SimCharacter target, CombatJobModelBridge model, CombatJobModelAction action,
        CombatJobActionMetadata row, bool offensive, int level, Fight? fight)
    {
        var onGlobalCooldown = action.CooldownKey == "cd_GCD" || action.SecondaryCooldownKey == "cd_GCD";
        return new(action.CastSeconds, action.Kind == "ability" ? .65f : action.RecastSeconds, action.ManaCost,
            offensive ? row.EffectiveRange : row.Range, action.ActionId, SourceOwnedMana: true, SourceOwnedCadence: true,
            SourceOwnedAbility: action.Kind == "ability" && action.CastSeconds == 0 && !onGlobalCooldown,
            SourceOwnedFixedRotation: IsFixedDragoonPlanAction(model, action),
            SourceOwnedPhaseTiming: level == 90 && fight is { SourceOwnsActions: true } && DragonsongCombatWindows.Supports(fight.Phase))
        {
            PreparedTarget = target,
            SourceOwnedInstantWeaponskill = action.Kind == "weaponskill" && action.CastSeconds == 0 && onGlobalCooldown,
            EncounterSync = LocalEncounter90?.Sync ?? CombatJobSync.Standalone
        };
    }

    private void PruneUnstartedPlans()
    {
        if (modelPlans.Count < 128) return;
        // Dictionary removal preserves the enumerator on this runtime. Active casts
        // must keep their exact plan instance across the prepare/release boundary.
        foreach (var pair in modelPlans)
            if (!IsActivePlan(pair.Value)) modelPlans.Remove(pair.Key);
    }
}
