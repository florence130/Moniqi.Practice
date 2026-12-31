#nullable enable
using System;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

// SourceOwnedAbility is opt-in proof of an original instant ability with no primary or secondary GCD cooldown.
public sealed record PartyCastPlan(float CastSeconds, float RecastSeconds, uint ManaCost, float Range, uint ActionId = 0,
    NpcOrdinaryPlan? NumericPlan = null, bool SourceOwnedMana = false, bool SourceOwnedCadence = false,
    bool SourceOwnedAbility = false, bool SourceOwnedFixedRotation = false, bool SourceOwnedPhaseTiming = false)
{
    public SimCharacter? PreparedTarget { get; init; }
    internal CombatJobSync EncounterSync { get; init; }
    internal bool SourceOwnedInstantWeaponskill { get; init; }
}
public sealed record PartySupportPlan(SimCharacter Target, PartyCastPlan Cast);
public enum PartyActionKind { Explicit, UniversalMitigation }
public sealed record PartyActionIntent(uint ActionId, SimCharacter Target, string Reason, PartyActionKind Kind = PartyActionKind.Explicit);

public interface IPartyCombatResolver
{
    bool OwnsRequiredActions => false;
    void ConfigurePartyAtStart(SimWorld world) { }
    bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out PartyCastPlan? plan);
    bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId);
    bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out PartySupportPlan? plan)
    { plan = null; return false; }
    bool TryPrepareRequiredAction(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, PartyActionIntent intent, out PartyCastPlan? plan)
    { plan = null; return false; }
    // Why the last TryPrepareRequiredAction returned false (diagnostics only).
    string? RequiredRefusal => null;
    // Seconds until the bot's job model can start its next weaponskill/spell, or null without a live model.
    double? GcdRemaining(SimPartyNpc source) => null;
    bool CanQueryOrdinaryActions(SimPartyNpc source) => true;
    bool RequiresMeleeTarget(SimPartyNpc source) => false;
    // Zero can mean a ready ability was deferred for range, weave fit or an assignment.
    double? NextAbilityReady(SimPartyNpc source) => null;
    // Diagnostic: the source model's state and ready keys, for an idle report (null without a model).
    string? DescribeModel(SimPartyNpc source) => null;
    bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, PartyCastPlan plan)
        => false;
    bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, PartyCastPlan plan) => true;
    void CancelPrepared(SimPartyNpc source, PartyCastPlan plan) { }
    bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, PartyCastPlan plan)
        => Resolve(world, source, target, preset, executionId);
}
