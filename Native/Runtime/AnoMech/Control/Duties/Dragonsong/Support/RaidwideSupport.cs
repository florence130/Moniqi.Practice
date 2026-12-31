#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using Role = AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Control.ClientCombatRuntime;
using P4Eyes = AnoMech.Scenarios.Dragonsong.P4Eyes;

namespace AnoMech.Control;

internal static class RaidwideSupport
{
    internal static SupportDecision BeforeRaidwide(SupportInput input, Fight fight)
    {
        var world = input.World;
        if (input.Source.ClassJob == 28)
        {
            if (fight is { Phase: "P2", SourceOwnsP1Support: true, Progression: { IsCurrent: true, Defeated: true } defeated })
            {
                var remaining = DragonsongRun.PhaseTwoInterlude - (world.Events.Elapsed - defeated.DefeatedAt);
                var next = input.Deployment(remaining);
                if (next.Complete) return next;
            }
            if (PrimeEyeHeal(input, fight) is { } recitation) return SupportDecision.Selected(recitation);
            if (fight.UntilSecondGigaflare(world) is > 4f and <= 11f and var lead &&
                world.Party.ActiveMembers().All(m => m.IsAlive() && m.Health > m.MaxHealth * .65))
            {
                var next = input.Deployment(lead - 4f);
                if (next.Complete) return next;
            }
        }
        if (fight.SanctityGroupRecovery(world))
        {
            var wounded = DragonsongRaidwideForecast.Sanctity(world);
            if (wounded.Length >= 2 && input.Group(wounded, split: true) is { } plan) return SupportDecision.Selected(plan);
        }
        return SupportDecision.Continue;
    }

    private static PartySupportPlan? PrimeEyeHeal(SupportInput input, Fight fight)
    {
        if (fight is not { Phase: "P4", SourceOwnsP1Support: true } || !fight.SoilReserved(input.World)) return null;
        var model = input.Model;
        const float at = P4Eyes.DragonsongP4EyesState.ColorsAt + Fight.EyeTankHealDelay;
        if (fight.LogTime(input.World) is not { } clock || clock < at - 4.5f || clock >= at - .4f ||
            !(input.Gcd >= .7 || clock >= at - 1.5f) || model.Resource("RECITATION") != 0 ||
            !(model.SecondsToNextCharge("cd_EXCOGITATION") <= at - clock)) return null;
        if (input.World.Party.Get(Role.OffTank) is not SimPartyNpc tank || !tank.IsAlive() ||
            tank.FindStatus(1220, input.Source.GameObjectId) != null) return null;
        return input.Prepare(model.Actions(16542).FirstOrDefault(a => OriginalP1ReferenceAction(a, false)));
    }

    internal static PartySupportPlan? ObservedRaidwide(SupportInput input, Fight fight)
    {
        var patients = DragonsongRaidwideForecast.EyesOrGigaflares(input.World, fight, out var flare);
        if (patients.Length == 0) return null;
        var model = input.Model;
        if (flare && patients.Length >= 2 && input.Source.ClassJob == 28 && model.Resource("RECITATION") == 0 &&
            input.CanWeave && model.SecondsToNextCharge("cd_INDOMITABILITY") <= 2f &&
            input.Prepare(model.Actions(16542).FirstOrDefault(a => OriginalP1ReferenceAction(a, false))) is { } prime) return prime;
        if (flare && input.Source.ClassJob == 24)
        {
            var (endangered, impact) = DragonsongRaidwideForecast.LastGigaflare(input.World, patients);
            if (endangered.Length > 0)
            {
                var plan = input.Group(endangered, true, impact, true) ?? input.Benediction(endangered[0], impact);
                if (plan != null) return plan;
            }
        }
        return input.Group(patients, split: flare);
    }

    internal static PartySupportPlan? Scheduled(SupportInput input, Fight fight)
    {
        var world = input.World;
        var model = input.Model;
        PartySupportPlan? Ready(uint id) => input.Prepare(model.Actions(id).FirstOrDefault(a => a.Ready));
        // Refill during meteors, then prepare the final moving Succor.
        if (input.Source.ClassJob == 28 && fight.Phase == "P2" && fight.LogTime(world) is { } time)
        {
            var setup = time is >= 135.8f and < 156.174f && model.Resource("AETHERFLOW") == 0 ? 166u :
                fight.UltimateEndSupportPlanned && time is >= 149.6f and <= 150.3f ? 7561u : 0u;
            if (setup != 0 && Ready(setup) is { } prepare) return prepare;
        }
        if (input.Source.ClassJob == 24 && fight.UltimateEndSupportPlanned && fight.LogTime(world) is >= 158f and < 164f &&
            DragonsongNumbers.Unmitigated("P2", 25534) is { } hit && world.Party.ActiveMembers().Any(m => m.IsAlive() &&
                m.Health + (long)m.ConfirmedShieldHp <= hit.LostFor(m) * (1 + Core.EnemyActions.IncomingDamage.Variance)) &&
            Ready(16534) is { } rapture) return rapture;
        foreach (var id in DragonsongRecovery.GroupHeals(input.Source.ClassJob, fight.UsesNidhoggHealerPair))
            if (fight.GroupHealApproaching(world, input.Source, id) && Ready(id) is { } plan) return plan;
        return null;
    }
}
