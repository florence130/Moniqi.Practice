using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

// NQ, no melds, no food. Store the original slot values and cap them with the live calculator.
internal sealed class CombatGear635 : CombatEquipment90
{
    internal const string Version = "combat-90-il635-v1";
    private const string Source = Version + "; CN 2026.11.25 equipment, NQ, no melds or food";
    private sealed record Piece(string Slot, int Level, Dictionary<uint,int> Stats, Dictionary<uint,int> Caps,
        int[] Defense, int[]? Weapon);
    private sealed record Export(string Build, int Level, int ItemLevel, uint Duty, Dictionary<uint,uint[]> Jobs,
        Dictionary<uint, Piece> Gear);
    private sealed record Loadout(CombatAttributeRequest Request, int PhysicalDefense, int MagicalDefense, int Range);
    private static readonly IReadOnlyDictionary<uint, Loadout> Loadouts = Load();

    internal int PhysicalDefense { get; }
    internal int MagicalDefense { get; }

    private CombatGear635(Loadout gear, ImmutableArray<uint> jobs)
        : base(CombatAttributeProfile.Compose(gear.Request with { PartyBonusPercent = CombatConfiguredPartyAttributes.Bonus(jobs) }),
            jobs, Source, gear.Range)
    {
        PhysicalDefense = gear.PhysicalDefense;
        MagicalDefense = gear.MagicalDefense;
    }

    internal static CombatGear635 For(uint job, IReadOnlyList<uint> jobs)
    {
        var roster = jobs.ToImmutableArray();
        if (!roster.Contains(job) || !Loadouts.TryGetValue(job, out var gear))
            throw new InvalidDataException("The requested i635 job must belong to the selected party.");
        return new(gear, roster);
    }

    // Action.Range == -1 resolves against this job's actual main hand.
    internal static float WeaponRange(uint job) => Loadouts.TryGetValue(job, out var gear) ? gear.Range :
        throw new InvalidDataException("Missing i635 main hand for job " + job);

    private static Dictionary<uint, Loadout> Load()
    {
        using var stream = typeof(CombatGear635).Assembly.GetManifestResourceStream("Moniqi.Combat.Equipment90.i635.v1.json")
            ?? throw new InvalidDataException("Missing i635 equipment.");
        var data = JsonSerializer.Deserialize<Export>(stream);
        var duty = CombatJobSync.Level90Item635V1.Equipment90();
        if (data == null || data.Build != "2026.11.25.0000.0000" || data.Level != duty.Level ||
            data.ItemLevel != duty.ItemLevel || data.Duty != duty.ContentFinderCondition ||
            data.Jobs.Count != CombatJobCatalog.Jobs.Count || data.Gear.Count != 82)
            throw new InvalidDataException("Unreviewed i635 sheet export.");

        var result = new Dictionary<uint, Loadout>();
        foreach (var job in CombatJobCatalog.Jobs)
        {
            var ids = data.Jobs[job.JobId];
            if (ids.Length != CombatAttributeProfile.Slots.Length || ids.Distinct().Count() != ids.Length ||
                (ids[1] == 0) != (job.Key != "PLD"))
                throw new InvalidDataException("Incomplete i635 loadout for " + job.Key);
            var slots = new List<EquipmentSyncItem>();
            var empty = ImmutableDictionary<uint,int>.Empty;
            for (var i = 0; i < ids.Length; i++)
            {
                var slot = CombatAttributeProfile.Slots[i];
                if (i == 1 && ids[i] == 0)
                {
                    slots.Add(new(slot, 0, 0, empty, empty, empty, true, Source, new(0, 0, 0, 0, Source)));
                    continue;
                }
                var piece = data.Gear[ids[i]];
                if (piece.Slot != slot || piece.Level is not (730 or 735) || piece.Defense.Length != 4 ||
                    piece.Stats.Count == 0 || (piece.Weapon != null) != (i == 0))
                    throw new InvalidDataException($"Invalid i635 {job.Key} slot {slot}.");
                var defense = piece.Defense;
                slots.Add(new(slot, ids[i], piece.Level, piece.Stats, empty, piece.Caps, true, Source,
                    new(defense[0], defense[1], defense[2], defense[3], Source), duty.ItemLevel));
            }
            var sync = EquipmentSyncCalculator.Calculate(duty.ItemLevel, slots, CombatAttributeProfile.Slots);
            if (!sync.Supported || sync.Defense is not { Supported: true, ProjectedEquipmentPhysical: > 0 and int physical,
                    ProjectedEquipmentMagical: > 0 and int magical } ||
                data.Gear[ids[0]].Weapon is not [int wd, int md, > 0 and int delay, > 0 and <= 100 and int range] ||
                wd < duty.PhysicalWeaponCap ||
                job.Role is "healer" or "caster" && md < duty.MagicalWeaponCap)
                throw new InvalidDataException("Missing i635 defense or weapon for " + job.Key);
            var request = new CombatAttributeRequest(CombatAttributeProfile.Level90Item635, CombatAttributeRules.Embedded.GameVersion,
                job.JobId, 1, 0, slots, new(ids[0], slots[0].ItemLevel, wd, md, delay, Source), null, null, Source);
            result.Add(job.JobId, new(request, physical, magical, range));
        }
        return result;
    }
}
