#nullable enable
using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    private sealed record PendingShieldBreak(CombatOwnedShieldPlan Plan, IReadOnlyList<CombatConfirmedShieldBreak> Receipts);
    private readonly Dictionary<(Guid Execution, CombatActorToken Target), PendingShieldBreak> pendingShieldBreaks = [];
    private readonly HashSet<(Guid Execution, CombatActorToken Target)> confirmedShieldBreaks = [];
    private readonly Dictionary<Guid,CombatConfirmedShieldBreak> confirmedShieldReceipts=[];
    public event Action<CombatConfirmedShieldBreak>? ShieldBroken;

    public void ConfirmShieldConsumption(Guid executionId, CombatOwnedShieldPlan plan)
    {
        var key = (executionId, plan.Target);
        if (confirmedShieldBreaks.Contains(key) || !pendingShieldBreaks.TryGetValue(key, out var pending)) return;
        if (pending.Plan != plan || !Ready || !TryRead(plan.Target, out _, out _))
            throw new InvalidOperationException("A shield-break confirmation no longer matches its owned native consumption.");
        pendingShieldBreaks.Remove(key);
        confirmedShieldBreaks.Add(key);
        foreach (var receipt in pending.Receipts){confirmedShieldReceipts.Add(receipt.ReceiptId,receipt);ShieldBroken?.Invoke(receipt);}
    }
}
