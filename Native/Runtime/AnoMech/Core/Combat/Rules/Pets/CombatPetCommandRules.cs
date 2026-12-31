#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatPetCommandStatus(string Resource, ushort StatusId, double MaximumDuration,
    ushort[] ConflictingStatuses, int MagicReductionPercent, string? HealingMagicModifier = null,
    string Placement = "recipient");

public sealed record CombatPetCommandRule(string Job, uint JobId, string InputKey, uint InputActionId,
    string EffectKey, uint EffectActionId, int MinimumLevel, string PetResource, uint PetRow, bool PartyArea,
    string InitialPolicy, string BarrierProfile, string ContractProfile = CombatPetCommandRules.Profile,
    string EffectKind = "barrier", string InputTarget = "self", CombatPetCommandStatus[]? Statuses = null,
    float ContinuousRange = 0, string? ChannelResource = null, uint CancelActionId = 0);

public sealed record CombatPetCommandDocument(string Profile, string GameVersion, string SourceCommit,
    string Evidence, CombatPetCommandRule[] Rules);

public sealed class CombatPetCommandRules
{
    public const string Profile = "cn-2026.10.06-source-pet-commands-v1";
    private const string EffectProfile = "cn-2026.10.06-source-pet-command-effects-v1";
    private static readonly Lazy<CombatPetCommandRules> embedded = new(ReadEmbedded);
    public static CombatPetCommandRules Embedded => embedded.Value;
    public IReadOnlyList<CombatPetCommandRule> Rules { get; }

    public CombatPetCommandRules(string json) : this(JsonSerializer.Deserialize<CombatPetCommandDocument>(json)
        ?? throw new ArgumentException("Missing pet command rules."), null) { }

    internal CombatPetCommandRules(CombatPetCommandDocument commands, CombatPetCommandDocument? effects)
    {
        if (!Reviewed(commands, Profile))
            throw new ArgumentException("Unreviewed source pet command profile.");
        if (!commands.Rules.All(IsBarrier))
            throw new ArgumentException("Invalid pet command contract.");
        if (commands.Rules.DistinctBy(r => (r.Job, r.InputKey)).Count() != commands.Rules.Length)
            throw new ArgumentException("Duplicate pet command contract.");
        if (effects == null)
        {
            Rules = commands.Rules;
            return;
        }

        if (!Reviewed(effects, EffectProfile) || !effects.Rules.All(IsEffect))
            throw new InvalidDataException("Unreviewed pet effect profile.");
        // Eos and Seraph share buttons. A command belongs to one variant of the current summon.
        var combined = commands.Rules.Concat(effects.Rules).ToArray();
        if (combined.DistinctBy(r => (r.Job, r.InputKey, r.PetResource)).Count() != combined.Length)
            throw new InvalidDataException("Duplicate pet effect variant.");
        Rules = combined;
    }

    public CombatPetCommandRule? Find(string job, string key, int level) =>
        Rules.FirstOrDefault(r => r.Job == job && r.InputKey == key && level >= r.MinimumLevel);

    internal CombatPetCommandRule? FindVariant(string job, string key, int level, uint petRow, string? resource = null) =>
        Rules.FirstOrDefault(r => r.Job == job && r.InputKey == key && level >= r.MinimumLevel &&
            r.PetRow == petRow && (resource == null || resource == r.PetResource));

    public CombatPetCommandRule? FindAction(string job, uint actionId, int level) =>
        Rules.FirstOrDefault(r => r.Job == job && r.InputActionId == actionId && level >= r.MinimumLevel);

    public bool OwnsResource(string job, string key) =>
        Rules.Any(r => r.Job == job && r.Statuses?.Any(s => s.Resource == key) == true);

    private static bool Reviewed(CombatPetCommandDocument document, string profile) =>
        PetRuleDocument.Reviewed(profile, document.Profile, document.GameVersion, document.SourceCommit, document.Evidence) &&
        document.Rules is { Length: > 0 };

    private static bool HasIdentity(CombatPetCommandRule rule) =>
        rule is { JobId: not (0 or 36), InputActionId: > 0, EffectActionId: > 0, PetRow: > 0,
            MinimumLevel: >= 1 and <= 100, InitialPolicy: "ack-only" } &&
        CombatJobCatalog.Find(rule.JobId)?.Key == rule.Job && !string.IsNullOrWhiteSpace(rule.Job) &&
        !string.IsNullOrWhiteSpace(rule.InputKey) && !string.IsNullOrWhiteSpace(rule.EffectKey) &&
        !string.IsNullOrWhiteSpace(rule.PetResource);

    private static bool IsBarrier(CombatPetCommandRule rule) => HasIdentity(rule) && rule is
        { ContractProfile: Profile, EffectKind: "barrier", InputTarget: "self", PartyArea: true,
            BarrierProfile: CombatHealerBarrierRules.PetProfile };

    private static bool IsEffect(CombatPetCommandRule rule)
    {
        if (!HasIdentity(rule) || rule is not { ContractProfile: EffectProfile, Job: "SCH", JobId: 28,
            PetRow: 6 or 15, Statuses: { } statuses } || !statuses.All(IsValidStatus)) return false;
        if (rule.EffectKind == "channel")
            return rule is { InputTarget: "selected", PartyArea: false, ContinuousRange: > 0, CancelActionId: > 0 } &&
                float.IsFinite(rule.ContinuousRange) && !string.IsNullOrWhiteSpace(rule.ChannelResource) &&
                statuses.Length == 2 && statuses.All(s => s.Resource == rule.ChannelResource) &&
                statuses.Count(s => s.Placement == "pet") == 1 && statuses[0].StatusId != statuses[1].StatusId;
        return rule is { EffectKind: "hot" or "heal" or "buff", InputTarget: "self", PartyArea: true,
            ContinuousRange: 0, ChannelResource: null, CancelActionId: 0 } && statuses.All(s => s.Placement == "recipient");
    }

    private static bool IsValidStatus(CombatPetCommandStatus status) =>
        status is { StatusId: > 0, MaximumDuration: >= 0 and <= 30, ConflictingStatuses: not null,
            MagicReductionPercent: >= 0 and <= 100, Placement: "recipient" or "pet" } &&
        !string.IsNullOrWhiteSpace(status.Resource);

    private static CombatPetCommandRules ReadEmbedded() => new(
        PetRuleDocument.Read<CombatPetCommandDocument>("PetCommands"),
        PetRuleDocument.Read<CombatPetCommandDocument>("PetCommandEffects"));
}
