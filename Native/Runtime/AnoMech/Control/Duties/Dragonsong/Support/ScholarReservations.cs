#nullable enable
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool ReserveSecondGigaflareFlow(SimPartyNpc source, CombatJobModelBridge model, bool damage = false) =>
        source.ClassJob == 28 && Fight.Of(game.World) is { } fight &&
        new DragonsongScholarPlan(fight, game.World, model).ReserveForGigaflare(damage);

    private bool HoldsFinalSoilStack(SimPartyNpc source, CombatJobModelBridge model) =>
        ReserveEncounterFlow(source, model) || source.ClassJob == 28 && Fight.Of(game.World) is { } fight &&
        new DragonsongScholarPlan(fight, game.World, model).HoldFlow(source, game.ActiveScenario);
}
