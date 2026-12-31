#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using Role = AnoMech.Core.Game.Party.PartyRole;
using Boss = AnoMech.Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId;
using static AnoMech.Control.ClientCombatRuntime;

namespace AnoMech.Control;

internal static class ScholarSupport
{
    internal static PartySupportPlan? Select(SupportInput input, Fight fight, bool fifthPhase)
    {
        if (fight is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            fight.LogTime(input.World) is { } time && input.CanWeave && Nidhogg(input, time) is { } plan) return plan;
        return fifthPhase || fight.FinalChainOpening(input.World) ? Chain(input, fight) : null;
    }

    private static PartySupportPlan? Nidhogg(SupportInput input, float clock)
    {
        var world = input.World;
        var source = input.Source;
        var model = input.Model;
        var readiness = new CombatJobReadiness(model);
        var tank = world.Party.Get(Role.MainTank);
        SimCharacter target = source;
        uint id;
        if (clock is >= 27f and < 30.3f && model.Actions(25868).Any(action => OriginalP1ReferenceAction(action, false)))
            id = 25868; // Cover the first two jump waves and their tower soaks.
        else if (clock is >= 37f and < 43f && readiness.HasFairy)
            id = 16545; // Seraph covers the second and third jump waves.
        else if (clock is >= 39.8f and < 46.8f or >= 51.2f and < 57.9f &&
                 readiness.HasSeraph &&
                 world.Party.ActiveMembers().Count(member => member.IsAlive() && member.FindStatus(1917, source.GameObjectId) == null) >= 3)
            id = 16546;
        else if (clock is >= 30f and < 36f or >= 71f and < 84f &&
                 world.Party.ActiveMembers().Count(member => member.IsAlive() && member.MaxHealth > 0 && member.Health < .85m * member.MaxHealth) >= 2 &&
                 readiness.HasFairy &&
                 model.Actions(16543).Any(action => OriginalP1ReferenceAction(action, false)))
            id = 16543;
        else if (clock is >= 90f and < 101f && model.Resource("AETHERFLOW") == 0 &&
                 readiness.HasFairy &&
                 model.Actions(3587).Any(action => OriginalP1ReferenceAction(action, false)))
            id = 3587;
        else if (clock is >= 4f and < 14f or >= 60f and < 66f or >= 85f and < 102f &&
                 tank is { MaxHealth: > 0 } && tank.IsAlive() && model.Resource("FAERIE_GAUGE") >= 10 &&
                 model.Resource("FEY_UNION") == 0 && readiness.HasFairy)
        {
            id = 7437;
            target = tank;
        }
        else return null;
        return Fairy(input, id, target);
    }

    internal static PartySupportPlan? TowerShield(SupportInput input, float windowRemaining)
    {
        if (input.Source.ClassJob != 28 || !input.CanWeave) return null;
        var readiness = new CombatJobReadiness(input.Model);
        var id = readiness.HasSeraph && input.World.Party.ActiveMembers().Count(m =>
            m.IsAlive() && m.FindStatus(1917, input.Source.GameObjectId) == null) >= 3 ? 16546u :
            windowRemaining > 4.5f && readiness.HasFairy ? 16545u : 0u;
        return id == 0 ? null : Fairy(input, id, input.Source);
    }

    private static PartySupportPlan? Fairy(SupportInput input, uint id, SimCharacter target)
    {
        var selected = input.Model.Actions(id).FirstOrDefault(a => a.ActionId == id && OriginalP1ReferenceAction(a, false));
        if (selected == null) return null;
        var world = input.World;
        var source = input.Source;
        var context = world.DamageContext;
        var phase = Fight.Of(world);
        var generation = phase?.PhaseGeneration;
        return input.Prepare(selected, target, validAtRelease: () => ReferenceEquals(Fight.Of(world), phase) &&
            phase?.PhaseGeneration == generation && world.DamageContext == context && source.IsAlive() && target.IsAlive());
    }

    private static PartySupportPlan? Chain(SupportInput input, Fight fight)
    {
        var world = input.World;
        var source = input.Source;
        var model = input.Model;
        var final = fight.Phase == "P7";
        if (!final && fight.PartyPlanHolds(world, source, source.ClassJob, 7436) != false)
        {
            // One missed first-return weave can still share the live BRD/DRG burst. Limit drift
            // to three GCDs after the reservation so Chain can return inside the next P6 slot.
            if (fight.LogTime(world) is not { } now ||
                Fight.PartyPlanHold("P5", now - 7.5f,
                    Fight.PartyPlanSeatOf(world, source), source.ClassJob, 7436) != false ||
                !source.ActiveStatuses.Any(status => status.IsActive && status.RemainingTime > 0 && status.StatusId is 141 or 2964 or 786)) return null;
        }
        var gcd = CombatJobActionPolicy.GcdRemaining(model);
        var king = final ? Boss.DragonKingThordan :
            Boss.KingThordanP5;
        if (!(final && gcd == 0) && !CombatWeave90.Fits("SCH", "CHAIN_STRATAGEM", gcd) ||
            world.Party.AllMembers().Any(member => member.IsAlive() && member.Health <= (final ? .5m : .3m) * member.MaxHealth) ||
            DragonsongPartyCombat.Target(world, source) is not { } boss || boss.BNpcBaseId != king ||
            model.Actions(7436).FirstOrDefault(a => a.Key == "CHAIN_STRATAGEM" && a.Ready) is not { } chain ||
            !CombatAttackTarget.CanSubmit(chain, input.Metadata(7436), source.Position,
                source.HitboxRadius, boss.Position, boss.HitboxRadius, false)) return null;
        return input.Prepare(chain, boss, healing: false);
    }
}
