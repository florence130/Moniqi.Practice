using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;

namespace AnoMech.Scenarios.Tea;

// One combat owner and one set of Lv.80 jobs survive each change of arena.
public abstract partial class TeaRun
{
    private ICombatEncounter90? PrimeCombat => Prime;
    CombatJobSync ICombatEncounter90.Sync => Numerical ? CombatJobSync.Level80Item475V1 : CombatJobSync.Standalone;
    bool ICombatEncounter90.CombatComplete => cleared || failed;
    CombatEquipment90 ICombatEncounter90.Equipment(uint job, IReadOnlyList<uint> roster) => CombatGear475.For(job, roster);

    IReadOnlyList<SimEnemy> ICombatEncounter90.TargetsFor(SimCharacter source)
    {
        if (!Numerical || cleared || failed || world == null) return [];
        if (PrimeCombat != null) return PrimeCombat.TargetsFor(source);
        return Stage?.AttackTargets(source) ?? [];
    }

    SimEnemy? ICombatEncounter90.AssignedTarget(SimCharacter source) =>
        Numerical && !cleared && !failed ? Stage?.AssignedTarget(source) : null;
    bool ICombatEncounter90.RequiresStillness(SimCharacter actor) =>
        Numerical && !cleared && !failed && Stage?.RequiresStillness(actor) == true;
    IReadOnlyList<SimEnemy> ICombatEncounter90.AreaTargetsFor(SimCharacter source) =>
        Stage?.AttackTargets(source, area: true) ?? PrimeCombat?.AreaTargetsFor(source) ?? [];
    bool ICombatEncounter90.HoldsOffense(SimCharacter actor) => PrimeCombat?.HoldsOffense(actor) ??
        (Stage != null && (Stage.HoldOffense(actor) || world.Party.IsBotDriven(actor) && world.Party.AutoStop.Holding(world)));
    bool ICombatEncounter90.HoldsAttack(SimCharacter actor, uint action) =>
        PrimeCombat?.HoldsAttack(actor, action) ?? Stage?.HoldAttack(actor, action) ?? false;
    float ICombatEncounter90.TargetWindowRemaining(SimEnemy enemy) =>
        PrimeCombat?.TargetWindowRemaining(enemy) ?? Stage?.Window(enemy) ?? 0;
    float ICombatEncounter90.UntargetableDurationAfterWindow(SimEnemy enemy) =>
        PrimeCombat?.UntargetableDurationAfterWindow(enemy) ?? Stage?.Downtime(enemy) ?? 0;
    bool ICombatEncounter90.HasSuccessor(SimEnemy enemy) => PrimeCombat?.HasSuccessor(enemy) ??
        (Numerical && !failed && !cleared && Step != TeaStep.Perfect);
    float? ICombatEncounter90.TargetReturnsIn => PrimeCombat?.TargetReturnsIn ?? Stage?.ReturnsIn;
    float? ICombatEncounter90.SecondTargetIn(SimCharacter actor) => PrimeCombat?.SecondTargetIn(actor) ?? Stage?.SecondTargetIn;
    bool ICombatEncounter90.HoldsPosition(SimCharacter actor) => PrimeCombat?.HoldsPosition(actor) ??
        (useRoute && world.Party.IsBotDriven(actor) && Stage?.Routing == true);
    bool ICombatEncounter90.HoldsFacing(SimCharacter actor, float releaseIn) =>
        PrimeCombat?.HoldsFacing(actor, releaseIn) ?? false;
    float ICombatEncounter90.NextImmediateMoveIn(SimCharacter actor) => PrimeCombat?.NextImmediateMoveIn(actor) ??
        Stage?.NextMove(actor) ?? float.MaxValue;
    uint? ICombatEncounter90.AssignedAbility(SimCharacter actor, SimEnemy target) =>
        PrimeCombat?.AssignedAbility(actor, target) ?? Stage?.AssignedAbility(actor, target);
    void ICombatEncounter90.ConfirmAbility(SimCharacter actor, SimEnemy target, uint action, uint global)
    {
        PrimeCombat?.ConfirmAbility(actor, target, action, global);
        Stage?.Ability(actor, target, action, global);
    }
    void ICombatEncounter90.AttackCommitted(SimCharacter actor, SimEnemy target, uint action)
        => Stage?.AttackCommitted(actor, target, action);
    IEnumerable<EncounterSupport90> ICombatEncounter90.SupportFor(SimCharacter actor) =>
        PrimeCombat?.SupportFor(actor) ?? Stage?.Support(actor) ?? [];
    void ICombatEncounter90.ConfirmSupport(SimCharacter actor, uint action)
    {
        PrimeCombat?.ConfirmSupport(actor, action);
        Stage?.SupportReleased(actor, action);
    }
    int ICombatEncounter90.ReservedHealingCharges(SimCharacter actor) => PrimeCombat?.ReservedHealingCharges(actor) ?? 0;
    uint ICombatEncounter90.ForecastRaidwide(uint cast) => PrimeCombat?.ForecastRaidwide(cast) ?? TeaDutyNumbers.Raidwide(cast);
    private IPartyEnmityControl? ThreatOwner => !Numerical || cleared || failed ? null :
        (IPartyEnmityControl?)Prime ?? Stage as IPartyEnmityControl;

    SimCharacter? IPartyEnmitySource.EnmityHolder(SimEnemy enemy) => ThreatOwner?.EnmityHolder(enemy);
    bool IPartyEnmityControl.CanTakeLead(SimEnemy enemy, SimCharacter member, ThreatChange change) =>
        ThreatOwner?.CanTakeLead(enemy, member, change) == true;
    void IPartyEnmityControl.SetEnmityHolder(SimEnemy enemy, SimCharacter member) =>
        ThreatOwner?.SetEnmityHolder(enemy, member);

    bool IEncounterLimitBreak.OwnsLimitBreak => Numerical && numbers != null && !cleared && !failed;
    LimitBreakAim? IEncounterLimitBreak.AssignedLimitBreak(SimCharacter actor) => null;
    IReadOnlyList<SimEnemy> IEncounterLimitBreak.LimitBreakTargets(SimCharacter actor) =>
        ((ICombatEncounter90)this).TargetsFor(actor);
    uint IEncounterLimitBreak.LimitBreakDamage(uint action, SimEnemy target) =>
        LimitBreakHandler.DamageAtMeleeReference(action, LimitBreakHandler.MeleeThreeDamage);
    void IEncounterLimitBreak.LimitBreakReleased(ActionReleased release, int level) { }
}
