using System;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

internal static class DragonsongPullCountdown
{
    internal const int Seconds = 15;

    internal static void WaitForPull(SimWorld world, float due, Action spawn, Action pull)
    {
        if (DragonsongFight.Of(world) is { } fight)
        {
            spawn();
            fight.WaitForOpeningCast(world, pull, due, fixedTime: true);
        }
        else world.Events.Add(due - world.Events.Elapsed, () => { spawn(); pull(); });
    }

    internal static float Start(SimWorld world)
    {
        var due = world.Events.Elapsed + Seconds;
        void Announce(int remaining) => world.Announce($"距离开战还有 {remaining} 秒。");
        Announce(Seconds);
        foreach (int remaining in new[] { 10, 5, 4, 3, 2, 1 })
            world.Events.Add(Seconds - remaining, () => Announce(remaining));
        return due;
    }
}
