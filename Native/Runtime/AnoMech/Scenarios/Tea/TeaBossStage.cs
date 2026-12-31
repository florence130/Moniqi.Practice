using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Tea;

// Only registered bosses participate in tank swaps. A doll's first hit and a
// shield's owner are encounter mechanics, independent of the party threat table.
internal abstract class TeaBossStage(SimWorld world, bool numerical, bool route)
    : TeaStage(world, numerical, route), IPartyEnmityControl
{
    protected const uint Provoke = 7533;
    private readonly Dictionary<SimEnemy, int> leads = [];
    private readonly HashSet<(SimCharacter Actor, uint Sequence)> provokes = [];

    protected void AssignBoss(SimEnemy enemy, int seat) => leads.Add(enemy, seat);
    protected int Lead(SimEnemy enemy) => leads[enemy];
    internal override SimCharacter? Tank(SimEnemy enemy) => leads.TryGetValue(enemy, out var seat) ? Seat(seat) : null;
    private bool Active(SimEnemy enemy) => Numerical && !Failed && !Complete && leads.ContainsKey(enemy) &&
        enemy.IsActive && CombatAttackTarget.Available(enemy);

    SimCharacter? IPartyEnmitySource.EnmityHolder(SimEnemy enemy) => Active(enemy) ? Tank(enemy) : null;
    bool IPartyEnmityControl.CanTakeLead(SimEnemy enemy, SimCharacter member, ThreatChange change) =>
        Active(enemy) && TeaCombatRoster.MayOvertake(World, member, change);
    void IPartyEnmityControl.SetEnmityHolder(SimEnemy enemy, SimCharacter member)
    {
        if (Active(enemy) && TeaCombatRoster.CurrentTank(World, member)) Exchange(enemy, member);
    }

    internal sealed override void Ability(SimCharacter actor, SimEnemy target, uint action, uint global)
    {
        if (action != Provoke || global == 0 || !Active(target) || !TeaCombatRoster.CurrentTank(World, actor) ||
            !provokes.Add((actor, global))) return;
        World.SimEvents.Threat.Provoke(target, actor);
        Exchange(target, actor);
    }

    protected void Exchange(SimEnemy enemy, SimCharacter actor)
    {
        if (!leads.ContainsKey(enemy)) return;
        leads[enemy] = (int)((ISimPartyMember)actor).Role;
        OnLeadChanged(enemy, actor);
    }

    protected virtual void OnLeadChanged(SimEnemy enemy, SimCharacter actor) => enemy.SetTarget(actor, follow: false);
}
