#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatBunshinAction(string Key, uint ParentAction, uint PetAction, int Potency, double ApplicationDelaySeconds)
{
    public bool Area => ParentAction is 2254 or 16488;
}

public static class CombatBunshinSettlement
{
    public const string Level80 = "cn-2026.10.06-bunshin80-v1";
    public const string Level90 = "cn-2026.10.06-bunshin90-v1";
    public const string Level100 = "cn-2026.10.06-bunshin100-v1";
    public const string Revision = "cn-bunshin-damage-reference-v1";
    private sealed record Rules(string GameVersion, Dictionary<string, string> Profiles, double CalculationDelaySeconds,
        int NinkiOnConfirmedHit, CombatBunshinAction[] Actions);
    private static readonly Rules rules = Load();
    internal static IReadOnlyDictionary<uint, CombatBunshinAction> Shadows { get; } =
        rules.Actions.ToDictionary(action => action.PetAction);
    public static double CalculationDelaySeconds => rules.CalculationDelaySeconds;
    public static CombatBunshinAction? Action(string key) => rules.Actions.SingleOrDefault(a => a.Key == key);

    private static Rules Load()
    {
        using var stream = typeof(CombatBunshinSettlement).Assembly.GetManifestResourceStream("Moniqi.Combat.Bunshin.json")!;
        var value = JsonSerializer.Deserialize<Rules>(stream)!;
        var actions = value.Actions;
        if (value.GameVersion != "2026.10.06.0000.0000" || value.Profiles["80"] != Level80 ||
            value.Profiles["90"] != Level90 || value.Profiles["100"] != Level100 ||
            value.CalculationDelaySeconds != .089 || value.NinkiOnConfirmedHit != 5 || actions.Length != 9 ||
            actions.Select(a => a.Key).Distinct().Count() != actions.Length ||
            actions.Select(a => a.PetAction).Distinct().Count() != actions.Length || actions.Count(a => !a.Area) != 7 ||
            actions.Any(a => !ValidAction(a) || !double.IsFinite(a.ApplicationDelaySeconds) || a.ApplicationDelaySeconds <= 0))
            throw new InvalidOperationException("Bunshin rules differ from the reviewed independent contract.");
        return value;
    }

    // The native action catalog contains the owner skills only. Pin each shadow to the
    // matching delivery type before accepting its timing and inheriting owner metadata.
    private static bool ValidAction(CombatBunshinAction action) => (action.Key, action.ParentAction, action.PetAction, action.Potency) is
        ("SPINNING_EDGE", 2240, 17413, 160) or ("GUST_SLASH", 2242, 17414, 160) or
        ("AEOLIAN_EDGE", 2255, 17415, 160) or ("ARMOR_CRUSH", 3563, 17417, 160) or
        ("THROWING_DAGGER", 2247, 17418, 160) or ("FORKED_RAIJU", 25777, 25878, 160) or
        ("FLEETING_RAIJU", 25778, 25879, 160) or ("DEATH_BLOSSOM", 2254, 17419, 80) or
        ("HAKKE_MUJINSATSU", 16488, 17420, 80);

    public static void ValidateProfile(string id, string numericId, CombatNumericProfile p, uint job)
    {
        if (id != (p.Level == 80 ? Level80 : p.Level == 90 ? Level90 : p.Level == 100 ? Level100 : "") || job != 30)
            throw new InvalidOperationException("Bunshin requires a matching independent level/version and NIN owner.");
        CombatHitSettlement.ValidateProfile(numericId, p);
    }

    public static CombatHitResult Damage(string id, CombatNumericProfile p, CombatAttributeSnapshot attributes,
        CombatHitInput input, CombatHitRolls rolls, CombatMedicineProfile? medicine = null, int primaryPercent = 100)
    {
        ValidateProfile(id, input.Profile, p, attributes.JobId);
        if (primaryPercent != 100 || attributes.Medicine != null || input.Attributes != attributes.HitAttributes ||
            p != (attributes.Numeric with { Source = p.Source }) || attributes.FoodBonuses.GetValueOrDefault(2u) != 0)
            throw new InvalidOperationException("Bunshin lost its original unpenalized owner attributes.");
        var race = CombatAttributeRules.Embedded.Tribes.Single(t => t.TribeId == attributes.TribeId).MainBonuses[2];
        return Calculate(p, attributes.BaseAndGear[2], attributes.PartyBonuses.GetValueOrDefault(2u), race, input, rolls, medicine);
    }

    // The full-party i735 capture has 5173 DEX, including 246 from the party. Race is
    // already in the remaining 4927 and cancels between the owner and shadow bases.
    internal static bool RecordedOwner(CombatNumericProfile p, CombatAutoAttackProfile? weapon)
    {
        if (p.WeaponDamage == 158)
        {
            var gear = CombatGear100.For(30, CombatJobSync.Level100Raid790V1);
            return CombatGear100.Numeric(gear) == p && CombatGear100.Weapon(gear) == weapon;
        }
        return p is { Level: 100, WeaponDamage: 146, MainStat: 5173, WeaponJobModifier: 110 } &&
            p.Source == CombatGear100.Version + "; tyAGQ8ZhFgMH9YCK/4; ItemLevel[735]" &&
            weapon is { MainStat: 5173, PhysicalDamage: 146, DelayMilliseconds: 2560 } &&
            weapon.JobModifier == p.WeaponJobModifier;
    }

    internal static CombatHitResult RecordedDamage(string id, CombatNumericProfile p, CombatAutoAttackProfile? weapon,
        CombatHitInput input, CombatHitRolls rolls, CombatMedicineProfile? medicine, int primaryPercent)
    {
        ValidateProfile(id, input.Profile, p, 30);
        if (p.WeaponDamage == 158)
        {
            var gear = CombatGear100.For(30, CombatJobSync.Level100Raid790V1);
            var set = gear.RaidSet!;
            var owner = new CombatPetOwnerStats(30, set.OwnerBase, set.BeforeParty, set.BeforeParty * 5 / 100);
            var baseline = CombatGear100.Numeric(gear);
            if (weapon != CombatGear100.Weapon(gear) || input.Attributes != gear.Hits ||
                !CombatPetSettlement.OwnerMatches(p, owner, primaryPercent) ||
                p != (baseline with { MainStat = p.MainStat, Source = p.Source }))
                throw new InvalidOperationException("Bunshin lost the selected raid equipment.");
            var race = set.OwnerBase - p.BaseMain * p.WeaponJobModifier / 100;
            return Calculate(p, set.BeforeParty, owner.PartyBonus, race, input, rolls, medicine, primaryPercent);
        }
        if (primaryPercent != 100 || !RecordedOwner(p, weapon) || input.Attributes != new CombatHitAttributes(3114, 2010, 2380, 420, 420))
            throw new InvalidOperationException("Bunshin requires the recorded Ninja owner and weapon.");
        return Calculate(p, 4927, 246, 0, input, rolls, medicine);
    }

    private static CombatHitResult Calculate(CombatNumericProfile p, int baseAndGear, int party, int race,
        CombatHitInput input, CombatHitRolls rolls, CombatMedicineProfile? medicine, int primaryPercent = 100)
    {
        CombatHitSettlement.ValidateAttributes(input.Attributes, p);
        var potency = rules.Actions.SingleOrDefault(a => a.PetAction == input.Pet?.ActionId)?.Potency;
        if (primaryPercent == 100 && baseAndGear + party != p.MainStat || party < 0 || potency == null || input.Component != "pet" ||
            input.Pet?.Kind != "bunshin" || !input.PetModifier || input.AutoAttack != null || input.Periodic != null ||
            input.AdditivePotency != 0 || input.BasePotency != potency || input.EffectivePotency != potency ||
            input.Falloff != 1 || input.IndependentHitsRequired || input.Factors.Any(f => f.Source is "PET" or "BUNSHIN" or "KAZEMATOI") ||
            input.ForceCritical || input.ForceDirect || !input.CanCritical || !input.CanDirect)
            throw new InvalidOperationException("Unsupported Bunshin component or attribute inheritance.");
        medicine?.Validate(p, input.Attributes, primaryPercent);
        var bonus = 0;
        if (input.TinctureRequiresAttributeProfile)
        {
            if (medicine == null) throw new InvalidOperationException("Bunshin tincture requires its original attribute frame.");
            bonus = medicine.BoostedWithPrimaryPenalty(primaryPercent).MainStat - p.MainStat;
        }
        var job = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == 30);
        var ownerBase = p.BaseMain * job.MainModifiers[2] / 100 + race;
        var petBase = p.BaseMain + race;
        var gear = baseAndGear - ownerBase;
        var scaling = new CombatPetScaling(checked((petBase + gear) * primaryPercent / 100 + bonus), bonus, p.MainStat, ownerBase, petBase, gear, party);
        return CombatHitSettlement.Calculate(p, DirectFormula.PhysicalDamage, input, rolls, null, primaryPercent, 1, false, pet: scaling);
    }
}
