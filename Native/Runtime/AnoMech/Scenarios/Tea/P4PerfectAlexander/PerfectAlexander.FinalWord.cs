using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P4PerfectAlexander;

internal sealed partial class PerfectAlexander
{
    // Each group has a beacon and three followers. The beta pairing uses the same four roles.
    private enum Order { LightBeacon, LightNear, LightFar, LightFree, DarkBeacon, DarkNear, DarkFar, DarkFree }
    private static readonly ushort[] WordStatuses = [2153, 2152, 2152, 2152, 2155, 2154, 2154, 2154];
    private static readonly ushort[] MarchStatuses = [3056, 3055, 3055, 3055, 3058, 3057, 3057, 3057];
    // Both marches use the same four-second walk. Distances are practice estimates.
    private const float MarchDuration = 4f, MarchDistance = 18.5f;
    private bool ordersActive, marching;
    private readonly bool[] retribution = new bool[8];
    private readonly Vector2[] prior = new Vector2[8];
    private readonly float[] movedAt = new float[8];
    private readonly List<float> stillChecks = [];
    private int[] orders = [];
    private float observeUntil;

    internal void ScheduleFinalWord()
    {
        var rng = World.Stream("tea.final-word");
        var roles = rng.Shuffle(Enumerable.Range(0, 8)).ToArray();
        var motion = rng.NextBool();
        At(5.1f, () => boss.Cast((uint)TeaSkill.FinalWord));
        At(9.9f, () => ApplyOrders(roles, 9.7f));
        Vector2? Position(int seat) => WordPosition((Order)Array.IndexOf(roles, seat));
        Move(10, Position);
        ScheduleSword(16.1f, motion);
        Move(16.6f, Position);
        At(19.6f, StartMarch);
        At(23.65f, EndMarch);
        ScheduleSword(26.3f, !motion);
        Move(26.9f, DefaultPosition);
    }

    private static Vector2 WordPosition(Order role) => role switch
    {
        Order.LightBeacon => new(0, -17.9f),
        Order.DarkBeacon => new(0, 13.75f),
        _ => new(0, 11)
    };
    private SimCharacter? Holder(Order order) => Seat(orders[(int)order]);

    private void ApplyOrders(int[] roles, float duration)
    {
        orders = roles;
        Array.Clear(retribution);
        ordersActive = true;
        for (var i = 0; i < roles.Length; i++) Seat(roles[i])?.AddStatus(WordStatuses[i], duration);
    }

    private void StartMarch()
    {
        ClearStatuses(WordStatuses);
        marching = true;
        CheckOrders();
        for (var i = 0; i < orders.Length; i++)
        {
            if (retribution[i] || Seat(orders[i]) is not { } member) continue;
            member.AddStatus(MarchStatuses[i], MarchDuration);
            member.StopMoving();
            var light = i < 4;
            var from = Flat(member);
            var destination = from;
            if (i % 4 != 0 && Holder(light ? Order.LightBeacon : Order.DarkBeacon) is { } beacon)
            {
                var offset = Flat(beacon) - from;
                var distance = offset.Length();
                if (distance >= .01f)
                    destination += offset / distance * (light ? MathF.Min(distance, MarchDistance) : -MarchDistance);
            }
            member.ForceMarchTo(Xz(destination), MarchDuration);
        }
    }

    private void EndMarch()
    {
        CheckOrders();
        ClearOrders();
    }

    private void CheckOrders()
    {
        for (var i = 0; i < orders.Length; i++)
        {
            if (i % 4 == 0 || retribution[i] || Seat(orders[i]) is not { } member) continue;
            var beacon = Holder(i < 4 ? Order.LightBeacon : Order.DarkBeacon);
            if (beacon != null && (!marching || ValidSeparation(i < 4, Vector2.Distance(Flat(beacon), Flat(member))))) continue;
            retribution[i] = true;
            Strike(TeaSkill.Retribution, member, i < 4 ? "终审判决：接触大光或大光阵亡。" : "终审判决：接触大暗、远离大暗过多或大暗阵亡。");
        }
    }

    internal static bool ValidSeparation(bool light, float distance) => distance > 1 && (light || distance <= MarchDistance + 5);
    private void ClearOrders()
    {
        ordersActive = marching = false;
        ClearStatuses(WordStatuses);
        ClearStatuses(MarchStatuses);
    }

    private void ScheduleSword(float at, bool motion, bool calibration = false)
    {
        if (!calibration) At(at - 4, () => boss.Cast((uint)(motion ? TeaSkill.Motion : TeaSkill.Stillness)));
        if (!motion) stillChecks.Add(at);
        At(at - .5f, () =>
        {
            observeUntil = at + .2f;
            for (var i = 0; i < 8; i++)
            {
                prior[i] = Seat(i) is { } member ? Flat(member) : default;
                movedAt[i] = float.NegativeInfinity;
            }
        });
        if (motion) WalkThroughSword(at);
        At(at, () =>
        {
            if (calibration) Helper(Vector2.Zero)?.Cast((uint)(motion ? TeaSkill.ResolveMotion : TeaSkill.ResolveStillness));
            CheckSword(motion);
        });
    }

    private void WalkThroughSword(float at)
    {
        var anchors = new Vector2[8];
        At(at - 1.95f, () =>
        {
            for (var i = 0; i < 8; i++)
                if (Seat(i) is { } member) anchors[i] = Flat(member);
        });
        for (var step = 0; step < 6; step++)
        {
            var outward = step % 2 == 1;
            Move(at - 1.9f + step * .33f, seat =>
            {
                var anchor = anchors[seat];
                var axis = anchor.LengthSquared() < 1 ? Vector2.UnitY : Vector2.Normalize(anchor);
                return anchor + (outward ? 1.4f : -1.4f) * axis;
            });
        }
    }

    internal override bool HoldOffense(SimCharacter actor) => RequiresStillness(actor);

    internal override bool RequiresStillness(SimCharacter actor)
    {
        if (!Party.IsBotDriven(actor)) return false;
        foreach (var at in stillChecks)
            if (Time >= at - 2.6f && Time <= at + .2f) return true;
        return false;
    }

    internal override void Tick(float delta)
    {
        if (ordersActive) CheckOrders();
        if (Time >= observeUntil) return;
        for (var i = 0; i < 8; i++)
        {
            if (Seat(i) is not { } member) continue;
            var point = Flat(member);
            if (Vector2.DistanceSquared(prior[i], point) > .000001f) movedAt[i] = Time;
            prior[i] = point;
        }
    }

    private void CheckSword(bool motion)
    {
        for (var i = 0; i < 8; i++)
        {
            if (Seat(i) is not { } member) continue;
            var moving = Time - movedAt[i] <= .15f || member switch
            {
                SimPlayer => Natives.PlayerInput.IsJumping,
                SimNetworkPuppet puppet => puppet.PoseJumping,
                SimPartyNpc bot => bot.SimulatedWalk?.ReportedJump == true,
                _ => false
            };
            var acting = member.Casting.IsBusy || member switch
            {
                SimPlayer player => player.IsActing,
                SimNpc remote => remote.OwnerActing,
                _ => false
            };
            if (motion ? !moving : moving || acting) Strike(motion ? TeaSkill.MotionFail : TeaSkill.StillnessFail, member,
                motion ? "动剑判定时需要移动或跳跃，原地施法无效。" : "静剑判定时应停止移动、施法和自动攻击。");
            else Helper(Flat(member))?.Cast((uint)(motion ? TeaSkill.MotionPass : TeaSkill.StillnessPass), member);
        }
    }
}
