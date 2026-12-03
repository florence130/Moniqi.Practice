using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed record CombatProfileInput(string GameVersion, uint JobId, int Level, bool LevelSynced,
    IReadOnlyDictionary<uint,int> CurrentAttributes, int CurrentMagicWeaponDamage, int ProjectedMagicWeaponDamage,
    int MindJobModifier, decimal TraitMultiplier, string TraitEvidence,
    EquipmentSyncResult Equipment, bool EquipmentCoverage, string[] UnresolvedContext, string[]? CurrentUnresolvedContext = null,
    CombatHealerJob? JobDefinition = null, EquipmentDefenseProjection? Defense = null);
public sealed record CombatProfileBuildResult(CombatNumericProfile? Current, CombatNumericProfile? Projected605,
    bool FullCoverage, string[] Unsupported, string[] Sources, bool CurrentCoverage = false, bool ProjectedCoverage = false,
    EquipmentDefenseProjection? Defense = null);

public static class CombatProfileBuilder
{
    public static CombatProfileBuildResult Build(CombatProfileInput input)
    {
        var sources = new[] { input.TraitEvidence, "CN ClassJob.ModifierMind / ParamGrow90",
            "xivgear f771f2b level90 non-tank AP coefficient195; level bases390/400 divisor1900" };
        CombatProfileBuildResult Reject(string reason) => new(null,null,false,new[]{reason},sources,Defense:input.Defense);
        var job = input.JobDefinition ?? (input.JobId == 28 ? CombatHealerJobs.Find(28) : null);
        if(!CombatHealerJobs.Matches(input.JobId, job) || input.Level!=90 || input.LevelSynced) return Reject("Only an explicitly validated unsynced level90 healer profile is modelled");
        if(input.MindJobModifier<=0 || input.TraitMultiplier!=1.3m || string.IsNullOrWhiteSpace(input.TraitEvidence)) return Reject("Missing verified healer job/trait sheet evidence");
        foreach(uint stat in new uint[]{5,44,19}) if(!input.CurrentAttributes.TryGetValue(stat,out var value)||value<=0) return Reject("Missing current attribute "+stat);
        if(input.CurrentMagicWeaponDamage<=0 || input.ProjectedMagicWeaponDamage<=0) return Reject("Missing weapon damage");
        var current=new CombatNumericProfile(input.GameVersion,"Actual current attributes; "+input.TraitEvidence,90,390,400,1900,
            input.CurrentAttributes[5],input.CurrentMagicWeaponDamage,input.MindJobModifier,195,
            input.CurrentAttributes[44],input.CurrentAttributes[19],false,input.TraitMultiplier);
        var unknown=input.UnresolvedContext.ToList();
        CombatNumericProfile? projected=null;
        if(input.EquipmentCoverage && input.Equipment.Supported)
        {
            projected=current with { Source="i605 equipment-only projection from actual current totals; "+input.TraitEvidence,
                MainStat=current.MainStat+input.Equipment.StatDelta.GetValueOrDefault(5u),
                Determination=current.Determination+input.Equipment.StatDelta.GetValueOrDefault(44u),
                Tenacity=current.Tenacity+input.Equipment.StatDelta.GetValueOrDefault(19u),WeaponDamage=input.ProjectedMagicWeaponDamage };
        }
        else unknown.Add("Equipment coverage incomplete; projected profile unavailable");
        var currentUnknown=input.CurrentUnresolvedContext ?? input.UnresolvedContext;
        var projectedCoverage=unknown.Count==0 && projected!=null;
        return new(current,projected,projectedCoverage && currentUnknown.Length==0,
            unknown.Concat(currentUnknown).Distinct().ToArray(),sources,currentUnknown.Length==0,projectedCoverage,input.Defense);
    }
}
