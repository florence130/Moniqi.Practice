using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public sealed record NpcIncomingPassive(int Numerator, int Denominator, uint TraitId, int TraitLevel, string Source);
public sealed record NpcDefensiveProfile(uint JobId, int Level, int TargetItemLevel,
    int EquipmentPhysicalDefense, int EquipmentMagicalDefense, int Tenacity, bool TenacityApplies,
    NpcIncomingPassive? IncomingPassive, string PassiveUnsupportedReason, string GameVersion, string Source,
    bool NativeValidated = false)
{
    public bool CompleteIncomingContext => false;
}

public static class NpcDefensiveProfiles
{
    public const string Evidence = "Sources/Combat/npc605-defensive-profiles.json";
    public const string AllJobsEvidence = "Sources/Combat/all-jobs-npc605-profiles-v4.json";
    public const string GameVersion = "2026.10.06.0000.0000";
    private const string Source = "CN Item.DefensePhys/DefenseMag plus explicit NQ bonuses; per-item ItemLevel605/BaseParam21/24 caps; " + Evidence;
    private const string UnknownPassive = "No generic passive incoming factor has been established for this job; unknown is not an identity factor.";
    private static NpcIncomingPassive Tank(uint id,string evidence=Evidence) => new(80,100,id,1,
        "Installed CN Trait"+id+" level1 Value-20 with matching ClassJobCategory and TraitTransient damage-taken clause; "+evidence);
    private static NpcDefensiveProfile Profile(uint job,int physical,int magical,int tenacity,NpcIncomingPassive? passive=null,string? evidence=null) =>
        new(job,90,605,physical,magical,tenacity,job is 19 or 21 or 32 or 37,passive,passive == null ? UnknownPassive : "",GameVersion,
            evidence==null?Source:"CN actual NQ equipment with per-item ItemLevel605 defense caps; "+evidence);
    private static readonly Dictionary<uint,NpcDefensiveProfile> Entries = new()
    {
        [21]=Profile(21,4492,4492,1095,Tank(318)),
        [19]=Profile(19,4492,4492,1095,Tank(317)),
        [24]=Profile(24,1800,3145,400),
        [28]=Profile(28,1800,3145,400),
        [22]=Profile(22,3145,2473,400),
        [20]=Profile(20,2473,2473,400),
        [23]=Profile(23,2473,2473,400),
        [25]=Profile(25,1800,3145,400),
        [27]=Profile(27,1800,3145,400),
        [32]=Profile(32,4492,4492,1095,Tank(319,AllJobsEvidence),AllJobsEvidence),
        [37]=Profile(37,4492,4492,1095,Tank(320,AllJobsEvidence),AllJobsEvidence),
        [33]=Profile(33,1800,3145,400,evidence:AllJobsEvidence),
        [40]=Profile(40,1800,3145,400,evidence:AllJobsEvidence),
        [30]=Profile(30,2473,2473,400,evidence:AllJobsEvidence),
        [34]=Profile(34,2473,2473,400,evidence:AllJobsEvidence),
        [39]=Profile(39,3145,2473,400,evidence:AllJobsEvidence),
        [41]=Profile(41,2473,2473,400,evidence:AllJobsEvidence),
        [31]=Profile(31,2473,2473,400,evidence:AllJobsEvidence),
        [38]=Profile(38,2473,2473,400,evidence:AllJobsEvidence),
        [35]=Profile(35,1800,3145,400,evidence:AllJobsEvidence),
        [42]=Profile(42,1800,3145,400,evidence:AllJobsEvidence),
    };

    public static bool TryGet(uint jobId,int level,out NpcDefensiveProfile? profile,out string reason)
    {
        profile=null;
        if(level != 90 || !Entries.TryGetValue(jobId,out var found))
        { reason="Only the21 explicitly exported level90 i605 standard NPC benchmark loadouts are supported.";return false; }
        profile=found;reason="Equipment-only source-backed profile; actor identity, native defense, active mitigation, shield and incoming base/order remain external.";
        return true;
    }
}
