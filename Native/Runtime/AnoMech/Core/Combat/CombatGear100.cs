using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

// Select equipment at the encounter boundary. Action policy and numerical formulas are shared.
internal static class CombatGear100
{
    internal const string Version = "combat-100-il735-v1";
    internal const string RaidVersion = "combat-100-raid790-weapon795-v1";
    internal sealed record RaidLoadout(string Source, int Index, uint Food, uint Weapon, int DelayMs, int OwnerBase, int BeforeParty);
    internal sealed record Stats(uint Job, string? Report, int Fight, int Strength, int Dexterity, int Intelligence,
        int Mind, uint MedicineItem, bool FoodActiveAtCapture, bool? MedicineActiveAtCapture, int Piety, int CriticalHit,
        int DirectHit, int Determination, int Tenacity, int SkillSpeed, int SpellSpeed, uint Hp)
    {
        public RaidLoadout? RaidSet { get; init; }
        internal int WeaponDamage => RaidSet == null ? 146 : 158;
        internal CombatHitAttributes Hits => new(CriticalHit, DirectHit, Determination, SkillSpeed, SpellSpeed);
    }

    private static readonly Dictionary<uint, Stats> Jobs = Load("Moniqi.Combat.Equipment100.v1.json", false);
    private static class Raid
    {
        internal static readonly Dictionary<uint, Stats> Jobs = Load("Moniqi.Combat.Equipment100.Raid790.v1.json", true);
    }

    private static Dictionary<uint, Stats> Load(string resource, bool raid)
    {
        using var stream = typeof(CombatGear100).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"Missing level 100 equipment {resource}.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.GetProperty("version").GetString() != (raid ? RaidVersion : Version) || root.GetProperty("level").GetInt32() != 100 ||
            root.GetProperty("itemLevel").GetInt32() != (raid ? 790 : 735) || root.GetProperty("weaponDamage").GetInt32() != (raid ? 158 : 146) ||
            raid && (root.GetProperty("weaponLevel").GetInt32() != 795 || root.GetProperty("partyBonus").GetInt32() != 5))
            throw new InvalidDataException("Unsupported level 100 equipment or weapon cap.");
        var jobs = root.GetProperty("jobs").Deserialize<Dictionary<uint, Stats>>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (jobs is not { Count: 21 } || jobs.Any(pair => pair.Key != pair.Value.Job || pair.Value.Hp == 0 ||
            !pair.Value.FoodActiveAtCapture || pair.Value.MedicineActiveAtCapture != false || raid != (pair.Value.RaidSet != null)) ||
            CombatJobCatalog.Jobs.Any(job => !jobs.ContainsKey(job.JobId)))
            throw new InvalidDataException("Incomplete level 100 equipment.");
        foreach (var stats in jobs.Values)
        {
            if (stats.RaidSet is not { } set) continue;
            if (set.Weapon is < 49658 or > 49678 || set.DelayMs <= 0 || set.Food == 0 || set.OwnerBase <= 0 ||
                set.BeforeParty <= set.OwnerBase || set.BeforeParty * 105 / 100 != Numeric(stats).MainStat)
                throw new InvalidDataException($"Invalid level 100 raid set for job {stats.Job}.");
        }
        return jobs;
    }

    private static Dictionary<uint, Stats> Roster(CombatJobSync contract) => contract switch
    {
        CombatJobSync.Level100Item735V1 => Jobs,
        CombatJobSync.Level100Raid790V1 => Raid.Jobs,
        _ => throw new InvalidDataException("A level 100 equipment contract is required.")
    };

    internal static Stats? Find(uint job, int level = 100, CombatJobSync contract = CombatJobSync.Level100Item735V1) =>
        level == 100 ? Roster(contract).GetValueOrDefault(job) : null;
    internal static Stats For(uint job, CombatJobSync contract = CombatJobSync.Level100Item735V1) =>
        Find(job, 100, contract) ?? throw new InvalidDataException($"No {contract} equipment for job {job}.");
    internal static bool TryStats(uint job, out Stats stats, CombatJobSync contract = CombatJobSync.Level100Item735V1) =>
        Roster(contract).TryGetValue(job, out stats!);

    internal static readonly CombatPetOwnerStats DarkKnightShadowOwner = new(32, 461, 4902, 245);
    internal static readonly CombatPetOwnerStats SummonerOwner = new(27, 506, 4939, 246);
    internal static readonly CombatPetOwnerStats MachinistQueenOwner = new(31, 506, 4945, 247);

    internal static CombatPetOwnerStats? PetOwner(Stats stats)
    {
        if (stats.Job is not (27 or 31 or 32)) return null;
        if (stats.RaidSet is { } set)
            return new(stats.Job, set.OwnerBase, set.BeforeParty, set.BeforeParty * 5 / 100);
        return stats.Job switch { 27 => SummonerOwner, 31 => MachinistQueenOwner, _ => DarkKnightShadowOwner };
    }

    internal static CombatAutoAttackProfile Weapon(Stats stats)
    {
        // ItemLevel 735, item rows 43101–43118. Attack type and reach follow the job's auto action.
        var delay = stats.RaidSet?.DelayMs ?? stats.Job switch { 32 or 42 => 2960, 19 => 2240, 22 => 2800, 24 or 35 => 3440, 28 or 38 => 3120,
            23 => 3040, 25 => 3280, 31 or 34 or 41 => 2640, 20 or 30 => 2560, 33 or 39 => 3200,
            21 => 3360, 27 => 3120, 37 or 40 => 2800, _ => throw new InvalidDataException("Missing i735 weapon.") };
        var job = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == stats.Job);
        var dexterity = stats.Job is 23 or 30 or 31 or 38 or 41;
        var action = CombatAutoAttackProfiles.Find(stats.Job) ?? throw new InvalidDataException("Missing auto action.");
        return new(dexterity ? stats.Dexterity : stats.Strength, job.MainModifiers[dexterity ? 2u : 1u], stats.WeaponDamage,
            delay, action.Range, action.AttackType, action.ActionId);
    }

    internal static CombatNumericProfile Numeric(Stats stats)
    {
        var job = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == stats.Job);
        int main = job.PrimaryStat switch { 1 => stats.Strength, 2 => stats.Dexterity, 4 => stats.Intelligence,
            5 => stats.Mind, _ => throw new InvalidDataException("Unexpected level 100 job primary stat.") };
        var source = stats.RaidSet is { } set
            ? $"{RaidVersion}; {set.Source}/{set.Index}; Weapon[{set.Weapon}]"
            : $"{Version}; {stats.Report}/{stats.Fight}; ItemLevel[735]";
        return new("2026.10.06.0000.0000", source, 100, 440, 420, 2780,
            main, stats.WeaponDamage, job.MainModifiers[job.PrimaryStat], job.Tank ? 190 : 237, stats.Determination,
            stats.Tenacity, job.Tank, job.PrimaryStat is 4 or 5 ? 1.3m : stats.Job is 23 or 31 or 38 ? 1.2m : 1m);
    }
}
