#nullable enable

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private void CaptureAreaRelease(in PressRequest request, in AdmittedPress actor, bool stellar,
        in PressModifiers modifiers, bool showRelease)
    {
        var sequence = request.Sequence;
        var action = actor.Skill.ActionId;
        var dual = modifiers.DualCircle && (UsesSelectedJobRules ||
            request.Healing && SharedManualArea(request));
        var empty = modifiers.EmptyAttack && !request.FinishWithoutTarget && !modifiers.DualCircle;
        if (dual || empty)
        {
            // A friendly-only placeholder must never turn into damage on the caster.
            if (request.Healing)
                friendlyOnlyAreaInputs.Add(sequence);
            if (showRelease)
                pendingDirectReleases[sequence] = (action, source);
            else if (request.Healing)
                statusInputs[sequence] = (action, source);
        }
        if (request.FinishWithoutTarget)
        {
            untargetedDanceInputs.Add(sequence);
            statusInputs[sequence] = (action, source);
        }
        if (UsesPainterLandscape && action == 34675 && request.Ground is { } landscape)
            painterLandscape = (sequence, landscape);
        if (action == 3639 && SharedSalt)
        {
            saltPlacement = (sequence, actor.Caster.Position);
            statusInputs[sequence] = (action, source);
        }
        if (modifiers.Salt is { Targets.Count: 0 } || stellar ||
            job == "AST" && UsesSelectedJobRules && action is 25874 or 25875)
            statusInputs[sequence] = (action, source);
        if (modifiers.Salt != null)
            saltBursts.Add(sequence, modifiers.Salt);
        if (request.Sword is { } sword)
            redMageSwordInputs.Add(sequence, sword);
        if (IsEnemyAreaMitigation(actor.Skill))
            enemyAreaInputs.Add(sequence);
    }

    private void CaptureReleaseMarker(in PressRequest request, in AdmittedPress actor, in PressArea area,
        in PressModifiers modifiers, bool showRelease)
    {
        var sequence = request.Sequence;
        var skill = actor.Skill;
        var primary = request.Targets[0];
        // A pure regeneration has no direct hit to acknowledge the button. Its ticks keep their own clock.
        if (showRelease && ManualTargeting && request.Healing && request.Targets.Count == 1 &&
            skill.HealingPotency == 0 && skill.DamagePotency == 0 && area.GroundInstance == null && !skill.DynamicAuraHealing &&
            !skill.MultiCenterHealing && skill.PetCommandEffectActionId == 0 && !conditionalInputs.ContainsKey(sequence) &&
            modifiers.HasHealingTicks)
            statusInputs.TryAdd(sequence, (skill.ActionId, primary));
        if (ManualTargeting && job == "MCH" && skill.ActionId == 7418)
            statusInputs[sequence] = (skill.ActionId, source);
        if (selectedSummoner && PrimalSummons.TryGetValue(skill.ActionId, out var primal))
        {
            currentPrimal = (sequence, primal);
            // Acknowledge the summoner's input once. The delayed attack belongs to the primal.
            statusInputs[sequence] = (skill.ActionId, primary);
        }
        // Keep dedicated responses intact, including multi-hit packets and Enhanced Fuka.
        if (!showRelease || !UsesSelectedJobRules || !ManualTargeting || pendingDirectReleases.ContainsKey(sequence) ||
            statusInputs.ContainsKey(sequence) || threeHitApplications.ContainsKey(sequence) || fukaGrants.Contains(sequence) ||
            skill.PetCommandEffectActionId != 0)
            return;
        var separate = request.Healing
            ? NeedsHealingRelease(request, skill, area, modifiers)
            : NeedsAttackRelease(request, skill, area, modifiers);
        if (separate)
            pendingDirectReleases[sequence] = (skill.ActionId, actor.Native.CanTargetSelf && actor.Native.Range == 0 ? source : primary);
    }

    private bool NeedsAttackRelease(in PressRequest request, CombatJobModelAction skill,
        in PressArea area, in PressModifiers modifiers)
    {
        if (skill.DamagePotency <= 0) return false;
        if (selectedManual90 && job == "DRG" && skill.Kind == "weaponskill") return true;
        // Manual direct hits can land after the next input. The marker owns only
        // the release. The original impact still owns hit flags, HP and any DoT.
        return request.Manual && transport is ICombatPeriodicTransport &&
            skill.Kind is ("weaponskill" or "spell" or "ability") &&
            request.Ground == null && request.Mudra == null && area.GroundInstance == null && modifiers.Salt == null &&
            !IsMeleeControl(skill) && !IsEnemyAreaMitigation(skill) && !conditionalInputs.ContainsKey(request.Sequence) &&
            !skill.MultiCenterHealing && !skill.DynamicAuraHealing && (skill.HealingPotency == 0 || skill.HasCombo);
    }

    private bool NeedsHealingRelease(in PressRequest request, CombatJobModelAction skill,
        in PressArea area, in PressModifiers modifiers) =>
        transport is ICombatPeriodicTransport && skill.Kind is ("weaponskill" or "spell" or "ability") &&
        request.Ground == null && !request.Sword.HasValue && modifiers.Salt == null && area.GroundInstance == null &&
        !IsMeleeControl(skill) && !IsEnemyAreaMitigation(skill) && skill.HealingPotency > 0 &&
        !skill.MultiCenterHealing && !skill.DynamicAuraHealing && !skill.Resurrection && !skill.VitalState &&
        !skill.LayeredBarrier && !skill.AbsoluteHealing && !skill.FriendlyLink && !skill.Dispel &&
        !conditionalInputs.ContainsKey(request.Sequence) && !IsDsrBenison(skill);
}
