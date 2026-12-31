#nullable enable
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;

namespace AnoMech.Scenarios.Dragonsong;

internal static class DragonsongJumpSafety
{
    internal static bool Blocks(DragonsongFight? fight, SimWorld world, IScenario? scenario, int level,
        SimCharacter actor, SimEnemy target, uint action)
    {
        if (fight is not { SourceOwnsActions: true }) return false;
        if (level == 90 && fight is { Phase: "P6", SourceOwnsP6Healing: true } && fight.LogTime(world) is { } twinClock)
        {
            var jump = action is 96 or 7506 or 16478 or 16480 or 36951 ? action : 7506u;
            return DragonsongP6MoguAi.JumpDisplacesMechanic(jump, twinClock, actor.Position, target.Position, target.HitboxRadius);
        }
        if (fight is not { Phase: "P7", HasFinalRaidPlan90: true } || fight.LogTime(world) is not { } finalClock) return false;
        var phase = scenario is DragonsongRun run ? run.Current : scenario;
        return phase is DragonsongP7Scenario king && king.UnsafeExaflareJump(finalClock, actor, target);
    }
}
