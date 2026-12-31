#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Combat;

public sealed record CombatActorState(CombatActorToken Token, bool LocalPlayer, bool PartyMember, bool Hostile, bool Alive,
    bool Targetable, bool PracticeProtected, uint Health, uint MaxHealth, Vector3 Position, float Rotation, float HitboxRadius)
{
    public uint HealthFloor { get; init; }
    internal bool TimersHeld { get; init; }
    internal bool ResurrectionLocked { get; init; }
    internal long LifeRevision { get; init; }

    // Mirror SimCharacter.ApplyDamage on this exact actor snapshot. A phase
    // label or rotation window has no bearing on the target's HP floor.
    internal uint BoundedDamage(uint amount) =>
        PracticeProtected ? 0 : Math.Min(amount, Health - Math.Min(Health, HealthFloor));
}
public enum CombatResolutionFormula { PhysicalDamage, CasterDamage, Level90DirectHealing, HistoricalDirectHealing, IncomingDamage }
public enum CombatComboMarker { None, Starter, Continuation }
public sealed record CombatModifierContext(bool Complete, string Evidence, bool Critical = false, bool DirectHit = false, decimal Variance = 1m,
    decimal ExtraDamageMultiplier = 1m, string ExtraDamageMultiplierSource = "");
public sealed record CombatDeliverySpec(ushort SpellId, float AnimationLock, byte AnimationVariation, byte Flags,
    byte AttackType, string Evidence, CombatComboMarker ComboMarker = CombatComboMarker.None);
public sealed record CombatTargetRules(bool CanTargetAlly, float? DynamicRange, string Evidence);
public sealed record CombatResolutionRequest(Guid ExecutionId, CombatActorToken Source, CombatActorToken Target, uint ActionId,
    CombatNumericProfile? Profile, IReadOnlyDictionary<uint, int> GlobalNumbers, CombatResolutionFormula Formula,
    CombatModifierContext? Modifiers, CombatDeliverySpec Delivery, CombatTargetRules? TargetRules = null,
    ushort SourceSequence = 0, bool ExclusiveResponseOwnership = false, uint? ActiveComboActionId = null,
    CombatActionSpec? NpcActionDefinition = null, IncomingDamageInput? IncomingDamage = null,
    IReadOnlyCollection<string>? CoveredSecondaryEffects = null,CombatLethalProtectionApplicability LethalProtection=CombatLethalProtectionApplicability.Unknown,
    CombatMnk100Context? ActualMnk100 = null);
public sealed record CombatResolutionResult(Guid ExecutionId, string State, string Reason, uint NominalAmount = 0, uint AppliedDelta = 0,
    uint HealthBefore = 0, uint HealthAfter = 0, uint GlobalSequence = 0, bool ResponseEmissionStarted = false,
    string FormulaRevision = "", string Calibration = "unsupported", bool NativeValidated = false,
    uint ActionId = 0, uint SourceEntityId = 0, uint TargetEntityId = 0,
    IReadOnlyDictionary<string, decimal>? CalculationSteps = null, uint ShieldAbsorbed = 0, uint ShieldRemaining = 0,
    Guid? ParentExecutionId = null,uint ParentGlobalSequence = 0,uint NativeEmitterEntityId=0)
{
    // Local response address for the original model press. ExecutionId, not this
    // wrapping number, is the peer's exactly-once settlement identity.
    internal ushort IssuedSequence { get; init; }
    internal CombatJobConfirmedAction? ConfirmedAction { get; init; }
}
public sealed record CombatIncomingBatchPresentation(CombatActorToken AnimationTarget,Vector3 Position,float Rotation,string Evidence);
public sealed record CombatIncomingBatchRequest(Guid ExecutionId, CombatActorToken Source, uint ActionId,
    CombatDeliverySpec Delivery, IReadOnlyList<CombatResolutionRequest> Targets, IReadOnlyList<CombatActorToken>? VisualTargets = null, CombatIncomingBatchPresentation? Presentation = null);
public sealed record CombatIncomingBatchTargetResult(byte TargetIndex, CombatActorToken Target, CombatResolutionResult Result);
public sealed record CombatIncomingBatchResult(Guid ExecutionId, string State, string Reason, uint GlobalSequence,
    bool ResponseEmissionStarted, IReadOnlyList<CombatIncomingBatchTargetResult> Targets);

public interface ICombatResolutionTransport
{
    bool IsFrameworkThread { get; }
    bool Ready { get; }
    bool TryRead(CombatActorToken token, out CombatActorState? actor, out string reason);
    uint Emit(CombatActorToken source, ActionEffectData action);
    uint ApplyDamage(CombatActorToken target, uint amount, uint actionId);
    uint ApplyDamage(CombatActorToken source, CombatActorToken target, uint amount, uint actionId, Guid executionId)
        => ApplyDamage(target, amount, actionId);
    uint ApplyHealing(CombatActorToken target, uint amount);
    void Confirm(CombatActorToken target, uint sequence, byte targetIndex, uint health);
}
