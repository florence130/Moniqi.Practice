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

    private readonly int[] phaseStartsMs;
    internal int RecordedPhaseInterval(EdenPhase from, EdenPhase to) => phaseStartsMs[(int)to] - phaseStartsMs[(int)from];

    private readonly CombatCooldownPlanner.Window[][] targetable;
    internal CombatCooldownPlanner.Window[] TargetableWindows(EdenPhase phase) => targetable[(int)phase];

    internal float[] PartyBurstWindows(EdenPhase phase, IReadOnlyList<Input> current, Func<PartyRole, byte?> jobInSeat)
    {
        var index = (int)phase;
        if ((uint)index >= phaseStartsMs.Length) return [];
        bool IsBurstAnchor(Input input)
        {
            var equipped = jobInSeat(input.Seat);
            if (CombatRaidBurstPlanner.IsTeamBuff(equipped, input.Action)) return true;
            // AST replaces WHM at H1. H2 Chain Stratagem is already counted above when SCH is present.
            // Only the following replacements borrow a recorded seat's burst anchor.
            return (input.Seat == PartyRole.CasterDps && equipped is 27 or 42 ||
                input.Seat == PartyRole.ShieldHealer && equipped == 33 ||
                input.Seat is (PartyRole.MeleeDpsA or PartyRole.MeleeDpsB) && equipped is 20 or 22) &&
                CombatRaidBurstPlanner.IsTeamBuff(FruRecordedParty.JobFor(input.Seat), input.Action);
        }
        var future = Enumerable.Range(index + 1, phaseStartsMs.Length - index - 1)
            .SelectMany(next => Inputs((EdenPhase)next).Where(IsBurstAnchor)
                .Select(input => (phaseStartsMs[next] - phaseStartsMs[index] + input.TimeMs) / 1000f));
        return CombatRaidBurstPlanner.GroupWindows(current.Where(IsBurstAnchor).Select(input => input.TimeMs / 1000f).Concat(future));
    }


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
        phaseStartsMs = root.GetProperty("phaseStartsMs").Deserialize<int[]>()!;
        if (phaseStartsMs.Length != (int)EdenPhase.Pandora + 1 || phaseStartsMs[0] != 0 ||
            phaseStartsMs.Zip(phaseStartsMs.Skip(1)).Any(pair => pair.First >= pair.Second))
            throw new InvalidDataException("Invalid reference phase boundaries for the party cooldown plan.");
        var intervals = root.GetProperty("targetableIntervalsMs").Deserialize<int[][][]>()!;
        if (intervals.Length != phaseStartsMs.Length || intervals.Where((windows, index) => windows.Length == 0 ||
            windows.Any(r => r.Length != 2 || r[0] < 0 || r[1] <= r[0] || index + 1 < intervals.Length &&
                r[1] > phaseStartsMs[index + 1] - phaseStartsMs[index]) || windows.Zip(windows.Skip(1)).Any(p => p.First[1] >= p.Second[0])).Any())
            throw new InvalidDataException("Invalid Eden targetable intervals.");
        targetable = phaseStartsMs.Select((start, index) => intervals.Skip(index).SelectMany((windows, next) =>
            windows.Select(r => new CombatCooldownPlanner.Window((phaseStartsMs[index + next] - start + r[0]) / 1000d,
                (phaseStartsMs[index + next] - start + r[1]) / 1000d))).ToArray()).ToArray();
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
            .Select(r => new Input(r[1], (PartyRole)r[2], (uint)r[3], r[4], r[5]))
            .Select(input => (g.Key, input) switch
            {
                // Let both light parties converge before healing the fourth Sinbound Holy pulse.
                (EdenPhase.Usurper, { Seat: PartyRole.RegenHealer, Action: 16534, TimeMs: 56287 }) => input with { TimeMs = 55950 },
                // Both tanks share Black Halo. Split the two assigned Adloquiums between them.
                (EdenPhase.Oracle, { Seat: PartyRole.ShieldHealer, Action: 185, TimeMs: 75833, Target: -2 }) =>
                    input with { Target = -((int)PartyRole.MainTank + 1) },
                _ => input
            })
            .Concat(schedule[g.Key]).OrderBy(r => r.TimeMs).ToArray());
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
    // The pinned xivgear BRD/ultimate/fru relic-bow set, food 49240, full party.
    // This alternate player slot does not participate in the eight-seat input recording.
    private const uint RangedDexterityMedicine = 49235;
    internal const string BardVersion = "fru-player-brd-100-il735-v1";
    internal Stats Bard { get; } = new(23, BardVersion, 0, 398, 5187, 373, 351, RangedDexterityMedicine, true, false,
        440, 3054, 1843, 2626, 420, 474, 420, 164271);
    internal Stats Machinist { get; } = new(31, "fru-player-mch-100-il735-v1", 0, 374, 5192, 352, 374, RangedDexterityMedicine, true, false,
        440, 3132, 1916, 2451, 420, 420, 420, 164271);
    internal static readonly CombatPetOwnerStats DarkKnightShadowOwner = new(32, 461, 4902, 245);
    internal static readonly CombatPetOwnerStats SummonerOwner = new(27, 506, 4939, 246);
    internal static readonly CombatPetOwnerStats MachinistQueenOwner = new(31, 506, 4945, 247);
    internal Stats Samurai { get; } = new(34, "fru-player-sam-100-il735-v1", 0, 5182, 475, 264, 218, 49234, true, false,
        440, 2659, 2178, 2406, 420, 695, 420, 164210);
    internal Stats Viper { get; } = new(41, "fru-player-vpr-100-il735-v1", 0, 442, 5174, 197, 241, RangedDexterityMedicine, true, false,
        440, 2678, 2010, 2565, 420, 685, 420, 164391);
    internal Stats BlackMage { get; } = new(25, "fPyXTMpnhGbxZ3AD", 10, 211, 458, 5185, 349, 49237, true, false,
        440, 3024, 2198, 1892, 420, 420, 803, 149191);
    internal Stats Pictomancer { get; } = new(42, "fru-player-pct-100-il735-v1", 0, 231, 484, 5185, 352, 49237, true, false,
        440, 3074, 1971, 2466, 420, 420, 420, 149191);
    internal Stats Summoner { get; } = new(27, "fru-player-smn-100-il735-v1", 0, 415, 440, 5185, 352, 49237, true, false,
            440, 3188, 1867, 1990, 420, 420, 880, 149191);
    internal Stats? AlternateStats(uint job) => job switch { 22 => FruDragoonPlayer.Gear, 23 => Bard, 25 => BlackMage, 27 => Summoner, 31 => Machinist, 34 => Samurai, 41 => Viper, 42 => Pictomancer, _ => null };
    internal Stats? ManualStats(uint job) => job switch
    {
        20 => new(20, "fru-player-mnk-100-il735-v1", 0, 5173, 462, 220, 396, 49234, true, false,
            440, 3211, 1675, 2071, 420, 964, 420, 164271),
        21 => new(21, "fru-player-war-100-il735-v1", 0, 5151, 418, 176, 240, 49234, true, false,
            440, 3192, 1176, 2466, 1084, 420, 420, 236252),
        22 => null, // The player Dragoon owns its existing weapon kit.
        33 => new(33, "fru-player-ast-100-il735-v1", 0, 229, 442, 462, 5185, 49238, true, false,
            626, 3188, 1068, 2942, 420, 420, 528, 149131),
        37 => new(37, "fru-player-gnb-100-il735-v1", 0, 5117, 415, 261, 443, 49234, true, false,
            440, 3249, 1230, 2589, 845, 420, 420, 234145),
        40 => new(40, "fru-player-sge-100-il735-v1", 0, 276, 442, 507, 5185, 49238, true, false,
            440, 3237, 1122, 2746, 420, 420, 790, 149131),
        _ => TryStats(job, out var stats) ? stats : AlternateStats(job)
    };
    internal IReadOnlyList<Input> Inputs(EdenPhase phase) => commands.GetValueOrDefault(phase) ?? [];
    internal static CombatAutoAttackProfile Weapon(Stats stats)
    {
        // ItemLevel 735, item rows 43101–43118. Attack type and reach follow the job's auto action.
        var delay = stats.Job switch { 32 or 42 => 2960, 19 => 2240, 22 => 2800, 24 or 35 => 3440, 28 or 38 => 3120,
            23 => 3040, 25 => 3280, 31 or 34 or 41 => 2640, 20 or 30 => 2560, 33 or 39 => 3200,
            21 => 3360, 27 => 3120, 37 or 40 => 2800, _ => throw new InvalidDataException("Missing Eden weapon.") };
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
            5 => stats.Mind, _ => throw new InvalidDataException("Unexpected Eden job primary stat.") };
        return new("2026.10.06.0000.0000", $"{Version}; {stats.Report}/{stats.Fight}; ItemLevel[735]", 100, 440, 420, 2780,
            main, 146, job.MainModifiers[job.PrimaryStat], job.Tank ? 190 : 237, stats.Determination,
            stats.Tenacity, job.Tank, job.PrimaryStat is 4 or 5 ? 1.3m : stats.Job is 23 or 31 or 38 ? 1.2m : 1m);
    }
}
