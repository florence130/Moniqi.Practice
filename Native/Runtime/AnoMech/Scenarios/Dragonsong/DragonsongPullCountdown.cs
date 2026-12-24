using System;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

internal static class DragonsongPullCountdown
{
    internal const int Seconds = Core.Game.PullCountdown.Seconds;

    internal static void WaitForPull(SimWorld world, float due, Action spawn, Action pull)
    {
        if (DragonsongFight.Of(world) is { } fight)
        {
            spawn();
            fight.WaitForOpeningCast(world, pull, due, fixedTime: true);
        }
        else world.Events.Add(due - world.Events.Elapsed, () =>
        {
            if (Core.Game.PullCountdown.PlayerInitiated(world) && Plugin.Game.LastRun?.OpeningCountdownDue != due) return;
            spawn();
            pull();
        });
    }

    internal static float Start(SimWorld world) => Core.Game.PullCountdown.Start(world, (delay, action) => world.Events.Add(delay, action));
}
