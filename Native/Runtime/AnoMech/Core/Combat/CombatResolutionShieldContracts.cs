using System;
namespace AnoMech.Core.Combat;

public sealed record CombatOwnedShieldPlan(CombatActorToken Target, uint TotalBefore, CombatShieldPreview Preview);
public sealed record CombatConfirmedShieldBreak(Guid ReceiptId, Guid ExecutionId, Guid OriginalBarrierExecution, CombatActorToken Source,
    CombatActorToken Target, uint StatusId, uint Absorbed,double WorldTime=double.NaN)
{
    internal double? RoomExpiry { get; init; }
}

public interface ICombatShieldTransport
{
    bool TryPrepareShield(CombatActorToken target, uint expectedShield, uint beforeShieldDamage, out CombatOwnedShieldPlan? plan, out string reason);
    bool ShieldPlanCurrent(CombatOwnedShieldPlan plan, out string reason);
    bool ConsumeShield(Guid executionId, CombatOwnedShieldPlan plan, out string reason);
    void ConfirmShieldConsumption(Guid executionId, CombatOwnedShieldPlan plan) { }
    void MarkShieldUncertain(Guid executionId, CombatOwnedShieldPlan plan);
}
