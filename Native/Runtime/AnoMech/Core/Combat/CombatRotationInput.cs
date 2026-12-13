using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

internal sealed class CombatRotationInput
{
    private readonly Dictionary<uint, float> abilityRetry = [];
    private readonly CombatInputDecisionClock clock = new();

    internal bool DecisionDue(float now) => clock.Due(now);

    internal bool TrySubmit(float now, Func<Func<CombatJobModelAction, bool>, CombatJobModelAction?> choose,
        Func<CombatJobModelAction, bool> submit, double? availableWeaveTime = null, double? modelRecovery = null,
        double? targetClosesIn = null)
    {
        clock.ObserveRecovery(now, availableWeaveTime ?? modelRecovery);
        bool Held(CombatJobModelAction action) => action.Kind == "ability" &&
            (abilityRetry.GetValueOrDefault(action.ActionId) > now || availableWeaveTime is { } remaining &&
             !CombatJobActionPolicy.WeaveFits(remaining, Math.Max(.7, action.CastSeconds)) &&
             !CombatJobActionPolicy.FinalShoha(action, targetClosesIn));
        for (int i = 0; i < 2; i++)
        {
            if (choose(Held) is not { } action) break;
            if (submit(action)) return true;
            if (action.Kind != "ability")
            {
                // An unavailable proc can be selected repeatedly while a legal filler is ready.
                // During recast keep the GCD reserved. At zero ask the same job priority for
                // another GCD and require that button to pass the normal submission checks.
                var remaining = availableWeaveTime ?? modelRecovery;
                if (remaining is not (<= 0) || !double.IsFinite(remaining.Value) || i != 0) return false;
                var alternate = choose(candidate => candidate.Kind == "ability" ||
                    candidate.ActionId == action.ActionId || Held(candidate));
                return alternate != null && alternate.Kind != "ability" && alternate.ActionId != action.ActionId && submit(alternate);
            }
            abilityRetry[action.ActionId] = now + 1f;
        }
        return false;
    }
}
