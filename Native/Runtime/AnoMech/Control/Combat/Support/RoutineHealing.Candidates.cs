#nullable enable
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private sealed partial class RoutineHealing
    {
        private PartySupportPlan? ChooseHeal(SimCharacter[] injured, CombatActorToken recipient, Limits limits)
        {
            var patient = injured[0];
            var group = patient is not SimEnemy && (adaptive ? injured.Count(m => m is not SimEnemy) : injured.Length) >= 3;
            var keys = HealingPriorities.For(Source.ClassJob, group, adaptive && limits.OpeningGcd && limits.TwinGcd);
            var actions = Model.SupportActions(keys);
            foreach (var key in keys)
            {
                if (Reserved(key, limits)) continue;
                var resolved = actions.FirstOrDefault(raw => raw.Key == key)?.ResolvedKey ?? key;
                var candidate = actions.FirstOrDefault(a => a.Key == resolved && a.Ready);
                if (candidate == null || !Allowed(candidate, patient, recipient, limits)) continue;
                if (adaptive && !Reachable(candidate, injured)) continue;
                if (runtime.DeferScholarSpell(Source, patient, candidate.ActionId)) continue;
                var plan = input.Prepare(candidate, patient, observedGroup: limits.ObservedGroup);
                if (plan != null || !adaptive) return plan;
            }
            return null;
        }

        private bool Reserved(string key, Limits limits)
        {
            if (limits.Excogitation && key == "EXCOGITATION" || limits.Physick && key == "PHYSICK") return true;
            if (limits.DirectCast && key is "PHYSICK" or "CURE_II" or "CURE") return true;
            if (key == "AFFLATUS_SOLACE" && runtime.HoldLastGroupLily(Source, Model, float.PositiveInfinity)) return true;
            if (key is "EXCOGITATION" or "LUSTRATE" or "INDOMITABILITY")
            {
                if (limits.SecondFlare is > -4f and <= 19f) return true;
                var free = runtime.LocalEncounter90 != null && key != "LUSTRATE" && Model.Resource("RECITATION") > 0;
                if (limits.Flow && !free) return true;
            }
            if (limits.SecondFlare is > 2.5f and <= 19f && key == "AFFLATUS_RAPTURE" && Model.Resource("LILLIES") <= 2) return true;
            var area = key switch { "SUCCOR" => 186u, "INDOMITABILITY" => 3583u, "AFFLATUS_RAPTURE" => 16534u, _ => 0u };
            return area != 0 && runtime.LocalEncounter90?.DeferAreaRecovery(Source, area, float.PositiveInfinity) == true;
        }

        private bool Allowed(CombatJobModelAction action, SimCharacter patient, CombatActorToken recipient, Limits limits)
        {
            if (limits.Sage.Holds(action.ActionId)) return false;
            if (deadlineDamage && patient.Health > .3m * patient.MaxHealth && action.Kind != "ability") return false;
            if (!limits.TwinGcd || !limits.OpeningGcd)
            {
                if (action.Kind != "ability" || action.CooldownKey == "cd_GCD" || action.SecondaryCooldownKey == "cd_GCD") return false;
                if (!limits.OpeningGcd && !CanWeaveP1Support(input.Gcd, runtime.P1SupportDowntime())) return false;
            }
            if (patient is SimEnemy && input.Metadata(action.ActionId)?.CanTargetAlly != true) return false;
            return !Model.EffectActive(action, recipient);
        }

        private bool Reachable(CombatJobModelAction action, SimCharacter[] injured)
        {
            if (!PartyRecovery.Fits(action, Source, World.Events.Elapsed, float.PositiveInfinity) ||
                input.Metadata(action.ActionId) is not { } row) return false;
            if (!action.AoeHeal) return PartyRecovery.Reaches(Source, injured[0], row);
            if (!row.IsSelfCenteredCircle) return true;
            return Vector3.Distance(Source.Position, injured[0].Position) <= row.EffectRange &&
                injured.Count(m => m is not SimEnemy && Vector3.Distance(Source.Position, m.Position) <= row.EffectRange) >= 2;
        }
    }
}
