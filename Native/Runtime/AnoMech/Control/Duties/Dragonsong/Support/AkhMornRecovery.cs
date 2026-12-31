#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private PartySupportPlan? PrepareAkhMornRecovery(SupportInput input, float remaining)
    {
        if (remaining <= 0 || transport == null) return null;
        if (ScholarSupport.TowerShield(input, remaining) is { } shield) return shield;
        var patients = TowerForecast.Observe(input.World, remaining, ShieldAt);
        var tanks = patients.Where(p => p.NeedsTankHeal(input.Source.ClassJob, remaining)).ToArray();
        if (tanks.Length != 0)
        {
            var first = tanks[0];
            if (first.Ratio < .70 && TowerExcogitation(input, first.Member, remaining) is { } excogitation) return excogitation;
            if (first.NeedsBenediction(remaining) && input.Benediction(first.Member, Math.Max(1.2f, remaining)) is { } rescue)
                return rescue;
        }
        if (remaining > 1.35f && TowerGroupRecovery(input, patients, tanks, remaining) is { } group) return group;
        // Share the two tanks unless the more injured one needs overlapping casts.
        foreach (var tank in tanks.OrderBy(t => t.Ratio >= .32 && CoveredByOtherHealer(input.Source, t.Member)))
            if (input.Direct(tank.Member, Math.Max(3.5f, remaining)) is { } heal) return heal;
        return null;
    }

    private static PartySupportPlan? TowerGroupRecovery(SupportInput input, TowerForecast.Patient[] patients,
        TowerForecast.Patient[] tanks, float remaining)
    {
        // Side towers can be farther apart than a group heal's radius. Check the local tower first.
        var deadline = Math.Max(3.5f, remaining);
        var local = patients.Where(p => p.NeedsLocalHeal(input.Source)).Select(p => p.Member).ToArray();
        if (local.Length >= 2 && (tanks.Length == 0 || tanks[0].Ratio >= .50 || local[0].Health < local[0].MaxHealth * .42m) &&
            input.Group(local, split: true, deadline: deadline) is { } heal) return heal;
        var party = patients.Where(p => p.NeedsPartyHeal).Select(p => p.Member).ToArray();
        if (party.Length < 3 || tanks.Length != 0 && tanks[0].Ratio < .66 && party[0].Health >= party[0].MaxHealth * .44m) return null;
        return input.Group(party, split: true, deadline: deadline);
    }

    private PartySupportPlan? TowerExcogitation(SupportInput input, SimCharacter tank, float remaining)
    {
        var source = input.Source;
        var model = input.Model;
        // Prime Excogitation on the move without borrowing Soil or the next deployment.
        if (source.ClassJob != 28 || remaining <= 2.8f || source.MoveDestination == null && model.Resource("RECITATION") <= 0 ||
            Fight.Of(input.World)?.UntilSecondGigaflare(input.World) is not > 101f ||
            model.Resource("AETHERFLOW") != 0 && !HoldsFinalSoilStack(source, model) ||
            model.Resource("EXCOGITATION") != 0 || tank.FindStatus(1220, source.GameObjectId) != null ||
            !(model.SecondsToNextCharge("cd_EXCOGITATION") <= 0) || input.Metadata(7434) is not { CanTargetParty: true } row ||
            !RecoveryTarget.InRange(source, tank, row)) return null;
        var primed = model.Resource("RECITATION") > 0;
        var action = model.Actions(primed ? 7434u : 16542u).FirstOrDefault(a => OriginalP1ReferenceAction(a, false));
        return input.Prepare(action, primed ? tank : source);
    }

    private bool CoveredByOtherHealer(SimPartyNpc source, SimCharacter tank) =>
        activeModelPlans.Values.Any(plan => plan.Source != source && plan.Source.IsAlive() && plan.Healing && ReferenceEquals(plan.Target, tank) &&
            plan.Action.ActionId is 135 or 130 or 140 or 3570 or 16531 or 185 or 189 or 190 or 3610 or 3594) ||
        game.World.Party.ActiveMembers().OfType<SimPartyNpc>().Any(other => other != source && other.IsAlive() &&
            other.ClassJob is 24 or 28 or 33 or 40 && other.Casting.IsCasting &&
            other.Casting.TargetId == tank.GameObjectId &&
            other.Casting.ActionId is 135 or 130 or 185 or 190 or 3610);
}
