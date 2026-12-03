using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed class FruPartyProfile
{
    internal const string Version = "fru-100-il735-v1";
    internal static readonly FruPartyProfile Instance = new();
    internal sealed record Input(int TimeMs, PartyRole Seat, uint Action, int Target, int CastMs, uint MedicineItem = 0);
    internal sealed record Stats(uint Job, string Report, int Fight, int Strength, int Dexterity, int Intelligence,
        int Mind, uint MedicineItem, bool FoodActiveAtCapture, bool? MedicineActiveAtCapture, int Piety, int CriticalHit, int DirectHit, int Determination, int Tenacity, int SkillSpeed, int SpellSpeed, uint Hp);
    private readonly Dictionary<uint, Stats> jobs;
    private readonly Dictionary<EdenPhase, Input[]> commands;

    internal const int OracleTransitionMs = 27_600;
    internal const int OraclePracticeLeadMs = 6_000;
    internal const int OraclePreparationMs = OracleTransitionMs + OraclePracticeLeadMs;
    internal IReadOnlyList<Input> OraclePreparation { get; }

    private static Stream Open(string key) => typeof(FruPartyProfile).Assembly.GetManifestResourceStream(key)
        ?? throw new InvalidDataException("Missing Eden party data: " + key);

    private FruPartyProfile()
    {
        using var statFile = Open("Moniqi.Fru.Party100.v1.json");
        using var document = JsonDocument.Parse(statFile);
        var root = document.RootElement;
        if (root.GetProperty("version").GetString() != Version || root.GetProperty("level").GetInt32() != 100 ||
            root.GetProperty("itemLevel").GetInt32() != 735 || root.GetProperty("weaponDamage").GetInt32() != 146)
            throw new InvalidDataException("Unsupported Eden party version or weapon cap.");
        jobs = root.GetProperty("jobs").Deserialize<Dictionary<uint, Stats>>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        using var inputFile = Open("Moniqi.Fru.Inputs100.v1.gz");
        using var decompressed = new GZipStream(inputFile, CompressionMode.Decompress);
        var rows = JsonSerializer.Deserialize<int[][]>(decompressed)!;
        if (jobs.Count != 8 || jobs.Any(pair => pair.Key != pair.Value.Job || pair.Value.Hp == 0 ||
            !pair.Value.FoodActiveAtCapture || pair.Value.MedicineActiveAtCapture != false) ||
            rows.Any(r => r.Length != 6 || r[0] is < 0 or > 5 || r[1] < 0 || r[2] is < 0 or > 7 || r[3] <= 0 || r[4] < -8 || r[5] < 0))
            throw new InvalidDataException("Invalid Eden party evidence.");
        if (root.GetProperty("consumables").GetString() != "fru-100-fed-hq-medicine-v1")
            throw new InvalidDataException("Unsupported Eden consumable profile.");
        var medicines = root.GetProperty("medicineInputs").Deserialize<int[][]>()!;
        var schedule = medicines.Select(r =>
        {
            if (r.Length != 4 || r[0] is < 0 or > 5 || r[1] < 0 || r[2] is < 0 or > 7 ||
                !jobs.Values.Any(job => FruRecordedParty.Matches((PartyRole)r[2], (byte)job.Job) && job.MedicineItem == r[3]))
                throw new InvalidDataException("Invalid recorded Eden dose.");
            return (Phase: (EdenPhase)r[0], Dose: new Input(r[1], (PartyRole)r[2], 0, 0, 0, (uint)r[3]));
        }).ToLookup(r => r.Phase, r => r.Dose);
        commands = rows.GroupBy(r => (EdenPhase)r[0]).ToDictionary(g => g.Key, g => g
            .Select(r => new Input(r[1], (PartyRole)r[2], (uint)r[3], r[4], r[5])).Concat(schedule[g.Key]).OrderBy(r => r.TimeMs).ToArray());
        // Retail's last Accession at +111.209 precedes its status loss at +111.742.
        // Our 20 s job window expires before that GCD. Swap the last Bio refresh
        // and heal; both still require an available skill, with a real target and cost.
        var opening = commands[EdenPhase.Fatebreaker];
        int bio = Array.FindIndex(opening, r => r is { Seat: PartyRole.ShieldHealer, Action: 16540, TimeMs: 108718 });
        int accession = Array.FindIndex(opening, r => r is { Seat: PartyRole.ShieldHealer, Action: 37016, TimeMs: 111209 });
        if (bio >= 0 && accession > bio)
        {
            var refresh = opening[bio];
            opening[bio] = opening[accession] with { TimeMs = refresh.TimeMs };
            opening[accession] = refresh with { TimeMs = opening[accession].TimeMs };
        }
        // Primary fight 6: Absolute Zero released at 4471115 ms, Oracle entered at 4562800 ms.
        // Replay only non-hostile inputs from the intermission, on a fresh job model with normal costs.
        const int preparationStart = 91_685 - OraclePreparationMs;
        OraclePreparation = commands[EdenPhase.Ice]
            .Where(r => r.TimeMs >= preparationStart && r.TimeMs < 91_685 && r.Target <= 0)
            .Select(r => r with { TimeMs = r.TimeMs - preparationStart }).ToArray();
    }

    internal bool TryStats(uint job, out Stats stats) => jobs.TryGetValue(job, out stats!);
    internal IReadOnlyList<Input> Inputs(EdenPhase phase) => commands.GetValueOrDefault(phase) ?? [];
    internal static CombatAutoAttackProfile Weapon(Stats stats)
    {
        // ItemLevel 735, item rows 43101–43118. Attack type and reach follow the job's auto action.
        var delay = stats.Job switch { 32 => 2960, 19 => 2240, 24 or 35 => 3440, 28 or 38 => 3120,
            30 => 2560, 39 => 3200, _ => throw new InvalidDataException("Missing Eden weapon.") };
        var job = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == stats.Job);
        var dexterity = stats.Job is 30 or 38;
        var action = CombatAutoAttackProfiles.Find(stats.Job) ?? throw new InvalidDataException("Missing auto action.");
        return new(dexterity ? stats.Dexterity : stats.Strength, job.MainModifiers[dexterity ? 2u : 1u], 146,
            delay, action.Range, action.AttackType, action.ActionId);
    }

    internal static CombatNumericProfile Numeric(Stats stats)
    {
        var job = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == stats.Job);
        int main = job.PrimaryStat switch { 1 => stats.Strength, 2 => stats.Dexterity, 4 => stats.Intelligence,
            5 => stats.Mind, _ => throw new InvalidDataException("Unexpected Eden job primary stat.") };
        return new("2026.10.06.0000.0000", $"{Version}; {stats.Report}/{stats.Fight}; ItemLevel[735]", 100, 440, 420, 2780,
            main, 146, job.MainModifiers[job.PrimaryStat], job.Tank ? 190 : 237, stats.Determination,
            stats.Tenacity, job.Tank, job.PrimaryStat is 4 or 5 ? 1.3m : stats.Job == 38 ? 1.2m : 1m);
    }
}
