using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P4PerfectAlexander;

internal sealed partial class PerfectAlexander
{
    private static readonly Vector2[] SpreadSpots =
    [
        new(0, -11), new(8, -6), new(-9, -7), Vector2.Zero,
        new(-11, 4), new(13, 2), new(0, 11), new(9, 9)
    ];
    private static readonly Vector2 NorthStack = new(0, -6.5f);
    private bool faithlessness;

    internal void ScheduleOpticalSight()
    {
        var spread = World.Stream("tea.optical").NextBool();
        ScheduleSight(38.6f, spread);
        ScheduleSight(44.7f, !spread);
        Move(45.5f, DefaultPosition);
    }

    private void ScheduleSight(float at, bool spread)
    {
        int[] marked = [];
        var north = new bool[8];
        At(at - 5.1f, () =>
        {
            boss.Cast((uint)(spread ? TeaSkill.OpticalSpread : TeaSkill.OpticalStack));
            marked = MarkSight(spread);
            if (spread || marked.Length != 2) return;
            var first = marked[0];
            var second = marked[1];
            if (SpreadSpots[first].Y > SpreadSpots[second].Y) (first, second) = (second, first);
            north[first] = true;
            var rest = Enumerable.Range(0, 8).Where(i => i != first && i != second && Seat(i) != null)
                .OrderBy(i => SpreadSpots[i].Y).ToArray();
            foreach (var seat in rest.Take(rest.Length / 2)) north[seat] = true;
        });
        Move(at - 5, seat => spread ? SpreadSpots[seat] : north[seat] ? NorthStack : -NorthStack);
        At(at, () => ResolveSight(spread, marked));
    }

    private int[] MarkSight(bool spread, int[]? beacons = null)
    {
        var rng = World.Stream("tea.optical-targets");
        var available = Enumerable.Range(0, 8).Where(i => Seat(i) != null).ToArray();
        if (available.Length == 0) return [];
        var marked = spread ? Enumerable.Range(0, 8).Select(i => i < available.Length ? available[i] : available[rng.Next(available.Length)]).ToArray()
            : beacons ?? rng.Shuffle(available).Take(2).ToArray();
        foreach (var seat in marked) Seat(seat)?.AttachLockonVfx(spread ? 139u : 62u);
        return marked;
    }

    private void ResolveSight(bool spread, int[] marked)
    {
        var hit = TeaHits.Hit(spread ? TeaSkill.Individual : TeaSkill.Collective) with
        {
            Effects = [Damage(TeaActions.MagicallyVulnerable, split: spread ? Distribution.Each : Distribution.Stack(2)),
                ApplyStatus(StatusId.MagicVulnerabilityUp, 1)]
        };
        foreach (var seat in marked)
            if (Seat(seat) is { } member) Helper(Flat(member))?.Cast(hit, member);
    }

    internal override void Resolved(ActionResolved action)
    {
        if (faithlessness || action.Action.ActionId != (uint)TeaSkill.Collective || action.Hits.Count > 1) return;
        faithlessness = true;
        Helper(Vector2.Zero)?.Cast(TeaHits.Enrage(TeaSkill.Faithlessness) with
        {
            DeathExplanation = "制导分摊只有一人承受，引发全队爆炸。"
        });
    }
}
