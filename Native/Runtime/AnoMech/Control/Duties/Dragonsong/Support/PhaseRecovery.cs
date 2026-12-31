#nullable enable
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using Role = AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Control.ClientCombatRuntime;

namespace AnoMech.Control;

internal static class PhaseRecovery
{
    internal static PartySupportPlan? Select(SupportInput input, Fight fight, SimCharacter? mightTank)
    {
        if (!fight.SourceOwnsP1Support || fight.LogTime(input.World) is not { } time) return null;
        if (fight.Phase == "P5" && fight.SourceOwnsActions && input.Source.ClassJob is 24 or 28)
            return HeavenlyHeel(input, fight, time);
        if (fight.Phase == "P3" && fight.SourceOwnsActions && input.Source.ClassJob == 24)
            return Nidhogg(input, time);
        if (fight.Phase != "P2") return null;
        if (input.Source.ClassJob == 28 && fight.SourceOwnsActions) return OpeningExcogitation(input, time);
        if (input.Source.ClassJob != 24) return null;
        if (time is >= 121f and < 144f && fight.SourceOwnsActions) return CometRunners(input);
        if (time is >= 12f and < 20f) return OpeningMights(input, time);
        if (time is >= 76f and <= 86f && mightTank is { MaxHealth: > 0 } && mightTank.IsAlive() &&
            mightTank.Health + (long)mightTank.ConfirmedShieldHp < mightTank.MaxHealth * .75)
            return input.Direct(mightTank);
        return null;
    }

    internal static PartySupportPlan? AncientQuaga(SupportInput input, Fight? fight, SimCharacter[] injured)
    {
        if (input.Source.ClassJob != 24 || fight is not { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true }) return null;
        var patient = injured[0];
        var casters = input.World.Children.OfType<SimEnemy>().Where(e => e.IsAlive() &&
            e.Proxy is { IsCasting: true, CastActionId: DragonsongConstants.ActionId.AncientQuaga });
        // Holmgang can leave a tank on one HP after Bladedance. Treat that tank first.
        if (Core.EnemyActions.DamageCheck.IsTank(patient) && patient.Health + (long)patient.ConfirmedShieldHp < patient.MaxHealth * .30 &&
            casters.FirstOrDefault(e => e.IsActive) is { } king &&
            input.Direct(patient, king.Casting.Total - king.Proxy!.CurrentCastTime) is { } direct) return direct;
        if (fight.PartyPlanHolds(input.World, input.Source, 24, 3571) != false || casters.FirstOrDefault(e => e.Targetable) is not { } quaga ||
            !(quaga.Casting.Total - quaga.Proxy!.CurrentCastTime > .8f) || input.Metadata(3571) is not { EffectRange: > 0 } area ||
            !(Vector3.Distance(input.Source.Position, quaga.Position) <= area.EffectRange + quaga.HitboxRadius) ||
            !injured.Any(m => !Core.EnemyActions.DamageCheck.IsTank(m) && m.Health + (long)m.ConfirmedShieldHp < .7m * m.MaxHealth &&
                Vector3.Distance(input.Source.Position, m.Position) <= area.EffectRange)) return null;
        return input.Prepare(input.Model.Actions(3571).FirstOrDefault(a => a.Ready), quaga, healing: false);
    }

    private static PartySupportPlan? CometRunners(SupportInput input)
    {
        var marked = input.World.Party.ActiveMembers().Where(member => member.IsAlive() && member.MaxHealth > 0 &&
            member.FindStatus(DragonsongConstants.StatusId.Prey) is { Hidden: false } &&
            member.Health + (long)member.ConfirmedShieldHp < .65m * member.MaxHealth)
            .OrderBy(member => (member.Health + (long)member.ConfirmedShieldHp) / (decimal)member.MaxHealth);
        foreach (var runner in marked)
            if (input.Direct(runner) is { } heal) return heal;
        return null;
    }

    private static PartySupportPlan? Nidhogg(SupportInput input, float time)
    {
        if (time is >= 27f and < 33f)
            return GroundField(input, 25862, input.World.Coordinates.ToGlobal(Vector3.Zero));
        var tank = input.World.Party.Get(Role.MainTank);
        if (tank == null || !tank.IsAlive()) return null;
        if (time is >= 1.5f and < 8f or >= 78f and < 99f && tank.Proxy is { Exists: true } proxy &&
            GroundField(input, 3569, proxy.Position) is { } asylum) return asylum;
        return time is >= 84.1f and < 98f && tank.MaxHealth > 0 &&
            tank.Health + (long)tank.ConfirmedShieldHp < tank.MaxHealth * .55 ? input.Direct(tank) : null;
    }

    private static PartySupportPlan? GroundField(SupportInput input, uint id, Vector3 position)
    {
        if (!input.CanWeave || input.Source.Proxy is not { Exists: true } caster ||
            CombatGroundEffectRules.Embedded.Placement("WHM", id, 90) is not { } rule ||
            input.Metadata(id) is not { CastType: 7 } || !(Vector3.Distance(caster.Position, position) <= rule.PlacementRange)) return null;
        var action = input.Model.Actions(id).FirstOrDefault(a => a.Key == rule.PlacementKey && OriginalP1ReferenceAction(a, false));
        return input.Prepare(action, ground: position);
    }

    private static PartySupportPlan? OpeningExcogitation(SupportInput input, float time)
    {
        var model = input.Model;
        if (time is not (>= 1.2f and < 11.5f) || !input.CanWeave || input.World.Party.Get(Role.MainTank) is not { } tank ||
            !tank.IsAlive() || tank.FindStatus(1220, input.Source.GameObjectId) != null || model.Resource("EXCOGITATION") != 0 ||
            model.Cooldowns.Find("cd_EXCOGITATION") is not { Charges: > 0 }) return null;
        var primed = model.Resource("RECITATION") > 0;
        var prime = !primed && model.Actions(16542).Any(a => OriginalP1ReferenceAction(a, false));
        if (!prime && !primed && model.Resource("AETHERFLOW") <= 1) return null;
        var action = model.Actions(prime ? 16542u : 7434u).FirstOrDefault(a => OriginalP1ReferenceAction(a, false));
        return input.Prepare(action, prime ? input.Source : tank);
    }

    private static PartySupportPlan? OpeningMights(SupportInput input, float time)
    {
        if (input.World.Party.Get(Role.MainTank) is not { MaxHealth: > 0 } tank || !tank.IsAlive()) return null;
        var hp = tank.Health + (long)tank.ConfirmedShieldHp;
        if (hp < tank.MaxHealth * .52 && input.Prepare(input.Model.Actions(140).FirstOrDefault(a => a.Ready && a.AbsoluteHealing), tank) is { } full)
            return full;
        if (hp < tank.MaxHealth * .75 && input.Direct(tank) is { } heal) return heal;
        if (time >= 15.8f || input.Source.MoveDestination != null || input.Metadata(135) is not { CanTargetParty: true } row ||
            !PartyRecovery.Reaches(input.Source, tank, row)) return null;
        return TimedCure(input, tank, time, 16.05f, 17.4f);
    }

    private static PartySupportPlan? HeavenlyHeel(SupportInput input, Fight fight, float time)
    {
        if (fight.HeelMightHolder != Role.MainTank || time is not (>= 155f and < 162f) ||
            input.World.Party.Get(Role.MainTank) is not SimPartyNpc { ClassJob: 21 } tank || !tank.IsAlive()) return null;
        if (tank.Health + (long)tank.ConfirmedShieldHp < tank.MaxHealth * .80 && input.Direct(tank, 162f - time) is { } heal) return heal;
        return input.Source.ClassJob == 24 && input.Source.MoveDestination == null
            ? TimedCure(input, tank, time, 158.6f, 161.7f) : null;
    }

    private static PartySupportPlan? TimedCure(SupportInput input, SimCharacter tank, float time, float from, float until)
    {
        var cure = input.Model.Actions(135).FirstOrDefault(a => a.Ready && a.CastSeconds > 0 &&
            time + a.CastSeconds + .98f >= from && time + a.CastSeconds + .98f < until);
        return input.Prepare(cure, tank);
    }
}
