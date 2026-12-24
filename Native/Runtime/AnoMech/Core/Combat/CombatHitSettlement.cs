#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatHitAttributes(int CriticalHit, int DirectHit, int Determination, int SkillSpeed, int SpellSpeed);
public sealed record CombatHitFactor(string Source, decimal Factor);
public sealed record CombatPeriodicInput(decimal BasePotency, string SpeedStat);
public sealed record CombatAutoInput(decimal BasePotency, int WeaponDelayMilliseconds);
public sealed record CombatPetInput(string Kind, uint ActionId);
public sealed record CombatHitInput(string Profile, int Target, string Component, decimal BasePotency, decimal AdditivePotency,
    decimal EffectivePotency, IReadOnlyList<CombatHitFactor> Factors, decimal Falloff, decimal CriticalRateBonus,
    decimal DirectRateBonus, bool ForceCritical, bool ForceDirect, bool CanCritical, bool CanDirect,
    bool PetModifier, bool IndependentHitsRequired, bool TinctureRequiresAttributeProfile,
    double SourceTime, double SnapshotTime, double ApplicationTime, CombatHitAttributes Attributes, int? AttributeRevision = null,
    CombatPeriodicInput? Periodic = null, CombatAutoInput? AutoAttack = null, CombatPetInput? Pet = null, CombatEncounterTargetSnapshot? EncounterTargetSnapshot = null)
{
    public static CombatHitInput Read(JsonElement value)
    {
        var time = value.GetProperty("timing"); var stats = value.GetProperty("attributes");
        return new(value.GetProperty("profile").GetString()!, value.GetProperty("target").GetInt32(),
            value.GetProperty("component").GetString()!, value.GetProperty("basePotency").GetDecimal(),
            value.GetProperty("additivePotency").GetDecimal(), value.GetProperty("effectivePotency").GetDecimal(),
            value.GetProperty("factors").EnumerateArray().Select(f => new CombatHitFactor(f.GetProperty("source").GetString()!, f.GetProperty("factor").GetDecimal())).ToArray(),
            value.GetProperty("falloff").GetDecimal(), value.GetProperty("criticalRateBonus").GetDecimal(), value.GetProperty("directRateBonus").GetDecimal(),
            value.GetProperty("forceCritical").GetBoolean(), value.GetProperty("forceDirect").GetBoolean(),
            value.GetProperty("canCritical").GetBoolean(), value.GetProperty("canDirect").GetBoolean(), value.GetProperty("petModifier").GetBoolean(),
            value.GetProperty("independentHitsRequired").GetBoolean(), value.GetProperty("tinctureRequiresAttributeProfile").GetBoolean(),
            time.GetProperty("sourceTime").GetDouble(), time.GetProperty("snapshotTime").GetDouble(), time.GetProperty("applicationTime").GetDouble(),
            new(stats.GetProperty("criticalHit").GetInt32(), stats.GetProperty("directHit").GetInt32(), stats.GetProperty("determination").GetInt32(),
                stats.GetProperty("skillSpeed").GetInt32(), stats.GetProperty("spellSpeed").GetInt32()),
            value.TryGetProperty("attributeRevision",out var revision)?revision.GetInt32():null,
            value.TryGetProperty("periodic",out var periodic)?new(periodic.GetProperty("basePotency").GetDecimal(),periodic.GetProperty("speedStat").GetString()!):null,
            value.TryGetProperty("autoAttack",out var auto)?new(auto.GetProperty("basePotency").GetDecimal(),auto.GetProperty("weaponDelayMilliseconds").GetInt32()):null,
            value.TryGetProperty("pet",out var pet)?new(pet.GetProperty("kind").GetString()!,pet.GetProperty("actionId").GetUInt32()):null,
            value.TryGetProperty("encounterTargetSnapshot",out var encounter)?new(encounter.GetProperty("profile").GetString()!,encounter.GetProperty("revision").GetInt64()):null);
    }
}

public sealed record CombatHitRolls(decimal Critical, decimal Direct, decimal Variance)
{
    public static CombatHitRolls Draw(Func<double> next) => new((decimal)next(), (decimal)next(), .95m + .1m * (decimal)next());
}
public sealed record CombatHitResult(uint Amount, bool Critical, bool Direct, IReadOnlyDictionary<string, decimal> Steps)
{
    public byte EffectFlags => (byte)((Critical ? 0x20 : 0) | (Direct ? 0x40 : 0));
}
public sealed record CombatHitSettlementContext(string ProfileId, CombatHitAttributes Attributes, Func<CombatHitRolls> Roll,
    CombatMedicineProfile? Medicine = null, CombatAttributeTimeline? Timeline = null,
    string? HealingProfileId = null, Func<CombatHealingRolls>? HealingRoll = null, string? PeriodicProfileId = null,
    Func<CombatHitRolls>? PeriodicDamageRoll = null, Func<CombatHealingRolls>? PeriodicHealingRoll = null,
    string? AutoProfileId = null, Func<CombatHitRolls>? AutoRoll = null,
    string? PetProfileId = null, Func<CombatHitRolls>? PetRoll = null,
    string? BarrageProfileId = null, Func<CombatHitRolls>? BarrageRoll = null,
    string? BunshinProfileId = null, Func<CombatHitRolls>? BunshinRoll = null,
    string? SmnAutoApplicationProfileId = null, string? CnPotencyProfileId = null,
    string? DreamProfileId = null, Func<CombatHitRolls>? DreamRoll = null, string? CnConditionalProfileId = null,
    CombatAttributeSnapshot? PresetAutoAttributes = null, CombatAutoAttackProfile? Weapon100 = null, CombatPetOwnerStats? RecordedQueenOwner = null,
    CombatPetOwnerStats? RecordedSummonerOwner = null, CombatPetOwnerStats? RecordedShadowOwner = null)
{
    internal CombatPetOwnerStats? RecordedPetOwner => RecordedQueenOwner ?? RecordedSummonerOwner ?? RecordedShadowOwner;
}

public static class CombatHitSettlement
{
    public const string Level80 = "cn-2026.10.06-numeric80-v1";
    public const string Level90 = "cn-2026.10.06-numeric90-v1";
    public const string Level100 = "cn-2026.10.06-numeric100-v1";
    public const string Revision = "cn-direct-hit-reference-v1";

    public static void ValidateProfile(string id, CombatNumericProfile p)
    {
        var expected = id switch
        {
            Level80 => (80, 340, 380, 1300, 115, 165),
            Level90 => (90, 390, 400, 1900, 156, 195),
            Level100 => (100, 440, 420, 2780, 190, 237),
            _ => throw new InvalidOperationException("Unknown numerical profile.")
        };
        if (p.GameVersion != "2026.10.06.0000.0000" || p.Level != expected.Item1 || p.BaseMain != expected.Item2 ||
            p.BaseSub != expected.Item3 || p.LevelDiv != expected.Item4 || p.AttackPowerCoefficient != (p.TenacityApplies ? expected.Item5 : expected.Item6))
            throw new InvalidOperationException("The numerical profile does not match its independent level/version contract.");
        var baseline = DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage, 100, p));
        if (!baseline.Supported) throw new InvalidOperationException(baseline.Reason);
    }

    public static void ValidateAttributes(CombatHitAttributes attributes, CombatNumericProfile p)
    {
        if (attributes.Determination != p.Determination || new[] { attributes.CriticalHit, attributes.DirectHit, attributes.SkillSpeed, attributes.SpellSpeed }.Any(s => s < p.BaseSub || s > 100000))
            throw new InvalidOperationException("Numerical attributes do not match the synchronized source profile.");
    }

    public static CombatHitResult Direct(CombatNumericProfile p, DirectFormula formula, CombatHitInput input, CombatHitRolls rolls,
        CombatMedicineProfile? medicine = null,int primaryPercent=100)
        => Calculate(p,formula,input,rolls,medicine,primaryPercent,1,false);

    internal static CombatHitResult Calculate(CombatNumericProfile p, DirectFormula formula, CombatHitInput input, CombatHitRolls rolls,
        CombatMedicineProfile? medicine, int primaryPercent, decimal speed, bool periodic,
        CombatAutoAttackProfile? autoAttack=null, int autoMedicineBonus=0, CombatPetScaling? pet=null)
    {
        ValidateProfile(input.Profile, p); ValidateAttributes(input.Attributes, p);
        if (formula is not (DirectFormula.PhysicalDamage or DirectFormula.CasterDamage) || input.Component != (pet!=null?"pet":autoAttack!=null?"auto":periodic ? "periodic" : "direct") || input.PetModifier!=(pet!=null) || (input.Pet!=null)!=(pet!=null) || input.IndependentHitsRequired)
            throw new InvalidOperationException("This contract requires one direct non-pet hit; composite, periodic and weapon-auto formulas are separate.");
        if(primaryPercent is not (100 or 75 or 50))throw new InvalidOperationException("Unknown primary-attribute penalty.");
        medicine?.Validate(p,input.Attributes,primaryPercent);
        var medicineBonus=autoMedicineBonus;
        if (autoAttack!=null)p=p with{MainStat=autoAttack.MainStat,WeaponJobModifier=autoAttack.JobModifier,WeaponDamage=autoAttack.PhysicalDamage,TraitMultiplier=1};
        if(pet!=null)
        {
            p=p with
            {
                MainStat=pet.MainStat,
                WeaponJobModifier=100,
                AttackPowerCoefficient=p.Level switch { 80 => 165, 90 => 195, _ => 237 }
            };
            medicineBonus=pet.MedicineBonus;
        }
        if (input.TinctureRequiresAttributeProfile&&autoAttack==null&&pet==null)
        {
            if(medicine==null)throw new InvalidOperationException("Tincture requires an explicit snapshotted attribute adjustment.");
            var boosted=medicine.BoostedWithPrimaryPenalty(primaryPercent);
            medicineBonus=boosted.MainStat-p.MainStat;
            p=boosted;
        }
        if (input.Target is < 1 or > 16 || input.BasePotency is < 0 or > 100000 || input.EffectivePotency is <= 0 or > 100000 ||
            input.EffectivePotency != input.BasePotency + input.AdditivePotency || input.Falloff is < 0 or > 1 ||
            input.CriticalRateBonus is < 0 or > 1 || input.DirectRateBonus is < 0 or > 1 ||
            input.Factors.Count > 64 || input.Factors.Any(f => string.IsNullOrWhiteSpace(f.Source) || f.Factor is < 0 or > 100) ||
            !double.IsFinite(input.SourceTime) || !double.IsFinite(input.SnapshotTime) || !double.IsFinite(input.ApplicationTime) ||
            input.ApplicationTime + 1e-9 < input.SnapshotTime || input.ApplicationTime + 1e-9 < input.SourceTime ||
            input.ForceCritical && !input.CanCritical || input.ForceDirect && !input.CanDirect ||
            rolls.Critical is < 0 or >= 1 || rolls.Direct is < 0 or >= 1 || rolls.Variance is < .95m or > 1.05m)
            throw new InvalidOperationException("Invalid direct-hit snapshot or random draw.");
        decimal F(decimal n) => decimal.Floor(n);
        var stats = input.Attributes;
        var criticalPart = F(200m * (stats.CriticalHit - p.BaseSub) / p.LevelDiv) / 1000;
        var criticalMultiplier = 1.4m + criticalPart;
        var criticalChance = Math.Clamp(.05m + criticalPart + input.CriticalRateBonus, 0, 1);
        var directChance = Math.Clamp(F(550m * (stats.DirectHit - p.BaseSub) / p.LevelDiv) / 1000 + input.DirectRateBonus, 0, 1);
        var critical = input.CanCritical && (input.ForceCritical || rolls.Critical < criticalChance);
        var direct = input.CanDirect && (input.ForceDirect || rolls.Direct < directChance);
        var weapon = F(p.BaseMain * (decimal)p.WeaponJobModifier / 1000 + p.WeaponDamage) / 100;
        if(autoAttack!=null)weapon=F(weapon*100*autoAttack.DelayMilliseconds/3000m)/100;
        var attack = Math.Max(0, (decimal.Truncate(p.AttackPowerCoefficient * (decimal)(p.MainStat - p.BaseMain) / p.BaseMain) + 100) / 100);
        var determination = (1000 + F(140m * (p.Determination - p.BaseMain) / p.LevelDiv)) / 1000;
        var guaranteedDirectBonus = input.ForceDirect ? F(140m * (stats.DirectHit - p.BaseSub) / p.LevelDiv) / 1000 : 0;
        determination += guaranteedDirectBonus;
        var tenacity = p.TenacityApplies ? (1000 + F(112m * (p.Tenacity - p.BaseSub) / p.LevelDiv)) / 1000 : 1;
        var potency = input.EffectivePotency;
        var amount = formula == DirectFormula.PhysicalDamage
            ? F(F(F(F(potency * attack) * determination) * tenacity) * weapon)
            : F(F(F(potency * weapon) * (F(attack * determination * 100) / 100)) * tenacity);
        amount = Math.Max(1, F(F(amount * speed) * p.TraitMultiplier) + (potency < 100 ? 1 : 0));
        var baseline = amount;
        if (periodic) amount = F(amount * rolls.Variance);
        if (critical) amount = F(amount * criticalMultiplier);
        if (direct) amount = F(amount * 1.25m);
        if (!periodic) amount = F(amount * rolls.Variance);
        var criticalConversion = input.ForceCritical ? F(1000 * (1 + (criticalMultiplier - 1) * input.CriticalRateBonus)) / 1000 : 1;
        var directConversion = input.ForceDirect ? F(1000 * (1 + .25m * input.DirectRateBonus)) / 1000 : 1;
        amount = F(F(amount * criticalConversion) * directConversion);
        foreach (var factor in input.Factors) amount = F(amount * factor.Factor);
        amount = F(amount * input.Falloff);
        if(autoAttack!=null)amount=Math.Max(1,amount);
        if (amount > 0xFFFFFF) throw new InvalidOperationException("Direct-hit amount exceeds native packet capacity.");
        var steps = new Dictionary<string, decimal>
        {
            ["effectivePotency"] = potency, ["attack"] = attack, ["weapon"] = weapon, ["determination"] = determination,
            ["mainStat"] = p.MainStat, ["medicineMainStatBonus"] = medicineBonus, ["primaryAttributePercent"] = primaryPercent,
            ["level"] = p.Level, ["weaponDamage"] = p.WeaponDamage, ["weaponJobModifier"] = p.WeaponJobModifier,
            ["determinationStat"] = p.Determination, ["tenacityStat"] = p.Tenacity,
            ["criticalHit"] = stats.CriticalHit, ["directHit"] = stats.DirectHit, ["skillSpeed"] = stats.SkillSpeed, ["spellSpeed"] = stats.SpellSpeed,
            ["tenacity"] = tenacity, ["trait"] = p.TraitMultiplier, ["baseAmount"] = baseline,
            ["criticalChance"] = criticalChance, ["directChance"] = directChance, ["criticalMultiplier"] = criticalMultiplier,
            ["critical"] = critical ? 1 : 0, ["direct"] = direct ? 1 : 0, ["variance"] = rolls.Variance,
            ["guaranteedDirectDetermination"] = guaranteedDirectBonus, ["criticalRateConversion"] = criticalConversion,
            ["directRateConversion"] = directConversion, ["falloff"] = input.Falloff,
            ["sourceTime"] = (decimal)input.SourceTime, ["snapshotTime"] = (decimal)input.SnapshotTime, ["applicationTime"] = (decimal)input.ApplicationTime
        };
        if(periodic){steps["periodic"]=1;steps["speed"]=speed;steps["speedStat"]=input.Periodic!.SpeedStat=="sks"?1:input.Periodic.SpeedStat=="sps"?2:0;}
        if(autoAttack!=null){steps["autoAttack"]=1;steps["speed"]=speed;steps["speedStat"]=1;steps["weaponDelayMilliseconds"]=autoAttack.DelayMilliseconds;}
        if(pet!=null){steps["pet"]=1;steps["petKind"]=input.Pet!.Kind switch{"automaton-queen"=>1,"living-shadow"=>2,"bunshin"=>3,"summoner"=>4,_=>throw new InvalidOperationException("Unknown pet inheritance.")};steps["ownerMainStat"]=pet.OwnerMainStat;steps["ownerBaseMainStat"]=pet.OwnerBaseMainStat;steps["petBaseMainStat"]=pet.PetBaseMainStat;steps["gearMainStat"]=pet.GearMainStat;steps["partyMainStatExcluded"]=pet.PartyBonus;steps["attackPowerCoefficient"]=p.AttackPowerCoefficient;}
        for (var i = 0; i < input.Factors.Count; i++) steps[$"factor:{i}:{input.Factors[i].Source}"] = input.Factors[i].Factor;
        steps["finalAmount"] = amount;
        return new((uint)amount, critical, direct, steps);
    }
}
