using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.UserActions;

namespace AnoMech.Scenarios.Uwu;

internal sealed record UwuJobStats(CombatNumericProfile Numeric, int SkillSpeed, int SpellSpeed, int CriticalHit, int DirectHit)
{
    internal static readonly IReadOnlyDictionary<uint, UwuJobStats> Jobs = Load();

    private static JsonDocument Read(string name)
    {
        using var stream = typeof(UwuJobStats).Assembly.GetManifestResourceStream($"Moniqi.Uwu.{name}.json")
            ?? throw new InvalidOperationException($"Missing UWU profile {name}");
        return JsonDocument.Parse(stream);
    }

    private static Dictionary<uint, UwuJobStats> Load()
    {
        using var frames = Read("StatFrames70");
        using var equipment = Read("Weapons375");
        var weapons = equipment.RootElement.GetProperty("weapons").EnumerateArray().ToDictionary(w => w.GetProperty("job").GetString()!);
        if (new[] { frames, equipment }.Any(d => d.RootElement.GetProperty("levelSync").GetInt32() != 70 ||
            d.RootElement.GetProperty("itemLevelSync").GetInt32() != 375)) throw new InvalidOperationException("Unexpected UWU stat sync");
        return CombatJobCatalog.Jobs.ToDictionary(job => job.JobId, job =>
        {
            var rules = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == job.JobId);
            var frame = frames.RootElement.GetProperty("jobs").GetProperty(((JobId)job.JobId).ToString());
            var attributes = frame.GetProperty("attributes");
            int Stat(string key) => attributes.GetProperty(key).GetInt32();
            bool magic = rules.PrimaryStat is 4 or 5;
            var primary = rules.PrimaryStat switch { 1 => "strength", 2 => "dexterity", 4 => "intelligence", 5 => "mind", _ => throw new InvalidOperationException() };
            var weapon = weapons[job.Key];
            var numeric = new CombatNumericProfile("2026.10.06.0000.0000", $"UWU70 {frame.GetProperty("report")}/{frame.GetProperty("fight")}, reference item {weapon.GetProperty("item")}",
                70, 292, 364, 900, Stat(primary), weapon.GetProperty(magic ? "magicDamage" : "physicalDamage").GetInt32(),
                rules.MainModifiers[rules.PrimaryStat], rules.Tank ? 105 : 125, Stat("determination"), Stat("tenacity"), rules.Tank,
                magic ? 1.3m : job.Key is "BRD" or "MCH" or "DNC" ? 1.2m : 1m);
            return new UwuJobStats(numeric, Stat("skillSpeed"), Stat("spellSpeed"), Stat("criticalHit"), Stat("directHit"));
        });
    }
}
