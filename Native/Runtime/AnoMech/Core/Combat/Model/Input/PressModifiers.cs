#nullable enable
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private bool UsesSelectedJobRules => UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules;

    private readonly record struct PressModifiers(double Time, bool HasHealingTicks, bool HasDamageTicks,
        bool SourceHealingMagic, string[]? ReceivedTargets, object[]? FieldTargets, bool Color90, bool PainterCast,
        SaltBurst? Salt, bool EmptyAttack, bool DualCircle, bool NoHostileContact);

    private PressModifiers CapturePressModifiers(in PressRequest request, in AdmittedPress actor,
        in PressSupport support)
    {
        var (skill, native, _, _) = actor;
        var sequence = request.Sequence;
        var time = snapshot.GetProperty("time").GetDouble();
        // The modifier queries and self-field placement need these two bindings before dispatch.
        SetFriendlySequence(sequence, support.Recipients);
        inputActions[sequence] = request.Action;
        var hasHealingTicks = false;
        var hasDamageTicks = false;
        foreach (var effect in skill.OverTime.EnumerateArray())
        {
            if (effect.GetProperty("healing").GetBoolean())
                hasHealingTicks = true;
            else
                hasDamageTicks = true;
        }
        var healing = skill.HealingPotency > 0 || hasHealingTicks;
        var observesMagic = transport is ICombatSourceHealingMagic;
        var sourceHealing = observesMagic && healing && skill.Kind == "spell" && (skill.DamagePotency == 0 || skill.ActionId == 24318);
        var receivedHealing = observesMagic && (support.Pepsis != null || IsDsrBenison(skill) || healing ||
            CombatComboHealingRules.Embedded.Find(job, skill.ActionId, profile.Level) != null || weaponHitRecoveryRules.Count > 0);
        var receivedTargets = receivedHealing ? support.Recipients.Select(target => target.InstanceId.ToString("N")).ToArray() : null;
        PrepareStatusMarker(request, actor, support);
        var fieldTargets = FieldTargets(sequence);
        var color90 = job == "PCT" && profile.Level == 90 && (selectedJob90 || BossModWindow?.Plan.RecastAware == true) &&
            !request.Healing && skill.ActionId is >= 34650 and <= 34661;
        var painterCast = request.DeferNative && JobRotationProfile == CombatJobActionPolicy.Pictomancer100 && skill.CastSeconds > 0 &&
            skill.ActionId is (>= 34650 and <= 34661) or (>= 34664 and <= 34669) or 34688;
        var salt = skill.ActionId == 25755 && SharedSalt ? CaptureSaltBurst() : null;
        // Manual input can be admitted without a selected rotation. Its caster placeholder
        // must not be submitted to the job engine as an enemy numbered 1.
        var empty = request.Healing && (ManualTargeting || SharedManualArea(request)) &&
            request.Targets.Count == 1 && request.Targets[0] == source &&
            Player.PlayerTargeting.AllowsEmptyAttack(skill, native);
        var dual = Player.PlayerTargeting.IsDualEffectCircle(skill, native);
        var noContact = empty || request.FinishWithoutTarget || request.Healing && dual;
        return new(time, hasHealingTicks, hasDamageTicks, sourceHealing, receivedTargets, fieldTargets,
            color90, painterCast, salt, empty, dual, noContact);
    }

    private bool SharedManualArea(in PressRequest request) => request.Manual && profile.Level is 80 or 90 or 100;

    private void PrepareStatusMarker(in PressRequest request, in AdmittedPress actor, in PressSupport support)
    {
        var skill = actor.Skill;
        var sequence = request.Sequence;
        // Pepsis and utility markers take precedence over the generic pet/caster marker.
        if (support.Pepsis != null)
            statusInputs[sequence] = (skill.ActionId, source);
        else if (NeedsUtilityMarker(skill, support.PopsGround))
            statusInputs[sequence] = (request.Mudra ?? skill.ActionId, request.Targets[0]);
        else if (support.PetCommand != null)
            statusInputs[sequence] = (skill.ActionId, request.Targets[0]);
        else if (actor.Seraphism || skill.PetCommandEffectActionId > 0 ||
            job == "WHM" && profile.Level == 100 && skill.ActionId == 37011 && transport is OwnedWorldCombatTransport { UsesLevel100Rules: true } ||
            skill.Key == "KERACHOLE" && EncounterPartyDefenseProfile is CombatEncounterPartyDefense.SageProfile80 or CombatEncounterPartyDefense.SageProfile90)
            statusInputs[sequence] = (skill.ActionId, source);
    }

    private bool NeedsUtilityMarker(CombatJobModelAction skill, bool popsGround)
    {
        if (IsDsrBenison(skill) || IsEnemyAreaMitigation(skill) || IsMeleeControl(skill))
            return false;
        if (popsGround || MnkEarthEnabled && skill.ActionId == CombatMnkEarthRules.Rule.RiddleAction)
            return true;
        return !skill.DynamicAuraHealing && !skill.Resurrection && !skill.DeathProtection && !skill.VitalState &&
            !skill.Dispel && !skill.FriendlyLink && !skill.AbsoluteHealing && !skill.LayeredBarrier &&
            skill.DamagePotency == 0 && skill.HealingPotency == 0 && skill.OverTime.GetArrayLength() == 0;
    }
}
