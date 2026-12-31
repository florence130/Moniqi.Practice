using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P4PerfectAlexander;

internal sealed partial class PerfectAlexander
{
    private static readonly float[] AlphaAngles = [-67.5f, -22.5f, 22.5f, 67.5f];

    internal void ScheduleAlpha()
    {
        var random = World.Stream("tea.calibration-alpha");
        var roles = random.Shuffle(Enumerable.Range(0, 8)).ToArray();
        var safe = 1 + random.Next(2);
        var firstMotion = random.NextBool();
        var secondMotion = random.NextBool();
        At(52.6f, () => boss.Cast((uint)TeaSkill.Alpha));
        At(57.6f, () =>
        {
            Project(roles, 25, role => Clock(45 * role, 10));
            for (var i = 0; i < AlphaAngles.Length; i++) ProjectBoss(i, Clock(AlphaAngles[i], 24));
        });
        At(60.6f, () => boss.Cast((uint)TeaSkill.CalibrateAlpha));
        ForecastSword(66.8f, firstMotion, false);
        At(72.7f, ForecastPlaints);
        ForecastSword(74.9f, secondMotion, true);
        At(75.9f, () => Sacraments(safe, forecast: true));
        At(82.6f, ClearShadows);
        At(AlphaGone, () => boss.SetTargetable(false));
        Vector2? Position(int seat) => AlphaPosition(AlphaAngles[safe], Array.IndexOf(roles, seat));
        Move(81, Position, sprint: true);
        ScheduleSword(89.8f, firstMotion, calibration: true);
        Move(90.3f, Position);
        At(92.8f, ResolvePlaints);
        ScheduleSword(93.8f, secondMotion, calibration: true);
        At(93.8f, () => Sacraments(safe, forecast: false));
        ResumeCombat(AlphaBack);
    }

    // The unlit inner clone takes the large circle. Looking inward from the opposite side,
    // aggravated assaults stand on the left, the shared sentence party on the right.
    internal static Vector2 AlphaPosition(float angle, int role)
    {
        var point = Clock(angle, 16.8f);
        if (role == 0) return point;
        var lateral = Clock(angle + 90, 2.45f);
        return -point + (role <= 3 ? -lateral : lateral);
    }

    private void ForecastSword(float at, bool motion, bool second)
    {
        var animation = second ? TeaSkill.ForecastSecond : TeaSkill.ForecastOrder;
        var effect = second ? motion ? TeaSkill.ForecastSecondMotion : TeaSkill.ForecastSecondStillness
            : motion ? TeaSkill.ForecastMotion : TeaSkill.ForecastStillness;
        At(at - 1, () => projections[second ? 3 : 0]?.Cast((uint)animation));
        At(at, () => Preview(second ? 7 : 0, effect));
    }

    private void ForecastPlaints()
    {
        Preview(0, TeaSkill.ForecastObloquy);
        for (var i = 1; i <= 3; i++) Preview(i, TeaSkill.ForecastSeverity);
        Preview(4, TeaSkill.ForecastSolidarity);
    }

    private void ResolvePlaints()
    {
        if (Seat(orders[0]) is { } large)
            Helper(Flat(large))?.Cast(TeaHits.Hit(TeaSkill.Obloquy) with
            {
                Effects = [OnTarget(Damage()), OnOthers(Damage(Severity.Lethal))]
            }, large);
        for (var i = 1; i <= 3; i++)
            if (Seat(orders[i]) is { } single) Helper(Flat(single))?.Cast(TeaActions.PlaintOfSeverity, single);
        if (Seat(orders[4]) is { } stack)
            Helper(Flat(stack))?.Cast(TeaActions.PlaintOfSolidarity with
            {
                Effects = [Damage(TeaActions.MagicallyVulnerable, split: Distribution.Stack(3)),
                    ApplyStatus(StatusId.MagicVulnerabilityUp, 4)]
            }, stack);
    }

    private void Sacraments(int safe, bool forecast)
    {
        var delay = 0f;
        for (var i = 0; i < projections.Length; i++)
        {
            if (i == safe || projections[i] is not { } clone) continue;
            At(Time + delay, () =>
            {
                if (forecast) clone.Cast((uint)TeaSkill.ForecastCross);
                else clone.Cast(TeaHits.Hit(TeaSkill.Cross, Severity.Lethal) with
                {
                    Area = new() { CastTypeOverride = CastType.Cross, Range = 100 },
                    Cast = new() { FaceTarget = false, KeepCastHeading = true }
                });
            });
            delay += .5f;
        }
    }
}
