using System;

namespace AnoMech.Core.Combat;

public static class CombatHealingProbeDefinition
{
    public const uint PresentationActionId = 25300;
    public const uint SyntheticBaseAmount = 100000;
    public const string Source = "SYNTHETIC controlled healing validation";
    public const string OrderSource = Source + "; chosen fixture order DEF->TEN->tank passive->identity mitigation->identity variance->identity split->identity falloff; not retail encounter calibration";

    public static bool TryBuild(uint sourceActionId, CombatActorToken targetToken, CombatActorState target,
        uint actualJobId, NpcDefensiveProfile profile, IncomingDamageType type, bool neutralContextKnown,
        out IncomingDamageInput? input, out IncomingDamageResult? predicted, out string reason)
    {
        input=null;predicted=null;
        if(sourceActionId!=PresentationActionId || !neutralContextKnown || !Enum.IsDefined(type))
        {reason="Only the explicit synthetic presentation action and a known neutral fixture context are supported.";return false;}
        if(target.Token!=targetToken || targetToken.WorldId==Guid.Empty || targetToken.InstanceId==Guid.Empty || targetToken.Generation<=0 ||
            targetToken.EntityId is 0 or 0xE0000000 || targetToken.GameObjectId==0 || target.LocalPlayer || !target.PartyMember || target.Hostile ||
            !target.Alive || target.PracticeProtected || target.Health==0 || target.MaxHealth!=target.Health || actualJobId!=21)
        {reason="The fixture requires an owned, full-health, unprotected non-player WAR party member with matching identity.";return false;}
        if(!NpcDefensiveProfiles.TryGet(actualJobId,90,out var reviewed,out _) || profile!=reviewed ||
            profile.IncomingPassive is not {Numerator:80,Denominator:100,TraitId:318,TraitLevel:1} passive)
        {reason="The actual job must match the reviewed i605 WAR armor/TEN and source-verified tank passive.";return false;}
        var defense=type==IncomingDamageType.Physical?profile.EquipmentPhysicalDefense:profile.EquipmentMagicalDefense;
        var defenseFactor=100-(int)decimal.Floor(15m*defense/1900);
        var tenacityFactor=profile.TenacityApplies?1000-(int)decimal.Floor(200m*(profile.Tenacity-400)/1900):1000;
        var targetProfile=new IncomingTargetProfile(targetToken.EntityId,targetToken.GameObjectId,90,
            profile.EquipmentPhysicalDefense,profile.EquipmentMagicalDefense,profile.Tenacity,profile.TenacityApplies,
            Source+"; model uses this NPC's benchmark equipment armor, not a claim of actual native DEF/MDef; "+profile.Source,profile.GameVersion);
        var candidate=new IncomingDamageInput(new(sourceActionId,SyntheticBaseAmount,profile.GameVersion,
                Source+"; pre-defense amount is an artificial test input unrelated to the presentation action's real potency or DSR damage"),
            targetProfile,type,new[]
            {
                new IncomingDamageStage(IncomingDamageStageKind.Defense,defenseFactor,100,Source+"; explicit benchmark armor; "+profile.Source),
                new IncomingDamageStage(IncomingDamageStageKind.Tenacity,tenacityFactor,1000,Source+"; explicit benchmark tank TEN; "+profile.Source),
                new IncomingDamageStage(IncomingDamageStageKind.Passive,passive.Numerator,passive.Denominator,Source+"; "+passive.Source),
                new IncomingDamageStage(IncomingDamageStageKind.Mitigation,1,1,Source+"; chosen no-active-mitigation fixture"),
                new IncomingDamageStage(IncomingDamageStageKind.Variance,1,1,Source+"; chosen deterministic variance1 fixture"),
                new IncomingDamageStage(IncomingDamageStageKind.Split,1,1,Source+"; chosen one-target/no-split fixture"),
                new IncomingDamageStage(IncomingDamageStageKind.Falloff,1,1,Source+"; chosen no-falloff fixture")
            },true,OrderSource,0,Source+"; chosen zero-shield fixture");
        var calculation=IncomingDamageCalculator.Calculate(candidate);
        if(!calculation.Supported || calculation.HealthDamage==0 || calculation.HealthDamage>=target.Health)
        {reason="The explicit fixture prediction is unsupported, zero, or not strictly nonlethal: "+calculation.Reason;return false;}
        input=candidate;predicted=calculation;
        reason=Source+"; pure plan only. Local P1, one-shot authorization, fresh ownership/health and application are controller responsibilities.";
        return true;
    }
}
