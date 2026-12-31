using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P1TeleTrouncing;

using Constants = UmadConstants;

internal sealed class TelePortentArrows(SimWorld world, UmadP1TeleTrouncingState state, bool fullPhase)
{
    internal const float TriggerRadius = 2f;
    internal const float ChaseStart = 29.09f;
    internal const float ChaseDuration = 6f;
    private const float CollisionDistance = TriggerRadius * 2;
    private const float BindDuration = 1f;
    private const float TriggerDwell = .35f;
    private const float GraceDuration = 3f;
    private const float Lifespan = 18.687f;
    private const float RetireDelay = 3.26f;
    // UNVERIFIED. The wait after landing keeps the last carry from restarting the chase.
    private const float PostCarryWait = 2f;

    private sealed class Arrow(SimEventObject prop)
    {
        internal SimEventObject Prop { get; } = prop;
        internal float Life = Lifespan;
        internal float Grace = GraceDuration;
        internal readonly float[] Dwell = new float[8];
    }

    private readonly List<Placement> pending = new(8);
    private readonly List<Arrow> active = new(16);
    private readonly float[] pushLock = new float[8];
    private readonly List<string> failures = [];
    private int placed;
    private int soaked;

    internal bool Failed => failures.Count > 0 || soaked < placed;

    internal void Clear()
    {
        foreach (var arrow in active) arrow.Prop.Despawn();
        active.Clear();
        pending.Clear();
    }

    internal void ApplyDebuffs(SimEnemy? boss, SimEnemy? helper = null)
    {
        foreach (var (role, (first, second)) in state.Debuffs)
        {
            if (world.Party.Get(role) is not { } member) continue;
            if (first == second)
            {
                // Identical status ids refresh unless the two casts have distinct sources.
                var status = PrimaryStatusId(first);
                member.AddStatus(status, 7f, sourceObject: boss?.GameObjectId ?? default);
                member.AddStatus(status, 10f, sourceObject: helper?.GameObjectId ?? default);
                continue;
            }

            var flipped = state.DifferentPolarity[role];
            member.AddStatus(PrimaryStatusId(first), flipped ? 10f : 7f);
            member.AddStatus(SecondaryStatusId(second), flipped ? 7f : 10f);
        }
    }

    internal void BeginChase(IReadOnlyDictionary<PartyRole, SimEnemy>? statues = null)
    {
        foreach (var role in state.Debuffs.Keys)
        {
            if (world.Party.Get(role) is not { } member || !member.IsAlive()) continue;
            if (UmadP1TeleTrouncingState.IsDps(role) == state.DpsGetsConfused)
            {
                member.ActorControl.SetConfused(true);
                continue;
            }
            var sleep = member.AddStatus(Constants.StatusId.Sleep, ChaseDuration);
            if (statues?.GetValueOrDefault(role) is { } statue) sleep?.ShownAsFrom(statue);
        }
    }

    internal void EndChase()
    {
        foreach (var role in state.Debuffs.Keys)
            if (UmadP1TeleTrouncingState.IsDps(role) == state.DpsGetsConfused)
                world.Party.Get(role)?.ActorControl.SetConfused(false);
    }

    // Members can move between the expiry that fixes the drop and the object spawn.
    internal void Queue(PartyRole role, Vector3 position, bool first)
    {
        var (at7, at10) = state.ExpiryDirections(role);
        pending.Add(new Placement(position, Heading(first ? at7 : at10)));
    }

    internal void Spawn(uint eventId)
    {
        foreach (var placement in pending)
        {
            // In the full phase the first eight slots belong to the earlier gravity puddles.
            var slot = (fullPhase ? 8 : 0) + placed;
            var prop = world.SpawnEventObject(new EventObjectSpawnConfig
            {
                EObjId = Constants.EObjId.TelePortent,
                Placement = placement,
                TargetableStatus = 5,
                EventId = eventId,
                EntityId = Constants.Spawn.TelePortentEntityIdBase + (uint)slot,
                Arg2 = ((uint)(Constants.Spawn.TelePortentArg2Serial + slot) << 16) | 0x3U,
            });
            if (prop == null)
            {
                if (!fullPhase)
                    DiagnosticLog.Warn($"[UmadP1TeleTrouncing] Arrow failed to spawn at {Point(placement.Position)} -- it will never trigger for anyone.");
                continue;
            }
            active.Add(new Arrow(prop));
            placed++;
            world.Obstacles.Add(new CircleObstacle(new Vector2(placement.Position.X, placement.Position.Z), TriggerRadius));
        }
        pending.Clear();
    }

    internal void Tick(float delta, float elapsed)
    {
        for (var i = 0; i < pushLock.Length; ++i)
            if (pushLock[i] > 0) pushLock[i] -= delta;
        if (active.Count == 0) return;

        ResolveCollisions(elapsed);
        for (var i = 0; i < active.Count;)
        {
            var arrow = active[i];
            if (!ExpiredOrUsed(arrow, delta, elapsed))
            {
                ++i;
                continue;
            }
            active.RemoveAt(i);
            arrow.Prop.DirectorEObjMod(Constants.EObjState.TelePortentUsed);
            world.Events.Add(RetireDelay, arrow.Prop.Despawn);
        }
    }

    private void ResolveCollisions(float elapsed)
    {
        for (var i = 0; i < active.Count;)
        {
            var first = active[i].Prop;
            var partner = CollisionPartner(i, first.Position);
            if (partner < 0)
            {
                ++i;
                continue;
            }
            var second = active[partner].Prop;
            ReportCollision(elapsed, first.Position, second.Position);
            active.RemoveAt(partner);
            active.RemoveAt(i);
            first.Despawn();
            second.Despawn();
        }
    }

    private int CollisionPartner(int index, Vector3 position)
    {
        for (var j = index + 1; j < active.Count; ++j)
            if (DistanceSquared(position, active[j].Prop.Position) <= CollisionDistance * CollisionDistance)
                return j;
        return -1;
    }

    private bool ExpiredOrUsed(Arrow arrow, float delta, float elapsed)
    {
        arrow.Life -= delta;
        if (arrow.Life <= 0f)
        {
            Fail(fullPhase ? $"arrow expired unused at t={elapsed:F2}s" :
                $"the arrow at {Point(arrow.Prop.Position)} expired unused at t={elapsed:F2}s ({Lifespan:F2}s after it spawned)");
            return true;
        }

        arrow.Grace -= delta;
        if (arrow.Grace > 0f) return false;
        foreach (var role in state.Debuffs.Keys)
        {
            if (world.Party.Get(role) is not { } member) continue;
            if (!CanTrigger(arrow, role, member.Position, delta)) continue;
            Carry(role, member, arrow.Prop, elapsed);
            return true;
        }
        return false;
    }

    private bool CanTrigger(Arrow arrow, PartyRole role, Vector3 position, float delta)
    {
        var slot = (int)role;
        if (DistanceSquared(position, arrow.Prop.Position) > TriggerRadius * TriggerRadius)
        {
            arrow.Dwell[slot] = 0f;
            return false;
        }
        arrow.Dwell[slot] += delta;
        return arrow.Dwell[slot] >= TriggerDwell && pushLock[slot] <= 0f;
    }

    private void Carry(PartyRole role, SimCharacter member, SimEventObject arrow, float elapsed)
    {
        var confused = member.ActorControl.Confused;
        if (!fullPhase)
            DiagnosticLog.Info($"[UmadP1TeleTrouncing] {role} used an arrow at t={elapsed:F2}s " +
                $"({(elapsed < ChaseStart ? "BEFORE confused-chase start" : "during/after confused-chase")}, {(confused ? "Confused" : "NOT Confused")}) -- " +
                $"member at {Point(member.Position)}, arrow at {Point(arrow.Position)}.");
        if (confused) soaked++;
        else Fail(fullPhase ? $"{role} triggered an arrow while not Confused at t={elapsed:F2}s" :
            $"{role} used the arrow at {Point(arrow.Position)} at t={elapsed:F2}s while not Confused");

        member.HoldConfusedChase(BindDuration + PostCarryWait);
        member.AddStatus(Constants.StatusId.Bind, BindDuration);
        pushLock[(int)role] = BindDuration;
        var direction = new Vector3(MathF.Sin(arrow.Rotation), 0f, MathF.Cos(arrow.Rotation));
        member.CarryTo(arrow.Position + direction * UmadP1TeleTrouncingState.Step);
    }

    private void ReportCollision(float elapsed, Vector3 a, Vector3 b)
    {
        if (!fullPhase)
            DiagnosticLog.Info($"[UmadP1TeleTrouncing] Two arrows collided at t={elapsed:F2}s -- {Point(a)} and {Point(b)}, " +
                $"{MathF.Sqrt(DistanceSquared(a, b)):F1}y apart -- poofing both.");
        Fail(fullPhase ? $"two arrows collided at t={elapsed:F2}s" :
            $"two arrows collided and vanished unused at t={elapsed:F2}s -- {Point(a)} and {Point(b)}");
    }

    private void Fail(string what)
    {
        failures.Add(what);
        DiagnosticLog.Warn(fullPhase ? $"[UmadP1Full] Arrow soak failure: {what}" :
            $"[UmadP1TeleTrouncing] Arrow-soak failure {failures.Count}: {what}.");
        world.Fail($"Arrow soak failed: {what}");
    }

    internal void Judge()
    {
        var score = $"{soaked}/{placed}";
        var summary = fullPhase ? $"{score} soaked" : $"{score} arrows soaked by Confused players";
        if (!fullPhase && !Failed) DiagnosticLog.Info($"[UmadP1TeleTrouncing] Arrow soaks passed: {summary}.");
        if (!Failed) return;
        if (!fullPhase) DiagnosticLog.Warn($"[UmadP1TeleTrouncing] Arrow soaks FAILED ({summary}): {string.Join("; ", failures)}.");
        if (failures.Count == 0) world.Fail($"Arrow soak failed: only {summary}");
    }

    private static string Point(Vector3 p) => $"({p.X:F1},{p.Z:F1})";

    private static float DistanceSquared(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return dx * dx + dz * dz;
    }

    private static float Heading(TelePortentDirection direction) => direction switch
    {
        TelePortentDirection.Up => float.Pi,
        TelePortentDirection.Down => 0f,
        TelePortentDirection.Right => float.Pi / 2f,
        TelePortentDirection.Left => -float.Pi / 2f,
        _ => 0f,
    };

    private static ushort PrimaryStatusId(TelePortentDirection direction) => direction switch
    {
        TelePortentDirection.Up => Constants.StatusId.TelePortentUpPrimary,
        TelePortentDirection.Down => Constants.StatusId.TelePortentDownPrimary,
        TelePortentDirection.Right => Constants.StatusId.TelePortentRightPrimary,
        TelePortentDirection.Left => Constants.StatusId.TelePortentLeftPrimary,
        _ => Constants.StatusId.TelePortentUpPrimary,
    };

    private static ushort SecondaryStatusId(TelePortentDirection direction) => direction switch
    {
        TelePortentDirection.Up => Constants.StatusId.TelePortentUpSecondary,
        TelePortentDirection.Down => Constants.StatusId.TelePortentDownSecondary,
        TelePortentDirection.Right => Constants.StatusId.TelePortentRightSecondary,
        TelePortentDirection.Left => Constants.StatusId.TelePortentLeftSecondary,
        _ => Constants.StatusId.TelePortentUpSecondary,
    };
}
