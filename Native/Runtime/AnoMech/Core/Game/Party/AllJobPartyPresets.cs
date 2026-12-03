using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Core.Game.Party;

public sealed record JobPartyPreset(string Id, PartyMemberPreset Member, string Appearance)
{
    public string Family => CombatJobCatalog.Find(Member.ClassJob)!.Role;
}

public static class AllJobPartyPresets
{
    public static IReadOnlyList<JobPartyPreset> All { get; } = PartyPresets.Standard.Select(p =>
        new JobPartyPreset(CombatJobCatalog.Find(p.ClassJob)!.Key.ToLowerInvariant() + "-af1", p,
            "Female Plainsfolk Lalafell; AF1 armor and job weapon")).Concat(new[]
        {
            Preset("smn", "Summoner", 27, 38987, 38988, 38989, 38990, 38991, 35255),
            Preset("drk", "Dark Knight", 32, 38957, 38958, 38959, 38960, 38961, 35251),
            Preset("gnb", "Gunbreaker", 37, 38957, 38958, 38959, 38960, 38961, 35260),
            Preset("ast", "Astrologian", 33, 38982, 38983, 38984, 38985, 38986, 35257),
            Preset("sge", "Sage", 40, 38982, 38983, 38984, 38985, 38986, 35262),
            Preset("nin", "Ninja", 30, 38977, 38978, 38979, 38980, 38981, 35250),
            Preset("sam", "Samurai", 34, 38967, 38968, 38969, 38970, 38971, 35258),
            Preset("rpr", "Reaper", 39, 38962, 38963, 38964, 38965, 38966, 35263),
            Preset("vpr", "Viper", 41, 38977, 38978, 38979, 38980, 38981, 43636),
            Preset("mch", "Machinist", 31, 38972, 38973, 38974, 38975, 38976, 35252),
            Preset("dnc", "Dancer", 38, 38972, 38973, 38974, 38975, 38976, 35261),
            Preset("rdm", "Red Mage", 35, 38987, 38988, 38989, 38990, 38991, 35259),
            Preset("pct", "Pictomancer", 42, 38987, 38988, 38989, 38990, 38991, 43657),
        }).ToArray();

    private static JobPartyPreset Preset(string key, string name, byte job, uint head, uint body, uint hands, uint legs, uint feet, uint weapon)
        => new(key + "-605", new(name, job, head, body, hands, legs, feet, weapon),
            "Female Plainsfolk Lalafell; level90 benchmark armor and job weapon");
}
