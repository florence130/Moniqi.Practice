#nullable enable
using System;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // Official SMN guide: the 400-potency heal precedes the 30s watch. Status 2704
    // becomes 2705 below 75% or at expiry, not on dispel. Only one per source:
    // successive Phoenix windows are farther apart than the entire effect.
    private sealed record RekindleWatch(CombatActorToken Target, CombatResolutionResult Parent,
        double Expires, uint Tick, double? Triggered = null, int Ticks = 0);
    private RekindleWatch? rekindle;

    private void AttachRekindle(CombatActorToken target, CombatResolutionResult receipt, CombatNumericProfile numeric, CombatAiBonus bonus)
    {
        if (!selectedSummoner || receipt.ActionId != 25830 || transport is not ICombatPeriodicTransport effects) return;
        var tick = CombatSourceHealingCalculator.Calculate(200, numeric);
        if (!tick.Supported) throw new InvalidOperationException(tick.Reason);
        ClearRekindle();
        if (effects.AddPeriodicStatus(source, target, 2704, 30))
            rekindle = new(target, receipt, snapshot.GetProperty("time").GetDouble() + 30, bonus.Healing(tick.Baseline));
    }

    private void AdvanceRekindle()
    {
        if (rekindle is not { } watch || transport is not ICombatPeriodicTransport effects) return;
        if (!transport.TryRead(watch.Target, out var target, out _) || target is not { Alive: true, Hostile: false } ||
            effects.PeriodicStatusState(source, watch.Target, watch.Triggered == null ? (ushort)2704 : (ushort)2705)
                is CombatPeriodicStatusState.Removed or CombatPeriodicStatusState.Missing)
        {
            ClearRekindle();
            return;
        }
        var now = snapshot.GetProperty("time").GetDouble();
        if (watch.Triggered == null)
        {
            if (now < watch.Expires && 4L * target.Health >= 3L * target.MaxHealth) return;
            effects.RemovePeriodicStatus(source, watch.Target, 2704);
            var start = Math.Min(now, watch.Expires);
            if (!effects.AddPeriodicStatus(source, watch.Target, 2705, (float)Math.Max(.001, start + 15 - now)))
            {
                rekindle = null;
                return;
            }
            rekindle = watch = watch with { Triggered = start };
        }
        // Three-second reference cadence; the live server tick phase is not known.
        while (watch.Ticks < 5 && now + 1e-6 >= watch.Triggered.Value + 3 * (watch.Ticks + 1))
        {
            rekindle = watch = watch with { Ticks = watch.Ticks + 1 };
            if (!ApplyDerivedRecovery(watch.Parent, watch.Target, watch.Tick, effects,
                "smn-rekindle-reference", "Undying Flame periodic recovery")) break;
        }
        if (watch.Ticks == 5) ClearRekindle();
    }

    private void ClearRekindle()
    {
        if (rekindle is { } watch && transport is ICombatPeriodicTransport effects)
            effects.RemovePeriodicStatus(source, watch.Target, watch.Triggered == null ? (ushort)2704 : (ushort)2705);
        rekindle = null;
    }
}
