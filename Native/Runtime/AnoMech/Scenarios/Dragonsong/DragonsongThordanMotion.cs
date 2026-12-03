using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

internal static class DragonsongThordanMotion
{
    public const uint LeapAction = 25540;
    public const float LandingDelay = 19f / 30f;

    public static void Leap(SimWorld world, SimEnemy? actor, Placement landing)
    {
        if (actor is not { IsActive: true }) return;
        // The native timeline moves toward the effect location, then restores draw at frame 19.
        actor.Cast(LeapAction, landing.Position, animationLock: 1.1f);
        world.Events.Add(LandingDelay, () =>
        {
            if (actor.IsActive) actor.SetPosition(landing);
        });
    }
}
