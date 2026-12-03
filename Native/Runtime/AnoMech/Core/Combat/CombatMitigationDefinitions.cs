using System.Collections.Generic;
using System.Linq;
namespace AnoMech.Core.Combat;

public enum CombatMitigationPlacement { Self, Enemy }
public sealed record CombatMitigationDefinition(uint ActionId, uint StatusId, int UnlockLevel,
    int DurationSeconds, int CooldownSeconds, int DamageNumerator, int DamageDenominator,
    CombatMitigationPlacement Placement, string Source, bool NativeValidated = false);

public static class CombatMitigationDefinitions
{
    public const string Evidence = "Sources/Combat/REVIEWED-MITIGATION.md";
    public const string GameVersion = "2026.10.06.0000.0000";
    public static bool TryGet(uint actionId, uint jobId, int level,
        out CombatMitigationDefinition? definition, out string reason)
    {
        definition = null;
        if(level != 90 || jobId is not (19 or 21 or 32 or 37))
        { reason = "Only reviewed level90 tank jobs are supported; higher-level traits are not assumed neutral."; return false; }
        definition = actionId switch
        {
            7531 => new(7531,1191,8,20,90,4,5,CombatMitigationPlacement.Self,Evidence),
            7535 => new(7535,1193,22,10,60,9,10,CombatMitigationPlacement.Enemy,Evidence),
            _ => null
        };
        reason = definition == null ? "Action is not a reviewed mitigation definition." : "Source-backed status ratio; native rounding/order/bypass and actual application remain caller-owned.";
        return definition != null;
    }
    public static bool TryBuildStages(IReadOnlyCollection<ushort>? sourceStatuses,
        IReadOnlyCollection<ushort>? targetStatuses, out IReadOnlyList<IncomingDamageStage> stages, out string reason)
    {
        stages = System.Array.Empty<IncomingDamageStage>();
        if(sourceStatuses == null || targetStatuses == null || sourceStatuses.Any(id=>id!=1193) || targetStatuses.Any(id=>id!=1191))
        { reason="Only source Reprisal1193 and recipient Rampart1191 are reviewed. Caller must separately account for tracked shields/periodics; unknown statuses cannot be stripped as neutral."; return false; }
        var result=new List<IncomingDamageStage>();
        if(sourceStatuses.Contains((ushort)1193))result.Add(new(IncomingDamageStageKind.Mitigation,9,10,Evidence+"; enemy Reprisal"));
        if(targetStatuses.Contains((ushort)1191))result.Add(new(IncomingDamageStageKind.Mitigation,4,5,Evidence+"; recipient Rampart"));
        if(result.Count==0)result.Add(new(IncomingDamageStageKind.Mitigation,1,1,"Caller supplied explicit empty reviewed mitigation snapshots; not proof of other context"));
        stages=result.AsReadOnly();reason="Reference order: source then recipient. Caller must validate integration order and remaining defensive context.";return true;
    }}


