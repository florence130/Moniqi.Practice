using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P2BruteJustice;

internal sealed partial class BruteJustice(SimWorld world, bool numerical, bool route) : TeaBossStage(world, numerical, route)
{
    protected override float EnrageAt => 197.6f;
    protected override uint HelperName => BNpcNameId.BruteJustice;
    private SimEnemy justice = null!;
    private SimEnemy chaser = null!;
    private SimEnemy? shield;
    private bool justiceDown, chaserDown;
    private static readonly Vector2 North = new(0, -6), South = new(0, 6);

    internal bool PlaceRobots()
    {
        if (Spawn(BNpcBaseId.BruteJustice, HelperName, North, list: true) is not { } bj ||
            Spawn(BNpcBaseId.CruiseChaser, BNpcNameId.CruiseChaser, South, list: true) is not { } cc) return false;
        justice = bj;
        chaser = cc;
        AssignBoss(justice, 0);
        AssignBoss(chaser, 1);
        return true;
    }

    internal override void Start()
    {
        if (!PlaceRobots()) return;
        justice.Cast(TeaHits.Hit(TeaSkill.Kick));
        PairAt(3, () =>
        {
            justice.SetTargetable(true);
            chaser.SetTargetable(true);
            justice.SetTarget(Tank(justice), follow: false);
            chaser.SetTarget(Tank(chaser), follow: false);
        });
        PairAt(38, ChaseTanks);
        At(48, () => justice.Follow(null));
        foreach (var (start, end) in new[] { (4f, 8f), (16f, 17.5f), (22.5f, 27f), (40f, 42f), (48f, 51f),
            (56f, 74f), (81f, 84f), (104f, 120f), (132f, 137f), (150f, 151f), (163f, 164.5f), (178f, 179f) })
        {
            AutoAttacks(justice, TeaSkill.JusticeAttack, start, end);
            AutoAttacks(chaser, TeaSkill.ChaserAttack, start, end);
        }
        ScheduleWhirlwind(12.2f);
        ScheduleWhirlwind(168.9f);
        ScheduleWhirlwind(177);
        ScheduleDecrees();
        ScheduleCompressions();
        ScheduleSight();
        ScheduleMissiles();
        ScheduleShield();
        ScheduleFinale();
        PlanRoute();
    }

    internal override float Window(SimEnemy target) => target == shield ? MathF.Max(0, 94.3f - Time) : base.Window(target);
    internal override float Downtime(SimEnemy target) => target == shield ? 0 : 13;
    internal override SimEnemy? AssignedTarget(SimCharacter actor) =>
        Routing && Party.IsBotDriven(actor) ? AttackTargets(actor).FirstOrDefault() : null;
    internal override float? ReturnsIn => Time < 3 ? 3 - Time : null;
    protected override SimEnemy? Preferred(int seat)
    {
        if (shield != null) return seat is 0 or 4 ? justice : shield;
        if (Seat(seat) is { } actor && seat is 0 or 1 or 4 or 5)
        {
            var nearJustice = CombatAttackTarget.InRange(actor, justice, 3);
            var nearChaser = CombatAttackTarget.InRange(actor, chaser, 3);
            if (nearJustice != nearChaser) return nearJustice ? justice : chaser;
            if (seat < 2) return seat == Lead(justice) ? justice : chaser;
            if (Time < 131.5f) return seat == 4 ? justice : chaser;
        }
        return Ratio(justice) >= Ratio(chaser) ? justice : chaser;
    }
    protected override bool CanHit(SimCharacter member, SimEnemy target)
    {
        if (target == chaser) return shield == null;
        if (target != shield) return true;
        var offset = Flat(member) - Flat(target);
        return offset.LengthSquared() > .001f && Vector2.Dot(Vector2.Normalize(offset), shieldFacing) >= .7071068f;
    }

    private void ChaseTanks()
    {
        justice.SetTarget(Tank(justice));
        chaser.SetTarget(Tank(chaser));
    }

    // Once either boss reaches its floor, the survivor's eight-second cast owns the timeline.
    private void PairAt(float second, Action callback) => At(second, () =>
    {
        if (!justiceDown && !chaserDown) callback();
    });

    protected override void OnLeadChanged(SimEnemy enemy, SimCharacter actor) =>
        enemy.SetTarget(actor, follow: !justiceDown && !chaserDown && (enemy == justice
            ? Time is >= 38 and < 48 or >= 73.15f and < 76.8f or >= 131.5f and < 151.9f or >= 165.5f and < 179.6f
            : Time is >= 38 and < 43.6f or >= 73.15f and < 85.4f or >= 102 and < 122.4f or >= 131.5f and < 189.6f));

    internal override void Defeated(SimEnemy enemy)
    {
        if (enemy == shield) { DropShield(); return; }
        if (enemy == justice && !justiceDown) justiceDown = true;
        else if (enemy == chaser && !chaserDown) chaserDown = true;
        else return;
        enemy.Follow(null);
        enemy.SetTargetable(false);
        enemy.CancelCast(CastCancelReason.Interrupted);
        if (justiceDown && chaserDown) Finish();
        else if (Numerical) StartEnrage(justiceDown ? chaser : justice);
    }

    private void StartEnrage(SimEnemy robot)
    {
        var skill = robot == justice ? TeaSkill.Sentence : TeaSkill.Darkness;
        if (robot.CastActionId == (uint)skill) return;
        robot.Follow(null);
        robot.CancelCast(CastCancelReason.Cancelled);
        robot.Cast(TeaHits.Enrage(skill));
    }

    internal override void Tick(float delta)
    {
        CheckContact(delta);
        MonitorMissiles();
        MonitorTornado();
        CheckCompressions();
    }

    internal override IEnumerable<EncounterSupport90> Support(SimCharacter actor) => Triage(actor);
    internal override void End()
    {
        ClearDecrees();
        ClearMissiles();
        ClearObstacles();
        ClearStatuses(CompressedWater, CompressedLightning, WaterResistDown, LightningResistDown);
    }
}
