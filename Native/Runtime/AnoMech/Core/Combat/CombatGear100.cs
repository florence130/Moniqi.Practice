using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

// Report and fight identify the measurement. They never select a job or a rotation.
internal static class CombatGear100
{
    internal const string Version = "combat-100-il735-v1";
    internal sealed record Stats(uint Job, string Report, int Fight, int Strength, int Dexterity, int Intelligence,
        int Mind, uint MedicineItem, bool FoodActiveAtCapture, bool? MedicineActiveAtCapture, int Piety, int CriticalHit, int DirectHit, int Determination, int Tenacity, int SkillSpeed, int SpellSpeed, uint Hp);

    private static readonly Dictionary<uint, Stats> Jobs = Load();

    private static Dictionary<uint, Stats> Load()
    {
        using var stream = typeof(CombatGear100).Assembly.GetManifestResourceStream("Moniqi.Combat.Equipment100.v1.json")
            ?? throw new InvalidDataException("Missing level 100 equipment.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.GetProperty("version").GetString() != Version || root.GetProperty("level").GetInt32() != 100 ||
            root.GetProperty("itemLevel").GetInt32() != 735 || root.GetProperty("weaponDamage").GetInt32() != 146)
            throw new InvalidDataException("Unsupported level 100 equipment or weapon cap.");
        var jobs = root.GetProperty("jobs").Deserialize<Dictionary<uint, Stats>>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (jobs is not { Count: 21 } || jobs.Any(pair => pair.Key != pair.Value.Job || pair.Value.Hp == 0 ||
            !pair.Value.FoodActiveAtCapture || pair.Value.MedicineActiveAtCapture != false) ||
            CombatJobCatalog.Jobs.Any(job => !jobs.ContainsKey(job.JobId)))
            throw new InvalidDataException("Incomplete level 100 equipment.");
        return jobs;
    }

    internal static Stats? Find(uint job, int level = 100) => level == 100 ? Jobs.GetValueOrDefault(job) : null;
    internal static Stats For(uint job) => Find(job) ?? throw new InvalidDataException($"No i735 equipment for job {job}.");
    internal static bool TryStats(uint job, out Stats stats) => Jobs.TryGetValue(job, out stats!);

    internal static readonly CombatPetOwnerStats DarkKnightShadowOwner = new(32, 461, 4902, 245);
    internal static readonly CombatPetOwnerStats SummonerOwner = new(27, 506, 4939, 246);
    internal static readonly CombatPetOwnerStats MachinistQueenOwner = new(31, 506, 4945, 247);

    internal static CombatAutoAttackProfile Weapon(Stats stats)
    {
        // ItemLevel 735, item rows 43101–43118. Attack type and reach follow the job's auto action.
        var delay = stats.Job switch { 32 or 42 => 2960, 19 => 2240, 22 => 2800, 24 or 35 => 3440, 28 or 38 => 3120,
            23 => 3040, 25 => 3280, 31 or 34 or 41 => 2640, 20 or 30 => 2560, 33 or 39 => 3200,
            21 => 3360, 27 => 3120, 37 or 40 => 2800, _ => throw new InvalidDataException("Missing i735 weapon.") };
        var job = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == stats.Job);
        var dexterity = stats.Job is 23 or 30 or 31 or 38 or 41;
        var action = CombatAutoAttackProfiles.Find(stats.Job) ?? throw new InvalidDataException("Missing auto action.");
        return new(dexterity ? stats.Dexterity : stats.Strength, job.MainModifiers[dexterity ? 2u : 1u], 146,
            delay, action.Range, action.AttackType, action.ActionId);
    }

    internal static CombatNumericProfile Numeric(Stats stats)
    {
        var job = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == stats.Job);
        int main = job.PrimaryStat switch { 1 => stats.Strength, 2 => stats.Dexterity, 4 => stats.Intelligence,
            5 => stats.Mind, _ => throw new InvalidDataException("Unexpected i735 job primary stat.") };
        return new("2026.10.06.0000.0000", $"{Version}; {stats.Report}/{stats.Fight}; ItemLevel[735]", 100, 440, 420, 2780,
            main, 146, job.MainModifiers[job.PrimaryStat], job.Tank ? 190 : 237, stats.Determination,
            stats.Tenacity, job.Tank, job.PrimaryStat is 4 or 5 ? 1.3m : stats.Job is 23 or 31 or 38 ? 1.2m : 1m);
    }
}
