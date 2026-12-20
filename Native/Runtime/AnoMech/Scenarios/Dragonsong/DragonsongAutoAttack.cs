using System;
using System.Collections.Generic;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;

namespace AnoMech.Scenarios.Dragonsong;

// A boss's auto-attacks at retail's own moments: the swings are fixed by the timeline, the three FFLogs
// kills put each one within 0.15s of the others (phase log time, the median kept below). Ids from
// BossMod's DSW1/DSW2 enums (P1 has its own, with the tank swaps, in DragonsongP1KnightsScenario). Which
// tank takes them differs between the kills; each block keeps its strategy's tank. The Dragon-king (P7)
// has none: no swing in any kill (Trinity hits the tanks).
// The numerical duty obtains the damage from its phase hit table.
public static class DragonsongAutoAttack
{
    public static class Id
    {
        public const uint SerAdelphel = 28531;
        public const uint SerGrinnaux = 28532;
        public const uint KingThordan = 25531;
        public const uint Nidhogg = 26416;
        public const uint Eye = 26811;
        public const uint NidhoggP6 = 27946;
        public const uint HraesvelgrP6 = 27938;
    }

    // Dynamic swings use the same reviewed identifiers as the room recorder.
    private static readonly uint[] SwingActionIds =
        [Id.SerAdelphel, Id.SerGrinnaux, Id.KingThordan, Id.Nidhogg, Id.Eye, Id.NidhoggP6, Id.HraesvelgrP6];

    // Phase log time of every swing.
    public static class Times
    {
        public static readonly float[] P2Thordan = [3.56f, 6.69f, 73.61f];
        public static readonly float[] P3Nidhogg = [7.12f, 10.24f, 13.36f, 62.63f, 65.75f, 89.38f, 92.5f, 95.62f, 98.74f, 101.86f];
        // Both eyes swing together.
        public static readonly float[] P4Eyes = [7.22f, 10.33f, 12.47f, 22.83f, 25.97f, 29.13f, 32.25f, 35.43f, 38.55f, 49.0f, 52.12f, 55.28f, 58.44f, 61.55f];
        // The longest clear also has a swing after the final three Mights.
        // A prior surrender retires the block and its remaining swings.
        public static readonly float[] P5Thordan = [14.28f, 17.4f, 65.52f, 148.23f, 163.57f];
        public static readonly float[] P6Nidhogg = [4.95f, 8.07f, 21.3f, 56.29f, 59.4f, 91.57f, 94.69f, 123.13f, 126.25f, 129.37f, 141.62f];
        public static readonly float[] P6Hraesvelgr = [5.0f, 8.11f, 21.34f, 24.41f, 56.33f, 59.45f, 62.52f, 82.35f, 85.43f, 88.5f, 91.62f, 94.73f, 123.17f, 126.29f, 129.41f, 141.67f];
    }

    // 25531 is the same 10y cone in P2 and P5 (Action.CastType 13). A second
    // stationary victim at 40 degrees rules out the default 30-degree half-angle.
    // Approximate the unrecorded boundary at 45 degrees on either side.
    // 26416 has its own sheet shape (CastType 12, 60y x 3y). All 30 logged
    // P3 impacts follow the facing at release by 0.798-0.807 seconds.
    public static EnemyAction Swing(uint actionId)
    {
        var directional = actionId is Id.KingThordan or Id.Nidhogg;
        return new(actionId)
        {
            Cast = new() { FaceTarget = directional },
            Area = actionId switch
            {
                Id.KingThordan => new() { Size = MathF.PI / 4f },
                Id.Nidhogg => new(),
                _ => new() { CastTypeOverride = CastType.SingleTarget },
            },
            Timing = directional ? new() { DamageDelay = .8f } : new(),
            Effects = [Damage()],
        };
    }

    // Swings at the boss's tank (DragonsongFight.Tank: `tank` unless another tank took it) at each log time T in [from, to), scenario time T - offset, whenever
    // the boss can: alive, targetable, not locked in another action.
    public static void Swings(SimWorld world, Func<SimEnemy?> boss, uint actionId, PartyRole tank, IEnumerable<float> times,
        float offset = 0f, float from = 0f, float to = float.MaxValue, Func<bool>? enraged = null)
    {
        var swing = Swing(actionId);
        float first = float.MaxValue, last = float.MinValue;
        foreach (var t in times) if (t >= from && t < to) { first = MathF.Min(first, t); last = MathF.Max(last, t); }
        // Until the last swing: a hold with no end would keep the block's event queue from ever draining.
        if (first < float.MaxValue) Hold(world, boss, tank, MathF.Max(0f, first - offset), MathF.Max(0f, last - offset));
        foreach (var t in times)
        {
            if (t < from || t >= to) continue;
            world.Events.Add(MathF.Max(0f, t - offset), () =>
            {
                if (boss() is { } b && b.IsAlive() && b.Targetable && !b.AnimationLock
                    && DragonsongFight.Tank(world, b, tank) is { } target && target.IsAlive())
                {
                    b.SetTarget(target, follow: false);
                    b.Cast(DragonsongActions.DragonAttack(swing, enraged?.Invoke() == true), target);
                }
            });
        }
    }

    private const float HoldInterval = .5f;
    private const float HoldRefresh = 2f;

    // From its first swing on, a targetable boss keeps its tank as its target between swings, as retail's
    // target line shows (user, 2026-11-13: P5 Thordan had no target and swung at empty space). Only the
    // target: facing stays with the swings (FaceTarget) and the mechanics, which script their own turns.
    internal static void Hold(SimWorld world, Func<SimEnemy?> boss, PartyRole tank, float start, float end)
    {
        SimCharacter? held = null;
        var sinceSent = 0f;
        // Events.Add delays are relative to now; `end` is relative to this call (Swings may run mid-block).
        var origin = world.Events.Elapsed;
        void Check()
        {
            if (boss() is not { IsActive: true } b || world.Events.Elapsed - origin >= end) return;
            if (b.IsAlive() && b.Targetable && DragonsongFight.Tank(world, b, tank) is { } target && target.IsAlive())
            {
                // Re-sent every couple of seconds too, in case the client dropped it (a cast, a model reload).
                sinceSent += HoldInterval;
                if (!ReferenceEquals(held, target) || sinceSent >= HoldRefresh) { b.SetTarget(target, follow: false); sinceSent = 0f; }
                held = target;
            }
            else held = null;
            world.Events.Add(HoldInterval, Check);
        }
        world.Events.Add(start, Check);
    }
}
