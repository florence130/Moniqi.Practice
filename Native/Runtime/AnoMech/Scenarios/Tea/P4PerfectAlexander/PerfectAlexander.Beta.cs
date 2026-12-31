using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P4PerfectAlexander;

internal sealed partial class PerfectAlexander
{
    // From west to east, the outer two and the inner west projection jump. The other shows Optical Sight.
    private static readonly int[] Jumpers = [0, 1, 3];
    private static readonly Order[] ProjectedBaits = [Order.DarkBeacon, Order.DarkFar, Order.DarkFree];
    private static readonly int[] BetaSpreadAngles = [0, 315, 45, 90, 270, 225, 180, 135];

    internal void ScheduleBeta()
    {
        var random = World.Stream("tea.calibration-beta");
        var roles = random.Shuffle(Enumerable.Range(0, 8)).ToArray();
        var donut = random.Next(3);
        var spread = random.NextBool();
        At(127.3f, () => boss.Cast((uint)TeaSkill.Beta));
        At(132.3f, () =>
        {
            Project(roles, 38, role => role % 4 == 0 ? BetaPosition((Order)role) : Clock(role * 45, 11));
            for (var i = 0; i < AlphaAngles.Length; i++) ProjectBoss(i, ProjectionOrigin(i));
        });
        At(135.3f, () => boss.Cast((uint)TeaSkill.CalibrateBeta));
        ForecastBeta(Jumpers[donut], spread);
        At(170.3f, () =>
        {
            ClearShadows();
            ApplyOrders(roles, 5);
            PairOrders(onShadows: false, 11.3f);
        });
        Move(169.6f, seat => BetaPosition((Order)Array.IndexOf(roles, seat)), sprint: true);
        At(BetaGone, () => boss.SetTargetable(false));
        Move(174.4f, seat => AdjustDarkPosition((Order)Array.IndexOf(roles, seat)));
        At(175.3f, StartMarch);
        At(179.35f, EndMarch);
        Move(179.4f, seat => Landing((Order)Array.IndexOf(roles, seat)), sprint: true);
        At(181.5f, ResolveBetaPairs);
        At(182.5f, () => Jump(false));
        ScheduleBetaSight(spread, Jumpers[donut], roles);
        ResumeCombat(BetaBack);
    }

    private void ForecastBeta(int donut, bool spread)
    {
        At(139, () =>
        {
            for (var i = 0; i < shadows.Length; i++)
            {
                shadows[i]?.AddStatusParam(FateStatus, i < 4 ? 0x84 : 0x85, 30);
                if (i % 4 == 0) shadows[i]?.AddStatus(MarchStatuses[i], 30);
            }
            PairOrders(onShadows: true, 9);
        });
        At(141, () =>
        {
            for (var i = 0; i < shadows.Length; i++)
                if (i % 4 != 0) shadows[i]?.MoveTo(Xz(Landing((Order)i)), 5.5f);
        });
        At(147.7f, () =>
        {
            Preview((int)Order.LightNear, TeaSkill.LightTether);
            Preview((int)Order.DarkNear, TeaSkill.DarkTether);
            Preview((int)Order.LightFar, TeaSkill.LightTether);
            Preview((int)Order.DarkFar, TeaSkill.DarkTether);
            Preview((int)Order.LightFree, TeaSkill.ForecastSolidarity);
        });
        At(150.5f, () => Jump(true));
        At(156, () => projections[2]?.Cast((uint)(spread ? TeaSkill.ForecastSpread : TeaSkill.ForecastStack)));
        At(158.1f, () =>
        {
            var skill = spread ? TeaSkill.BeaconSpread : TeaSkill.BeaconStack;
            Preview((int)Order.LightBeacon, skill);
            Preview((int)Order.DarkBeacon, skill);
        });
        At(161.5f, () => projections[donut]?.Cast((uint)TeaSkill.ForecastDonut));
        At(170.3f, () =>
        {
            foreach (var i in Jumpers)
            {
                var point = ProjectionOrigin(i);
                projections[i]?.SetPosition(new Placement(Xz(point), Heading(point, Vector2.Zero)));
            }
        });
    }

    private void PairOrders(bool onShadows, float duration)
    {
        SimCharacter? Actor(Order role) => onShadows ? shadows[(int)role] : Holder(role);
        void Link(Order first, Order second, ushort id)
        {
            if (Actor(first) is { } a && Actor(second) is { } b) links.Add(World.Tether(a, b, id, duration));
        }
        Link(Order.LightNear, Order.DarkNear, TetherId.HouseArrest);
        Link(Order.LightFar, Order.DarkFar, TetherId.RestrainingOrder);
    }

    private static Vector2 BetaPosition(Order role) => role switch
    {
        Order.LightBeacon => new(0, -17.9f),
        Order.DarkBeacon => new(17.9f, 0),
        Order.DarkFree => new(14.5f, 0),
        Order.DarkFar => new(14.5f, 3.5f),
        _ => new(14.5f, -3.5f)
    };

    private Vector2? AdjustDarkPosition(Order role)
    {
        if (role is not (Order.DarkFree or Order.DarkFar or Order.DarkNear) ||
            !ordersActive || Holder(Order.DarkBeacon) is not { } dark) return null;
        return Flat(dark) + BetaPosition(role) - BetaPosition(Order.DarkBeacon);
    }

    private static Vector2 ProjectionOrigin(int index) => Clock(AlphaAngles[index], 24);

    private static Vector2 Landing(Order role) => role switch
    {
        Order.DarkFree => new(-17, 0),
        Order.DarkFar => new(0, 17),
        Order.DarkBeacon => BetaPosition(role),
        _ => new(0, -16.5f)
    };

    private void ResolveBetaPairs()
    {
        CheckPair(Order.LightNear, Order.DarkNear, true);
        CheckPair(Order.LightFar, Order.DarkFar, false);
        if (Holder(Order.LightFree) is { } light)
            Helper(Flat(light))?.Cast(TeaActions.PlaintOfSolidarity with
            {
                Effects = [Damage(split: Distribution.Stack(3))]
            }, light);
    }

    private void CheckPair(Order first, Order second, bool near)
    {
        var a = Holder(first);
        var b = Holder(second);
        if (a == null || b == null)
        {
            if ((a ?? b) is { } survivor) Strike(TeaSkill.Retribution, survivor, "未来观测β：连线对象已阵亡。");
            return;
        }
        var distance = Vector2.Distance(Flat(a), Flat(b));
        var valid = near ? distance <= 5 : distance >= 30;
        Helper(Vector2.Zero)?.Cast(TeaActions.PlaintOfSurety(a, b, valid ? null :
            near ? "未来观测β：近线间距超过5米。" : "未来观测β：远线间距不足30米。"));
    }

    private void Jump(bool preview)
    {
        var candidates = preview ? [] : Alive.Select(Flat).ToArray();
        for (var i = 0; i < Jumpers.Length; i++)
        {
            if (projections[Jumpers[i]] is not { } clone) continue;
            if (!preview && candidates.Length == 0) return;
            var origin = Flat(clone);
            var point = preview ? Landing(ProjectedBaits[i]) : candidates.MaxBy(p => Vector2.DistanceSquared(p, origin));
            if (preview) clone.Cast((uint)TeaSkill.ForecastJump, Xz(point));
            else clone.Cast(TeaHits.Hit(TeaSkill.Jump) with
            {
                Area = new() { CastTypeOverride = CastType.GroundCircle, Range = 10 },
                Effects = [Damage(TeaActions.PhysicallyVulnerable), ApplyStatus(StatusId.PhysicalVulnerabilityUp, 2)]
            }, Xz(point));
            clone.SetPosition(new Placement(Xz(point), Heading(point, Vector2.Zero)));
        }
    }

    private void ScheduleBetaSight(bool spread, int donut, int[] roles)
    {
        int[] marked = [];
        Vector2? Position(int seat) => spread
            ? seat == 3 ? Vector2.Zero : Clock(BetaSpreadAngles[Array.IndexOf(roles, seat)], 11)
            : new Vector2(0, Array.IndexOf(roles, seat) < 4 ? -6 : 6);
        Move(183, seat => seat is 2 or 3 ? Vector2.Zero : Position(seat), sprint: true);
        Move(185.6f, seat => seat is 2 or 3 ? Position(seat) : null, sprint: true);
        At(186.5f, () =>
        {
            Helper(Vector2.Zero)?.Cast((uint)(spread ? TeaSkill.BetaSpread : TeaSkill.BetaStack));
            marked = MarkSight(spread, [orders[(int)Order.LightBeacon], orders[(int)Order.DarkBeacon]]);
        });
        At(188.6f, () => ResolveSight(spread, marked));
        Move(189, _ => projections[donut] is { } clone ? Flat(clone) : null, sprint: true);
        At(193.5f, () => projections[donut]?.Cast(TeaHits.Hit(TeaSkill.Radiant, Severity.Lethal) with
        {
            Area = new() { CastTypeOverride = CastType.Donut, Size = 8, Range = 60 }
        }));
    }
}
