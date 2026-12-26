#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly CombatHitSettlementContext? hitSettlement;
    private readonly Dictionary<string, int> numericDeferred = [];
    public string? NumericProfileId => hitSettlement?.ProfileId;
    public int SettledDirectHits { get; private set; }
    public string? HealingProfileId => hitSettlement?.HealingProfileId;
    public int SettledDirectHeals { get; private set; }
    public string? PeriodicProfileId => hitSettlement?.PeriodicProfileId;
    public int SettledPeriodicDamage { get; private set; }
    public int SettledPeriodicHealing { get; private set; }
    public string? AutoProfileId => hitSettlement?.AutoProfileId;
    public int SettledAutoHits { get; private set; }
    public string? PetProfileId => hitSettlement?.PetProfileId;
    public int SettledPetHits { get; private set; }
    public string? BarrageProfileId => hitSettlement?.BarrageProfileId;
    public string? DreamProfileId => hitSettlement?.DreamProfileId;
    public string? BunshinProfileId => hitSettlement?.BunshinProfileId;
    public IReadOnlyDictionary<string, int> DeferredNumericComponents => numericDeferred;

    private bool UsesAutoTiming100 => UsesLevel100JobRules && AutoProfileId == CombatAutoSettlement.Level100;

    private JsonElement CreateNumericSession(object request)
    {
        if (hitSettlement == null) return dispatch(request);
        var node = JsonSerializer.SerializeToNode(request)!;
        node["numericProfile"] = hitSettlement.ProfileId;
        if (SamuraiRecovery90) node["ownedSamurai90"] = true;
        if (EncounterTargetProfile != null) node["encounterTargetProfile"] = EncounterTargetProfile;
        if (hitSettlement.CnPotencyProfileId != null) node["cnPotencyProfile"] = hitSettlement.CnPotencyProfileId;
        if (hitSettlement.CnConditionalProfileId != null) node["cnConditionalProfile"] = hitSettlement.CnConditionalProfileId;
        if (HealingProfileId != null) node["healingProfile"] = HealingProfileId;
        if (AutoProfileId != null) node["autoNumericProfile"] = AutoProfileId;
        if (BardProfile != null) node["bardProfile"] = BardProfile;
        if (UsesAutoTiming100)
            node["edenAutoTiming"] = "fru-recorded-auto-timing-100-v1";
        if (PetProfileId != null) node["petNumericProfile"] = PetProfileId;
        if (BarrageProfileId != null) node["barrageProfile"] = BarrageProfileId;
        if (DreamProfileId != null) node["dreamProfile"] = DreamProfileId;
        if (BunshinProfileId != null) node["bunshinProfile"] = BunshinProfileId;
        if (hitSettlement.SmnAutoApplicationProfileId != null) node["smnAutoApplicationProfile"] = hitSettlement.SmnAutoApplicationProfileId;
        if(hitSettlement.Timeline is{} timeline)
        {
            node["attributeTimeline"]=JsonSerializer.SerializeToNode(new{contract=CombatAttributeTimeline.Contract,frames=timeline.SourceFrames()});
            node["stats"]!["piety"]=timeline.Frames[0].Attributes.Attributes[6];
        }
        try { return dispatch(node); }
        catch when (awaitingNpcBinding)
        {
            // The engine registers the id before producing its initial snapshot.
            // Release a partial creation so normal admission can still use the id.
            Dispose();
            throw;
        }
    }

    // releaseTarget removes a retired number from all in-flight potencies. If
    // every frozen target has since been replaced, the source may still send
    // the confirmed action with four empty rosters. Never bind it to the new
    // occupants, or accept a missing numeric snapshot for a live target.
    private bool CancelRecycledDirectHit(JsonElement emitted, JsonElement potency, uint action)
    {
        if (hitSettlement == null || potency.GetProperty("targetCount").GetInt32() != 0 ||
            Origin(emitted) is not { } sequence || !directTargetSnapshots.TryGetValue(sequence, out var frozen) ||
            !frozen.Confirmed || frozen.Action != action || frozen.Targets.Count == 0 ||
            frozen.Targets.Any(pair => !enemies.TryGetValue(pair.Key, out var current) || current == pair.Value) ||
            potency.GetProperty("targets").GetArrayLength() != 0 || potency.GetProperty("perTarget").GetArrayLength() != 0 ||
            potency.GetProperty("numericTargets").GetArrayLength() != 0 || potency.GetProperty("expectedPotency").GetDecimal() != 0)
            return false;
        foreach (var retired in frozen.Targets.Values)
        {
            CancelledTargets++;
            completed(new(Guid.NewGuid(), "cancelled", "All confirmed targets retired before the delayed hit.",
                FormulaRevision: Revision, ActionId: action, SourceEntityId: source.EntityId, TargetEntityId: retired.EntityId));
        }
        return true;
    }

    private IReadOnlyDictionary<int, CombatHitInput>? DirectHitInputs(JsonElement potency, bool healing, bool periodic, bool isAuto, bool petHelper, bool specializedHealing)
    {
        if (hitSettlement == null) return null;
        var sourceTime = potency.GetProperty("sourceTime").GetDouble();
        var applicationTime = potency.GetProperty("applicationTime").GetDouble();
        // Compare the normalized numeric time while keeping the original auto receipt for settlement.
        if (isAuto && (hitSettlement.ProfileId is CombatHitSettlement.Level80 or CombatHitSettlement.Level90 || UsesAutoTiming100 || BardProfile != null) &&
            potency.GetProperty("skill").GetString() == "ATTACK" &&
            double.IsFinite(sourceTime) && double.IsFinite(applicationTime) &&
            sourceTime > applicationTime && sourceTime - applicationTime <= 1e-6 + (BardProfile == null ? 0 : 2 * (Math.BitIncrement(sourceTime) - sourceTime)))
            sourceTime = applicationTime;
        var inputs = potency.GetProperty("numericTargets").EnumerateArray().Select(CombatHitInput.Read).ToArray();
        if (inputs.Length is < 1 or > 16 || inputs.Select(i => i.Target).Distinct().Count() != inputs.Length ||
            inputs.Any(i => i.Profile != hitSettlement.ProfileId || !MatchesAttributeFrame(i) ||
                i.BasePotency != potency.GetProperty("base").GetDecimal() || i.SnapshotTime != potency.GetProperty("snapshotTime").GetDouble() ||
                i.SourceTime != sourceTime || i.ApplicationTime != potency.GetProperty("applicationTime").GetDouble()))
            throw new InvalidOperationException("The source numerical snapshot differs from its retained session or event identity.");
        foreach(var input in inputs) ValidateEncounterTargetSnapshot(input,healing);
        // Only owned job contracts classify delayed direct hits. The encounter clock may have no phase yet.
        if ((UsesLevel80JobRules || selectedJob90 && NumericProfileId == CombatHitSettlement.Level90 ||
             JobRotationProfile == CombatJobActionPolicy.Machinist100 && NumericProfileId == CombatHitSettlement.Level100) &&
            !healing && !periodic && !isAuto &&
            potency.TryGetProperty("overTime", out var tag) && tag.ValueKind == JsonValueKind.String)
        {
            var key = potency.GetProperty("skill").GetString();
            var actionId = potency.GetProperty("actionId").GetUInt32();
            if (job == "MCH" && tag.GetString() == "WILDFIRE" && key == "WILDFIRE" && actionId == 2878)
            {
                if (inputs.Length != 1 || petHelper || inputs[0] is not { Component: "periodic", Periodic: null,
                    CanCritical: false, CanDirect: false, PetModifier: false, Pet: null, IndependentHitsRequired: false })
                    throw new InvalidOperationException("Unexpected Wildfire detonation snapshot.");
                inputs[0] = inputs[0] with { Component = "direct" };
            }
            else if (PetProfileId == null && (job == "MCH" && tag.GetString() == "QUEEN" || job == "DRK" && tag.GetString() == "ESTEEM_TRACKER"))
            {
                var queen = job == "MCH";
                CombatPetSettlement.ValidateAction(new(queen ? "automaton-queen" : "living-shadow", actionId), key!, actionId, queen ? 31u : 32u);
                petHelper = true;
            }
        }
        foreach(var input in inputs.Where(i=>i.Pet!=null))
        {
            if(PetProfileId==null||healing||periodic||isAuto)throw new InvalidOperationException("Unexpected pet numerical component.");
            CombatPetSettlement.ValidateAction(input.Pet!,potency.GetProperty("skill").GetString()!,potency.GetProperty("actionId").GetUInt32(),hitSettlement.RecordedPetOwner?.Job ?? hitSettlement.Timeline!.At(input.SnapshotTime).Attributes.JobId);
            if(input.Pet!.Kind=="summoner"&&input.Falloff!=(input.Target==inputs[0].Target?1:.5m))
                throw new InvalidOperationException("SMN pet target order lost the CN primary/secondary potency contract.");
        }
        var deferred = inputs.Any(i => i.Component == "limit-break") ? "limit-break" : healing && HealingProfileId == null ? "healing" : periodic && PeriodicProfileId==null ? "periodic" : isAuto && AutoProfileId==null ? "auto" : (petHelper || inputs.Any(i => i.PetModifier)) && inputs.Any(i=>i.Pet==null) ? "pet" :
            periodic && inputs.Any(i=>i.Component!="periodic"||i.Periodic==null) ? "specialized-periodic" :
            healing && specializedHealing ? "specialized-healing" :
            inputs.Any(i => i.IndependentHitsRequired) && !(BarrageProfileId!=null&&potency.TryGetProperty("barrage",out _)||DreamProfileId!=null&&potency.TryGetProperty("dream",out _)) ? "independent-hit-sequence" : null;
        if (deferred != null)
        {
            numericDeferred[deferred] = numericDeferred.GetValueOrDefault(deferred) + 1;
            return null;
        }
        if (!inputs.Select(i => i.Target).Order().SequenceEqual(potency.GetProperty("perTarget").EnumerateArray().Select(t => t.GetProperty("target").GetInt32()).Order()))
            throw new InvalidOperationException("The direct-hit numerical and presentation target rosters differ.");
        return inputs.ToDictionary(i => i.Target);
    }

    private CombatHitResult SettlePetDamage(CombatNumericProfile numeric, CombatHitInput input, int primaryPercent)
    {
        var rolls = hitSettlement!.PetRoll!();
        var medicine = MedicineAt(input);
        if (hitSettlement.RecordedSummonerOwner is { } summoner)
            return CombatSmnPetSettlement.RecordedDamage(numeric, summoner, input, rolls, primaryPercent, medicine);
        return hitSettlement.RecordedPetOwner is { } owner
            ? CombatPetSettlement.Damage(PetProfileId!, numeric, owner, input, rolls, medicine, primaryPercent)
            : CombatPetSettlement.Damage(PetProfileId!, numeric, hitSettlement.Timeline!.At(input.SnapshotTime).Attributes,
                input, rolls, medicine, primaryPercent);
    }

    private bool MatchesAttributeFrame(CombatHitInput input)
    {
        var frame=hitSettlement!.Timeline?.At(input.SnapshotTime);
        return frame==null?input.AttributeRevision==null&&input.Attributes==hitSettlement.Attributes:
            input.AttributeRevision==frame.Revision&&input.Attributes==frame.Attributes.HitAttributes;
    }

    private CombatMedicineProfile? MedicineAt(CombatHitInput input)=>hitSettlement?.Timeline?.At(input.SnapshotTime).Medicine??hitSettlement?.Medicine;

    private CombatResolutionResult WithHitEvidence(CombatResolutionResult receipt, CombatHitResult? hit, bool healing, bool periodic=false,bool isAuto=false)
    {
        if (hit == null) return receipt;
        var pet=hit.Steps.ContainsKey("pet");
        if(pet)SettledPetHits++;
        else if(isAuto)SettledAutoHits++;
        else if(periodic){if(healing)SettledPeriodicHealing++;else SettledPeriodicDamage++;}
        else if (healing) SettledDirectHeals++; else SettledDirectHits++;
        var barrage=hit.Steps.ContainsKey("barrage");
        var dream=hit.Steps.ContainsKey("dreamWithinADream");
        var bunshin=hit.Steps.GetValueOrDefault("petKind")==3;
        var steps=hit.Steps;
        if(hit.Steps.GetValueOrDefault("petKind")==4&&receipt.CalculationSteps?.TryGetValue("smnAutoApplicationDelay",out var smnDelay)==true)
            steps=new Dictionary<string,decimal>(hit.Steps){["smnAutoApplicationDelay"]=smnDelay};
        return receipt with { FormulaRevision = hit.Steps.GetValueOrDefault("petKind")==4?CombatSmnPetSettlement.Revision:bunshin?CombatBunshinSettlement.Revision:barrage?CombatBarrageSettlement.Revision:dream?CombatDreamSettlement.Revision:pet?CombatPetSettlement.Revision:isAuto?CombatAutoSettlement.Revision:periodic ? healing ? CombatPeriodicSettlement.HealingRevision : CombatPeriodicSettlement.DamageRevision : healing ? CombatHealingSettlement.Revision : CombatHitSettlement.Revision,
            Calibration = (bunshin?BunshinProfileId:barrage?BarrageProfileId:dream?DreamProfileId:pet?PetProfileId:isAuto?AutoProfileId:periodic ? PeriodicProfileId : healing ? HealingProfileId : NumericProfileId) + (hitSettlement?.CnPotencyProfileId is{} potencyProfile?";"+potencyProfile:"") + (hitSettlement?.CnConditionalProfileId is{} conditionalProfile?";"+conditionalProfile:"") + (EncounterTargetProfile is{} encounterProfile?";"+encounterProfile:"") + ";per-event-reference;retail-unvalidated", CalculationSteps = steps };
    }

    private static ActionEffectEntry WithHitFlags(ActionEffectEntry effect, CombatHitResult? hit)
        => hit == null ? effect : effect with { Param0 = hit.EffectFlags };
}
