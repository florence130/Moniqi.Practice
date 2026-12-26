#nullable enable
using System;
using System.Linq;
using System.Collections.Immutable;

namespace AnoMech.Core.Combat;

public sealed class CombatMedicineProfile
{
    // CN ItemAction for the reviewed tinctures and gemdraughts uses normal/item_end.
    internal const ushort PresentationActionId = 846;
    internal const ushort StatusId = 49;
    public CombatAttributeSnapshot? AttributeBaseline { get; }
    public CombatAttributeSnapshot Baseline => AttributeBaseline ?? throw new InvalidOperationException("NPC calibration is numerical, not an equipment capture.");
    public CombatAttributeSnapshot Boosted { get; } = null!;
    public CombatNumericProfile BaselineNumeric { get; }
    public CombatNumericProfile BoostedNumeric { get; }
    private readonly CombatHitAttributes hitAttributes;
    private readonly CombatConsumableSelection selection;
    private readonly int? npcBasePrimary;
    private readonly int npcPartyBonus;
    private readonly CombatPetOwnerStats? recordedOwner;
    private CombatMedicineProfile(CombatAttributeSnapshot baseline,CombatAttributeSnapshot boosted)
    {AttributeBaseline=baseline;Boosted=boosted;BaselineNumeric=baseline.Numeric;BoostedNumeric=boosted.Numeric;
        hitAttributes=baseline.HitAttributes;selection=boosted.Medicine!;}

    private CombatMedicineProfile(NpcCombatPreset preset, CombatConsumableSelection medicine, int basePrimary, int partyBonus)
    {
        BaselineNumeric=preset.Profile;hitAttributes=new(preset.CriticalHit,preset.DirectHit,preset.Profile.Determination,preset.SkillSpeed,preset.SpellSpeed);
        selection=medicine;npcBasePrimary=basePrimary;npcPartyBonus=partyBonus;
        BoostedNumeric=BaselineNumeric with{MainStat=checked(BaselineNumeric.MainStat+Bonus(BaselineNumeric.MainStat,medicine))};
    }

    internal uint? MedicineItem100 { get; }
    internal uint ItemId => selection.ItemId;
    internal ushort StatusParameter
    {
        get
        {
            var row = CombatAttributeRules.Embedded.Consumables.Single(c => c.ItemId == ItemId && c.StatusId == StatusId);
            return checked((ushort)(row.ItemFoodId + (selection.HighQuality ? 10000u : 0u)));
        }
    }

    internal CombatMedicineProfile(CombatNumericProfile profile, CombatHitAttributes attributes, uint job, uint medicineItem100,
        CombatPetOwnerStats? owner = null)
    {
        var primary = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == job).PrimaryStat;
        var rule = CombatAttributeRules.Embedded.Consumables.Single(c => c.ItemId == medicineItem100);
        if (profile.Level != 100 ||
            !(profile.WeaponDamage == 146 && profile.Source.StartsWith(CombatGear100.Version + ";", StringComparison.Ordinal) ||
              profile.WeaponDamage == 158 && profile.Source.StartsWith(CombatGear100.RaidVersion + ";", StringComparison.Ordinal)) ||
            medicineItem100 is not (49234 or 49235 or 49237 or 49238 or 45999) || !rule.HighQualityAllowed ||
            rule.Kind != "medicine" || rule.Parameters.Length != 1 || rule.Parameters[0].Stat != primary)
            throw new InvalidOperationException("The level 100 medicine must match its level-100 owner and primary stat.");
        recordedOwner = owner;
        MedicineItem100 = medicineItem100;
        BaselineNumeric = profile;
        hitAttributes = attributes;
        selection = new(medicineItem100, true);
        if (profile.WeaponDamage == 158)
        {
            var gear = CombatGear100.For(job, CombatJobSync.Level100Raid790V1);
            if (CombatGear100.Numeric(gear) != profile || gear.Hits != attributes || gear.MedicineItem != medicineItem100)
                throw new InvalidOperationException("The raid medicine must use the selected job's unmodified equipment.");
            npcBasePrimary = gear.RaidSet!.BeforeParty;
            npcPartyBonus = 5;
        }
        else npcBasePrimary = profile.MainStat;
        BoostedNumeric = profile with { MainStat = checked(profile.MainStat + Bonus(profile.MainStat, selection)) };
    }

    public static CombatConsumableSelection DsrSelection(uint job)
    {
        var primary=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==job).PrimaryStat;
        var item=CombatAttributeRules.Embedded.Consumables.Single(c=>c.ItemId is >=39727 and <=39731 &&
            c.Kind=="medicine" && c.Parameters.Length==1 && c.Parameters[0].Stat==primary);
        return new(item.ItemId,true);
    }

    private static int Bonus(int main,CombatConsumableSelection medicine)
    {
        var rule=CombatAttributeRules.Embedded.Consumables.Single(c=>c.ItemId==medicine.ItemId).Parameters.Single();
        var value=medicine.HighQuality?rule.ValueHQ:rule.Value;var cap=medicine.HighQuality?rule.MaxHQ:rule.Max;
        return rule.Relative?Math.Min(cap,checked(main*value)/100):value;
    }

    public static CombatMedicineProfile FromSnapshot(CombatAttributeSnapshot baseline)
    {
        CombatJobContracts.ForEquipment(baseline);
        if(baseline.Medicine!=null||baseline.MedicineBonuses.Count!=0)
            throw new InvalidOperationException("Medicine requires an unmedicated synchronized baseline.");
        var medicine=DsrSelection(baseline.JobId);
        var primary=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==baseline.JobId).PrimaryStat;
        var bonus=Bonus(baseline.Numeric.MainStat,medicine);
        var boosted=baseline with{Medicine=medicine,MedicineBonuses=ImmutableDictionary<uint,int>.Empty.Add(primary,bonus),
            Attributes=baseline.Attributes.ToImmutableDictionary().SetItem(primary,checked(baseline.Attributes[primary]+bonus)),
            Numeric=baseline.Numeric with{MainStat=checked(baseline.Numeric.MainStat+bonus)}};
        return new(baseline,boosted);
    }

    public static CombatMedicineProfile FromNpc(NpcCombatPreset preset)
    {
        if(preset.Profile.Level!=90||!NpcCombatPresets.TryGet(preset.JobId,out var plain))
            throw new InvalidOperationException("DSR medicine requires a reviewed90 NPC preset.");
        var party=Enumerable.Range(0,6).Where(b=>plain!.Profile.MainStat*(100+b)/100==preset.Profile.MainStat).ToArray();
        if(party.Length!=1||preset.CriticalHit!=plain!.CriticalHit||preset.DirectHit!=plain.DirectHit||
            preset.Profile!=(plain.Profile with{MainStat=preset.Profile.MainStat,Source=preset.Profile.Source}))
            throw new InvalidOperationException("Medicine must retain the calibrated baseline and its single party bonus.");
        return new(preset,DsrSelection(preset.JobId),plain.Profile.MainStat,party[0]);
    }

    public CombatNumericProfile BaselineWithPrimaryPenalty(int percent)
    {
        if(AttributeBaseline!=null)return CombatAttributeProfile.WithPrimaryPenalty(AttributeBaseline,percent);
        if(percent is not(100 or 75 or 50))throw new InvalidOperationException("Unknown primary penalty.");
        if (recordedOwner != null)
            return BaselineNumeric with { MainStat = recordedOwner.PrimaryAt(percent)
                ?? throw new InvalidOperationException("Recorded owner has no matching party bonus.") };
        return BaselineNumeric with{MainStat=checked(npcBasePrimary!.Value*percent/100*(100+npcPartyBonus)/100)};
    }

    public static CombatMedicineProfile Create(CombatAttributeRequest baseline,CombatConsumableSelection medicine)
    {
        if(baseline.Medicine!=null)throw new InvalidOperationException("Medicine requires a baseline without an existing medicine bonus.");
        var plain=CombatAttributeProfile.Compose(baseline);
        var boosted=CombatAttributeProfile.Compose(baseline with{Medicine=medicine});
        var primary=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==baseline.JobId).PrimaryStat;
        if(boosted.MedicineBonuses.Count!=1||!boosted.MedicineBonuses.ContainsKey(primary)||boosted.HitAttributes!=plain.HitAttributes)
            throw new InvalidOperationException("Source tincture requires a reviewed primary-attribute medicine for this job.");
        return new(plain,boosted);
    }

    public void Validate(CombatNumericProfile profile,CombatHitAttributes attributes,int primaryPercent=100)
    {
        if(profile!=(BaselineWithPrimaryPenalty(primaryPercent) with{Source=profile.Source})||attributes!=hitAttributes)
            throw new InvalidOperationException("Medicine does not belong to this numerical baseline.");
    }

    public CombatNumericProfile BoostedWithPrimaryPenalty(int percent)
    {
        if(percent==100)return BoostedNumeric;
        var baseline=BaselineWithPrimaryPenalty(percent);
        return baseline with{MainStat=checked(baseline.MainStat+Bonus(baseline.MainStat,selection))};
    }
}
