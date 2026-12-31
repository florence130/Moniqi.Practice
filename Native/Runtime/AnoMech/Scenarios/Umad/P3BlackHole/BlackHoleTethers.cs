using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Umad.P3BlackHole.BlackHoleArena;

namespace AnoMech.Scenarios.Umad.P3BlackHole;

internal sealed class BlackHoleTethers(UmadP3BlackHoleState state, SimWorld world, RoleList roles, bool fullStage)
{
    private const float RegrabInterval = 0.4f;
    private const float PollInterval = 0.05f;
    private readonly float start = fullStage ? world.Events.Elapsed : 0f;
    private readonly SimCharacter?[] assigned = new SimCharacter?[8];
    private readonly Dictionary<SimCharacter, float> claimed = [];
    private float Now => world.Events.Elapsed - start;
    private IReadOnlyList<SimTether> Active => state.ScenarioObjects.OrderedTethers(fullStage);

    internal void GrabNew(int index, int player, float holdUntil) =>
        AwaitWave(index, player, Now, 0f, holdUntil);

    private void AwaitWave(int index, int player, float dueAt, float waited, float holdUntil)
    {
        var tethers = Active;
        var ready = index < tethers.Count && !tethers.Any(t =>
            t.A is { } source && claimed.TryGetValue(source, out var previous) && previous < dueAt);
        if (!ready && waited < (fullStage ? 4f : 3f))
        {
            world.Events.Add(PollInterval, () => AwaitWave(index, player, dueAt, waited + PollInterval, holdUntil));
            return;
        }
        if (waited > 0f)
            AnoMech.Core.DiagnosticLog.Info($"[UmadP3BlackHoleAi] GrabTether: the new set showed {waited:F2}s after the grab was due{(ready ? "" : " -- gave up waiting")}.");
        if (Grab(index, player, 3f, tethers)?.A is not { } hole) return;
        claimed.TryAdd(hole, dueAt);
        var until = fullStage ? holdUntil : dueAt + 3f;
        world.Events.Add(RegrabInterval, () => Hold(hole, player, until, 3f));
    }

    internal void Handoff(int index, int player, float until)
    {
        const float intercept = 2.5f;
        if (Grab(index, player, intercept)?.A is not { } hole) return;
        world.Events.Add(RegrabInterval, () => Hold(hole, player, until, intercept));
    }

    private void Hold(SimCharacter hole, int seat, float until, float intercept)
    {
        var member = roles.Get(seat);
        if (member is null || Now >= until) return;
        if (fullStage && (!CanDrive(member) || !ReferenceEquals(assigned[seat], hole))) return;
        var tether = Active.FirstOrDefault(t => ReferenceEquals(t.A, hole));
        if (tether is null) return;
        var held = ReferenceEquals(tether.B, member);
        if (!fullStage && held) return;
        if (!held && !member.IsIntercepting)
        {
            if (fullStage) (member as ISimPartyMember)?.UseSprint(2f);
            member.Intercept(tether, intercept);
            if (fullStage) world.Events.Add(0.6f, () => Pull(seat, 2));
        }
        world.Events.Add(RegrabInterval, () => Hold(hole, seat, until, intercept));
    }

    internal SimTether? Grab(int index, int seat, float intercept = 3f) => Grab(index, seat, intercept, Active);

    private SimTether? Grab(int index, int seat, float intercept, IReadOnlyList<SimTether> tethers)
    {
        var player = roles.Get(seat);
        var tether = tethers.ElementAtOrDefault(index);
        assigned[seat] = tether?.A;
        var role = (player as ISimPartyMember)?.Role.ToString() ?? $"player#{seat}";
        if (tether is null)
        {
            AnoMech.Core.DiagnosticLog.Warn($"[UmadP3BlackHoleAi] GrabTether: tetherIndex {index} not found ({tethers.Count} known) -- {role} sent nowhere.");
            return null;
        }
        var bh = tether.A is { } a ? new Vector2(a.Position.X, a.Position.Z) : Vector2.Zero;
        var from = player is null ? "(no player)" : $"({player.Position.X:F1},{player.Position.Z:F1})";
        AnoMech.Core.DiagnosticLog.Info($"[UmadP3BlackHoleAi] GrabTether: {role} intercepting tetherIndex {index} (black hole at ({bh.X:F1},{bh.Y:F1})) from {from}, margin={intercept}.");
        if (player is not null && (!fullStage || world.Party.IsBotDriven(player)))
        {
            if (fullStage) (player as ISimPartyMember)?.UseSprint(3f);
            player.Intercept(tether, intercept);
        }
        return tether;
    }

    internal void Pull(int seat) => Pull(seat, fullStage ? 8 : 4);

    private void Pull(int seat, int retriesLeft)
    {
        var player = roles.Get(seat);
        if (fullStage && !CanDrive(player)) return;
        var role = (player as ISimPartyMember)?.Role.ToString() ?? $"player#{seat}";
        var hole = assigned[seat];
        var tether = hole is null ? null : Active.FirstOrDefault(t => ReferenceEquals(t.A, hole));
        if (tether is not { A: { } blackHole, B: { } held } || !ReferenceEquals(held, player))
        {
            AnoMech.Core.DiagnosticLog.Warn($"[UmadP3BlackHoleAi] PullTether: {role} does not hold their assigned tether yet -- " +
                $"pull skipped (still mid-Intercept, grab never happened, or a different hole's random seed briefly gave them someone else's). " +
                $"Current pos ({player?.Position.X:F1},{player?.Position.Z:F1}). Retries left: {retriesLeft}.");
            if (retriesLeft > 0) world.Events.Add(fullStage ? 0.5f : 1f, () => Pull(seat, retriesLeft - 1));
            return;
        }
        var bhPos = new Vector2(blackHole.Position.X, blackHole.Position.Z);
        var heldPos = new Vector2(held.Position.X, held.Position.Z);
        var isMelee = held is ISimPartyMember pm && (pm.Role.IsTank() || pm.Role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB);
        var spot = fullStage ? PickSafeTetherPullSpot(bhPos, isMelee) : PracticeSpot(bhPos, heldPos);
        AnoMech.Core.DiagnosticLog.Info($"[UmadP3BlackHoleAi] PullTether: {role} held at ({heldPos.X:F1},{heldPos.Y:F1}), black hole at ({bhPos.X:F1},{bhPos.Y:F1}) -- moving to ({spot.X:F1},{spot.Y:F1}) (dist {Vector2.Distance(heldPos, spot):F1}y).");
        held.MoveTo(new Vector3(spot.X, 0f, spot.Y));
    }

    private Vector2 PracticeSpot(Vector2 hole, Vector2 holder)
    {
        var clockwise = RotateVec(Vector2.Normalize(hole), MathF.PI / 3f) * 14f;
        return world.Obstacles.ClampOutside(clockwise + Vector2.Normalize(holder - hole) * 1.5f, margin: 2f);
    }

    internal void ScheduleRegrab(float from, float to, int index, int seat)
    {
        for (var t = from; t < to; t += RegrabInterval)
            world.Events.Add(t, () => RegrabIfLost(index, seat));
    }

    private void RegrabIfLost(int index, int seat)
    {
        var member = roles.Get(seat);
        if (member is null || member.IsIntercepting || fullStage && !world.Party.IsBotDriven(member)) return;
        if (state.ScenarioObjects.HeldBy(member) is null) Grab(index, seat);
    }

    internal void Return(int seat)
    {
        if (fullStage) assigned[seat] = null;
        var member = roles.Get(seat);
        if (!fullStage || CanDrive(member)) member?.MoveTo(Vector3.Zero);
    }

    internal void ReturnWhenFree(int seat, float until)
    {
        var member = roles.Get(seat);
        if (!CanDrive(member)) return;
        if (state.ScenarioObjects.HeldBy(member) is not null)
        {
            if (Now < until) world.Events.Add(0.2f, () => ReturnWhenFree(seat, until));
            return;
        }
        assigned[seat] = null;
        (member as ISimPartyMember)?.UseSprint(3f);
        member!.MoveTo(Vector3.Zero);
    }

    private bool CanDrive(SimCharacter? member) => member is not null && member.IsAlive() && world.Party.IsBotDriven(member);

    private Vector2 PickSafeTetherPullSpot(Vector2 bhPos, bool isMelee)
    {
        var dir = bhPos.LengthSquared() > 1e-4f ? Vector2.Normalize(bhPos) : new Vector2(0f, -1f);
        ReadOnlySpan<float> anglesDeg = [66f, 70f, 62f, 74f, 58f, 78f, 54f, 50f, -66f, -60f, -72f];
        ReadOnlySpan<float> radii = isMelee
            ? [8.0f, 8.6f, 9.2f, 9.8f, 10.5f, 11.5f]
            : [9.5f, 10.2f, 8.8f, 11.0f, 12.0f];

        Vector2? best = null;
        var bestScore = float.MaxValue;
        const float minLaserCenterClearance = 7.8f;
        var preferredRadius = isMelee ? 8.2f : 9.8f;

        foreach (var deg in anglesDeg)
        {
            var rad = deg * (MathF.PI / 180f);
            var rot = RotateVec(dir, rad);
            foreach (var r in radii)
            {
                var cand = rot * r;
                if (cand.Length() > ArenaRadius - 1.5f) continue;
                var clamped = world.Obstacles.ClampOutside(cand, margin: 1.5f);
                if (Vector2.DistanceSquared(clamped, cand) > 0.04f) continue;
                var seg = cand - bhPos;
                var len = seg.Length();
                if (len < 4.0f) continue;
                var laserDistToCenter = MathF.Abs(bhPos.X * seg.Y - bhPos.Y * seg.X) / len;
                if (laserDistToCenter < minLaserCenterClearance) continue;

                var score = (deg < 0f ? 50f : 0f)
                          + MathF.Abs(MathF.Abs(deg) - 67f) * 0.25f
                          + MathF.Abs(r - preferredRadius) * 0.8f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = cand;
                }
            }
        }

        if (best is { } found) return found;
        var fallback = RotateVec(dir, 67f * (MathF.PI / 180f)) * preferredRadius;
        return world.Obstacles.ClampOutside(fallback, margin: 1.5f);
    }
}
