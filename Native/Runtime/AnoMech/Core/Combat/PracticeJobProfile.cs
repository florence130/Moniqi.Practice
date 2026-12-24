using System;
using System.Collections.Generic;
using System.Collections.Immutable;
namespace AnoMech.Core.Combat;

/// <summary>Explicit local practice benchmark, not a capture of the player's server equipment or proof of complete job support.</summary>
public sealed record PracticeJobProfile(uint JobId, int Level, CombatNumericProfile Profile,
    IReadOnlyDictionary<uint,int> Globals, int SpellSpeed, int SkillSpeed, int Piety,
    int Vitality, uint MaxHealth, uint MaxMana, string Source)
{
    public bool NativeValidated => false;
    public bool FullJobImplemented => false;
    public static bool TryGet(uint jobId,int level,out PracticeJobProfile? profile)
    {
        profile=null;
        if (CombatJobCatalog.Find(jobId) == null) return false;
        if (level == 90)
        {
            if (!NpcCombatPresets.TryGet(jobId, out var preset) || preset == null ||
                preset.Profile.Level != 90 || preset.MaxHealth == 0) return false;
            profile = new(jobId, 90, preset.Profile, ImmutableDictionary<uint, int>.Empty.Add(68, (int)jobId).Add(72, 90),
                preset.SpellSpeed, preset.SkillSpeed, preset.Piety, preset.Vitality, preset.MaxHealth, 10000,
                "Explicit local practice benchmark from " + preset.EquipmentSource + "; not the original player's equipment, level or server state");
            return true;
        }
        if (level != 80) return false;
        profile = CombatGear475.For(jobId, [jobId]).Practice;
        return true;
    }
    public static bool IsReviewed(PracticeJobProfile profile)
    {
        if(!TryGet(profile.JobId,profile.Level,out var expected)||expected==null)return false;
        return profile.Profile==expected.Profile&&profile.SpellSpeed==expected.SpellSpeed&&profile.SkillSpeed==expected.SkillSpeed&&
            profile.Piety==expected.Piety&&profile.Vitality==expected.Vitality&&profile.MaxHealth==expected.MaxHealth&&profile.MaxMana==expected.MaxMana&&
            profile.Source==expected.Source&&profile.Globals.Count==2&&profile.Globals.TryGetValue(68,out var job)&&job==profile.JobId&&
            profile.Globals.TryGetValue(72,out var level)&&level==profile.Level;
    }
    public string? ActivationRejection(bool frameworkThread,bool contained,bool ownedWorld,bool originalStateCaptured,
        uint nativeJob,int nativeLevel,bool nativeGaugeMatches)
    {
        if(!IsReviewed(this))return "Unreviewed practice job profile.";
        if(!frameworkThread||!contained||!ownedWorld)return "Practice overrides require the Framework thread and an owned contained world.";
        if(!originalStateCaptured)return "Original job, level, stats, gauge, action state and restoration ownership must be captured first.";
        if(nativeJob!=JobId||nativeLevel!=Level||!nativeGaugeMatches)return "Native job, level and job gauge have not all confirmed the selected practice profile.";
        return null;
    }
}
