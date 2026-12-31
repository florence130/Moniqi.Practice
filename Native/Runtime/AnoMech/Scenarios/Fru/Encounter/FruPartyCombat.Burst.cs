using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private IReadOnlyList<FruPartyProfile.Input> PlanCarriedBurstInputs(float now)
    {
        var inputs = FruPartyProfile.Instance.Inputs(EdenPhase.Usurper);
        var planned = inputs.ToArray();
        foreach (var seat in inputs.Select((input, index) => (input, index)).GroupBy(row => row.input.Seat))
        {
            if (world.Party.Get(Owner(seat.Key)) is not { } actor || actor.Proxy is not { Level: 100 } proxy ||
                proxy.ClassJob is not (24 or 30 or 32 or 35 or 38) || !FruRecordedParty.Matches(seat.Key, proxy.ClassJob) ||
                !models.TryGetValue(actor, out var model) || model.Faulted) continue;
            AdvanceModel(actor, model, now);
            if (model.Faulted) continue;
            var requests = seat.ToArray();
            var times = CombatRaidBurstPlanner.CarryLevel100Recasts(proxy.ClassJob,
                requests.Select(r => (r.input.Action, r.input.TimeMs)).ToArray(), model.SingleUseCooldown);
            for (int i = 0; i < requests.Length; i++)
            {
                var input = requests[i].input;
                // The carried Lucid recast comes up on the last offensive GCD before
                // Diamond Dust. Weave it in downtime after Medica lands. Thin Air
                // stays in its original weave and the heal still precedes the cones.
                var time = (seat.Key, input.Action, input.TimeMs) switch
                {
                    (PartyRole.RegenHealer, 7562, 29196) => 35600,
                    (PartyRole.RegenHealer, 37010, 32541) => 33200,
                    _ => times[i]
                };
                planned[requests[i].index] = input with { TimeMs = time };
            }
        }
        var carried = hasNinjaRotation ? NinjaPlans.AlignUsurperReturns(planned) : planned;
        return carried.OrderBy(input => input.TimeMs).ToArray();
    }
}
