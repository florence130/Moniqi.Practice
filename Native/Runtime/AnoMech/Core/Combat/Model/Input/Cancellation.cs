#nullable enable
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // These flags are part of the job engine protocol. Derive them before ReadState consumes the response.
    private readonly record struct SourceRetirements(bool MultiCenter, bool Resurrection, bool Absolute,
        bool Dispel, bool Vital, bool Death, bool PersistentSummon)
    {
        internal bool RequiresRetirement => MultiCenter || Resurrection || Absolute || Dispel || Vital || Death || PersistentSummon;
    }

    private readonly record struct InputCancellation(SourceRetirements Source, GroundPlacement? Field, bool Pepsis,
        bool WhiteMage, bool LeyLines, bool Layered, bool Protected);

    public bool CancelInput(string sequence)
    {
        Guard();
        if (!pendingInputs.Contains(sequence))
            return false;
        var plan = PrepareCancellation(sequence);
        var result = CancelAtSource(sequence, plan.Source);
        ReadState(result.GetProperty("state"));
        // A native interruption overrides prediction. Scripted actions retain the late-confirmation policy.
        if (!plan.Pepsis && !pendingManual.ContainsKey(sequence) && result.GetProperty("confirmed").GetBoolean() &&
            IsInputCurrent(sequence))
        {
            LateCancellationConfirmations++;
            if (CanHonorLateConfirmation(sequence, plan))
                return CompleteInput(sequence);
        }
        DiscardInterruptedInput(sequence, plan);
        return true;
    }

    private JsonElement CancelAtSource(string sequence, SourceRetirements retire) => dispatch(new
    {
        op = "cancelInput",
        id,
        sequence,
        retireMultiCenter = retire.MultiCenter,
        retireResurrection = retire.Resurrection,
        retireAbsolute = retire.Absolute,
        retireDispel = retire.Dispel,
        retireVital = retire.Vital,
        retireDeath = retire.Death,
        retirePersistentSummon = retire.PersistentSummon
    });

    private InputCancellation PrepareCancellation(string sequence)
    {
        var pepsis = pepsisInputs.Remove(sequence);
        RetireBunshinApplications(sequence);
        var dream = RetireDream(sequence);
        var action = inputActions.GetValueOrDefault(sequence);
        var retire = new SourceRetirements(multiCenterInputs.ContainsKey(sequence), resurrectionInputs.ContainsKey(sequence),
            absoluteInputs.ContainsKey(sequence), dispelInputs.ContainsKey(sequence), vitalInputs.ContainsKey(sequence),
            action != null && DeathRule is { } death && action == death.ActionKey,
            action != null && PersistentSummonRules.Any(rule => rule.Job == job && rule.InputKey == action));
        var whiteMage = action != null && ProtectsWhiteMageInput(action);
        var leyLines = DsrLeyLinesProfile != null && (leyLineInputs.ContainsKey(sequence) || pendingRetraces.ContainsKey(sequence));
        var field = pendingGroundPlacements.GetValueOrDefault(sequence);
        var layered = layeredInputTargets.ContainsKey(sequence);
        var protectedInput = dream || conditionalInputs.ContainsKey(sequence) || meleeControlInputs.ContainsKey(sequence) ||
            ProtectsBarrier(sequence) || action != null && ProtectsAction(sequence, action) || HasPredictedSummon(sequence);
        return new(retire, field, pepsis, whiteMage, leyLines, layered, protectedInput);
    }

    private bool RetireDream(string sequence)
    {
        if (DreamProfileId == null || !threeHitApplications.TryGetValue(sequence, out var plan) || plan.ActionId != 3566)
            return false;
        plan.Retired = true;
        ((ICombatSourceLifeObserver)transport).UnregisterSourceLifeObserver(plan.Target, plan);
        return true;
    }

    private bool ProtectsWhiteMageInput(string action) =>
        DsrHealerSupportProfile != null && CombatDsrHealerSupportRules.ProtectsCancellation(action) ||
        HasTemperanceProfile && action == "TEMPERANCE" ||
        JobRotationProfile == CombatWhiteMageActionPolicy.Level100 && action == "AQUAVEIL";

    private bool ProtectsBarrier(string sequence) => statusInputs.TryGetValue(sequence, out var status) &&
        CombatPercentBarrierRules.Embedded.Find(CombatJobCatalog.Jobs.Single(identity => identity.Key == job).JobId,
            status.Action, profile.Level) != null;

    private bool ProtectsAction(string sequence, string action)
    {
        if (RoleResistanceEnabled && CombatRoleResistance.For(job, profile.Level)?.Resource == action)
            return true;
        if (comboContinuations.Contains(sequence) &&
            CombatComboHealingRules.Embedded.Rules.Any(rule => rule.JobKey == job && rule.ActionKey == action))
            return true;
        if (weaponHitRecoveryRules.Any(rule => rule.ActionKey == action))
            return true;
        if (PartyMitigationRules.Any(rule => rule.Job == job && rule.Resource == action))
            return true;
        if (EncounterPartyDefenseProfile != null && action is "EXPEDIENT" or "KERACHOLE" or "MAGICK_BARRIER")
            return true;
        return TankStatusProfile != null && (action == "INTERVENTION" ||
            CombatDsrTankStatusRules.For(job, profile.Level).Any(rule => rule.ActionKey == action));
    }

    private bool HasPredictedSummon(string sequence) => (job != "DRK" || LivingShadowEnabled) &&
        snapshot.GetProperty("resources").EnumerateArray().Any(resource =>
            CombatTimedSummonRules.Embedded.Find(job, resource.GetProperty("key").GetString()!,
                (int)resource.GetProperty("value").GetDecimal()) != null &&
            resource.TryGetProperty("grant", out var grant) && grant.ValueKind == JsonValueKind.Object &&
            grant.GetProperty("sequence").GetString() == sequence);

    private bool CanHonorLateConfirmation(string sequence, in InputCancellation plan)
    {
        if (plan.Source.RequiresRetirement || plan.Protected || plan.Field != null || plan.WhiteMage || plan.LeyLines || plan.Layered)
            return false;
        // These bindings can change while reading the cancellation response.
        return !SeraphismInput100(sequence) && !enemyAreaInputs.Contains(sequence) && !auraInputs.ContainsKey(sequence) &&
            !friendlyLinkInputs.ContainsKey(sequence) && !healingPayloadInputs.ContainsKey(sequence) &&
            !areaHealingInputs.ContainsKey(sequence) && !petCommandInputs.ContainsKey(sequence);
    }

    private void DiscardInterruptedInput(string sequence, InputCancellation plan)
    {
        pendingDirectReleases.Remove(sequence);
        directTargetSnapshots.Remove(sequence);
        if (auraInputs.TryGetValue(sequence, out var aura))
            RetireAura(aura);
        if (plan.Field != null)
        {
            if (plan.Field.Rule.Kind == "periodic")
                RetireGroundField(plan.Field);
            pendingGroundPlacements.Remove(sequence);
        }
        RetireUnreleasedInput(sequence);
        painterCastInputs.Remove(sequence);
        completedSourceInputs.Remove(sequence);
        if (plan.WhiteMage)
            RetireDsrBenisonInput(sequence);
        if (plan.LeyLines)
            RetireDsrLeyLinesInput(sequence);
        DiscardInputSelections(sequence);
        utilityInputs.Remove(sequence);
        healingCentres.Remove(sequence);
        if (plan.Layered)
            foreach (var target in layeredInputTargets[sequence])
                RetireLayered($"layered:{sequence}:{target.InstanceId:N}", target);
        pendingEvents.RemoveAll(emitted => Origin(emitted) == sequence);
    }
}
