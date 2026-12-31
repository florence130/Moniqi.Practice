using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Umad.P3BlackHole;
using static AnoMech.Scenarios.Umad.P3BlackHole.BlackHoleArena;

namespace AnoMech.Scenarios.Umad.P3Full;

internal sealed class FullBlackHoleTanks(UmadP3FullState phase, SimWorld simulation, RoleList priorityRoles)
    : BlackHoleTanks(phase.BlackHole, simulation)
{
    private readonly PartyRole chaosTank = phase.Decisive2ChaosTank;
    private readonly PartyRole exdeathTank = phase.Decisive2ExdeathTank;
    private readonly float bossFollowStopOffset = UmadP3FullStateOverrides.ClampBossFollowStopOffset(phase.BossFollowStopOffset);
    internal override void Opening(AiManager ai, float offset)
    {
        ai.Automarker(offset + 8.80f, BuildCnBlackHoleMarkers, owner: this);
        world.Events.Add(offset + 143.7f, () => world.Party.ClearOwnedMarks(this));
        ai.Move(offset + 5f, StackCentreTanksHoldBossesCentred, sprint: true);
        ai.Move(offset + 9.5f, StackCentreTanksHoldBossesCentred);
        ai.Move(offset + 13f, StackCentre);
    }

    internal override void FirstThunder(AiManager ai, float offset)
    {
        world.Events.Add(offset + 39.4f, () => CenterTank(state.ThunderSet1));
        ai.Move(offset + 39.45f, MoveMtClearOfFirstThunder, sprint: true);
        world.Events.Add(offset + 42.10f, () => CenterTank(state.ThunderSet1));
        ai.Move(offset + 43.19f, () => SwapThunderTanks(state.ThunderSet1));
        Clearance(state.ThunderSet1, offset, 39.5f, 43.19f, 43.5f, 46.2f);
    }

    internal override void SecondThunder(AiManager ai, float offset)
    {
        world.Events.Add(offset + 79.6f, () => CenterTank(state.ThunderSet2));
        ai.Move(offset + 79.65f, MovePartyClearOfSecondThunder, sprint: true);
        world.Events.Add(offset + 83.35f, () => CenterTank(state.ThunderSet2));
        ai.Move(offset + 84.2f, SwapSecondThunderTanksKeepChaosCentered, sprint: true);
        Clearance(state.ThunderSet2, offset, 80.5f, 84.2f, 85.6f, 87.5f);
    }

    internal override void Finish(AiManager ai, float offset)
    {
        ai.Move(offset + 158f, () => BlizzardRingSpots(0f), sprint: true);
        ai.Move(offset + 160.2f, () => BlizzardRingSpots(0.45f));
        ai.Move(offset + 163f, StackCentre);
    }

    internal override void AnchorForImplosion()
    {
        var ct = world.Party.Get(chaosTank);
        if (ct is null || !ct.IsAlive() || !world.Party.IsBotDriven(ct)) return;
        var spot = state.KefkaPosition[3].Rotate(1).Apply(new Vector3(0f, 0f, -4.2f));
        ct.MoveTo(spot);
    }

    private Dictionary<PartyRole, Sign> BuildCnBlackHoleMarkers() => new()
    {
        [priorityRoles[4]] = Sign.Attack1,
        [priorityRoles[0]] = Sign.Attack2,
        [priorityRoles[3]] = Sign.Attack3,
        [priorityRoles[5]] = Sign.Bind1,
        [priorityRoles[1]] = Sign.Bind2,
        [priorityRoles[7]] = Sign.Bind3,
        [priorityRoles[6]] = Sign.Ignore1,
        [priorityRoles[2]] = Sign.Ignore2,
    };

    private IAiMove StackCentreTanksHoldBossesCentred()
    {
        var chaosSpot = BossCenterPullSpot(state.ScenarioObjects.Chaos, world.Party.Get(chaosTank), 6.0f);
        var exdeathSpot = BossCenterPullSpot(state.ScenarioObjects.Exdeath, world.Party.Get(exdeathTank), 3.8f);
        var coords = new Vector2?[8];
        for (var i = 0; i < 8; i++) coords[i] = Vector2.Zero;
        coords[(int)chaosTank] = chaosSpot;
        coords[(int)exdeathTank] = exdeathSpot;
        return AiMove.Create(coords).NaturalOrder();
    }

    private Vector2 BossCenterPullSpot(SimCharacter? boss, SimCharacter? tank, float fallbackStopDist)
    {
        if (boss is null || !boss.IsAlive()) return Vector2.Zero;
        var bossPos = new Vector2(boss.Position.X, boss.Position.Z);
        if (bossPos.LengthSquared() <= 0.64f) return Vector2.Zero;
        var baseStop = boss.HitboxRadius + (tank?.HitboxRadius ?? 0f);
        if (baseStop < 1.0f) baseStop = fallbackStopDist;
        var stopDist = MathF.Min(baseStop + bossFollowStopOffset, ArenaRadius - 2f);
        return -Vector2.Normalize(bossPos) * stopDist;
    }

    private IAiMove MoveMtClearOfFirstThunder()
    {
        var (first, _) = ThunderIIIPlanning.Roles(state.ThunderSet1);
        var otherTank = first == PartyRole.MainTank ? PartyRole.OffTank : PartyRole.MainTank;
        var exPos = state.ScenarioObjects.Exdeath is { } ex
            ? new Vector2(ex.Position.X, ex.Position.Z)
            : Vector2.Zero;
        var otherPos = world.Party.Get(otherTank) is { } other
            ? new Vector2(other.Position.X, other.Position.Z)
            : exPos;
        var coords = new Vector2?[8];
        coords[(int)otherTank] = PickThunderSafeSpot(exPos, otherPos, 11.5f);
        return AiMove.Create(coords).NaturalOrder();
    }

    private IAiMove MovePartyClearOfSecondThunder()
    {
        var (first, _) = ThunderIIIPlanning.Roles(state.ThunderSet2);
        var exPos = state.ScenarioObjects.Exdeath is { } ex
            ? new Vector2(ex.Position.X, ex.Position.Z)
            : Vector2.Zero;
        var coords = new Vector2?[8];
        for (int i = 0; i < 8; i++)
        {
            var role = (PartyRole)i;
            if (role == first) continue;
            if (world.Party.Get(i) is not { } member || !member.IsAlive()) continue;
            var pos = new Vector2(member.Position.X, member.Position.Z);
            if (role == chaosTank)
            {
                var preferredPos = exPos.LengthSquared() > 1f
                    ? exPos + Vector2.Normalize(-exPos) * 11.5f
                    : pos;
                coords[i] = PickThunderSafeSpot(exPos, preferredPos, 11.5f);
            }
            else if (Vector2.DistanceSquared(pos, exPos) < 11.0f * 11.0f)
            {
                coords[i] = PickThunderSafeSpot(exPos, pos, 11.5f);
            }
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private IAiMove SwapSecondThunderTanksKeepChaosCentered()
    {
        var (first, second) = ThunderIIIPlanning.Roles(state.ThunderSet2);
        if (second is not { } secondRole) return AiMove.Create().NaturalOrder();
        if (first != exdeathTank || secondRole != chaosTank)
            return SwapThunderTanks(state.ThunderSet2);

        var chaosPos = state.ScenarioObjects.Chaos is { } ch
            ? new Vector2(ch.Position.X, ch.Position.Z)
            : Vector2.Zero;
        var exPos = state.ScenarioObjects.Exdeath is { } ex
            ? new Vector2(ex.Position.X, ex.Position.Z)
            : new Vector2(0f, 7.4f);
        var diff = exPos - chaosPos;
        var dir = diff.LengthSquared() > 0.25f ? Vector2.Normalize(diff) : new Vector2(0f, 1f);
        var ctSpot = exPos;
        var etSpot = PickThunderSafeSpot(exPos, exPos, exPos + dir * 11.5f, 11.5f);

        var coords = new Vector2?[8];
        coords[(int)chaosTank] = ctSpot;
        coords[(int)exdeathTank] = etSpot;
        for (int i = 2; i < 8; i++)
        {
            if (world.Party.Get(i) is not { } member || !member.IsAlive()) continue;
            var pos = new Vector2(member.Position.X, member.Position.Z);
            if (Vector2.DistanceSquared(pos, exPos) < 11.0f * 11.0f)
                coords[i] = PickThunderSafeSpot(exPos, pos, 11.5f);
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private void CenterTank(ThunderIIIAssignment plan)
    {
        if (state.ScenarioObjects.Exdeath is not { } exdeath || !exdeath.IsAlive()) return;
        var (first, _) = ThunderIIIPlanning.Roles(plan);
        if (world.Party.Get((int)first) is not { } firstMember || !firstMember.IsAlive() || !world.Party.IsBotDriven(firstMember)) return;
        (firstMember as ISimPartyMember)?.UseSprint(2.0f);
        firstMember.MoveTo(new Vector3(exdeath.Position.X, 0f, exdeath.Position.Z), speed: AiManager.SprintSpeed);
    }

    protected override void EnforceClearance(PartyRole first, PartyRole? second)
    {
        if (state.ScenarioObjects.Exdeath is not { } exdeath || !exdeath.IsAlive()) return;
        var bossPos = new Vector2(exdeath.Position.X, exdeath.Position.Z);
        var firstMember = world.Party.Get((int)first);
        var firstAlive = firstMember is not null && firstMember.IsAlive();
        var firstPos = firstAlive ? new Vector2(firstMember!.Position.X, firstMember.Position.Z) : Vector2.Zero;
        var firstAtBoss = firstAlive && (firstPos - bossPos).LengthSquared() <= 36f;
        if (firstAtBoss && second is { } next) ClearSeat(next, bossPos, firstPos);
        foreach (var (role, _) in world.Party.FilledSlots())
            if (role != first && role != second) ClearSeat(role, bossPos, firstAtBoss ? firstPos : null);
    }

    private void ClearSeat(PartyRole role, Vector2 boss, Vector2? tank)
    {
        if (world.Party.Get(role) is not { } member || !member.IsAlive() || !world.Party.IsBotDriven(member)) return;
        var position = new Vector2(member.Position.X, member.Position.Z);
        var bossDistance = (position - boss).LengthSquared();
        var tankDistance = tank.HasValue ? (position - tank.Value).LengthSquared() : float.PositiveInfinity;
        const float clear = ThunderClearDistance * ThunderClearDistance;
        if (bossDistance >= clear && tankDistance >= clear) return;
        var other = tank ?? boss;
        var target = tankDistance < bossDistance
            ? PickThunderSafeSpot(other, boss, position, 11.5f)
            : PickThunderSafeSpot(boss, other, position, 11.5f);
        (member as ISimPartyMember)?.UseSprint(2f);
        member.MoveTo(new Vector3(target.X, 0f, target.Y), speed: AiManager.SprintSpeed);
    }

    private Vector2 PickThunderSafeSpot(Vector2 anchor, Vector2 current, float minDist)
        => PickThunderSafeSpot(anchor, anchor, current, minDist);

    private Vector2 PickThunderSafeSpot(Vector2 primary, Vector2 secondary, Vector2 current, float minDist)
    {
        var maxRadius = ArenaRadius - 1.5f;
        var maxRadiusSq = maxRadius * maxRadius;
        var minClearSq = ThunderClearDistance * ThunderClearDistance;
        var offset = current - primary;
        var baseDir = offset.LengthSquared() > 1e-4f
            ? Vector2.Normalize(offset)
            : (primary.LengthSquared() > 1f ? Vector2.Normalize(-primary) : new Vector2(0f, 1f));

        bool IsValid(Vector2 p) =>
            p.LengthSquared() <= maxRadiusSq
            && Vector2.DistanceSquared(p, primary) >= minClearSq
            && Vector2.DistanceSquared(p, secondary) >= minClearSq;

        var direct = world.Obstacles.ClampOutside(primary + baseDir * minDist, margin: 1.5f);
        if (IsValid(direct))
            return direct;

        for (var step = 1; step <= 5; step++)
        {
            var angle = step * (MathF.PI / 6f);
            var candL = world.Obstacles.ClampOutside(primary + RotateVec(baseDir, angle) * minDist, margin: 1.5f);
            var candR = world.Obstacles.ClampOutside(primary + RotateVec(baseDir, -angle) * minDist, margin: 1.5f);
            var okL = IsValid(candL);
            var okR = IsValid(candR);
            if (okL && okR)
                return Vector2.DistanceSquared(candL, current) <= Vector2.DistanceSquared(candR, current) ? candL : candR;
            if (okL) return candL;
            if (okR) return candR;
        }

        var toCenter = primary.LengthSquared() > 1f ? Vector2.Normalize(-primary) : new Vector2(0f, 1f);
        var inward = world.Obstacles.ClampOutside(primary + toCenter * minDist, margin: 1.5f);
        if (Vector2.DistanceSquared(inward, secondary) < minClearSq)
        {
            var secToCenter = secondary.LengthSquared() > 1f ? Vector2.Normalize(-secondary) : toCenter;
            inward = world.Obstacles.ClampOutside(secondary + secToCenter * minDist, margin: 1.5f);
        }
        if (inward.LengthSquared() > maxRadiusSq)
            inward = Vector2.Normalize(inward) * maxRadius;
        return inward;
    }

    private static IAiMove BlizzardRingSpots(float angleOffset)
    {
        var coords = new Vector2?[8];
        const float radius = 12.5f;
        for (int i = 0; i < 8; i++)
        {
            var angle = angleOffset + i * (MathF.PI / 4f);
            coords[i] = new Vector2(MathF.Sin(angle) * radius, -MathF.Cos(angle) * radius);
        }
        return AiMove.Create(coords).NaturalOrder();
    }
}
