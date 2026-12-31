using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Tea;

internal static class TeaCombatRoster
{
    internal static SimCharacter? Member(SimWorld world, SimCharacter source)
    {
        if (source is ISimPartyMember seat && ReferenceEquals(world.Party.Get(seat.Role), source)) return source;
        if (source is not SimEnemy { IsActive: true, SpawnConfig: { IsHostile: false, PetOwnership: { } pet } } summon ||
            !world.Children.Contains(summon)) return null;
        return world.Party.AllMembers().FirstOrDefault(m => m.EntityId == pet.OwnerEntityId);
    }

    internal static bool CurrentTank(SimWorld world, SimCharacter member) =>
        member is ISimPartyMember tank && tank.Role.IsTank() && member.IsAlive() &&
        ReferenceEquals(world.Party.Get(tank.Role), member);

    // Bot tanks follow the route until explicitly given the lead by a transfer or Provoke.
    internal static bool MayOvertake(SimWorld world, SimCharacter member, ThreatChange change) =>
        CurrentTank(world, member) && (change == ThreatChange.Shirk || !world.Party.IsBotDriven(member));

    internal static SimCharacter? Attacker(SimWorld world, DamageApplied damage)
    {
        if (damage.Context != world.DamageContext || damage.ActualDelta == 0 ||
            damage.Target.Actor is not SimEnemy { IsActive: true, Targetable: true } enemy ||
            enemy.Health > damage.HealthAfter || !Current(damage.Target) ||
            damage.Source is not { } source || !Current(source)) return null;
        return Member(world, source.Actor);
    }

    internal static SimEnemy? Defeated(SimWorld world, DamageApplied damage) =>
        damage.HealthAfter == 1 && damage.Target.Actor is SimEnemy { Health: 1, HealthFloor: 1 } enemy &&
        Attacker(world, damage) != null ? enemy : null;

    private static bool Current(DamageActorIdentity actor) => actor.Actor.EntityId == actor.EntityId &&
        actor.Actor.GameObjectId.Id == actor.GameObjectId;
}
