using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P1LivingLiquid;

internal sealed partial class LivingLiquid
{
    internal override SimEnemy? AssignedTarget(SimCharacter actor) =>
        Routing && Party.IsBotDriven(actor) && !HoldOffense(actor) ? AttackTargets(actor).FirstOrDefault() : null;

    protected override SimEnemy? Preferred(int seat)
    {
        if (seat >= 4 && dolls[seat - 4] is { Actor: var doll } && !CanFeed(doll.Health, doll.MaxHealth)) return doll;
        if (hand == null) return liquid;
        if (ProvokeTarget(seat) is { } swap) return swap;
        if (Seat(seat) is { } actor && seat is 0 or 1 or 4 or 5)
        {
            var nearHand = CombatAttackTarget.InRange(actor, hand, 3f);
            var nearLiquid = CombatAttackTarget.InRange(actor, liquid, 3f);
            if (nearHand != nearLiquid) return nearHand ? hand : liquid;
        }
        return Ratio(hand) > Ratio(liquid) ? hand : liquid;
    }

    internal override bool HoldOffense(SimCharacter actor) =>
        Numerical && Routing && actor is ISimPartyMember member && (int)member.Role is >= 4 and < 8 &&
        dolls[(int)member.Role - 4] is { } doll && doll.Owner == actor && doll.WaitForHit(Time) &&
        !CanFeed(doll.Actor.Health, doll.Actor.MaxHealth) && Party.IsBotDriven(actor);

    private static readonly CombatJobNativeData ActionData = CombatJobNativeData.LoadEmbedded();
    internal override bool HoldAttack(SimCharacter actor, uint action)
    {
        if (!Numerical || !Routing || !Party.IsBotDriven(actor) || !dolls.Any(d => d != null)) return false;
        if (action == 3571) return dolls.Any(d => d != null && Within(Flat(actor), Flat(d.Actor), 15 + d.Actor.HitboxRadius));
        if (ActionData.Action(action) is not { EffectRange: > 0 } row || AttackTargets(actor) is not [var primary, ..]) return false;
        var candidates = dolls.OfType<Doll>().Select(d => d.Actor);
        return PlayerTargeting.Hostile(PlayerTargeting.EffectArea(row), actor, primary, candidates).Any(hit => hit != primary);
    }

    private SimCharacter? Patient(SimCharacter actor)
    {
        if (actor.HasStatus(Throttle)) return actor;
        var patients = Enumerable.Range(0, 8).Select(Seat).Where(m => m != null && m.HasStatus(Throttle));
        return actor == Seat(2) ? patients.FirstOrDefault() : patients.LastOrDefault();
    }

    internal override IEnumerable<EncounterSupport90> Support(SimCharacter actor)
    {
        if (!Numerical || !Routing || !Party.IsBotDriven(actor) || actor.Proxy is not { } proxy) yield break;
        var job = proxy.ClassJob;
        if (job is 19 or 21 or 32 or 37)
        {
            foreach (var request in TankSupport(actor, job)) yield return request;
            yield break;
        }
        if (Time is >= 78 and < 81.2f && CombatDefensiveActions.Ranged(job) is > 0 and var mitigation)
            yield return new(mitigation);
        if (job is not (24 or 28 or 33 or 40)) yield break;
        if (Time is >= 95.9f and < 108 && (actor == Seat(2) || actor == Seat(3)) && Patient(actor) is { } victim)
            yield return new(7568, Recipient: victim);
        if (Time is >= 30 and < 33.75f or >= 78 and < 81.5f or >= 124 and < 127.5f &&
            job == 24 && !actor.HasStatusFromAnySource(150))
            yield return new(133);
        if (Time is >= 31 and < 33.75f or >= 78 and < 80.5f or >= 124 and < 126.5f && job == 28)
            yield return new(186);
        if (Time is >= 78 and < 81.5f && job == 24) yield return new(16536);
        if (Time is >= 78 and < 81.5f or >= 124 and < 127.5f && job == 40) yield return new(24298);
        if (Time is >= 38.9f and < 42 ||
            Time is >= 83 and < 95 or >= 128 and < 136 && Alive.Count(m => m.Health < .85f * m.MaxHealth) >= 3)
            foreach (var group in PartyRecovery.Area(job, Level)) yield return new(group);
        if (Time is >= 32 and <= 55 or >= 76 and < 95 or > 108)
            foreach (var request in Triage(actor)) yield return request;
    }

    private void PlanRoute()
    {
        Move(0, seat => seat == 0 ? Clock(0, 5) : Clock(180, 4));
        Move(19.6f, SplitPosition, true);
        Move(30.75f, BaitPosition, true);
        Move(33.82f, EvadeTornadoes, true);
        Move(36.85f, seat => seat is 4 or 5 ? HandlerPosition(seat - 4) : BaitPosition(seat), true);
        Move(38.85f, ExhaustPosition, true);
        Move(39.85f, seat => seat == 6 ? Local(6.7f, -2.5f) : null, true);
        Move(40.85f, seat => seat == 6 ? HandlerPosition(2) : null, true);
        Move(42, OrbPosition, true);
        Move(43.3f, seat => seat is 1 or 2 or 3 ? WaitClearOfOrbs(seat, Relative(-14, 13.5f), 10) : null, true);
        Move(53.7f, PrepareRegroup, true);
        Move(RegroupAt + .1f, RegroupPosition, true);
        WaveRoute(FirstWave);
        Move(76, seat => seat < 2 ? Local(seat == 0 ? 4.3f : -4.3f, 4.3f) : Relative(0, 5));
        Move(86.8f, seat => Stacked(seat));
        WaveRoute(SecondWave);
        Move(112.32f, LastBaits, true);
        Move(115.3f, seat => seat switch
        {
            0 => Relative(0, 15), 1 => Relative(225, 12),
            4 => Local(-5, 2), 5 => Local(5, -2),
            _ => Relative(seat < 4 ? 330 : 30, 6)
        }, true);
        Move(117, seat => seat is 4 or 5 ? Relative(seat == 4 ? 330 : 30, 6) : null, true);
        Move(119.25f, seat => seat == 1 ? Local(-4, 3) : null, true);
        Move(119.85f, seat => seat switch
        {
            0 => Relative(-52, 18.6f),
            1 => Local(-5, -5),
            _ => Local(-5.5f, -3.5f)
        }, true);
        Move(121.1f, seat => seat == 1 ? Relative(-50, 18) : null, true);
    }

    private Vector2 Local(float x, float y) => Rotate(new(x, y), north);

    private Vector2? LastBaits(int seat) => seat switch
    {
        0 => Relative(0, 11), 1 => Local(-8.8f, 14), 4 => Local(-14, 8.8f), 5 => Local(14, -8.8f),
        _ => Local(seat < 4 ? -4 : 4, -1)
    };

    private Vector2? RegroupPosition(int seat)
    {
        if (seat < 4 || dolls[seat - 4] == null) return Stacked(seat);
        return feeding == seat - 4 ? Vector2.Zero : PrepareRegroup(seat);
    }

    private Vector2? PrepareRegroup(int seat)
    {
        if (seat is 1 or 2 or 3) return WaitClearOfOrbs(seat, Relative(0, 6), 5);
        if (seat >= 4 && dolls[seat - 4] == null) return WaitClearOfOrbs(seat, Relative(0, 8), 5);
        if (seat < 6 || feeding == seat - 4 || dolls[seat - 4] is not { } doll) return null;
        if (Numerical && !CanFeed(doll.Actor.Health, doll.Actor.MaxHealth)) return null;
        return WaitClearOfOrbs(seat, Relative(DollAngle(seat - 4), 6), 6);
    }

    private Vector2? OrbPosition(int seat)
    {
        if (seat == 0) return WaitClearOfOrbs(seat, Relative(-51, 18.5f), 16, 9);
        if (seat < 4 || dolls[seat - 4] == null || feeding == seat - 4) return null;
        if (seat is 4 or 5) return Local(seat == 4 ? -6.2f : 6.2f, -3.1f);
        return WaitClearOfOrbs(seat, HandlerPosition(seat - 4), 10);
    }

    private Vector2? ExhaustPosition(int seat) => seat switch
    {
        0 => Relative(0, 17), 1 => Relative(5, 16),
        2 or 3 => Relative(355, 16), 6 => Local(9, -8), _ => HandlerPosition(seat - 4)
    };

    private Vector2 HandlerPosition(int slot) => Relative(315 + slot * 90, 10.2f);

    private float nextFeed;
    private int feeding = -1;
    private void GuideDolls()
    {
        if (!Routing || Time < (Numerical ? 40.3f : 50.6f) || Time < nextFeed || Time >= FirstWave) return;
        if (feeding >= 0 && dolls[feeding] != null) return;
        for (var i = 0; i < dolls.Length; i++)
        {
            if (dolls[i] is not { } doll) continue;
            if (Numerical && !CanFeed(doll.Actor.Health, doll.Actor.MaxHealth)) return;
            if (doll.Owner is not { } owner || owner != Seat(i + 4)) return;
            var destination = Time >= RegroupAt ? Vector2.Zero : Flat(liquid);
            if (Numerical && Time < 50.9f && Time + Vector2.Distance(Flat(doll.Actor), destination) / DollSpeed >= 50.3f) return;
            if (Numerical && Time is >= 50.9f and < RegroupAt && Vector2.DistanceSquared(Flat(owner), destination) > 1.5f * 1.5f)
                destination += Vector2.Normalize(Flat(owner) - destination) * 1.5f;
            if (OrbClearanceSquared(Flat(owner), destination, 0) < SafeLaneSquared || !DryPath(Flat(owner), destination)) return;
            var handler = i + 4;
            feeding = i;
            Move(Time, seat => seat == handler ? destination : null, true);
            return;
        }
    }

    private Vector2? EvadeTornadoes(int seat)
    {
        if (Seat(seat) is not { } member) return null;
        var origin = Flat(member);
        bool Safe(Vector2 point) => point.LengthSquared() < 18.5f * 18.5f && DryPath(origin, point) && telegraphs.All(cone =>
            Vector2.Dot(point - cone.From, cone.Axis) < (point - cone.From).Length() * .952f);
        if (Safe(origin)) return origin;
        if (Safe(origin * .72f)) return origin * .72f;
        for (var radius = 2; radius <= 14; radius++)
            for (var angle = 0; angle < 360; angle += 15)
                if (origin + Relative(angle, radius) is var candidate && Safe(candidate)) return candidate;
        return null;
    }

    private Vector2 Stacked(int seat) => Relative(seat switch { 0 => 315, 1 => 45, _ => 180 }, 4.5f);
    private Vector2? SplitPosition(int seat) => seat switch
    {
        0 => Relative(0, 15), 1 => Relative(225, 10),
        4 => Relative(0, 9), 5 => Relative(225, 6), _ => Relative(0, 2)
    };

    private Vector2? BaitPosition(int seat) => seat switch
    {
        0 => Relative(338, 9), 1 => Relative(0, 17),
        2 => Local(-5.5f, -12), 3 => Local(-14, -8.8f),
        4 => Relative(330, 9), 5 => Relative(30, 9),
        6 => Local(14, -8.8f), _ => Local(-8.8f, 14)
    };

    private Vector2 WavePosition(int seat) => Relative(seat == 0 ? 0 : 180, 4);

    private void WaveRoute(float start)
    {
        Move(start - WaveLead, seat => seat >= 4 && dolls[seat - 4] != null ? null : WavePosition(seat));
        var second = start == SecondWave;
        Move(start + .1f, seat => seat switch
        {
            0 => Relative(45, 4.7f), 1 => Relative(205, 4.7f),
            4 => Relative(270, 4.7f), 5 => Relative(90, 4.7f),
            2 => Relative(second ? 326 : 214, 12), 3 => Relative(second ? 304 : 236, 12),
            6 => Relative(124, 12), _ => Relative(146, 12)
        }, true);
        Move(start + 3.2f, seat => seat == 1 ? Relative(180, 4.7f) : null);
        Move(start + 5.25f, seat => seat switch
        {
            0 => Relative(45, 7), 1 => Relative(second ? 202 : 180, 7),
            4 => Relative(second ? 226 : 315, 7), 5 => Relative(65, 7),
            _ => null
        }, true);
        Move(start + (second ? 6.15f : 5.25f), seat => seat switch
        {
            2 => Relative(second ? 315 : 225, 3.5f), 3 => Relative(270, 3.5f),
            6 => Relative(90, 3.5f), 7 => Relative(135, 3.5f), _ => null
        }, true);
    }
}
