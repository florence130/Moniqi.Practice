#nullable enable
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;

namespace AnoMech.Scenarios.Dragonsong;

internal readonly record struct DragonsongOffenseWindow(DragonsongFight Fight, SimWorld World, SimPartyNpc Actor)
{
    private bool Planned => Fight.SourceOwnsActions && Fight.SourceOwnsP1Support;

    internal bool PreparingThordan(IScenario? scenario) => Planned && Fight.Phase == "P1.5" &&
        scenario is DragonsongRun { PreparingThordan: true };

    internal static bool UsesNinjaRotation(DragonsongFight? fight, SimPartyNpc source, NpcCombatPreset preset) =>
        fight != null && source.ClassJob == 30 && preset.Profile.Level == 90;

    internal static bool SavesGauge(string key) => key is "AFFLATUS_MISERY" or "APEX_ARROW" or "HISSATSU_SHINTEN" or "SHOHA";

    internal float DepartureIn(IScenario? scenario)
    {
        var finalMove = Fight.FinalCasterMovementIn(Actor);
        if (!Planned || Fight.Phase != "P3" || Actor.ClassJob is not (25 or 28)) return finalMove;
        var clock = Fight.LogTime(World);
        var next = DragonsongFight.NidhoggCasterMovementIn(clock, HoldsThroughRay(scenario, clock));
        // Other dive assignments must not replace a full Broil with Ruin II.
        if (Actor.ClassJob == 25 ? next <= 4f : clock is >= 53f and < 85f) return Math.Min(finalMove, next);
        return finalMove;
    }

    private bool HoldsThroughRay(IScenario? scenario, float? clock)
    {
        var start = DragonsongP3DiveFromGraceState.GeirskogulAimAt(2);
        if (Actor.ClassJob != 25 || clock == null || clock < start || clock > start + DragonsongP3DiveFromGraceState.GeirskogulCast)
            return false;
        var phase = scenario is DragonsongRun run ? run.Current : scenario;
        return phase is DragonsongP3DiveFromGraceScenario dive && dive.HoldingThroughThirdRay(Actor);
    }

    internal float? HealerDepartureIn()
    {
        if (!Planned || Actor.ClassJob is not (24 or 28)) return null;
        var beforeDeparture = Fight.Phase switch
        {
            "P5" => Fight.LogTime(World) is >= 0 and < 92f,
            "P2" => Fight.LogTime(World) is >= 0 and < 100.3f,
            _ => false,
        };
        return beforeDeparture ? Fight.PartyPlanDowntimeIn(World) : null;
    }

    internal (float? Remaining, bool Pierce, bool Finish) Burn(uint target)
    {
        var pierce = Fight.SourceOwnsActions && Actor.ClassJob is 24 or 28 ? Fight.ActiveRescue?.PierceTimeRemaining(target) : null;
        var remaining = pierce ?? Fight.MeteorStrategy?.TimeToDetonation(World) ?? Fight.ThordanBurnRemaining(World) ??
            Fight.NidhoggBurnRemaining(World) ?? (Planned && Fight.Phase == "P6" ? Fight.Progression?.TwinEnrageRemaining() : null);
        var finish = pierce.HasValue || Planned && (Fight.Phase is "P3" or "P6" ||
            Fight.Phase == "P5" && (Actor.ClassJob == 28 || Fight.MeteorStrategy != null));
        return (remaining, pierce.HasValue, finish);
    }

    internal bool? PlanDecision(CombatJobModelAction action, ICombatPlanningSource model, bool legacy)
    {
        // The plan owns both decisions. An explicit release must bypass fallback reservations.
        if (Fight.PartyPlanHolds(World, Actor, Actor.ClassJob, action, model) is { } planned) return planned;
        if (legacy && Fight.Holds(World, Actor, action.ResolvedKey ?? action.Key, action.RecastSeconds)) return true;
        if (legacy && action.ResolvedKey != null && action.ResolvedKey != action.Key &&
            Fight.Holds(World, Actor, action.Key, action.RecastSeconds)) return true;
        return null;
    }
}
