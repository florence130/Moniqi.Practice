using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public sealed record NpcOrdinaryAction(uint ActionId, int Potency, DirectFormula Formula,
    int BaseCastMilliseconds, int BaseRecastMilliseconds, int CooldownGroup,
    int PrimaryCostType, int PrimaryCostValue, string Scope);
public sealed record NpcCombatPreset(uint JobId, CombatNumericProfile Profile, NpcOrdinaryAction Action,
    string EquipmentSource, bool NativeValidated = false, int SkillSpeed = 400, int SpellSpeed = 400,
    int Piety = 390, int Vitality = 0, int HitPointsJobModifier = 0, uint MaxHealth = 0,
    int CriticalHit = 400, int DirectHit = 400);

public static class NpcCombatPresets
{
    const string Source = "Sources/Combat/npc605-profiles.json; CN2026.10.06.0000.0000 actual Item/ItemLevel/BaseParam/ClassJob/Tribe1; no materia/food/party";
    static CombatNumericProfile Profile(int main, int modifier, int det, int tenacity, bool tank, decimal trait) =>
        new("2026.10.06.0000.0000",Source,90,390,400,1900,main,120,modifier,tank?156:195,det,tenacity,tank,trait);
    static NpcCombatPreset Make(uint job,int main,int mod,int det,int ten,bool tank,decimal trait,
        uint action,int potency,bool magic,int cast,int recast,int group,int cost,string scope,
        int sks,int sps,int pie,int vit,int hpMod) => new(job,Profile(main,mod,det,ten,tank,trait),
            new(action,potency,magic?DirectFormula.CasterDamage:DirectFormula.PhysicalDamage,cast,recast,group,cost>0?3:0,cost,scope),
            Source,false,sks,sps,pie,vit,hpMod,Level90DerivedStats.MaxHealth(vit,hpMod,tank));
    static readonly IReadOnlyDictionary<uint,NpcCombatPreset> Entries = new Dictionary<uint,NpcCombatPreset>
    {
        [21]=Make(21,2586,105,1304,1095,true,1m,31,200,false,0,2500,58,0,"Unbuffed Heavy Swing; no combo",902,400,390,2714,145),
        [19]=Make(19,2567,100,1304,1095,true,1m,9,200,false,0,2500,58,0,"Unbuffed Fast Blade; no combo",902,400,390,2714,140),
        [24]=Make(24,2622,115,1375,400,false,1.3m,25859,310,true,1500,2500,58,4,"Glare III; Trait26 value30; no Presence of Mind",400,1007,1096,2449,105),
        [28]=Make(28,2622,115,1375,400,false,1.3m,25865,295,true,1500,2500,58,4,"Broil IV; Trait69 value30; no pet actions",400,1007,1096,2449,105),
        [22]=Make(22,2625,115,1291,400,false,1m,75,230,false,0,2500,58,0,"Unbuffed True Thrust; no combo",966,400,390,2694,115),
        [20]=Make(20,2606,110,1586,400,false,1m,74,280,false,0,2500,58,0,"Use NpcOrdinaryState: Dragon Kick / True Strike / Snap Punch with forms, positional and Trait367 haste",948,400,390,2675,110),
        [23]=Make(23,2622,115,1277,400,false,1.2m,110,130,false,0,15000,10,0,"Bloodletter; Trait20 value20; conservative one charge per 15s; no songs or cooldown resets",821,400,390,2675,105),
        [25]=Make(25,2626,115,1202,400,false,1.3m,142,180,true,2000,2500,58,4,"Blizzard; Trait31 value30; neutral/Umbral Ice only, never Astral Fire; ice MP restoration separate",400,1109,390,2449,105),
        [27]=Make(27,2626,115,1390,400,false,1.3m,3579,310,true,1500,2500,58,3,"Neutral Ruin III; Trait69 value30; no attunement",400,840,390,2449,105)
    };
    private const string AllJobsSource = "Sources/Combat/all-jobs-npc605-profiles.json; actual CN2026.10.06 Item/ItemLevel605 cap/ClassJob/Tribe1; source model owns action values";
    private static readonly IReadOnlyDictionary<uint,NpcCombatPreset> AllJobs = new Dictionary<uint,NpcCombatPreset>
    {
        [32]=Imported(32,2586,105,1304,1095,true,1m,3617,false,902,400,390,2714,140,1553,400),
        [37]=Imported(37,2567,100,1304,1095,true,1m,16137,false,902,400,390,2714,140,1553,400),
        [33]=Imported(33,2622,115,1375,400,false,1.3m,25871,true,400,1007,1096,2449,105,1366,400),
        [40]=Imported(40,2622,115,1375,400,false,1.3m,24312,true,400,1007,1096,2449,105,1366,400),
        [30]=Imported(30,2603,110,1465,400,false,1m,2240,false,772,400,390,2675,108,1530,1087),
        [34]=Imported(34,2613,112,1586,400,false,1m,7477,false,948,400,390,2675,109,1535,785),
        [39]=Imported(39,2625,115,1291,400,false,1m,24373,false,966,400,390,2694,115,1620,977),
        [41]=Imported(41,2603,110,1471,400,false,1m,34606,false,772,400,390,2675,111,1530,1087),
        [31]=Imported(31,2622,115,1277,400,false,1.2m,7411,false,821,400,390,2675,105,1548,1208),
        [38]=Imported(38,2622,115,1277,400,false,1.2m,15989,false,821,400,390,2675,105,1548,1208),
        [35]=Imported(35,2626,115,1390,400,false,1.3m,7503,true,400,840,390,2449,105,1566,1058),
        [42]=Imported(42,2626,115,1396,400,false,1.3m,34650,true,400,840,390,2449,105,1566,1058),
    };
    private static NpcCombatPreset Imported(uint job,int main,int modifier,int det,int ten,bool tank,decimal trait,uint action,bool magic,
        int sks,int sps,int pie,int vit,int hpModifier,int crit,int dh) => new(job,
            Profile(main,modifier,det,ten,tank,trait) with {Source=AllJobsSource},
            new(action,0,magic?DirectFormula.CasterDamage:DirectFormula.PhysicalDamage,0,2500,58,0,0,"Source-owned actions; no duplicated action arithmetic"),
            AllJobsSource,false,sks,sps,pie,vit,hpModifier,Level90DerivedStats.MaxHealth(vit,hpModifier,tank),crit,dh);
    public static bool TryGet(uint jobId,out NpcCombatPreset? preset)
    {
        if(!AllJobs.TryGetValue(jobId,out preset)&&!Entries.TryGetValue(jobId,out preset)||preset==null)return false;
        // Crit/DH of melded, fed DSR parties, not the unmelded 605 pieces (was WAR 1553/400, WHM 1366/400, DRG
        // 1620/977, MNK 1535/785, BRD 1548/1208, BLM 1485/1058): per-skill plain hits already matched the three FFLogs
        // kills but all-hit means were .88-.93 (game run 2026-11-14). WAR and WHM are the loggers' own stats
        // (JTYX WAR 2349/580, TH9p WHM 2425/580; Fending/Healing peers take their role set). The rest invert each
        // role set's unbuffed crit/DH budget in i605 melded+fed gear; BLM keeps its high-SpS piece distribution.
        // Determination and main stat are unchanged.
        var stats=jobId switch
        {
            19 or 21 or 32 or 37=>(2349,580),
            24 or 28 or 33 or 40=>(2425,580),
            22 or 39=>(2068,1464),
            20 or 34=>(2100,1124),
            30 or 41=>(2174,1363),
            23 or 31 or 38=>(2338,1352),
            25=>(1965,1474),
            27 or 35 or 42=>(2332,1222),
            _=>(400,400)
        };
        var provenance = preset.EquipmentSource + "; final crit/DH calibrated from FFLogs fed/melded samples; main/determination unchanged; party bonus composed separately";
        preset=preset with {CriticalHit=stats.Item1,DirectHit=stats.Item2,EquipmentSource=provenance,
            Profile=preset.Profile with{Source=provenance}};return true;
    }
}
