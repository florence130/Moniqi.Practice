#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatSummonHelper(string Key, uint ActionId);
public sealed record CombatTimedSummonRule(string Job, uint JobId, string Resource, int Value, uint PetRow,
    uint ModelCharaId, uint BNpcBaseId, uint NameId, bool FollowTarget, CombatSummonHelper[] Helpers);
public sealed record CombatTimedSummonDocument(string Profile, string GameVersion, string SourceCommit,
    string Evidence, CombatTimedSummonRule[] Rules);

public sealed class CombatTimedSummonRules
{
    private const string Profile = "cn-2026.10.06-source-timed-summons-v1";
    private static readonly Lazy<CombatTimedSummonRules> embedded = new(ReadEmbedded);
    public static CombatTimedSummonRules Embedded => embedded.Value;
    private readonly Dictionary<(string Job, string Resource, int Value), CombatTimedSummonRule> variants = [];
    private readonly HashSet<string> jobs = new(StringComparer.Ordinal);
    private readonly HashSet<(string Job, string Key)> helpers = [];
    private readonly HashSet<(string Job, string Key)> chasingHelpers = [];
    public IReadOnlyList<CombatTimedSummonRule> Rules { get; }

    public CombatTimedSummonRules(string json) : this(JsonSerializer.Deserialize<CombatTimedSummonDocument>(json)
        ?? throw new ArgumentException("Missing timed summons.")) { }

    private CombatTimedSummonRules(CombatTimedSummonDocument document)
    {
        if (!PetRuleDocument.Reviewed(Profile, document.Profile, document.GameVersion, document.SourceCommit, document.Evidence) ||
            document.Rules is not { Length: > 0 }) throw new ArgumentException("Unreviewed timed summons.");
        if (!document.Rules.All(ValidIdentity)) throw new ArgumentException("Invalid timed summon identity.");
        Rules = document.Rules;
        foreach (var rule in Rules)
        {
            if (!variants.TryAdd((rule.Job, rule.Resource, rule.Value), rule))
                throw new ArgumentException($"Duplicate timed summon for {rule.Job}/{rule.Resource}/{rule.Value}.");
            jobs.Add(rule.Job);
            foreach (var helper in rule.Helpers)
            {
                helpers.Add((rule.Job, helper.Key));
                if (rule.FollowTarget) chasingHelpers.Add((rule.Job, helper.Key));
            }
        }
    }

    private static bool ValidIdentity(CombatTimedSummonRule rule) =>
        rule is { JobId: not (0 or 36), Value: >= 0, PetRow: > 0, ModelCharaId: > 0, BNpcBaseId: > 0,
            NameId: > 0, Helpers: not null } && !string.IsNullOrWhiteSpace(rule.Job) &&
        !string.IsNullOrWhiteSpace(rule.Resource) &&
        rule.Helpers.All(h => h is { ActionId: > 0 } && !string.IsNullOrWhiteSpace(h.Key));

    // Value zero in a rule denotes a live counter. A zero resource has expired unless
    // the model separately confirms that the summon outlives its final attack.
    public CombatTimedSummonRule? Find(string job, string resource, int value) =>
        FindActive(job, resource, value, timerActive: false);

    internal CombatTimedSummonRule? FindActive(string job, string resource, int value, bool timerActive)
    {
        if (value < 0 || value == 0 && !timerActive) return null;
        var counter = variants.GetValueOrDefault((job, resource, 0));
        if (value == 0 || !variants.TryGetValue((job, resource, value), out var variant)) return counter;
        if (counter != null) throw new InvalidOperationException($"Ambiguous summon for {job}/{resource}/{value}.");
        return variant;
    }

    internal bool SupportsJob(string job) => jobs.Contains(job);
    internal bool FollowsTarget(string job, string key) => chasingHelpers.Contains((job, key));
    public bool Helper(string job, string key) => helpers.Contains((job, key));

    private static CombatTimedSummonRules ReadEmbedded()
    {
        var document = PetRuleDocument.Read<CombatTimedSummonDocument>("TimedSummons");
        var timed = new CombatTimedSummonRules(document);
        var persistent = CombatPersistentPetRules.Embedded.Rules.Select(r => r.Summon);
        var helpers = CombatPetCommandRules.Embedded.Rules.Where(r => r.EffectKind != "barrier")
            .ToLookup(r => (r.Job, r.PetRow), r => new CombatSummonHelper(r.InputKey, r.EffectActionId));
        var merged = timed.Rules.Concat(persistent).Select(r => r with
        {
            Helpers = r.Helpers.Union(helpers[(r.Job, r.PetRow)]).ToArray()
        });
        return new CombatTimedSummonRules(document with { Rules = merged.ToArray() });
    }
}
