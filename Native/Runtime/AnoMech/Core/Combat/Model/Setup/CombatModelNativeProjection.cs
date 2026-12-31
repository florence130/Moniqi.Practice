#nullable enable

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private (string Resource, uint Action, ushort Status)? SelectRoleDebuff()
    {
        if (!UsesLevel80JobRules && !selectedJob90)
            return null;
        return job switch
        {
            "BLM" or "SMN" or "RDM" or "PCT" => ("ADDLE", 7560u, (ushort)1203),
            "DRG" or "SAM" or "NIN" or "RPR" or "VPR" => ("FEINT", 7549u, (ushort)1195),
            _ => null,
        };
    }

    private CombatJobNativeData? ProjectNativeData(CombatJobNativeData? data)
    {
        if (MnkEarthEnabled)
            data = data?.WithMnkEarth();
        // Food can change between attribute frames. The selected medicine is fixed for the run.
        if ((hitSettlement?.Medicine ?? hitSettlement?.Timeline?.At(0).Medicine) is { } medicine)
            data = data?.WithMedicine(job, medicine);
        if (SamuraiRecovery90)
            data = data?.WithJobStatus("SAM", "TENGENTSU", 3853)
                .WithJobStatus("SAM", "TENGENTSUS_FORESIGHT", 3854).WithJobStatus("SAM", "MEDITATE", 1231);
        if (UsesLevel80JobRules || selectedJob90 || profile.Level == 100 && data?.JobInputProfile == CombatJobNativeData.Level100Inputs)
            data = data?.WithPveFollowUps(job, profile.Level);
        if (UsesLevel80JobRules)
            data = ProjectLevel80(data);
        if (UsesLevel80JobRules || selectedJob90)
            data = ProjectSyncedStatuses(data);
        data = ProjectJobUtilities(data);
        data = ProjectJobAbilities(data);
        if (TankStatusProfile != null)
            data = data!.WithDsrTankStatus90(job, profile.Level, TankStatusProfile);
        if (DsrHealerSupportProfile != null)
            data = data!.WithDsrHealerSupport90(job, profile.Level, DsrHealerSupportProfile);
        if (DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile90)
            data = data!.WithBossModBlm90(job, profile.Level, CombatBossModBlm90.NativeStateProfile90);
        return data;
    }

    private CombatJobNativeData? ProjectLevel80(CombatJobNativeData? data) => job switch
    {
        "PLD" => data?.WithJobStatus(job, "SENTINEL", 74),
        "WAR" => data?.WithJobStatus(job, "VENGEANCE", 89),
        "DRK" => data?.WithJobStatus(job, "SHADOW_WALL", 747),
        "GNB" => data?.WithJobStatus(job, "NEBULA", 1834),
        "BLM" => data?.WithBlackMageCastStatuses(),
        _ => data
    };

    private CombatJobNativeData? ProjectSyncedStatuses(CombatJobNativeData? data)
    {
        if (ManualTargeting && job is ("WHM" or "SCH" or "AST" or "SGE" or "SMN"))
            data = data?.WithJobStatus(job, "SWIFTCAST", 167);
        if (ManualTargeting && job == "AST")
            data = data?.WithJobStatus(job, "LIGHTSPEED", 841);
        if (job is "SAM" or "RPR" or "VPR" or "SMN")
            data = data?.WithJobFollowUps(job);
        if (roleDebuff is { } role)
            data = data?.WithJobStatus(job, role.Resource, role.Status);
        return data;
    }

    private CombatJobNativeData? ProjectJobUtilities(CombatJobNativeData? data)
    {
        if (JobRotationProfile is CombatJobActionPolicy.Summoner100 or CombatReaperActionPolicy.Level100 or CombatJobActionPolicy.Viper100)
            data = data?.WithJobFollowUps(job);
        if (JobRotationProfile == CombatReaperActionPolicy.Level100)
            data = data?.WithJobStatus("RPR", "PERFECTIO_PARATA", 3860);
        if (job == "PCT" && (UsesLevel80JobRules || selectedJob90 || JobRotationProfile == CombatJobActionPolicy.Pictomancer100))
            data = data?.WithPictomancerColors();
        if (JobRotationProfile == CombatWhiteMageActionPolicy.Level100)
            data = data?.WithJobStatus(job, "AQUAVEIL", CombatDsrHealerSupportRules.AquaveilStatus);
        if (JobRotationProfile == CombatJobActionPolicy.Warrior100)
            data = data?.WithJobStatus(job, "STEM_THE_FLOW", CombatDsrTankStatusRules.StemTheFlow);
        if (Mnk100Enabled || selectedMonkEarth100)
            data = data?.WithMnk100();
        if (MeleeUtilityEnabled)
            data = data?.WithMeleeUtilities();
        if (RoleResistanceEnabled)
            data = data?.WithRoleResistance(profile.Level);
        return data;
    }

    private CombatJobNativeData? ProjectJobAbilities(CombatJobNativeData? data)
    {
        if (JobRotationProfile != null && job is ("WHM" or "SCH" or "AST" or "SGE" or "SMN" or "PCT"))
            data = data?.WithSelectedCastStatuses100(job);
        if ((UsesLevel80JobRules || selectedJob90) && job == "NIN" || JobRotationProfile == CombatNinja90Rotation.Level100)
            data = data?.WithNinjaMudra(includeBunshin: manualSeat || UsesLevel80JobRules);
        if (job == "DNC" && (UsesLevel80JobRules || selectedJob90 || JobRotationProfile == CombatJobActionPolicy.DancerCombo100))
            data = data?.WithDancerFans();
        if (job == "MCH" && (UsesLevel80JobRules || selectedJob90 || JobRotationProfile == CombatJobActionPolicy.Machinist100))
            data = data?.WithMachinistStatuses(includeFollowUps: ManualTargeting || profile.Level == 100);
        if (JobRotationProfile == CombatJobActionPolicy.BlackMage100)
            data = data?.WithBlackMageCastStatuses();
        if (JobRotationProfile == CombatJobActionPolicy.Samurai100)
            data = data?.WithSamurai100();
        if (job == "RDM" && (UsesLevel80JobRules || selectedJob90 || JobRotationProfile == CombatRedMageActionPolicy.Level100))
            data = data?.WithRedMageStatuses(profile.Level);
        if (hitSettlement?.BarrageProfileId is CombatBarrageSettlement.Level80 or CombatBarrageSettlement.Level90 || BardProfile != null)
            data = data?.WithBardStatuses(profile.Level);
        return data;
    }
}
