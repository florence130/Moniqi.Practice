using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

// A suggested input during a mechanic. The job model and live client still
// validate availability, range, movement and release. Ground is scenario-local.
internal readonly record struct EncounterSupport90(uint Action, Vector3? Ground = null, bool WeaveOnly = false,
    SimCharacter? Recipient = null, (IncomingHit Hit, float ImpactIn)? BarrierFor = null);
internal readonly record struct EncounterHealthCap90(ushort StatusId, byte RetainedPercent);

// A local opening may opt into the shared job runtime without inheriting Dragonsong's
// targets, encounter actions, food, checkpoint resources or support schedule.
internal interface ICombatEncounter90
{
    CombatJobSync Sync { get; }
    // Stop new delegated inputs during settlement. Existing casts and impacts
    // retain their original scheduling and ownership.
    bool CombatComplete => false;
    // A tactical pause only affects new delegated attacks. Manual admission,
    // support, and hits already in flight still use the live target list.
    bool HoldsOffense(SimCharacter source) => false;
    // Candidate filter for delegated rotation choices only. An area action
    // already in flight must still resolve against every physical recipient.
    bool HoldsAttack(SimCharacter source, uint action) => false;
    CombatEquipment90 Equipment(uint job, IReadOnlyList<uint> party);
    // Ordered for AI. A manual attack can choose any eligible target without
    // being redirected to another actor when its original target goes away.
    IReadOnlyList<SimEnemy> TargetsFor(SimCharacter source);

    // Physical recipients of a hostile area. A visible immune actor can be hit
    // without becoming an AI target or receiving damage or hostile statuses.
    IReadOnlyList<SimEnemy> AreaTargetsFor(SimCharacter source) => TargetsFor(source);

    // A scripted departure is independent of the party's observed damage rate.
    // Decisions can use the earlier boundary. Admission still reads the live enemy.
    float TargetWindowRemaining(SimEnemy target) => float.MaxValue;
    float UntargetableDurationAfterWindow(SimEnemy target) => 0;

    // A kill can immediately expose a different target. This does not grant
    // permission to attack it before the original encounter transition.
    bool HasSuccessor(SimEnemy target) => false;

    // Only a known return of the current boss can authorize a downtime plan.
    float? TargetReturnsIn => null;
    float? SecondTargetIn(SimCharacter source) => null;
    float PreferAreaFor(SimCharacter source) => 0;
    // The next planned burst after this target window. No reservation by default.
    float? NextBurstIn => null;

    // Read-only AI forecast. A move may already be on the encounter clock
    // before the actor receives its destination.
    float NextImmediateMoveIn(SimCharacter source) => float.MaxValue;

    // An arrived actor can still own a spread position until the snapshot.
    // Only delegated gap closers consult this, never manual movement.
    bool HoldsPosition(SimCharacter source) => false;
    bool HoldsPosition(SimCharacter source, SimEnemy target) => HoldsPosition(source);

    // A targeted cast can turn its user at release. Only delegated actions
    // consult this forecast. Manual targeting still follows the client.
    bool HoldsFacing(SimCharacter source, float releaseIn) => false;

    IEnumerable<EncounterSupport90> SupportFor(SimCharacter source) => [];
    void ConfirmSupport(SimCharacter source, uint action) { }
    bool DeferAreaRecovery(SimCharacter source, uint action, float deadline) => false;
    EncounterHealthCap90? HealthCapOnHit(uint action) => null;
    // For discretionary recovery only. A visible lethal cast still takes priority.
    bool RecoveryCanWait(SimCharacter member) => false;
    bool ReserveHealingResource(SimCharacter source) => false;
    int ReservedHealingCharges(SimCharacter source) =>
        ReserveHealingResource(source) ? source.Proxy?.ClassJob == 24 ? 3 : 1 : 0;
    // A visible assignment can precede an instant helper hit with no cast bar.
    (SimEnemy Owner, uint Action, float In)? AssignedHit(SimCharacter member) => null;
    // A visible cast can release a different action from a helper. Zero leaves
    // only the ordinary single-target forecast available.
    uint ForecastRaidwide(uint cast) => 0;

    // The encounter can request a role action. Only the original model's
    // successful release can change the encounter's enmity holder.
    uint? AssignedAbility(SimCharacter source, SimEnemy target) => null;
    void ConfirmAbility(SimCharacter source, SimEnemy target, uint action, uint global) { }
    // A completed input may still be awaiting its damage response. This is an
    // AI forecast only, never authority for a hit, status or enmity change.
    void AttackCommitted(SimCharacter source, SimEnemy target, uint action) { }

    // An assignment supersedes a stale client selection only for delegated input.
    SimEnemy? AssignedTarget(SimCharacter source) => null;
    bool RequiresStillness(SimCharacter actor) => false;
    SimEnemy? PreferredTarget(SimCharacter source) =>
        !HoldsOffense(source) && TargetsFor(source) is [var first, ..] ? first : null;

    CombatDamageAdmissionDecision QuoteDamage(SimCharacter source, SimCharacter target)
    {
        foreach (var enemy in TargetsFor(source))
            if (ReferenceEquals(enemy, target))
                return new(CombatDamageAdmissionState.Allowed, "Active encounter target.",
                    "encounter90", enemy, enemy.TargetabilityRevision);
        return new(CombatDamageAdmissionState.Denied, "Target is outside this actor's attack window.", "encounter90");
    }
}
