using System;
using System.Linq;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// Read-only encounter facts used by the same job plans on either side of
// a room. The host alone owns sequences, aggro, target registration and HP.
internal interface IFruCombatTimeline : IFruPartyCombatEncounter
{
    bool AnoMech.Core.Combat.ICombatEncounter100.PartyEngaged => !PartyPreparation && PhaseStartedAt.HasValue;
    EdenPhase StartingPhase { get; }
    float? PhaseStartedAt { get; }
    float? CountdownRemaining { get; }
    float? TimeUntilSecondOriginal { get; }
    double? TimeUntilSingleOriginalReturn { get; }
    double? TimeUntilOriginalsReturn { get; }
    float? TimeUntilTowerBlastburn { get; }
    float? TimeUntilPandoraRelease { get; }
    bool PreparingJunction { get; }
    bool PreparingJoint { get; }
    bool JointVictoryBeforeStun { get; }
    bool SaveForPandora { get; }
    bool NeedsJointEnrageBurst { get; }
    bool RaysPending { get; }
    uint PendingRayDamage(SimCharacter target);
}

public sealed record FruRoomTarget(uint Enemy, uint HealthFloor, double? HideAt, double? HiddenFor);
public sealed record FruRoomPlan(EdenPhase Phase, long Generation, float Entered, bool Preparing,
    float? PullAt, uint OpeningTarget, FruRoomTarget[] Targets, uint[] RayDamage, bool PreparingJoint,
    bool PreparingJunction, bool JointVictoryBeforeStun, bool SaveForPandora, bool NeedsJointEnrageBurst,
    double? SecondOriginalAt, double? SingleReturnAt, double? JointReturnAt, double? BlastburnAt, double? PandoraReleaseAt)
{
    internal bool SameAs(FruRoomPlan? other) => other != null &&
        (this with { Targets = other.Targets, RayDamage = other.RayDamage }) == other &&
        Targets.SequenceEqual(other.Targets) && RayDamage.SequenceEqual(other.RayDamage);
}

internal sealed partial class FruEncounterScenario
{
    public float? PhaseStartedAt => entered;
    // A successful Memory's End schedules the joint phase before the Oracle disappears.
    // Tell both controllers in time to fit a stationary Soulsow after the regroup.
    public bool PreparingJoint => CombatPhase == EdenPhase.Oracle && sequence is FruOracleSequence { JointEntryAt: > 0 };
    public bool RaysPending => ActiveRays != null;
    public uint PendingRayDamage(SimCharacter target) => ActiveRays?.PendingRayDamage(target) ?? 0;

    internal FruRoomPlan RoomPlan()
    {
        // Absolute deadlines survive packet delay. Quantizing the reconstructed
        // times avoids resending a schedule because of float subtraction noise.
        double? AtTime(double? remaining) => remaining is { } time && double.IsFinite(time)
            ? Math.Round(world.Events.Elapsed + time, 2) : null;
        var targets = DamageTargets.Select(enemy =>
        {
            var interval = NextIntermission(enemy);
            return new FruRoomTarget(enemy.EntityId, enemy.HealthFloor, AtTime(interval?.TargetableFor), interval?.HiddenFor);
        }).ToArray();
        uint[] damage = [];
        if (ActiveRays is { } rays)
        {
            damage = new uint[8];
            foreach (var (role, member) in world.Party.FilledSlots()) damage[(int)role] = rays.PendingRayDamage(member);
        }
        return new(CombatPhase, world.DamageContext.Generation, entered, PartyPreparation,
            PartyPreparation && pullAt > 0 ? pullAt : null, CountdownTarget?.EntityId ?? 0, targets, damage,
            PreparingJoint, PreparingJunction, JointVictoryBeforeStun, SaveForPandora, NeedsJointEnrageBurst,
            AtTime(TimeUntilSecondOriginal), AtTime(TimeUntilSingleOriginalReturn), AtTime(TimeUntilOriginalsReturn),
            AtTime(TimeUntilTowerBlastburn), AtTime(TimeUntilPandoraRelease));
    }
}
