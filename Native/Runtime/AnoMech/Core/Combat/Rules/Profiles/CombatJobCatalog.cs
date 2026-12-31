using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed record CombatJobIdentity(uint JobId, string Key, string Role);

public static class CombatJobCatalog
{
    public static IReadOnlyList<CombatJobIdentity> Jobs { get; } = new CombatJobIdentity[]
    {
        new(19,"PLD","tank"), new(21,"WAR","tank"), new(32,"DRK","tank"), new(37,"GNB","tank"),
        new(24,"WHM","healer"), new(28,"SCH","healer"), new(33,"AST","healer"), new(40,"SGE","healer"),
        new(20,"MNK","melee"), new(22,"DRG","melee"), new(30,"NIN","melee"), new(34,"SAM","melee"),
        new(39,"RPR","melee"), new(41,"VPR","melee"), new(23,"BRD","ranged"), new(31,"MCH","ranged"),
        new(38,"DNC","ranged"), new(25,"BLM","caster"), new(27,"SMN","caster"), new(35,"RDM","caster"), new(42,"PCT","caster")
    };
    public static CombatJobIdentity? Find(uint job) => Jobs.FirstOrDefault(j => j.JobId == job);
}
