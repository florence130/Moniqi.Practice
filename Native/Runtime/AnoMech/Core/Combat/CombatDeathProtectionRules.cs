#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatDeathProtectionRule(
    string Profile, string GameVersion, string SourceCommit, string Job, string ActionKey, uint ActionId,
    int MinimumLevel, string LivingResource, string WalkingResource, string RebirthResource,
    ushort LivingStatus, ushort WalkingStatus, ushort RebirthStatus, int RecoveryPotency,
    string HealingCredit, string Threshold, string RecoveryMultiplicity, string Source,
    string Mode = "living-dead", bool AllowHostileBinding = false, ushort BoundStatus = 0, bool CapHealthAtHalf = false)
{
    private const string ReviewedSource = "a880ff8721bc1f159bbadb1b8276b428f72a6fd7";
    private static readonly Lazy<CombatDeathProtectionRule> livingDead = ProfileFor("DRK", "DeathProtection");
    private static readonly Lazy<CombatDeathProtectionRule> holmgang = ProfileFor("WAR", "Holmgang");
    private static readonly Lazy<CombatDeathProtectionRule> hallowed = ProfileFor("PLD", "HallowedGround");
    private static readonly Lazy<CombatDeathProtectionRule> superbolide = ProfileFor("GNB", "Superbolide");
    private static readonly Lazy<IReadOnlyDictionary<ushort, CombatDeathProtectionRule>> byStatus = new(() =>
        new[] { Embedded, holmgang.Value, hallowed.Value, superbolide.Value }
            .SelectMany(rule => rule.Statuses.Select(status => (status, rule)))
            .ToDictionary(pair => pair.status, pair => pair.rule));

    public static CombatDeathProtectionRule Embedded => livingDead.Value;
    internal static IReadOnlyDictionary<ushort, CombatDeathProtectionRule> ByStatus => byStatus.Value;

    private static Lazy<CombatDeathProtectionRule> ProfileFor(string job, string resource) => new(() =>
    {
        var name = $"Moniqi.Combat.{resource}.json";
        using var stream = typeof(CombatDeathProtectionRule).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"Missing death protection profile {name}");
        var rule = JsonSerializer.Deserialize<CombatDeathProtectionRule>(stream)
            ?? throw new InvalidDataException($"Missing death protection rules in {name}");
        if (rule.Job != job || rule.GameVersion != CombatPeriodicDefinitions.GameVersion ||
            rule.SourceCommit != ReviewedSource || rule.ActionId == 0 || rule.CapHealthAtHalf != (job == "GNB") ||
            !rule.ValidMode()) throw new InvalidDataException($"Unreviewed death protection contract in {name}");
        return rule;
    });

    private bool ValidMode() => (Job, Mode) switch
    {
        ("DRK", "living-dead") => RecoveryPotency > 0 && HealingCredit == "confirmed-nominal-reference" &&
            Threshold == "walking-entry-maximum-reference" && RecoveryMultiplicity == "once-per-successful-input-reference",
        ("WAR", "floor") or ("PLD", "immune") => NoRecovery,
        ("GNB", "immune") => NoRecovery && ActionId == 16152 && LivingStatus == 1836 &&
            ActionKey == "SUPERBOLIDE" && !AllowHostileBinding,
        _ => false
    };

    private bool NoRecovery => RecoveryPotency == 0 && HealingCredit == "none" && Threshold == "none" &&
        RecoveryMultiplicity == "none";

    public static CombatDeathProtectionRule? ForJob(string job) => job switch
    {
        "DRK" => Embedded,
        "WAR" => holmgang.Value,
        "PLD" => hallowed.Value,
        "GNB" => superbolide.Value,
        _ => null
    };

    public static CombatDeathProtectionRule? Find(string job, uint action, int level) =>
        ForJob(job) is { } rule && rule.Matches(job, action, level) ? rule : null;

    public ushort[] Statuses => new[] { LivingStatus, WalkingStatus, RebirthStatus }
        .Where(status => status != 0).Distinct().ToArray();
    public bool Matches(string job, uint action, int level) => Job == job && ActionId == action && level >= MinimumLevel;
    public bool Owns(string job, string key) => job == Job &&
        (key == LivingResource || key == WalkingResource || key == RebirthResource);
}

public enum CombatLethalProtectionApplicability { Unknown, Eligible, Bypass }

public sealed record CombatDeathProtectionState(string Instance, long Revision, string Phase, ushort StatusId, double Remaining);

public sealed record CombatDeathDamageQuote(CombatActorToken Target, CombatDeathProtectionState State,
    uint BeforeHealth, uint Maximum, uint Nominal, uint HealthAfter, JsonElement SourceQuote, bool Immune = false)
{
    public uint AppliedDamage => BeforeHealth - HealthAfter;
}

public sealed record CombatConfirmedHealing(Guid ReceiptId, Guid ExecutionId, CombatActorToken Source,
    CombatActorToken Target, uint ActionId, uint GlobalSequence, uint ParentGlobalSequence, uint Nominal,
    uint Effective, uint HealthBefore, uint HealthAfter, double WorldTime, uint FullRestoreMaximum = 0);

public interface ICombatHealingFeedbackTransport
{
    void ConfirmHealing(CombatResolutionResult result, CombatActorToken source, CombatActorToken target);
}

public interface ICombatDeathProtectionTransport
{
    double CombatWorldTime { get; }
    void RetainUnacknowledgedDeathInput(CombatActorToken source, ushort acceptedSequence, string reason);
    void ProjectDeathProtectionStatus(CombatActorToken owner, CombatDeathProtectionState state);
    void RegisterDeathProtection(CombatActorToken owner, string instance, uint nativeSequence,
        CombatDeathProtectionRule rule, CombatActorToken? boundTarget, Func<CombatDeathProtectionState> state,
        Func<uint, uint, uint, CombatLethalProtectionApplicability, JsonElement> preview,
        Action<CombatDeathDamageQuote, uint, Guid> confirmedDamage, Action<CombatConfirmedHealing> healing,
        Action retired, Action<string> failed);
    bool TryPrepareIncomingPrevention(CombatActorToken target, uint beforeShield,
        CombatLethalProtectionApplicability applicability, out CombatDeathDamageQuote? quote, out string reason);
    bool TryPrepareDeathDamage(CombatActorToken target, uint amount,
        CombatLethalProtectionApplicability applicability, out CombatDeathDamageQuote? quote, out string reason);
    bool DeathDamageCurrent(CombatDeathDamageQuote quote);
    uint ApplyDeathDamage(CombatActorToken source, uint action, Guid execution, CombatDeathDamageQuote quote);
    void ConfirmDeathDamage(CombatDeathDamageQuote quote, uint global, Guid execution);
    void MarkDeathDamageUncertain(CombatDeathDamageQuote quote, string reason);
    void RetireDeathProtection(CombatActorToken source, string instance);
    void FailDeathProtection(CombatActorToken source, string instance);
}
