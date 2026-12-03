#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public sealed record CombatMnk100Rule(string Profile,string GameVersion,string SourceCommit,uint JobId,int Level,int BaseMain,int BaseSub,int LevelDiv,
    int WeaponJobModifier,int AttackPowerCoefficient,string EarthProfile,int FireReadyDuration,ushort[] NeutralReadinessStatuses,string Evidence);
public sealed record CombatMnk100Context(CombatNumericProfile Profile,CombatStatsSnapshot Stats,CombatAutoAttackProfile AutoAttack)
{
    public bool NativeValidated=>false;
}
public static class CombatMnk100Profile
{
    public static readonly CombatMnk100Rule Rule=Read();
    private static CombatMnk100Rule Read()
    {
        using var stream=typeof(CombatMnk100Profile).Assembly.GetManifestResourceStream("Moniqi.Combat.Mnk100.json")??throw new InvalidDataException("MNK100 rule missing.");
        var r=JsonSerializer.Deserialize<CombatMnk100Rule>(stream)??throw new InvalidDataException("MNK100 rule empty.");
        if(r.Profile!="cn-2026.10.06-owned-mnk100-v1"||r.GameVersion!="2026.10.06.0000.0000"||r.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||
            r.JobId!=20||r.Level!=100||r.BaseMain!=440||r.BaseSub!=420||r.LevelDiv!=2780||r.WeaponJobModifier!=110||r.AttackPowerCoefficient!=237||
            r.EarthProfile!="cn-2026.10.06-mnk-earth-native100-v1"||r.FireReadyDuration!=20||!r.NeutralReadinessStatuses.SequenceEqual(new ushort[]{3841,3842,3843})||string.IsNullOrWhiteSpace(r.Evidence))
            throw new InvalidDataException("Unreviewed MNK100 rule.");
        return r;
    }
    public static bool TryBuild(CombatStatsSnapshot stats,string gameVersion,IReadOnlyList<uint> activeStatuses,out CombatMnk100Context? context,out string reason)
    {
        context=null;reason="MNK100 requires an actual unsynced MNK100 identity and reviewed current attributes.";
        var r=Rule;
        if(gameVersion!=r.GameVersion||stats.EntityId is 0 or 0xE0000000||stats.ContentId==0||stats.ClassJobId!=r.JobId||stats.CurrentLevel!=100||stats.EffectiveLevel!=100||stats.IsLevelSynced||stats.SyncedLevel!=0||
            stats.PrimaryStatId!=1||stats.PrimaryStat!=stats.Strength||stats.AttackPower!=stats.Strength||stats.Strength is <440 or >100000||
            stats.Determination is <440 or >100000||new[]{stats.Tenacity,stats.CriticalHit,stats.DirectHit,stats.SkillSpeed,stats.SpellSpeed}.Any(s=>s is <420 or >100000))return false;
        reason="Current effect modifiers must be resolved before MNK100 numeric settlement.";
        if(activeStatuses.Count!=0)return false;
        reason="MNK100 requires a nonbroken equipped physical weapon, including its actual HQ bonus and delay.";
        var w=stats.EquippedWeapon;
        if(w==null||w.ItemId==0||w.ItemLevel==0||w.Condition==0||w.SheetPhysicalDamage==0||w.HighQualityPhysicalDamageBonus<0||
            !w.HighQuality&&w.HighQualityPhysicalDamageBonus!=0||w.SheetDelayMilliseconds==0)return false;
        var wd=(long)w.SheetPhysicalDamage+w.HighQualityPhysicalDamageBonus;
        if(wd is <=0 or >10000)return false;
        var provenance=$"{r.Profile}; actual entity{stats.EntityId} item{w.ItemId} HQ{w.HighQuality} condition{w.Condition}; current unsynced totals; {r.Evidence}";
        var numeric=new CombatNumericProfile(r.GameVersion,provenance,100,r.BaseMain,r.BaseSub,r.LevelDiv,stats.Strength,(int)wd,r.WeaponJobModifier,r.AttackPowerCoefficient,
            stats.Determination,stats.Tenacity,false,1m);
        var aa=CombatAutoAttackProfiles.Find(20)! with{MainStat=stats.Strength,PhysicalDamage=(int)wd,DelayMilliseconds=w.SheetDelayMilliseconds};
        context=new(numeric,stats,aa);reason="Actual MNK100 reference profile; no i605 projection or native numeric calibration.";return true;
    }
    public static bool Matches(CombatMnk100Context context,CombatNumericProfile profile)=>
        TryBuild(context.Stats,profile.GameVersion,Array.Empty<uint>(),out var rebuilt,out _)&&rebuilt!=null&&rebuilt.Profile==profile&&context.Profile==profile&&rebuilt.AutoAttack==context.AutoAttack;
    public static bool SameCurrentInputs(CombatMnk100Context expected,CombatStatsSnapshot current)=>
        Matches(expected,expected.Profile)&&TryBuild(current,expected.Profile.GameVersion,Array.Empty<uint>(),out var rebuilt,out _)&&rebuilt!=null&&
        rebuilt.Profile==expected.Profile&&rebuilt.AutoAttack==expected.AutoAttack&&current.ContentId==expected.Stats.ContentId&&
        (current.CriticalHit,current.DirectHit,current.SkillSpeed,current.SpellSpeed,current.Vitality,current.PhysicalDefense,current.MagicalDefense)==
        (expected.Stats.CriticalHit,expected.Stats.DirectHit,expected.Stats.SkillSpeed,expected.Stats.SpellSpeed,expected.Stats.Vitality,expected.Stats.PhysicalDefense,expected.Stats.MagicalDefense);
    public static bool AllowsOwnedSnapshot(uint job,JsonElement snapshot,CombatMnk100Context? context)=>
        context!=null&&Matches(context,context.Profile)&&job==20&&snapshot.GetProperty("job").GetString()=="MNK"&&
        snapshot.GetProperty("level").GetInt32()==100&&snapshot.TryGetProperty("ownedMnk100",out var owned)&&owned.ValueKind==JsonValueKind.True;
}
