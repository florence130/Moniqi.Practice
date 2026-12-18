using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
namespace AnoMech.Core.Combat;

public static class CombatAutoAttackProfiles
{
    // Actual CN weapon/primary-stat export; AA range/attack kind remain explicit reference metadata.
    private static readonly IReadOnlyDictionary<uint,CombatAutoAttackProfile> Entries=new Dictionary<uint,CombatAutoAttackProfile>
    {
        [21]=new(2586,105,120,3360,2.1f,1),
        [19]=new(2567,100,120,2240,2.1f,1),
        [24]=new(216,55,120,3440,2.1f,3),
        [28]=new(353,90,120,3120,2.1f,3),
        [22]=new(2625,115,120,2800,2.1f,2),
        [20]=new(2606,110,120,2560,2.1f,3),
        [23]=new(2622,115,120,3040,25,2,8),
        [25]=new(177,45,120,3280,2.1f,3),
        [27]=new(353,90,120,3120,2.1f,3),
        [32]=new(2586,105,120,2960,2.1f,1),
        [37]=new(2567,100,120,2800,2.1f,1),
        [33]=new(197,50,120,3200,2.1f,3),
        [40]=new(236,60,120,2800,2.1f,3),
        [30]=new(2603,110,120,2560,2.1f,1),
        [34]=new(2613,112,120,2640,2.1f,1),
        [39]=new(2625,115,120,3200,2.1f,1),
        [41]=new(2603,110,120,2640,2.1f,1),
        [31]=new(2622,115,120,2640,25,2,8),
        [38]=new(2622,115,120,3120,25,1),
        [35]=new(216,55,120,3440,2.1f,3),
        [42]=new(197,50,120,2960,2.1f,3),
    };
    private static readonly Lazy<IReadOnlyDictionary<uint, CombatAttributeRequest>> benchmarkEquipment = new(ReadEquipment);

    // The export already contains the per-slot stats after the 605 cap. Compose the same
    // unmelded equipment and actual roster used by the selected practice damage profile.
    private static IReadOnlyDictionary<uint, CombatAttributeRequest> ReadEquipment()
    {
        using var data = typeof(CombatAutoAttackProfiles).Assembly.GetManifestResourceStream("Moniqi.Combat.Preset605Equipment.json")
            ?? throw new InvalidDataException("Missing level 90 benchmark equipment.");
        using var document = JsonDocument.Parse(data);
        var result = new Dictionary<uint, CombatAttributeRequest>();
        foreach (var row in document.RootElement.EnumerateArray())
        {
            var job = row.GetProperty("Job").GetUInt32();
            var cap = row.GetProperty("TargetItemLevel").GetInt32();
            var version = row.GetProperty("GameVersion").GetString()!;
            if (row.GetProperty("Level").GetInt32() != 90 || cap != 605 || version != CombatAttributeRules.Embedded.GameVersion)
                throw new InvalidDataException("Unexpected benchmark equipment version.");
            const string source = "CN level 90/i605 benchmark, per-slot synced stats from all-jobs-npc605-profiles-v4.json";
            var gear = row.GetProperty("Gear").EnumerateArray().ToArray();
            var equipment = gear.Select(item => new EquipmentSyncItem(item.GetProperty("Slot").GetString()!,
                item.GetProperty("ItemId").GetUInt32(), Math.Min(cap, item.GetProperty("ItemLevel").GetInt32()),
                item.GetProperty("Stats").Deserialize<Dictionary<uint,int>>()!, new Dictionary<uint,int>(),
                new Dictionary<uint,int>(), true, source)).ToList();
            if (equipment.All(item => item.Slot != "offHand"))
                equipment.Add(new("offHand", 0, 0, new Dictionary<uint,int>(), new Dictionary<uint,int>(), new Dictionary<uint,int>(), true, "Empty off hand"));
            var main = equipment.Single(item => item.Slot == "mainHand");
            var weapon = gear.Single(item => item.GetProperty("Slot").GetString() == "mainHand").GetProperty("Weapon");
            result.Add(job, new(CombatAttributeProfile.Dsr90, version, job, row.GetProperty("TribeId").GetUInt32(), 0, equipment,
                new(main.ItemId, main.ItemLevel, weapon.GetProperty("PhysicalDamage").GetInt32(), weapon.GetProperty("MagicalDamage").GetInt32(),
                    weapon.GetProperty("DelayMilliseconds").GetInt32(), source), null, null, source));
        }
        return result;
    }

    internal static CombatAttributeSnapshot ConfiguredWeaponFrame(NpcCombatPreset preset, IReadOnlyList<uint> jobs)
    {
        if (!NpcCombatPresets.TryGet(preset.JobId, out var plain) || plain == null ||
            CombatConfiguredPartyAttributes.ComposeNpc(plain, jobs).Profile != preset.Profile)
            throw new InvalidOperationException("Weapon settlement requires the configured job's reviewed preset.");
        return BenchmarkWeaponFrame(preset, plain, CombatConfiguredPartyAttributes.Bonus(jobs));
    }

    internal static CombatAttributeSnapshot PracticeWeaponFrame(NpcCombatPreset preset)
    {
        if (!NpcCombatPresets.TryGet(preset.JobId, out var plain) || plain != preset)
            throw new InvalidOperationException("Solo practice requires the original level 90 preset.");
        return BenchmarkWeaponFrame(preset, preset, 0);
    }

    private static CombatAttributeSnapshot BenchmarkWeaponFrame(NpcCombatPreset preset, NpcCombatPreset plain, int partyBonus)
    {
        var attributes = CombatAttributeProfile.Compose(benchmarkEquipment.Value[preset.JobId] with
            { PartyBonusPercent = partyBonus });
        if ((attributes.Numeric with { Source = preset.Profile.Source }) != preset.Profile ||
            (attributes.HitAttributes with { CriticalHit = plain.CriticalHit, DirectHit = plain.DirectHit }) != new CombatHitAttributes(preset.CriticalHit, preset.DirectHit, preset.Profile.Determination, preset.SkillSpeed, preset.SpellSpeed) ||
            Find(preset.JobId) is not { } weapon || weapon.DelayMilliseconds != attributes.Weapon.DelayMilliseconds || weapon.PhysicalDamage != attributes.Weapon.PhysicalDamage)
            throw new InvalidOperationException("Benchmark stats or weapon differ from the configured source model.");
        return attributes;
    }

    public static CombatAutoAttackProfile? Find(uint job)=>Entries.GetValueOrDefault(job);
}
