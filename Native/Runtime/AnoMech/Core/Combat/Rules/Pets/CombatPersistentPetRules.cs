#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatPersistentPetAction(string Key, uint ActionId, int MinimumLevel);
public sealed record CombatPersistentPetRule(string Job, uint JobId, string InputKey, uint InputActionId,
    int MinimumLevel, double Cast, double Recast, uint Mana, string Resource, uint PetRow, uint ModelCharaId,
    uint BNpcBaseId, uint NameId, string[] SuppressedResources, string? SuppressedCooldown,
    CombatPersistentPetAction[] ReviewedTemporaryActions, string[] InputBlockedResources)
{
    public CombatTimedSummonRule Summon => new(Job, JobId, Resource, 1, PetRow, ModelCharaId, BNpcBaseId, NameId, false, []);
}

public sealed record CombatPersistentPetDocument(string Profile, string GameVersion, string SourceCommit,
    string Evidence, string ApplicationPolicy, CombatPersistentPetRule[] Rules);

public sealed class CombatPersistentPetRules
{
    private const string Profile = "cn-2026.10.06-source-persistent-pets-v1";
    private const string Policy = "source-cast-confirm/no-additional-application-delay-reference";
    private static readonly Lazy<CombatPersistentPetRules> embedded = new(() =>
        new CombatPersistentPetRules(PetRuleDocument.Read<CombatPersistentPetDocument>("PersistentPets")));
    public static CombatPersistentPetRules Embedded => embedded.Value;
    public IReadOnlyList<CombatPersistentPetRule> Rules { get; }

    public CombatPersistentPetRules(string json) : this(JsonSerializer.Deserialize<CombatPersistentPetDocument>(json)
        ?? throw new ArgumentException("Persistent pet profile missing.")) { }

    private CombatPersistentPetRules(CombatPersistentPetDocument document)
    {
        if (!PetRuleDocument.Reviewed(Profile, document.Profile, document.GameVersion, document.SourceCommit, document.Evidence) ||
            document.ApplicationPolicy != Policy || document.Rules is not { Length: > 0 })
            throw new ArgumentException("Unreviewed persistent pet profile.");
        if (!document.Rules.All(ValidIdentity) ||
            document.Rules.DistinctBy(r => (r.Job, r.Resource)).Count() != document.Rules.Length)
            throw new ArgumentException("Invalid persistent pet identity.");
        Rules = document.Rules;
    }

    private static bool ValidIdentity(CombatPersistentPetRule rule) => rule is
        { JobId: not (0 or 36), InputActionId: > 0, PetRow: > 0, ModelCharaId: > 0, BNpcBaseId: > 0,
            NameId: > 0, MinimumLevel: > 0, Cast: > 0, Recast: > 0, Mana: <= 10000, InputBlockedResources: not null,
            SuppressedResources: not null, ReviewedTemporaryActions: not null } &&
        !string.IsNullOrWhiteSpace(rule.InputKey) && !string.IsNullOrWhiteSpace(rule.Resource) &&
        rule.ReviewedTemporaryActions.All(a => a is { ActionId: > 0, MinimumLevel: > 0 } && !string.IsNullOrWhiteSpace(a.Key));

    public CombatPersistentPetRule? Find(string job, uint actionId, int level) =>
        Rules.SingleOrDefault(r => r.Job == job && r.InputActionId == actionId && level >= r.MinimumLevel);

    public CombatPersistentPetAction? FindTemporary(string job, uint actionId, int level) =>
        Rules.Where(r => r.Job == job).SelectMany(r => r.ReviewedTemporaryActions)
            .SingleOrDefault(a => a.ActionId == actionId && level >= a.MinimumLevel);
}
