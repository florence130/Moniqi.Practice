using System.Numerics;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P4PerfectAlexander;

internal sealed partial class PerfectAlexander(SimWorld world, bool numerical, bool route, bool directEntry = true) : TeaBossStage(world, numerical, route)
{
    protected override float EnrageAt => 356.3f;
    protected override uint HelperName => BNpcNameId.PerfectAlexander;
    private SimEnemy boss = null!;
    private int MainTank => Lead(boss);
    private const float AlphaGone = 85.6f, AlphaBack = 98.8f, BetaGone = 173.3f, BetaBack = 198.5f;

    internal override void Start()
    {
        if (!PlaceBoss()) return;
        foreach (var (begin, end) in new[] { (1f, 4f), (28f, 33f), (46f, 51f), (99f, 104f),
            (119f, 126f), (199f, 203f), (218f, 222f), (244f, 248f), (264f, 268f), (290f, 297f) })
            AutoAttacks(boss, PerfectAttack, begin, end);
        ScheduleFinalWord();
        ScheduleOpticalSight();
        ScheduleAlpha();
        ScheduleBeta();
        SchedulePunishment(108, shared: true);
        SchedulePunishment(206.8f, shared: false);
        SchedulePunishment(252.6f, shared: false);
        ScheduleJudgment(226.2f);
        ScheduleJudgment(271.7f);
        SchedulePrison();
    }

    internal bool PlaceBoss()
    {
        if (Spawn(BNpcBaseId.PerfectAlexander, HelperName, Vector2.Zero, target: true) is not { } enemy) return false;
        boss = enemy;
        foreach (var member in Party.AllMembers())
        {
            if (!directEntry) member.RemoveStatus(StatusId.DownForTheCount);
            else if ((member.FindStatus(StatusId.EnigmaCodex) ?? member.AddStatus(StatusId.EnigmaCodex)) is { } codex)
                codex.SurvivesDeath = true;
        }
        AssignBoss(boss, 0);
        Move(0, DefaultPosition);
        return true;
    }

    private Vector2? DefaultPosition(int seat) => seat == MainTank ? new(0, -4) : new(0, 4);
    internal override SimCharacter? Tank(SimEnemy enemy) => enemy == boss ? base.Tank(enemy) ?? Seat(1 - MainTank) : null;
    internal override void Defeated(SimEnemy enemy)
    {
        if (enemy != boss) return;
        boss.SetTargetable(false);
        Finish();
    }

    internal override float? ReturnsIn => Time switch
    {
        >= AlphaGone and < AlphaBack => AlphaBack - Time,
        >= BetaGone and < BetaBack => BetaBack - Time,
        _ => null
    };

    internal override float Window(SimEnemy target) => Time switch
    {
        < AlphaGone => AlphaGone - Time,
        < AlphaBack => 0,
        < BetaGone => BetaGone - Time,
        < BetaBack => 0,
        _ => base.Window(target)
    };

    internal override float Downtime(SimEnemy target) => Time switch
    {
        < AlphaBack => AlphaBack - AlphaGone,
        < BetaBack => BetaBack - BetaGone,
        _ => 0
    };

    internal override void End()
    {
        ClearOrders();
        ClearProjection();
        ClearPrisonOmen();
        punishment = null;
        ClearStatuses(PrisonStatus, FateStatus, StatusId.PhysicalVulnerabilityUp, StatusId.EnigmaCodex);
    }
}
