using System.Collections.Generic;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Multiplayer;

internal sealed class RoomDragonsongCombatRun : RoomDragonsongRun, IRoomCombatScenario
{
    public byte RequiredLevel => 90;
    public bool AllowsJobOverride => true;

    internal RoomDragonsongCombatRun() { }

    private RoomDragonsongCombatRun(string label, IReadOnlyList<IScenario> sequence, bool fullThordanOpening)
        : base(label, sequence, fullThordanOpening)
    {
        UseEntryHealth = !fullThordanOpening;
    }

    internal static RoomDragonsongCombatRun FromPhase(IPhase phase, bool fullThordanOpening = false) =>
        new($"{phase.Name}–P7", DragonsongRegistration.FromPhase(phase), fullThordanOpening);

    internal static RoomDragonsongCombatRun FromBlock(IScenario first) =>
        new($"{first.Phase.Name}–P7", DragonsongRunFrom.From(first), false);

    internal static RoomDragonsongCombatRun RescueToP5() =>
        new("P4.5–P5", DragonsongRegistration.RescueThroughReturns(), false)
        { UseEntryHealth = false };
}

internal class RoomDragonsongRun : DragonsongRun
{
    internal RoomDragonsongRun() => EnableOpeningCountdown();

    protected RoomDragonsongRun(string label, IReadOnlyList<IScenario> sequence, bool fullThordanOpening = false)
        : base(label, sequence, fullThordanOpening) => EnableOpeningCountdown();
}
