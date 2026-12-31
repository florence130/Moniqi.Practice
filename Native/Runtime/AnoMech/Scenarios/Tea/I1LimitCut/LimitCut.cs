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

namespace AnoMech.Scenarios.Tea.I1LimitCut;

internal sealed partial class LimitCut(SimWorld world, bool numerical, bool route) : TeaStage(world, numerical, route)
{
    protected override float EnrageAt => 30.1f;
    protected override uint HelperName => BNpcNameId.CruiseChaser;
    private static readonly float[] Swords = [11.4f, 16.1f, 20.8f, 25.4f];
    private static readonly float[] Blasts = [4, 6.2f, 8.4f, 10.6f, 12.8f, 15, 17.2f, 19.5f, 21.7f, 23.9f];
    private int[] order = [];
    private SimEnemy? plane;
    private float first;
    internal override float? ReturnsIn => MathF.Max(0, EnrageAt + 3 - Time);

    internal override IEnumerable<EncounterSupport90> Support(SimCharacter actor)
    {
        if (!Numerical || !Routing || actor is not ISimPartyMember member || !Party.IsBotDriven(actor) ||
            actor.Proxy is not { } proxy || CombatJobCatalog.Find(proxy.ClassJob) is not { } job ||
            CombatRoleResistance.For(job.Key, Level) is not { } resistance) yield break;
        var index = Array.IndexOf(order, (int)member.Role);
        if (index >= 0 && index % 2 == 1 && Swords[index / 2] - Time is > -1.5f and <= 2 &&
            !actor.HasStatus(resistance.StatusId))
            yield return new(resistance.ActionId);
    }

    internal override void Start()
    {
        var rng = World.Stream("tea.limit-cut");
        order = rng.Shuffle(Enumerable.Range(0, 8)).ToArray();
        // The guide assigns north to the left half and south to the right half.
        first = 45 * (1 + rng.Next(4));
        for (var i = 0; i < order.Length; i++) Seat(order[i])?.AttachLockonVfx(LimitCutLockons[i]);
        for (var wave = 0; wave < Blasts.Length; wave++) ScheduleBlast(wave);
        for (var pair = 0; pair < Swords.Length; pair++) SchedulePair(pair);
        PlanRoute();
        At(EnrageAt, Finish);
    }

    private void ScheduleBlast(int wave) => At(Blasts[wave], () =>
    {
        var direction = wave % 5;
        if (direction == 4) Blast(Vector2.Zero);
        else
        {
            var point = Clock(first + direction * 45, 14);
            Blast(point);
            Blast(-point);
        }
    });

    private void Blast(Vector2 point) => Helper(point)?.Cast(TeaHits.Hit(TeaSkill.HawkBlaster, Severity.Lethal), Xz(point));

    private void SchedulePair(int pair)
    {
        var time = Swords[pair];
        var odd = order[pair * 2];
        var even = order[pair * 2 + 1];
        At(time - .42f, () => PlaceBehind(odd));
        At(time, () =>
        {
            if (Seat(odd) is not { } bait || plane == null) return;
            plane.Face(bait);
            plane.Cast(TeaActions.AlphaSword(bait) with { Cast = new() { AnimationLock = 1.1f } });
        });
        At(time + 1.25f, () =>
        {
            if (Seat(even) is { } bait && Party.IsBotDriven(bait) && Routing) bait.Face(plane);
        });
        At(time + 1.5f, () => Charge(even));
        At(time + 2.35f, () => { plane?.Despawn(); plane = null; });
    }

    private void PlaceBehind(int seat)
    {
        if (Seat(seat) is not { } bait) return;
        if (Routing && Party.IsBotDriven(bait)) bait.Face(Xz(Rotate(Flat(bait), 12)));
        var back = new Vector2(MathF.Sin(bait.Rotation), MathF.Cos(bait.Rotation));
        plane = Spawn(BNpcBaseId.CruiseChaser, HelperName, Flat(bait) - back * 3, rotation: bait.Rotation);
    }

    private void Charge(int seat)
    {
        if (Seat(seat) is not { } bait || plane == null) return;
        plane.Face(bait);
        plane.Cast(TeaActions.SuperBlasstyChargeP3(bait) with { ActionId = (uint)TeaSkill.Charge });
        plane.MoveTo(bait.Position, 35);
    }

    internal override void End() => ClearStatuses(StatusId.MagicVulnerabilityUp, StatusId.PhysicalVulnerabilityUp);
}
