#nullable enable

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private object SessionRequest(object? stats) => new
    {
        op = "create",
        id,
        job,
        actionTimingProfile = OwnedActionTiming100 ? "cn-action-timing100-v1" : null,
        painterLandscapeProfile = selectedManual90 && job == "PCT" ? "cn-2026.10.06-pct-landscape90-v1" : null,
        painterProfile = JobRotationProfile == CombatJobActionPolicy.Pictomancer100 ? JobRotationProfile : null,
        ordinaryRecastProfile = OrdinaryRecast100 ? "cn-ordinary-recast100-v1" : null,
        edenDanceProfile = job == "DNC" && UsesLevel100JobRules ? "fru-recorded-dnc-finishes-100-v1" : null,
        edenSheltronProfile = SheltronProfile100,
        dsrShakeProfile = DsrShakeProfile,
        divineVeil90Profile = DivineVeil90Profile,
        tankStatusProfile = TankStatusProfile,
        dsrHealerSupportProfile = DsrHealerSupportProfile,
        dsrLeyLinesProfile = DsrLeyLinesProfile,
        level = profile.Level,
        stats,
        ownedMnk100 = Mnk100Enabled,
        ownedMnkEarth = MnkEarthEnabled,
        monkEarthProfile = selectedMonkEarth100 ? CombatMnk100Profile.Rule.EarthProfile : null,
        ownedMeleeUtilities = MeleeUtilityEnabled,
        roleResistanceProfile,
        ownedTankStance = UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules,
        ownedParty = true,
        ownedGround = true,
        ownedConditional = true,
        ownedAbsolute = true,
        ownedDispel = true,
        ownedResurrection = true,
        ownedMultiCenter = true,
        ownedAuras = true,
        ownedWeaponRecovery = true,
        ownedVitals = true,
        ownedDeathProtection = true,
        ownedLayered = true,
        ownedCombo = true,
        ownedHitRecovery = true,
        ownedFriendlyLinks = true,
        ownedHealingPayloads = true,
        ownedPetCommands = true,
        ownedPersistentSummons = true,
        ownedPartner = partnerBinding != null,
        autoApplicationProfile = AutoApplicationProfile,
        autoAttackSeconds = autoAttack == null ? (double?)null : autoAttack.DelayMilliseconds / 1000d,
        ruleProfile = "cn-2026.10.06-shell7.5-additions-v1"
    };
}
