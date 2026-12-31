#nullable enable
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Scenarios.Dragonsong;

internal readonly record struct DragonsongScholarPlan(DragonsongFight Fight, SimWorld World, ICombatPlanningSource Model)
{
    internal bool ReserveForGigaflare(bool damage)
    {
        if (Model.Level != 90 || Fight.UntilSecondGigaflare(World) is not (> 0f and <= 20f and var lead)) return false;
        var flow = Model.Readiness.Aetherflow;
        var refill = Model.Cooldowns.ReadyIn("cd_AETHERFLOW");
        if (flow == 0 || refill <= Math.Max(0f, lead - 4.5f)) return false;

        // Recitation pays for Indomitability, but does not make an Energy Drain free.
        var reserved = damage || !Model.Readiness.HasRecitation ? 1 : 0;
        if (Model.Cooldowns.ReadyIn("cd_SACRED_SOIL") < lead) ++reserved;
        if (Fight.ReserveLastTowerFlow(World, refill)) ++reserved;
        return flow <= reserved;
    }

    internal bool HoldFlow(SimPartyNpc source, IScenario? scenario)
    {
        var stacks = Model.Readiness.Aetherflow;
        if (stacks <= 0) return false;
        if (Model.Level == 90)
        {
            if (stacks == 1 && NeedsTankExcogitation(source, scenario)) return true;
            if (Fight is { Phase: "P4", SourceOwnsActions: true, SourceOwnsP1Support: true } && Fight.SoilReserved(World))
                return stacks <= Fight.EyeReservedAetherflow(World, Model);
        }

        var reserved = RequiredStacks(source);
        // A late refill must cover the first 4+4 recovery as well as Wroth Soil and Indomitability.
        if (reserved == 2 && Fight is { Phase: "P6", SourceOwnsP6Healing: true } &&
            Fight.LogTime(World) is >= 0 and <= DragonsongP6State.AkhAfah1At) return true;
        if (reserved > 0) return stacks <= reserved;
        return stacks == 1 && Fight.ObservesRaidwide(World, float.PositiveInfinity, DragonsongFight.Move.HealerField);
    }

    private bool NeedsTankExcogitation(SimPartyNpc source, IScenario? scenario)
    {
        if (Fight is not { Phase: "P2", SourceOwnsActions: true } || Fight.LogTime(World) is not (>= 58.175f and < 82.7f)) return false;
        var phase = scenario is DragonsongRun run ? run.Current : scenario;
        var role = phase is DragonsongP2StrengthOfTheWardScenario ward ? ward.MightTank : PartyRole.OffTank;
        return World.Party.Get(role) is { } tank && tank.FindStatus(1220, source.GameObjectId) == null;
    }

    private int RequiredStacks(SimPartyNpc source) => (Model.Level, Fight) switch
    {
        (90, { Phase: "P6", SourceOwnsP6Healing: true }) => Fight.P6ReservedAetherflow(World, source, Model),
        (90, { Phase: "P1", SourceOwnsP1Support: true }) => Fight.P1ReservedAetherflow(World, source),
        (90, { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true }) => FinalSoilStacks(),
        _ => Fight.SoilReserved(World) ? 1 : 0,
    };

    internal int FinalSoilStacks()
    {
        if (!Fight.SoilReserved(World)) return 0;
        if (Fight.LogTime(World) is not { } now) return 1;
        var refill = Model.Cooldowns.ReadyIn("cd_AETHERFLOW");
        var soil = Model.Cooldowns.ReadyIn("cd_SACRED_SOIL");
        bool RefillAfter(float deadline) => refill > Math.Max(0f, deadline - now);
        int ForPair(float first, float second) => RefillAfter(second) ? 2 : RefillAfter(first) ? 1 : 0;
        if (now < 31.5f)
        {
            if (now < 25f || soil < 5f) return ForPair(28f, 55.5f);
            return RefillAfter(55.5f) ? 1 : 0;
        }
        if (now < 59.5f)
        {
            if (now < 54f || soil < 5f) return ForPair(55.5f, 106.5f);
            return RefillAfter(106.5f) ? 1 : 0;
        }
        var lastTower = Fight.ReserveLastTowerFlow(World, refill);
        if (now < 110.5f && (now < 104f || soil < 5f)) return ForPair(106.5f, 133.5f);
        if (now < 140f && (now < 133.5f || soil < 5f))
        {
            if (lastTower) return 2;
            return RefillAfter(133.5f) ? 1 : 0;
        }
        return lastTower && (now < 184f || soil < 5f) ? 1 : 0;
    }
}
