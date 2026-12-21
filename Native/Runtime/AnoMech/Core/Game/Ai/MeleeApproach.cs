using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game.Ai;

// The encounter decides when the route is free. A destination on a steered
// player can persist after arrival, so test actual travel before retrying.
internal static class MeleeApproach
{
    internal static bool Driven(SimWorld world, SimCharacter member) =>
        member is SimPartyNpc { NavigationEnabled: true } or SimPlayer && world.Party.IsBotDriven(member) &&
        member.IsAlive() && !member.MovementLocked && !member.IsForcedMoving && !member.IsIntercepting &&
        member is not SimPlayer { HoldingAiFacing: true } && !world.Party.IsUsingLimitBreak(member) &&
        !(member.PlannedDepartureAt > world.Events.Elapsed) && world.Party.CastRemainingForNavigation(member) <= 0;

    internal static bool CloseRange(SimCharacter member) =>
        CombatJobCatalog.Find(member is SimPartyNpc bot ? bot.ClassJob : member.Proxy?.ClassJob ?? 0)?.Role is "melee" or "tank";

    internal static void Stage(SimWorld world, SimCharacter member, Vector3 point)
    {
        if (!Driven(world, member) || member.NeedsCastTravel ||
            Vector2.DistanceSquared(new(member.Position.X, member.Position.Z), new(point.X, point.Z)) <= .25f) return;
        member.MovePreciselyTo(point, AiManager.RunSpeed);
    }

    internal static void Recover(SimWorld world, SimCharacter member, SimEnemy boss, SimEnemy? alternate = null)
    {
        if (!CloseRange(member) || !Driven(world, member) || member.NeedsCastTravel ||
            CombatAttackTarget.InRange(member, boss, 3f)) return;
        if (alternate != null)
        {
            if (CombatAttackTarget.InRange(member, alternate, 3f)) return;
            if (Vector3.Distance(member.Position, alternate.Position) - alternate.HitboxRadius <
                Vector3.Distance(member.Position, boss.Position) - boss.HitboxRadius) boss = alternate;
        }
        var offset = member.Position - boss.Position;
        offset.Y = 0;
        if (offset.LengthSquared() < .01f) return;
        var reach = boss.HitboxRadius + member.HitboxRadius + 2.25f;
        member.MovePreciselyTo(boss.Position + Vector3.Normalize(offset) * reach, AiManager.RunSpeed);
    }
}
