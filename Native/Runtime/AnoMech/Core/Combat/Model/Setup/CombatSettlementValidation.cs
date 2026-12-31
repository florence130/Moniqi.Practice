#nullable enable
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

internal sealed class CombatSettlementValidation(CombatModelSource actor, CombatModelProfiles rules,
    ICombatResolutionTransport transport, CombatHitSettlementContext hitSettlement)
{
    internal static void Validate(CombatModelSource actor, CombatModelProfiles rules,
        ICombatResolutionTransport transport, object? stats)
    {
        if (actor.Settlement is not { } settlement)
            return;
        var validation = new CombatSettlementValidation(actor, rules, transport, settlement);
        validation.ValidatePotencies();
        validation.ValidateHealingAndTicks();
        validation.ValidateAutoAttacks();
        validation.ValidatePets();
        validation.ValidateExtraHits();
        validation.ValidateSource(stats);
    }

    private CombatNumericProfile profile => actor.Numeric;
    private string job => actor.Job;

    private void ValidatePotencies()
    {
        CombatHitSettlement.ValidateProfile(hitSettlement.ProfileId, profile);
        if (hitSettlement.CnPotencyProfileId is { } cnPotency && cnPotency != $"cn-2026.10.06-potencies{profile.Level}-v1")
            throw new InvalidOperationException("CN potency corrections require an independent matching level contract.");
        if (hitSettlement.CnConditionalProfileId is { } conditional &&
            (conditional != $"cn-2026.10.06-conditional{profile.Level}-v1" || hitSettlement.CnPotencyProfileId != $"cn-2026.10.06-potencies{profile.Level}-v1"))
            throw new InvalidOperationException("CN conditional potencies require matching independent base-potency and level contracts.");
        CombatHitSettlement.ValidateAttributes(hitSettlement.Attributes, profile);
    }

    private void ValidateHealingAndTicks()
    {
        if (hitSettlement.HealingProfileId != null)
        {
            CombatHealingSettlement.ValidateProfile(hitSettlement.HealingProfileId, hitSettlement.ProfileId, profile);
            if (hitSettlement.HealingRoll == null)
                throw new InvalidOperationException("Healing settlement requires an owned random stream.");
        }
        else if (hitSettlement.HealingRoll != null)
            throw new InvalidOperationException("A healing random stream requires its versioned contract.");
        if (hitSettlement.PeriodicProfileId != null)
        {
            CombatPeriodicSettlement.ValidateProfile(hitSettlement.PeriodicProfileId, hitSettlement.ProfileId, profile);
            if (hitSettlement.PeriodicDamageRoll == null || hitSettlement.HealingProfileId != null && hitSettlement.PeriodicHealingRoll == null)
                throw new InvalidOperationException("Periodic settlement requires separate owned random streams.");
        }
        else if (hitSettlement.PeriodicDamageRoll != null || hitSettlement.PeriodicHealingRoll != null)
            throw new InvalidOperationException("Periodic random streams require a versioned contract.");
    }

    private void ValidateAutoAttacks()
    {
        if (hitSettlement.AutoProfileId == null)
        {
            if (hitSettlement.AutoRoll != null || hitSettlement.PresetAutoAttributes != null || hitSettlement.Weapon100 != null)
                throw new InvalidOperationException("An auto random stream requires its versioned contract.");
            return;
        }

        CombatAutoSettlement.ValidateProfile(hitSettlement.AutoProfileId, hitSettlement.ProfileId, profile);
        if (hitSettlement.AutoRoll == null || rules.AutoApplication == null || actor.Weapon == null)
            throw new InvalidOperationException("Auto settlement requires full attribute frames, an application owner and a separate random stream.");
        if (hitSettlement.Weapon100 is { } recorded)
        {
            if (hitSettlement.Timeline != null || hitSettlement.PresetAutoAttributes != null || recorded != actor.Weapon ||
                profile.Level != 100 || actor.Native?.JobInputProfile != CombatJobNativeData.Level100Inputs ||
                transport is not OwnedWorldCombatTransport { UsesLevel100Rules: true })
                throw new InvalidOperationException("The equipped weapon requires the level 100 job rules and the matching weapon profile.");
            return;
        }

        if ((hitSettlement.Timeline == null) == (hitSettlement.PresetAutoAttributes == null))
            throw new InvalidOperationException("Exactly one source of weapon attributes is required.");
        var attributes = hitSettlement.AutoAttributesAt(0);
        var intrinsic = attributes.Numeric with { Source = profile.Source };
        if (CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId != attributes.JobId ||
            actor.Weapon.DelayMilliseconds != attributes.Weapon.DelayMilliseconds ||
            hitSettlement.ExpectedAutoHitAttributes(attributes) != hitSettlement.Attributes || intrinsic != profile)
            throw new InvalidOperationException("Auto source identity or intrinsic weapon delay differs from its attributes.");
    }

    private void ValidatePets()
    {
        if (hitSettlement.PetProfileId == null)
        {
            if (hitSettlement.PetRoll != null || hitSettlement.RecordedPetOwner != null)
                throw new InvalidOperationException("A pet random stream requires its versioned contract.");
            return;
        }

        var recorded = hitSettlement.RecordedPetOwner;
        if (hitSettlement.PetRoll == null || (recorded == null) == (hitSettlement.Timeline == null))
            throw new InvalidOperationException("Pet settlement requires one owner stat source and its own random stream.");
        var ownsRecordedPet = job switch
        {
            "MCH" => recorded?.Job == 31 && transport is OwnedWorldCombatTransport { UsesLevel100Rules: true },
            "DRK" => hitSettlement.RecordedShadowOwner?.Job == 32 && hitSettlement.PetProfileId == CombatPetSettlement.Level100 &&
                rules.PartyDefense == CombatEncounterPartyDefense.DarkMissionary100,
            "SMN" => recorded?.Job == 27 && hitSettlement.PetProfileId == CombatSmnPetSettlement.Level100 &&
                transport is OwnedWorldCombatTransport { UsesLevel100Rules: true },
            _ => false
        };
        if (recorded != null && (profile.Level != 100 || actor.Native?.JobInputProfile != CombatJobNativeData.Level100Inputs || !ownsRecordedPet ||
            hitSettlement.Weapon100 == null || RecordedOwnerCount() != 1))
            throw new InvalidOperationException("The recorded pet requires its equipped owner and matching level 100 profile.");
        var petJob = recorded?.Job ?? hitSettlement.Timeline!.At(0).Attributes.JobId;
        CombatPetSettlement.ValidateProfile(hitSettlement.PetProfileId, hitSettlement.ProfileId, profile, petJob);
        if (CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId != petJob)
            throw new InvalidOperationException("Pet owner differs from its original attribute profile.");
    }

    private int RecordedOwnerCount() =>
        (hitSettlement.RecordedQueenOwner == null ? 0 : 1) +
        (hitSettlement.RecordedSummonerOwner == null ? 0 : 1) +
        (hitSettlement.RecordedShadowOwner == null ? 0 : 1);

    private void ValidateExtraHits()
    {
        if (hitSettlement.BarrageProfileId != null)
        {
            CombatBarrageSettlement.ValidateProfile(hitSettlement.BarrageProfileId, hitSettlement.ProfileId, profile, job);
            if (hitSettlement.BarrageRoll == null || transport is not ICombatSourceLifeObserver)
                throw new InvalidOperationException("Barrage requires its own outcome stream and target life observer.");
        }
        else if (hitSettlement.BarrageRoll != null)
            throw new InvalidOperationException("Barrage outcomes require a versioned contract.");
        if (hitSettlement.DreamProfileId != null)
        {
            CombatDreamSettlement.ValidateProfile(hitSettlement.DreamProfileId, hitSettlement.ProfileId, profile, job);
            if (hitSettlement.DreamRoll == null || transport is not ICombatSourceLifeObserver)
                throw new InvalidOperationException("Dream Within a Dream requires its own outcome stream and target life observer.");
        }
        else if (hitSettlement.DreamRoll != null)
            throw new InvalidOperationException("Dream outcomes require a versioned contract.");
        if (hitSettlement.BunshinProfileId != null)
        {
            var bunshinOwner = hitSettlement.Timeline?.At(0).Attributes ?? hitSettlement.PresetAutoAttributes;
            if (hitSettlement.BunshinRoll == null || transport is not ICombatSourceLifeObserver || job != "NIN" ||
                bunshinOwner == null && !CombatBunshinSettlement.RecordedOwner(profile, hitSettlement.Weapon100))
                throw new InvalidOperationException("Bunshin requires a matching NIN owner, its own outcome stream and target life observer.");
            CombatBunshinSettlement.ValidateProfile(hitSettlement.BunshinProfileId, hitSettlement.ProfileId, profile, bunshinOwner?.JobId ?? 30u);
        }
        else if (hitSettlement.BunshinRoll != null)
            throw new InvalidOperationException("Bunshin outcomes require a versioned contract.");
    }

    private void ValidateSource(object? stats)
    {
        hitSettlement.Medicine?.Validate(profile, hitSettlement.Attributes);
        hitSettlement.Timeline?.Validate(profile, hitSettlement.Attributes);
        if (hitSettlement.Medicine != null && hitSettlement.Timeline != null)
            throw new InvalidOperationException("Use medicine frames or a fixed medicine profile, not both.");
        if (hitSettlement.Roll == null)
            throw new InvalidOperationException("Per-hit settlement requires an owned random stream.");
        var supplied = JsonSerializer.SerializeToElement(stats);
        var a = hitSettlement.Attributes;
        if (supplied.ValueKind != JsonValueKind.Object || supplied.GetProperty("criticalHit").GetInt32() != a.CriticalHit ||
            supplied.GetProperty("directHit").GetInt32() != a.DirectHit || supplied.GetProperty("determination").GetInt32() != a.Determination ||
            supplied.GetProperty("skillSpeed").GetInt32() != a.SkillSpeed || supplied.GetProperty("spellSpeed").GetInt32() != a.SpellSpeed)
            throw new InvalidOperationException("Per-hit settlement and source state must use the same explicit attributes.");
    }
}
