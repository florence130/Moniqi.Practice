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
    private readonly Dictionary<EdenPhase, Input[]> commands;

    private readonly int[] phaseStartsMs;
    internal int RecordedPhaseInterval(EdenPhase from, EdenPhase to) => phaseStartsMs[(int)to] - phaseStartsMs[(int)from];

    private readonly CombatCooldownPlanner.Window[][] targetable;
    private readonly CombatCooldownPlanner.Window[][] phaseTargetable;
    internal CombatCooldownPlanner.Window[] TargetableWindows(EdenPhase phase) => targetable[(int)phase];
    internal CombatCooldownPlanner.Window[] PhaseTargetableWindows(EdenPhase phase) => phaseTargetable[(int)phase];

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
        phaseTargetable = intervals.Select(windows => windows.Select(r => new CombatCooldownPlanner.Window(r[0] / 1000d, r[1] / 1000d)).ToArray()).ToArray();
        targetable = phaseStartsMs.Select((start, index) => intervals.Skip(index).SelectMany((windows, next) =>
            windows.Select(r => new CombatCooldownPlanner.Window((phaseStartsMs[index + next] - start + r[0]) / 1000d,
                (phaseStartsMs[index + next] - start + r[1]) / 1000d))).ToArray()).ToArray();
        if (rows.Any(r => r.Length != 6 || r[0] is < 0 or > 5 || r[1] < 0 || r[2] is < 0 or > 7 || r[3] <= 0 || r[4] < -8 || r[5] < 0))
            throw new InvalidDataException("Invalid Eden party evidence.");
        if (root.GetProperty("consumables").GetString() != "fru-100-fed-hq-medicine-v1")
            throw new InvalidDataException("Unsupported Eden consumable profile.");
        var medicines = root.GetProperty("medicineInputs").Deserialize<int[][]>()!;
        var schedule = medicines.Select(r =>
        {
            if (r.Length != 4 || r[0] is < 0 or > 5 || r[1] < 0 || r[2] is < 0 or > 7 ||
                CombatGear100.For(FruRecordedParty.JobFor((PartyRole)r[2])).MedicineItem != r[3])
                throw new InvalidDataException("Invalid recorded Eden dose.");
            return (Phase: (EdenPhase)r[0], Dose: new Input(r[1], (PartyRole)r[2], 0, 0, 0, (uint)r[3]));
        }).ToLookup(r => r.Phase, r => r.Dose);
        commands = rows.GroupBy(r => (EdenPhase)r[0]).ToDictionary(g => g.Key, g => g
            .Select(r => new Input(r[1], (PartyRole)r[2], (uint)r[3], r[4], r[5]))
            .Select(input => (g.Key, input) switch
            {
                // Cover the caster after Thunder. At 56.908 the client registered the shield after Cyclonic Break.
                (EdenPhase.Fatebreaker, { Seat: PartyRole.MainTank, Action: 7393, TimeMs: 56908, Target: -8 }) => input with { TimeMs = 54500 },
                // Weave Veil after Blade of Honor, before Holy Spirit can lock out the first fire stack.
                (EdenPhase.Fatebreaker, { Seat: PartyRole.OffTank, Action: 3540, TimeMs: 109922, Target: 0 }) => input with { TimeMs = 108200 },
                // The healer always soaks a tower. Queue Benison before the next Glare can delay it past the soak.
                (EdenPhase.Fatebreaker, { Seat: PartyRole.RegenHealer, Action: 7432, TimeMs: 146370, Target: -3 }) => input with { TimeMs = 142800 },
                // Let both light parties converge before healing the fourth Sinbound Holy pulse.
                (EdenPhase.Usurper, { Seat: PartyRole.RegenHealer, Action: 16534, TimeMs: 56287 }) => input with { TimeMs = 55950 },
                // Open Medica before the last laser departure. The subsequent return
                // leaves less than a second before the party is stunned.
                (EdenPhase.Oracle, { Seat: PartyRole.RegenHealer, Action: 37010, TimeMs: 53245 }) => input with { TimeMs = 53080 },
                // With the 0.621s application delay, cover both Pulsar and Memory's End
                // even when the caster can weave immediately after the preceding spell.
                (EdenPhase.Oracle, { Seat: PartyRole.CasterDps, Action: 7560, TimeMs: 142322 }) => input with { TimeMs = 142800 },
                // The CN Apocalypse route sends MT out for Darkest Dance. Use TBN and Dark Mind
                // on the shared Halo and save Shadowed Vigil for the solo hit.
                (EdenPhase.Oracle, { Seat: PartyRole.MainTank, Action: 36927, TimeMs: 78239 }) => input with { TimeMs = 126200 },
                // MT keeps the next three autos. Excogitation covers ST and WHM rechecks both tanks at the next weave.
                (EdenPhase.Oracle, { Seat: PartyRole.OffTank, Action: 3541, TimeMs: 83353, Target: -2 }) => input with { Target = -1 },
                // Weave Expedient after Ruin II. Desperate Measures must still be up at +131.865,
                // even without a parry or a critical shield on the tank baiting Darkest Dance.
                (EdenPhase.Oracle, { Seat: PartyRole.ShieldHealer, Action: 25868, TimeMs: 110912 }) => input with { TimeMs = 112470 },
                (EdenPhase.Oracle, { Seat: PartyRole.OffTank, Action: 25746, TimeMs: 129888 }) => input with { Action = 7382, Target = -1 },
                (EdenPhase.Oracle, { Seat: PartyRole.RegenHealer, Action: 7432, TimeMs: 124856 } or
                    { Seat: PartyRole.MainTank, Action: 25754, TimeMs: 128119 } or
                    { Seat: PartyRole.ShieldHealer, Action: 185, TimeMs: 129769 } or
                    { Seat: PartyRole.MainTank, Action: 7393, TimeMs: 130289 }) => input with { Target = -1 },
                // Weave Swiftcast after Concitation before the healer leaves the second water stack.
                (EdenPhase.Oracle, { Seat: PartyRole.ShieldHealer, Action: 7561, TimeMs: 133379 }) => input with { TimeMs = 129600 },
                // Queue just before the 40327 refill (~263.14). At 263.986 a Samurai can already
                // be casting Tendo Setsugekka, pushing the LB hit past the 40328 release.
                (EdenPhase.Pandora, { Seat: PartyRole.MeleeDpsA, Action: 4243, TimeMs: 263986, Target: (int)EdenActor.Pandora }) =>
                    input with { TimeMs = 263100 },
                // The breath baits can be outside Rapture range of the Unholy Darkness stack.
                // Heal on the third exaflare regroup, before the three Quietus hits.
                (EdenPhase.Both, { Seat: PartyRole.RegenHealer, Action: 16534, TimeMs: 115305, Target: 0 }) => input with { TimeMs = 122700 },
                // Exchange the two self weaves around Assize. With its application delay,
                // Temperance covers pulses two through four and the following Morn Afah.
                (EdenPhase.Both, { Seat: PartyRole.RegenHealer, Action: 16536, TimeMs: 155316, Target: -3 }) => input with { TimeMs = 153179 },
                (EdenPhase.Both, { Seat: PartyRole.RegenHealer, Action: 7430, TimeMs: 153179, Target: -3 }) => input with { TimeMs = 155316 },
                // Spend the carried stack on Soil after Adloquium. Leave Deployment ahead of
                // Energy Drain and queue the next Soil before Broil for the first Akh Morn.
                (EdenPhase.Pandora, { Seat: PartyRole.ShieldHealer, Action: 167, TimeMs: 1117 }) => input with { TimeMs = 7800 },
                (EdenPhase.Pandora, { Seat: PartyRole.ShieldHealer, Action: 188, TimeMs: 6683 }) => input with { TimeMs = 5100 },
                (EdenPhase.Pandora, { Seat: PartyRole.ShieldHealer, Action: 188, TimeMs: 36848 }) => input with { TimeMs = 34500 },
                // The second Polarizing return interrupts Concitation before the third hit.
                // Use the Swiftcast previously assigned to the moving Broil after the lines.
                (EdenPhase.Pandora, { Seat: PartyRole.ShieldHealer, Action: 7561, TimeMs: 234100 }) => input with { TimeMs = 196700 },
                // The second Polarizing return leaves less than a second to stand still.
                // Cast Medica at line setup and save that Rapture for the return.
                (EdenPhase.Pandora, { Seat: PartyRole.RegenHealer, Action: 16534, TimeMs: 183364, Target: 0 }) => input with { TimeMs = 196505 },
                (EdenPhase.Pandora, { Seat: PartyRole.RegenHealer, Action: 124, TimeMs: 196505, Target: 0 }) => input with { TimeMs = 183364 },
                // Both tanks share Black Halo. Split the two assigned Adloquiums between them.
                (EdenPhase.Oracle, { Seat: PartyRole.ShieldHealer, Action: 185, TimeMs: 75833, Target: -2 }) =>
                    input with { Target = -((int)PartyRole.MainTank + 1) },
                _ => input
            })
            // The split can put returning melee outside the Scholar's first shield.
            // Weave Swiftcast after Rapture so Medica III settles before the image hits.
            .Concat(g.Key == EdenPhase.Fatebreaker ? new Input[] { new(53950, PartyRole.RegenHealer, 7561, -3, 0) } : [])
            .Concat(g.Key == EdenPhase.Oracle ? new Input[] {
                new(78239, PartyRole.MainTank, 7393, -1, 0),
                new(79800, PartyRole.MainTank, 3634, -1, 0)
            } : [])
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

    internal IReadOnlyList<Input> Inputs(EdenPhase phase) => commands.GetValueOrDefault(phase) ?? [];
}
