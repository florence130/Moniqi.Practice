using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal EnemyDamageAbsorption? PrepareEncounterShieldAbsorption(SimCharacter recipient, uint amount)
    {
        if (!ShieldReady(out _) || !TryBind(recipient, out var target)) return null;
        var total = exactShields.Snapshot(ShieldActor(target!)).Aggregate(0u, (sum, entry) => checked(sum + entry.RemainingHp));
        if (!TryPrepareShield(target!, total, amount, null, "", out var plan, out var reason,
                reconcileDisplay: UsesLevel80Rules || UsesLevel90Rules || UsesLevel100Rules) || plan == null)
        {
            var statuses = string.Join(",", recipient.ActiveStatuses.Where(s => IsShieldStatus(s.StatusId)).Select(s => s.StatusId));
            var ledger = string.Join(",", exactShields.Snapshot(ShieldActor(target!)).Select(s => $"{s.Key.StatusId}={s.RemainingHp}"));
            DiagnosticLog.Warn($"[EncounterShield] target={recipient.EntityId:X} hit={amount} logical=[{statuses}] ledger=[{ledger}] reason={reason}");
            return null;
        }
        // No layers means no consumption transaction or break callback. Still
        // validate the preview at release, including a shield applied meanwhile.
        if (plan.Preview.Entries.Count == 0)
            return new(amount, () => ShieldPlanCurrent(plan, out _), _ => true, _ => { }, _ => { }, 0);
        return new(amount - plan.Preview.Absorbed, () => ShieldPlanCurrent(plan, out _),
            execution => ConsumeShield(execution, plan, out _),
            execution => ConfirmShieldConsumption(execution, plan), execution => MarkShieldUncertain(execution, plan),
            plan.Preview.Absorbed);
    }
}
