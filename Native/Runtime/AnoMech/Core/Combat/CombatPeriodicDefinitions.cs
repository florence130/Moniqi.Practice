using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public enum CombatPeriodicKind { MagicalDamage, Healing }

public sealed record CombatPeriodicDefinition(uint ActionId, uint JobId, uint StatusId,
    CombatPeriodicKind Kind, int TickPotency, int DurationSeconds, int InitialPotency, int Range,
    int BaseCastMilliseconds, int BaseRecastMilliseconds, int CooldownGroup,
    int PrimaryCostType, int PrimaryCostValue, string Name, CombatSource Source, string StatusSource);

public static class CombatPeriodicDefinitions
{
    public const string GameVersion = "2026.10.06.0000.0000";
    public const string Evidence = "Sources/Combat/cn-periodic-source.json";
    public const int ReferenceTickIntervalSeconds = 3;
    public const bool NativeValidated = false;
    public const string TickPhaseRequirement = "Explicit independent DoT/HoT clock phase required; CN initial phase and application boundary uncalibrated";
    private const string StatusEvidence = "CN typed Status plus BossMod aa70fc3ef0e88a5c8136eca790f70334dfc3f476 Healers/SCH.cs or WHM.cs SID mapping";
    private static readonly Dictionary<uint, CombatPeriodicDefinition> Entries = new()
    {
        [137] = new(137, 24, 158, CombatPeriodicKind.Healing, 250, 18, 0, 30, 0, 2500, 58, 3, 4, "再生", new(GameVersion, "ActionTransient", 137, "Description/level90 branch", "令目标体力持续恢复　<colortype(504)><edgecolortype(505)>恢复力：<edgecolortype(0)><colortype(0)><if([gnum68==24],<if([gnum72>=85],250,200)>,200)>　<colortype(504)><edgecolortype(505)>持续时间：<edgecolortype(0)><colortype(0)>18秒"), StatusEvidence),
        [16532] = new(16532, 24, 1871, CombatPeriodicKind.MagicalDamage, 65, 30, 65, 25, 0, 2500, 58, 3, 4, "天辉", new(GameVersion, "ActionTransient", 16532, "Description/level90 branch", "对目标发动无属性魔法攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==24],<if([gnum72>=94],85,65)>,65)><br><colortype(504)><edgecolortype(505)>追加效果：<edgecolortype(0)><colortype(0)>无属性持续伤害<br><colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==24],<if([gnum72>=94],85,65)>,65)>　<colortype(504)><edgecolortype(505)>持续时间：<edgecolortype(0)><colortype(0)>30秒"), StatusEvidence),
        [16540] = new(16540, 28, 1895, CombatPeriodicKind.MagicalDamage, 70, 30, 0, 25, 0, 2500, 58, 3, 4, "蛊毒法", new(GameVersion, "ActionTransient", 16540, "Description/level90 branch", "对目标附加无属性持续伤害状态<br><colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==28],<if([gnum72>=94],85,70)>,70)>　<colortype(504)><edgecolortype(505)>持续时间：<edgecolortype(0)><colortype(0)>30秒"), StatusEvidence),
    };

    public static bool TryGet(uint actionId, uint jobId, int level, out CombatPeriodicDefinition? definition, out string reason)
    {
        definition = null;
        if (level != 90 || jobId is not (24 or 28)) { reason = "Only source-reviewed level90 WHM/SCH periodic definitions are supported."; return false; }
        if (!Entries.TryGetValue(actionId, out var found) || found.JobId != jobId)
        { reason = "The periodic action is unknown or does not belong to the supplied source job."; return false; }
        definition = found; reason = ""; return true;
    }

    public static bool TryManaCost(CombatPeriodicDefinition definition, int maximumMana, out int cost)
    {
        cost = 0;
        if (maximumMana != 10000 || !IsReviewed(definition)) return false;
        cost = definition.PrimaryCostValue * maximumMana / 100;
        return true;
    }

    public static bool IsReviewed(CombatPeriodicDefinition definition) =>
        Entries.TryGetValue(definition.ActionId, out var expected) && definition == expected;
}
