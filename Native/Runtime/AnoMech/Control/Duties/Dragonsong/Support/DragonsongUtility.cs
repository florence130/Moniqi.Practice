#nullable enable
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using Boss = AnoMech.Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId;
using static AnoMech.Control.ClientCombatRuntime;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Control;

internal static class DragonsongUtility
{
    internal static bool HoldMeteorGcd(SupportInput input, Fight fight)
    {
        // Between Doom and detonation keep the next damage GCD if everyone is safe.
        var source = input.Source;
        var world = input.World;
        return source.ClassJob == 28 && fight is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true, MeteorStrategy: not null } &&
            !input.CanWeave && !fight.ObservesRaidwide(world, 8f) && world.Party.ActiveMembers().All(m =>
                m.IsAlive() && m.MaxHealth > 0 && m.Health > .3m * m.MaxHealth) &&
            DragonsongPartyCombat.Target(world, source) is { BNpcBaseId: Boss.MeteorCircle } meteor &&
            input.Metadata(25865) is { } broil && Vector3.Distance(source.Position, meteor.Position) <=
                broil.EffectiveRange + source.HitboxRadius + meteor.HitboxRadius;
    }

    internal static PartySupportPlan? Song(SupportInput input, Fight fight, bool hasTarget)
    {
        var model = input.Model;
        if (fight is not { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } ||
            fight.LogTime(input.World) is not { } time) return null;
        var song = time switch
        {
            >= 43.484f and < 63.6f when !hasTarget => 114u,
            >= 85.37f and < 100.3f => 116u,
            _ => 0u
        };
        if (song != 0 && (!hasTarget || CombatWeave90.Fits("BRD", "ARMYS_PAEON", input.Gcd)) &&
            model.Actions(song).FirstOrDefault(a => a.Ready && a.ComboReady) is { } next && model.Resource(next.Key) == 0)
            return input.Prepare(next);
        // Ballad can survive the transition. The opener still reserves Minuet's first weave.
        if (!hasTarget || time is not (>= 0 and < 32.1f) || fight.PartyPlanHolds(input.World, input.Source, 23, 3559) != false ||
            model.Resource("MAGES_BALLAD") <= 0 || !CombatWeave90.Fits("BRD", "WANDERERS_MINUET", input.Gcd)) return null;
        return input.Prepare(model.Actions(3559).FirstOrDefault(a => a.Key == "WANDERERS_MINUET" && a.Ready));
    }

    internal static PartySupportPlan? SurrenderRefill(SupportInput input, Fight fight)
    {
        // Thordan is still targetable after surrender. Only submit self actions.
        var model = input.Model;
        if (model.DsrLeyLinesProfile != CombatDsrLeyLinesRules.Profile90 ||
            fight is not { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true } ||
            model.Resource("MANA") >= 10000 && model.Resource("UMBRAL_HEART") >= 3) return null;
        var id = model.Resource("ASTRAL_FIRE") > 0 ? 149u : 16506u;
        return input.Prepare(model.Actions(id).FirstOrDefault(a => a.Ready && a.Key is "TRANSPOSE" or "UMBRAL_SOUL"));
    }

    internal static SupportDecision BlackMage(SupportInput input, Fight fight, bool hasTarget, bool fullRun, bool level90)
    {
        var model = input.Model;
        var original = model.DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile90;
        if (!fight.SourceOwnsActions) return SupportDecision.Continue;
        if (!hasTarget)
        {
            if (level90 && fullRun && fight is { Phase: "P6", SourceOwnsP6Healing: true } &&
                TwinBlackMageLandingMedicineWindow(fight.LogTime(input.World)) && model.Resource("TINCTURE") == 0 &&
                model.TryUseDsrMedicine()) return SupportDecision.Wait;
            return SupportDecision.Continue;
        }
        if (!original || !fight.SourceOwnsP1Support) return SupportDecision.Continue;
        if (fight.Phase == "P3" && fight.LogTime(input.World) is > 98.5f and < 114f && fight.NidhoggBurnRemaining(input.World) is > 4f &&
            model.Resource("POLYGLOT") == 0 && input.CanWeave && input.Prepare(model.Actions(25796).FirstOrDefault(a =>
                a.Key == "AMPLIFIER" && OriginalP1ReferenceAction(a, false))) is { } amp) return SupportDecision.Selected(amp);
        if (!level90 || !FieldWindow(input, fight) || !input.Source.ReadyForLeyLines(input.World.Events.Elapsed) ||
            !(input.Gcd >= .75) || model.Resource("LEY_LINES") != 0) return SupportDecision.Continue;
        var action = model.Actions(CombatDsrLeyLinesRules.Action).FirstOrDefault(a => a.Key == "LEY_LINES" && a.Ready && a.ComboReady);
        return SupportDecision.FromPlan(input.Prepare(action));
    }

    private static bool FieldWindow(SupportInput input, Fight fight)
    {
        var source = input.Source;
        var time = fight.LogTime(input.World);
        return fight.Phase switch
        {
            "P6" => fight.Progression?.TwinEnrageRemaining() > 10f && source.MoveDestination == null &&
                time > DragonsongP6State.PassAt[3] + 2.1f &&
                Vector3.Distance(source.Position, new Vector3(MathF.CopySign(7f, source.Position.X), 0, 8f)) < .6f,
            "P3" => time is >= 2.5f and < 5f || time is >= 86.5f and < 101f && source.MoveDestination == null &&
                Vector3.Distance(source.Position, DragonsongConstants.Bearing(0, 4)) <= CombatDsrLeyLinesRules.Radius,
            _ => false
        };
    }

    internal static PartySupportPlan? Downtime(SupportInput input, Fight fight)
    {
        var model = input.Model;
        if (model.DsrLeyLinesProfile != CombatDsrLeyLinesRules.Profile90 || !fight.SourceOwnsActions) return null;
        if (fight is { Phase: "P2", SourceOwnsP1Support: true } &&
            fight.LogTime(input.World) is (>= 60.5f and < 64.1f) or (>= 148.64f and < 152.3f) &&
            model.Resource("TRIPLECAST") == 0 && model.Resource("SWIFTCAST") == 0 &&
            input.Prepare(model.Actions(7421).FirstOrDefault(a => a.Key == "TRIPLECAST" && a.Ready)) is { } triple) return triple;
        // Downtime belongs to this query. Later targetable frames must retain their own plan.
        var idle = CombatBossModBlm90.Select(CombatBossModBlm90.Profile90, model, null, input.Metadata, _ => true,
            window: new(DowntimeIn: 0));
        return idle is { Key: "TRANSPOSE" or "UMBRAL_SOUL" } ? input.Prepare(idle) : null;
    }
}
