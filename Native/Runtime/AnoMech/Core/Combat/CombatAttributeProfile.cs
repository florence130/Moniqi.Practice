#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatAttributeJob(uint JobId, uint PrimaryStat, bool Tank, Dictionary<uint,int> MainModifiers, int HpModifier = 0);
public sealed record CombatAttributeTribe(uint TribeId, Dictionary<uint,int> MainBonuses);
public sealed record CombatAttributeDuty(uint ContentFinderCondition, int Level, int ItemLevel, int PhysicalWeaponCap, int MagicalWeaponCap);
public sealed record CombatConsumableParameter(uint Stat, bool Relative, int Value, int Max, int ValueHQ, int MaxHQ);
public sealed record CombatConsumableRule(uint ItemId, string Name, bool HighQualityAllowed, string Kind, uint StatusId, uint ItemFoodId,
    int DurationSeconds, CombatConsumableParameter[] Parameters);
public sealed record CombatConsumableSelection(uint ItemId, bool HighQuality);
public sealed record CombatAttributeWeapon(uint ItemId, int ItemLevel, int PhysicalDamage, int MagicalDamage, int DelayMilliseconds, string Source);
public sealed record CombatAttributeRequest(string Profile, string GameVersion, uint JobId, uint TribeId, int PartyBonusPercent,
    IReadOnlyList<EquipmentSyncItem> Equipment, CombatAttributeWeapon Weapon, CombatConsumableSelection? Food,
    CombatConsumableSelection? Medicine, string Source);
public sealed record CombatAttributeSnapshot(string Profile, string GameVersion, uint JobId, uint TribeId, int Level, int? ItemLevel,
    int PartyBonusPercent, IReadOnlyDictionary<uint,int> BaseAndGear, IReadOnlyDictionary<uint,int> PartyBonuses,
    IReadOnlyDictionary<uint,int> FoodBonuses, IReadOnlyDictionary<uint,int> MedicineBonuses, IReadOnlyDictionary<uint,int> Attributes,
    CombatAttributeWeapon Weapon, CombatNumericProfile Numeric, CombatHitAttributes HitAttributes,
    CombatConsumableSelection? Food, CombatConsumableSelection? Medicine, string Source)
{
    public bool NativeValidated => false;
}

public sealed record CombatAttributeRules(string Revision, string GameVersion, string SourceSha256, string ExecutableSha256,
    string FormulaSource, CombatAttributeDuty Duty, CombatAttributeJob[] Jobs, CombatAttributeTribe[] Tribes, CombatConsumableRule[] Consumables)
{
    public static readonly CombatAttributeRules Embedded = Read();
    private static CombatAttributeRules Read()
    {
        using var stream = typeof(CombatAttributeRules).Assembly.GetManifestResourceStream("Moniqi.Combat.Attributes.json") ?? throw new InvalidDataException("Attribute rules missing.");
        var rule = JsonSerializer.Deserialize<CombatAttributeRules>(stream) ?? throw new InvalidDataException("Attribute rules empty.");
        if (rule.Revision != "cn-2026.10.06-attributes-v1" || rule.GameVersion != "2026.10.06.0000.0000" ||
            rule.SourceSha256 != "443dc6a50f7f9792514829725f77ee8f95b155cc93f7c3e9692dc3c34d746bd0" ||
            rule.ExecutableSha256 != "958B78E278AD896493C484EB313FF605AB41EDEFEF74F92B0EE078E69B281BF9" ||
            rule.Jobs.Length != 21 || rule.Jobs.Select(j=>j.JobId).Distinct().Count()!=21 || rule.Duty != new CombatAttributeDuty(788,90,605,120,120) ||
            rule.Consumables.Select(c=>c.ItemId).Distinct().Count()!=rule.Consumables.Length ||
            !rule.Jobs.Select(j=>j.JobId).Order().SequenceEqual(CombatJobCatalog.Jobs.Select(j=>j.JobId).Order()) ||
            !rule.Tribes.Select(t=>t.TribeId).Order().SequenceEqual(Enumerable.Range(1,16).Select(i=>(uint)i)))
            throw new InvalidDataException("Unreviewed attribute rule identity.");
        return rule;
    }
}

public static class CombatAttributeProfile
{
    public const string Dsr90 = "cn-2026.10.06-attributes-dsr90-v1";
    public const string Level90Item635 = "cn-2026.10.06-attributes-l90-i635-v1";
    public const string Level80Item475 = "cn-2026.10.06-attributes-l80-i475-v1";
    public const string Unsynced90 = "cn-2026.10.06-attributes-unsynced90-v1";
    public const string Unsynced100 = "cn-2026.10.06-attributes-unsynced100-v1";
    public static readonly string[] Slots = ["mainHand","offHand","head","body","hands","legs","feet","ears","neck","wrists","rightRing","leftRing"];
    private static readonly uint[] Stats = [1,2,3,4,5,6,19,22,27,44,45,46];
    private static IReadOnlyDictionary<uint,int> Freeze(Dictionary<uint,int> values) => new ReadOnlyDictionary<uint,int>(new Dictionary<uint,int>(values));

    public static CombatNumericProfile WithPrimaryPenalty(CombatAttributeSnapshot snapshot,int percent)
    {
        if(percent==100)return snapshot.Numeric;
        if(percent is not (75 or 50)||snapshot.Medicine!=null)throw new InvalidOperationException("Unknown primary penalty or already medicated attribute baseline.");
        var primary=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==snapshot.JobId).PrimaryStat;
        if(snapshot.FoodBonuses.GetValueOrDefault(primary)!=0)
            throw new InvalidOperationException("Historical primary-stat food with weakness requires a separate ordering contract.");
        var value=(long)snapshot.BaseAndGear[primary]*percent/100;
        value=value*(100+snapshot.PartyBonusPercent)/100;
        return snapshot.Numeric with{MainStat=checked((int)value)};
    }

    public static CombatAttributeSnapshot Compose(CombatAttributeRequest request)
    {
        var rules = CombatAttributeRules.Embedded;
        var duty = request.Profile switch
        {
            Level80Item475 => CombatJobSync.Level80Item475V1.Equipment80(),
            Dsr90 => CombatJobSync.Level90Item605V1.Equipment90(),
            Level90Item635 => CombatJobSync.Level90Item635V1.Equipment90(),
            Unsynced90 or Unsynced100 => null,
            _ => throw new InvalidOperationException("Unknown attribute profile.")
        };
        var level = duty?.Level ?? (request.Profile == Unsynced90 ? 90 : 100);
        if (request.GameVersion != rules.GameVersion || string.IsNullOrWhiteSpace(request.Source) || request.PartyBonusPercent is <0 or >5)
            throw new InvalidOperationException("Invalid attribute identity, provenance or party bonus.");
        var job = rules.Jobs.SingleOrDefault(j=>j.JobId==request.JobId) ?? throw new InvalidOperationException("Unsupported combat job.");
        var tribe = rules.Tribes.SingleOrDefault(t=>t.TribeId==request.TribeId) ?? throw new InvalidOperationException("Missing actual tribe.");
        if (request.Equipment.Count!=Slots.Length || request.Equipment.Any(i=>i.BaseStats.Keys.Concat(i.EffectiveMateria.Keys).Any(s=>!Stats.Contains(s))))
            throw new InvalidOperationException("Complete combat equipment is required.");
        // An unsynced contract has no cap; this sentinel never names an ItemLevel sheet row.
        if (request.Profile is Level80Item475 or Level90Item635 && request.Equipment.Any(i => i.ItemLevel > duty!.ItemLevel && i.TargetItemLevel != duty.ItemLevel))
            throw new InvalidOperationException($"Over-level equipment requires verified i{duty!.ItemLevel} slot caps.");
        var sync = EquipmentSyncCalculator.Calculate(duty?.ItemLevel ?? int.MaxValue,request.Equipment,Slots);
        if (!sync.Supported) throw new InvalidOperationException(string.Join("; ",sync.Unsupported));
        var mainHand = request.Equipment.Single(i=>i.Slot=="mainHand"); var weapon = request.Weapon;
        if (weapon.ItemId==0 || weapon.ItemId!=mainHand.ItemId || weapon.ItemLevel!=mainHand.ItemLevel ||
            weapon.PhysicalDamage is <0 or >10000 || weapon.MagicalDamage is <0 or >10000 ||
            weapon.DelayMilliseconds is <=0 or >10000 || string.IsNullOrWhiteSpace(weapon.Source))
            throw new InvalidOperationException("Resolved actual weapon identity, quality and delay are required.");
        if (duty != null && weapon.ItemLevel > duty.ItemLevel)
            weapon=weapon with {PhysicalDamage=Math.Min(weapon.PhysicalDamage,duty.PhysicalWeaponCap),MagicalDamage=Math.Min(weapon.MagicalDamage,duty.MagicalWeaponCap)};
        var main=level switch { 80 => 340, 90 => 390, _ => 440 };
        var sub=level switch { 80 => 380, 90 => 400, _ => 420 };
        var div=level switch { 80 => 1300, 90 => 1900, _ => 2780 };
        var basis=Stats.ToDictionary(s=>s,s=>s<=5 ? main*job.MainModifiers[s]/100+tribe.MainBonuses[s] : s is 6 or 44?main:sub);
        foreach (var item in sync.SyncedItems.Values) foreach (var stat in item) basis[stat.Key]=checked(basis[stat.Key]+stat.Value);
        var values=new Dictionary<uint,int>(basis); var party=new Dictionary<uint,int>();
        var autoStat=job.PrimaryStat is 4 or 5?1u:job.PrimaryStat;
        foreach (var stat in new[]{job.PrimaryStat,autoStat,3u}.Distinct())
        { party[stat]=checked(basis[stat]*request.PartyBonusPercent)/100; values[stat]+=party[stat]; }
        var food=ApplyConsumable(request.Food,"food",basis,values);
        var medicine=ApplyConsumable(request.Medicine,"medicine",new Dictionary<uint,int>(values),values);
        if (values.Values.Any(v=>v is <0 or >100000)) throw new InvalidOperationException("Composed attributes exceed the supported range.");
        var caster=job.PrimaryStat is 4 or 5;
        var provenance=$"{request.Profile}; job{job.JobId}; tribe{tribe.TribeId}; party{request.PartyBonusPercent}; food{request.Food}; medicine{request.Medicine}; {request.Source}; rules {rules.SourceSha256}";
        var numeric=new CombatNumericProfile(rules.GameVersion,provenance,level,main,sub,div,values[job.PrimaryStat],
            caster?weapon.MagicalDamage:weapon.PhysicalDamage,job.MainModifiers[job.PrimaryStat],
            job.Tank ? level switch { 80 => 115, 90 => 156, _ => 190 } :
                level switch { 80 => 165, 90 => 195, _ => 237 },
            values[44],values[19],job.Tank,caster?1.3m:job.JobId is 23 or 31 or 38?1.2m:1m);
        var attributes=new CombatHitAttributes(values[27],values[22],values[44],values[45],values[46]);
        CombatHitSettlement.ValidateProfile(level switch
        {
            80 => CombatHitSettlement.Level80,
            90 => CombatHitSettlement.Level90,
            _ => CombatHitSettlement.Level100
        },numeric);
        CombatHitSettlement.ValidateAttributes(attributes,numeric);
        return new(request.Profile,rules.GameVersion,job.JobId,tribe.TribeId,level,duty?.ItemLevel,request.PartyBonusPercent,
            Freeze(basis),Freeze(party),Freeze(food),Freeze(medicine),Freeze(values),weapon,numeric,attributes,request.Food,request.Medicine,provenance);
    }

    private static Dictionary<uint,int> ApplyConsumable(CombatConsumableSelection? selection,string kind,IReadOnlyDictionary<uint,int> basis,Dictionary<uint,int> values)
    {
        var bonuses=new Dictionary<uint,int>(); if(selection==null)return bonuses;
        var rule=CombatAttributeRules.Embedded.Consumables.SingleOrDefault(c=>c.ItemId==selection.ItemId&&c.Kind==kind)
            ?? throw new InvalidOperationException("Consumable lacks a reviewed combat attribute rule.");
        if(selection.HighQuality&&!rule.HighQualityAllowed || rule.Parameters.Select(p=>p.Stat).Distinct().Count()!=rule.Parameters.Length)
            throw new InvalidOperationException("Invalid consumable quality or repeated parameter.");
        foreach(var p in rule.Parameters)
        {
            var value=selection.HighQuality?p.ValueHQ:p.Value; var cap=selection.HighQuality?p.MaxHQ:p.Max;
            if(!Stats.Contains(p.Stat)||value<0||cap<0)throw new InvalidOperationException("Unsupported consumable parameter.");
            bonuses[p.Stat]=p.Relative?Math.Min(cap,checked(basis[p.Stat]*value)/100):value;
            values[p.Stat]=checked(values[p.Stat]+bonuses[p.Stat]);
        }
        return bonuses;
    }
}
