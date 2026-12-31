#nullable enable
using System.Collections.Immutable;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private void AcceptPress(in PressRequest request, in AdmittedPress actor, in PressArea area,
        in PressSupport support, in PressModifiers modifiers)
    {
        var sequence = request.Sequence;
        var skill = actor.Skill;
        RegisterAcceptedInput(request, actor, support, modifiers);
        CaptureFriendlyLives(request, actor, area, support.Recipients);
        if (modifiers.PainterCast)
            painterCastInputs.Add(sequence);
        if (request.DeferNative && transport is OwnedWorldCombatTransport synced && synced.JobSync.IsSynchronized())
            PrepareProtectionRecipients(sequence, skill, actor.Native, request.Healing);
        if (ManualTargeting && transport is OwnedWorldCombatTransport && skill.ActionId is 16 or 7540 or 7571 && request.Targets.Count == 1)
            utilityInputs[sequence] = (skill.ActionId, request.Targets[0]);

        // A remote seat's native sequence belongs only to the requesting client.
        var showRelease = request.DeferNative && (localPlayer ? request.NativeSequence != 0 : request.Manual && ManualTargeting);
        CaptureAreaRelease(request, actor, support.StellarInput, modifiers, showRelease);
        CaptureDirectTargets(request, actor);
        CaptureJobEffects(request, skill);
        CaptureReleaseMarker(request, actor, area, modifiers, showRelease);
        CaptureSummonTargets(sequence);
        ObserveAcceptedResurrectedAction(skill.ActionId);
    }

    private void RegisterAcceptedInput(in PressRequest request, in AdmittedPress actor,
        in PressSupport support, in PressModifiers modifiers)
    {
        var (skill, native, caster, _) = actor;
        var sequence = request.Sequence;
        var targets = request.Targets;
        var recipients = support.Recipients;
        friendlyOrigins[(request.Action, modifiers.Time)] = recipients;
        if (ManualTargeting && request.Healing && skill.AoeHeal && native.Range > 0 && native.EffectRange > 0 && targets.Count == 1)
            healingCentres[sequence] = targets[0];
        inputParties[sequence] = UsesPainterLandscape && skill.ActionId == 34675
            ? friendlyParty.Where(t => transport.TryRead(t, out var ally, out _) && ally is { Alive: true } &&
                System.Numerics.Vector3.Distance(caster.Position, ally.Position) <= native.EffectRange + ally.HitboxRadius).ToImmutableArray()
            : friendlyParty;
        inputKinds[sequence] = skill.Kind;
        if (modifiers.HasDamageTicks)
            periodicDamageInputs.Add(sequence);
        if (!request.Healing && (skill.DamagePotency > 0 || modifiers.HasDamageTicks))
            hostileDamageInputs.Add(sequence);
        if (modifiers.HasHealingTicks)
            foreach (var effect in skill.OverTime.EnumerateArray())
                if (effect.GetProperty("healing").GetBoolean())
                    friendlyEffects[effect.GetProperty("effect").GetString()!] = recipients;
        if (request.Healing)
        {
            friendlyInputs.Add(sequence);
            if (recipients.Length == 1)
                singleHealingTarget = recipients[0];
        }
        if (request.DeferNative || actor.Seraphism || support.Pepsis != null)
            pendingInputs.Add(sequence);
        if (localPlayer)
            nativeSequences.Add(sequence, request.NativeSequence);
        if (ContinuesCombo(skill))
            comboContinuations.Add(sequence);
        if (!request.Healing && (!ManualTargeting || hostileDamageInputs.Contains(sequence)))
            lastAcceptedEnemy = autoTarget = targets[0];
    }

    private bool ContinuesCombo(CombatJobModelAction skill)
    {
        if (skill.HasCombo && skill.ComboReady)
            return true;
        if (job == "VPR" && skill.ActionId is (>= 34608 and <= 34613) or (>= 34616 and <= 34619) or
            34621 or 34622 or 34624 or 34625)
            return true;
        // Drakesbane accepts both fourth steps. The native combo field only describes one.
        return job == "DRG" && skill.Key == "DRAKESBANE" && UsesSelectedJobRules &&
            (Resource("DRG_CHAOS_COMBO_TRACKER") == 4 || Resource("DRG_HEAVENS_COMBO_TRACKER") == 4);
    }

    private void CaptureFriendlyLives(in PressRequest request, in AdmittedPress actor, in PressArea area,
        ImmutableArray<CombatActorToken> recipients)
    {
        if (!ManagedSourceLife || actor.Skill.Resurrection || transport is not OwnedWorldCombatTransport world ||
            area.GroundInstance != null || actor.Skill.DynamicAuraHealing || actor.Seraphism)
            return;
        if (!request.Healing && request.Friends == null && actor.Skill.HealingPotency <= 0 &&
            !PartyGrantActions.Contains(request.Action) && actor.Skill.ActionId != 25874)
            return;
        // Keep selected allies outside the party as well, including recipients of a self-targeted pet command.
        var roster = inputParties[request.Sequence];
        var count = roster.Length;
        foreach (var ally in recipients)
            if (!roster.Contains(ally))
                count++;
        var lives = new (CombatActorToken Target, long? Life)[count];
        var index = 0;
        foreach (var ally in roster)
            lives[index++] = (ally, world.BoundLife(ally));
        foreach (var ally in recipients)
            if (!roster.Contains(ally))
                lives[index++] = (ally, world.BoundLife(ally));
        friendlyLives[request.Sequence] = lives;
    }

    private void CaptureJobEffects(in PressRequest request, CombatJobModelAction skill)
    {
        var sequence = request.Sequence;
        var targets = request.Targets;
        var healing = request.Healing;
        if (roleDebuff is { } debuff && skill.ActionId == debuff.Action && !healing && targets.Count == 1)
            roleDebuffInput = (sequence, targets[0]);
        // Capture the pre-press combo. The pinned job model consumes Meikyo on confirmation.
        if (JobRotationProfile == CombatJobActionPolicy.Samurai100 && skill.ActionId is (7479 or 7482 or 7485) &&
            (Resource("MEIKYO_SHISUI") > 0 || skill.ActionId != 7482 && skill.HasCombo && skill.ComboReady))
            fukaGrants.Add(sequence);
        CaptureDsrDragoonNativeInput(skill, sequence);
        CaptureThreeHitInput(skill, sequence, targets, healing);
        CaptureBunshinInput(skill, sequence, targets, healing);
    }
}
