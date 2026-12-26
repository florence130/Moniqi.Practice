using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Control;


// Map the host's timeline to this client's own enemies and clock. RoomPhase
// also carries music cues and cannot identify a combat transition on its own.
internal sealed class PeerFruPartyEncounter(SimWorld world) : IFruCombatTimeline
{
    public bool LocalSeatOnly => true;
    private static FruRoomPlan? Plan => Plugin.Multiplayer?.EdenPlan;
    public EdenPhase StartingPhase => Plugin.Game.CombatSession?.Scenario is FruEncounterScenario scenario
        ? scenario.StartingPhase : EdenPhase.Fatebreaker;

    public EdenPhase CombatPhase => Plan?.Phase ?? StartingPhase;
    public float? PhaseStartedAt => Plan?.Entered;
    public bool PartyPreparation => Plan?.Preparing ?? true;
    public float? CountdownRemaining => Plan?.PullAt - world.Events.Elapsed;
    public SimEnemy? CountdownTarget => Plan is { OpeningTarget: > 0 } plan ? Enemy(plan.OpeningTarget) : null;
    public bool CanPrecast(SimCharacter source, SimEnemy target, uint action, float castSeconds) =>
        FruEncounterScenario.AllowsPrecast(this, world, source, target, action, castSeconds);

    private static SimEnemy? Enemy(uint id) => Plugin.Multiplayer?.RoomEnemy(id);
    private float? Remaining(double? at) => at is { } time ? (float)(time - world.Events.Elapsed) : null;
    public float? TimeUntilSecondOriginal => Remaining(Plan?.SecondOriginalAt);
    public double? TimeUntilSingleOriginalReturn => Remaining(Plan?.SingleReturnAt);
    public double? TimeUntilOriginalsReturn => Remaining(Plan?.JointReturnAt);
    public float? TimeUntilTowerBlastburn => Remaining(Plan?.BlastburnAt);
    public float? TimeUntilPandoraRelease => Remaining(Plan?.PandoraReleaseAt);
    public bool PreparingJoint => Plan?.PreparingJoint == true;
    public bool PreparingJunction => Plan?.PreparingJunction == true;
    public bool JointVictoryBeforeStun => Plan?.JointVictoryBeforeStun == true;
    public bool SaveForPandora => Plan?.SaveForPandora == true;
    public bool NeedsJointEnrageBurst => Plan?.NeedsJointEnrageBurst == true;
    public bool RaysPending => Plan?.RayDamage.Length == 8;
    public uint PendingRayDamage(SimCharacter target) => target is ISimPartyMember member && Plan is { RayDamage.Length: 8 } plan
        ? plan.RayDamage[(int)member.Role] : 0;

    public (double TargetableFor, double HiddenFor)? NextIntermission(SimEnemy enemy)
    {
        if (Plan?.Targets.FirstOrDefault(row => ReferenceEquals(Enemy(row.Enemy), enemy)) is
            { HideAt: { } at, HiddenFor: { } duration } && at > world.Events.Elapsed)
            return (at - world.Events.Elapsed, duration);
        return null;
    }

    public IReadOnlyList<SimEnemy> DamageTargets => Plan?.Targets.Select(row => Enemy(row.Enemy))
        .OfType<SimEnemy>().Where(CombatAttackTarget.Available).ToArray() ?? [];

    public bool CanApplyPartyDamage(SimWorld currentWorld, SimCharacter source, SimEnemy target,
        uint actionId, DamageEventContext acceptedContext) =>
        ReferenceEquals(currentWorld, world) && acceptedContext == world.DamageContext && actionId != 0 &&
        CombatAttackTarget.Available(target) && Plan?.Targets.Any(row => ReferenceEquals(Enemy(row.Enemy), target)) == true;
}
