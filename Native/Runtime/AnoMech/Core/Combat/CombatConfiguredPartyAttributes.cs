#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatConfiguredPartyAttributes
{
    public const string Contract = "cn-2026.10.06-configured-party-dsr90-v1";
    public const string NpcContract90 = "cn-2026.10.06-configured-party-dsr90-npc-v1";

    public static NpcCombatPreset ComposeNpc(NpcCombatPreset baseline, IReadOnlyList<uint> jobs)
    {
        if (!NpcCombatPresets.TryGet(baseline.JobId, out var canonical) || baseline != canonical ||
            baseline.Profile.Level != 90 || baseline.Profile.GameVersion != CombatAttributeRules.Embedded.GameVersion ||
            !jobs.Contains(baseline.JobId))
            throw new InvalidOperationException("NPC party attributes require the original unmodified90/i605 preset and its actual configured job roster.");
        var bonus = Bonus(jobs);
        var main = checked(baseline.Profile.MainStat + baseline.Profile.MainStat * bonus / 100);
        var vitality = checked(baseline.Vitality + baseline.Vitality * bonus / 100);
        var source = $"{NpcContract90}; jobs[{string.Join(",", jobs)}]; party{bonus}; {baseline.EquipmentSource}";
        return baseline with
        {
            Profile = baseline.Profile with { MainStat = main, Source = source },
            EquipmentSource = source,
            Vitality = vitality,
            MaxHealth = Level90DerivedStats.MaxHealth(vitality, baseline.HitPointsJobModifier, baseline.Profile.TenacityApplies),
        };
    }

    public static uint FedPartyMaxHealth(NpcCombatPreset baseline, NpcCombatPreset composed)
    {
        var foodVitality = Math.Min(260, baseline.Vitality * 10 / 100);
        return Level90DerivedStats.MaxHealth(checked(composed.Vitality + foodVitality),
            composed.HitPointsJobModifier, composed.Profile.TenacityApplies);
    }

    internal static CombatAttributeSnapshot PresetPetOwner(CombatAttributeSnapshot equipment, NpcCombatPreset preset)
    {
        if (equipment.JobId is not (27 or 31 or 32) || preset.JobId != equipment.JobId || equipment.Profile != CombatAttributeProfile.Dsr90 ||
            equipment.Level != 90 || equipment.ItemLevel != 605 || equipment.Food != null || equipment.Medicine != null ||
            (equipment.Numeric with { Source = preset.Profile.Source }) != preset.Profile)
            throw new InvalidOperationException("Pet settlement requires matching level 90 owner equipment.");
        // The configured actor uses calibrated critical and direct hit values for every action.
        // These secondary stats receive no party bonus. Main stat inheritance stays gear based.
        var hit = equipment.HitAttributes with { CriticalHit = preset.CriticalHit, DirectHit = preset.DirectHit };
        return equipment with
        {
            Source = preset.Profile.Source, Numeric = preset.Profile, HitAttributes = hit,
            Attributes = equipment.Attributes.ToImmutableDictionary().SetItem(27, hit.CriticalHit).SetItem(22, hit.DirectHit),
            BaseAndGear = equipment.BaseAndGear.ToImmutableDictionary().SetItem(27, hit.CriticalHit).SetItem(22, hit.DirectHit),
        };
    }

    public static int Bonus(IReadOnlyList<uint> jobs)
    {
        if (jobs.Count is <1 or >8) throw new InvalidOperationException("A configured local party requires one to eight standard combat jobs.");
        var roles = jobs.Select(id => CombatAttributeRules.Embedded.Jobs.SingleOrDefault(j => j.JobId == id)
            ?? throw new InvalidOperationException("Configured party contains an unsupported combat job."))
            .Select(j => j.Tank ? 1 : j.PrimaryStat == 5 ? 2 : j.PrimaryStat == 4 ? 3 : j.JobId is 23 or 31 or 38 ? 4 : 5).ToArray();
        return jobs.Count == 1 ? 0 : roles.Distinct().Count();
    }

    public static CombatAttributeSnapshot Compose(CombatAttributeSnapshot captured, IReadOnlyList<uint> jobs)
    {
        if (captured.Profile != CombatAttributeProfile.Dsr90 || captured.Level != 90 || captured.ItemLevel != 605 ||
            captured.GameVersion != CombatAttributeRules.Embedded.GameVersion || captured.Food != null || captured.Medicine != null ||
            captured.FoodBonuses.Count != 0 || captured.MedicineBonuses.Count != 0 || !jobs.Contains(captured.JobId))
            throw new InvalidOperationException("Configured party attributes require an unmedicated, unfed actual90/i605 capture containing the player job.");
        var bonus = Bonus(jobs);
        var job = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == captured.JobId);
        var primary = job.PrimaryStat;
        var auto = primary is 4 or 5 ? 1u : primary;
        var party = new[] { primary, auto, 3u }.Distinct()
            .ToImmutableDictionary(stat => stat, stat => checked(captured.BaseAndGear[stat] * bonus) / 100);
        var attributes = captured.BaseAndGear.ToImmutableDictionary(p => p.Key, p => checked(p.Value + party.GetValueOrDefault(p.Key)));
        var source = $"{Contract}; jobs[{string.Join(",", jobs)}]; captured party{captured.PartyBonusPercent} replaced by party{bonus}; {captured.Source}";
        return captured with { PartyBonusPercent = bonus, PartyBonuses = party, Attributes = attributes,
            Numeric = captured.Numeric with { MainStat = attributes[primary], Source = source }, Source = source };
    }
}
