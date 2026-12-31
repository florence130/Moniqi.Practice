#nullable enable
using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

internal readonly record struct CombatHealthChange(uint Delta, uint Health)
{
    internal static CombatHealthChange Verify(ICombatResolutionTransport transport, CombatActorState before,
        uint amount, uint applied, bool healing, string failure)
    {
        var expected = healing ? Math.Min(amount, before.MaxHealth - before.Health) : before.BoundedDamage(amount);
        var health = healing ? before.Health + expected : before.Health - expected;
        if (applied != expected || !transport.TryRead(before.Token, out var after, out _) || after?.Health != health)
            throw new InvalidOperationException(failure);
        return new(applied, health);
    }
}

// A quote belongs to one actor life and one execution. Keep numeric evidence and any
// pending barrier on the quote so that skipping a recipient cannot shift them to another.
internal readonly record struct SettlementTarget(CombatActorState Actor, uint Amount, Guid Execution,
    CombatDamageAdmissionQuote? Admission, IReadOnlyDictionary<string, decimal>? ReferenceSteps,
    CombatHitResult? Hit, CombatNativeHealerBarrierPlan? Barrier)
{
    internal CombatDamageAdmissionQuote? Blocked =>
        Admission is { Decision.State: not CombatDamageAdmissionState.Allowed } ? Admission : null;

    internal uint DisplayAmount => Admission != null && Actor.PracticeProtected ? 0 : Amount;

    internal CombatHealthChange Apply(ICombatResolutionTransport transport, string failure)
    {
        var delta = Admission == null
            ? transport.ApplyHealing(Actor.Token, Amount)
            : CombatDamageAdmission.Apply(transport, Admission, Amount, Execution);
        return CombatHealthChange.Verify(transport, Actor, Amount, delta, Admission == null, failure);
    }
}
