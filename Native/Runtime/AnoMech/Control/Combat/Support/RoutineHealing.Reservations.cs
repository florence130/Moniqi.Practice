#nullable enable
using System.Linq;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private sealed partial class RoutineHealing
    {
        private readonly record struct Limits(bool OpeningGcd, bool TwinGcd, Fight.P1SageReserve Sage,
            bool Flow, bool Excogitation, bool DirectCast, bool Physick, bool ObservedGroup, float? SecondFlare);

        private Limits Reservations(SimCharacter patient, bool opening, bool twins, Fight.P1SageReserve sage)
        {
            var observed = fight is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true };
            var defer = level90 && Source.ClassJob is 24 or 28 && fight?.DeferOpeningCure(World, patient, imminentRaidwide) == true;
            return new(opening, twins, sage, ReserveFlow(patient, twins), ReserveExcogitation(patient),
                defer || CoveredDive(patient), PendingCure(patient), observed, observed ? fight!.UntilSecondGigaflare(World) : null);
        }

        private bool ReserveFlow(SimCharacter patient, bool twins)
        {
            var stable = patient.Health > .3m * patient.MaxHealth;
            if (stable && Source.ClassJob == 28 && level90 && fight is { Phase: "P6", SourceOwnsP6Healing: true } &&
                fight.P6ReservedAetherflow(World, Source, Model) is > 0 and var stacks && Model.Resource("AETHERFLOW") <= stacks) return true;
            if (stable && runtime.ReserveSecondGigaflareFlow(Source, Model)) return true;
            return (stable || level90 && fight?.ReserveRoutineSoil(World) == true) && (!p6Healing || !twins) &&
                runtime.HoldsFinalSoilStack(Source, Model);
        }

        private bool ReserveExcogitation(SimCharacter patient)
        {
            if (Source.ClassJob != 28) return false;
            // HeelSwap owns the cooldown. Recitation must survive a routine heal above the trigger threshold.
            if (level90 && fight is { Phase: "P2", SourceOwnsActions: true } && fight.LogTime(World) is >= 0f and < 83f) return true;
            return runtime.LocalEncounter90 is { } local && patient.Health >= .50m * patient.MaxHealth &&
                local.AssignedHit(patient) is not { In: <= 5 };
        }

        private bool PendingCure(SimCharacter patient) => Source.ClassJob == 28 && level90 &&
            (fight is { Phase: "P2", UltimateEndSupportPlanned: true } && fight.LogTime(World) is >= 148.64f and < 161f ||
             fight is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } && fight.LogTime(World) is > 86f and < 109f) &&
            patient.Health > .5m * patient.MaxHealth && !imminentRaidwide && runtime.activeModelPlans.Values.Any(plan =>
                plan.Source.ClassJob == 24 && plan.Source.IsAlive() && plan.Healing && plan.Action.ActionId == 135 && ReferenceEquals(plan.Target, patient));

        private bool CoveredDive(SimCharacter patient)
        {
            if (!level90 || Source.ClassJob is not (24 or 28) || fight is not { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } ||
                fight.LogTime(World) is not (>= 30f and < 81f) || Core.EnemyActions.DamageCheck.IsTank(patient)) return false;
            if (!imminentRaidwide) return patient.Health > .5m * patient.MaxHealth && runtime.activeModelPlans.Values.Any(plan =>
                plan.Source != Source && plan.Source.IsAlive() && plan.Healing &&
                plan.Action.ActionId is 135 or 190 && ReferenceEquals(plan.Target, patient));
            var covered = runtime.activeModelPlans.Keys.Any(healer => healer != Source && healer.IsAlive() &&
                healer.ClassJob is 24 or 28 or 33 && healer.Proxy is { Exists: true, IsCasting: true } proxy &&
                healer.Casting.ActionId is 135 or 190 or 3610 && proxy.CastActionId == healer.Casting.ActionId &&
                healer.Casting.TargetId == patient.GameObjectId);
            return NidhoggRecovery.CoveredDiveHeal(fight.ObservesRaidwide(World, 3f), patient.Health / (decimal)patient.MaxHealth, covered);
        }
    }
}
