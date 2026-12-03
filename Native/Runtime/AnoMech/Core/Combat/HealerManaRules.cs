#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record HealerManaRule(uint JobId, uint ActionId, int RequiredLevel, uint BaselineCost,
    uint ExternalBaselineCost, bool CnCostOverridesExternal, string CostModifier, string SourcePath, int SourceLine);

public sealed record HealerManaRuleDocument(string Repository, string Commit, string License, string CnGameVersion,
    HealerManaRule[] Rules);

public sealed class HealerManaRules
{
    public const string SourceCommit = "a880ff8721bc1f159bbadb1b8276b428f72a6fd7";
    private readonly Dictionary<(uint JobId, uint ActionId), HealerManaRule> rules = new();
    public int Count => rules.Count;

    public HealerManaRules(string json)
    {
        var document = JsonSerializer.Deserialize<HealerManaRuleDocument>(json)
            ?? throw new ArgumentException("Missing healer MP document.");
        if (document.Repository != "https://github.com/xivintheshell/xivintheshell" || document.Commit != SourceCommit ||
            document.License != "MIT" || document.CnGameVersion != CombatPeriodicDefinitions.GameVersion || document.Rules is not { Length: > 0 })
            throw new ArgumentException("The healer MP source/version does not match the reviewed import.");
        foreach (var rule in document.Rules)
        {
            if (CombatHealerJobs.Find(rule.JobId) == null || rule.ActionId == 0 || rule.RequiredLevel is < 1 or > 90 ||
                rule.BaselineCost is 0 or > 10000 || rule.ExternalBaselineCost is 0 or > 10000 ||
                rule.CnCostOverridesExternal != (rule.BaselineCost != rule.ExternalBaselineCost) || rule.SourceLine <= 0 ||
                rule.SourcePath != $"src/Game/Jobs/{CombatHealerJobs.Find(rule.JobId)!.Category}.ts" ||
                rule.CostModifier != "none" && !(rule.JobId == 24 && rule.ActionId == 135 && rule.CostModifier == "freecure") ||
                !rules.TryAdd((rule.JobId, rule.ActionId), rule))
                throw new ArgumentException("Invalid, unreviewed or duplicate healer MP rule.");
        }
    }

    public bool TryGet(uint jobId, uint actionId, int level, out HealerManaRule? rule)
    {
        rule = null;
        if (level != 90 || !rules.TryGetValue((jobId, actionId), out var found) || found.RequiredLevel > level) return false;
        rule = found;
        return true;
    }

    public static bool MatchesNativeCost(HealerManaRule rule, int baseline, int contextual, bool freecureAvailable) =>
        baseline == rule.BaselineCost && contextual >= 0 && (contextual == baseline ||
            rule.CostModifier == "freecure" && contextual == 0 && freecureAvailable);
}
