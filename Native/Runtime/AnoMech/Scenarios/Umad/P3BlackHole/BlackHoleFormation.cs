using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Umad.UmadConstants;
using static AnoMech.Scenarios.Umad.P3BlackHole.BlackHoleArena;

namespace AnoMech.Scenarios.Umad.P3BlackHole;

internal sealed class BlackHoleFormation(UmadP3BlackHoleState state, SimWorld world, RoleList roles, bool fullStage)
{
    private const int HolderIndex = 2;
    private const float SideTieTolerance = 1e-3f;
    private const float TowerX = 10f;
    private const float TowerGap = 1.5f;
    private ImplosionRoute? implosion;

    internal IAiMove DodgeSlap(int slapIndex, int kefkaIndex)
    {
        var move = SlapSpots(slapIndex, kefkaIndex);
        for (int i = 0; i < 8; i++)
        {
            var member = world.Party.Get(i);
            if (member is null || !member.IsAlive()) continue;
            AnoMech.Core.DiagnosticLog.Info(
                $"[UmadP3BlackHoleAi] DodgeSlap({slapIndex},{kefkaIndex}): role{i} from ({member.Position.X:F1},{member.Position.Z:F1}) -> target {move[i]}.");
        }
        return move;
    }

    private IAiMove SlapSpots(int slapIndex, int kefkaIndex)
    {
        var attack = state.SlapAttacks[slapIndex];
        var facing = state.KefkaPosition[kefkaIndex];
        var direction = attack == ActionId.SlapHappy_Right ? facing.Flip() : facing;
        var left = attack == ActionId.SlapHappy_Left;
        if (fullStage) return FullStageSlap(left).ApplyPositions(direction.Apply);
        if (left) return AiMove.All(new(9f, 0f)).ApplyPositions(direction.Apply).ApplyPositions(p => p.Multiply(1, 9f / 7f));
        return AiMove.Create(
            new(7f, 7f), new(7f, 7f), new(9f, 0f), new(9f, 0f),
            new(7f, -7f), new(7f, -7f), new(7f, -7f), new(7f, -7f))
            .NaturalOrder().ApplyPositions(direction.Apply);
    }

    private static IPositionStep FullStageSlap(bool left) => left
        ? AiMove.Create(new(7.4f, 0f), new(7.6f, 0f), new(7.8f, 0f), new(7.8f, 0f),
            new(7.8f, 0f), new(7.8f, 0f), new(7.8f, 0f), new(7.8f, 0f)).NaturalOrder()
        : AiMove.Create(new(6.2f, 4.6f), new(6.4f, 4.8f), new(7.6f, 0f), new(7.6f, 0f),
            new(6.2f, -4.6f), new(6.2f, -4.6f), new(6.2f, -4.6f), new(6.2f, -4.6f)).NaturalOrder();

    internal IAiMove DodgeEdict()
    {
        var boss = state.ScenarioObjects.Chaos;
        if (boss is null) return StackCentre();

        var bossPos = new Vector2(boss.Position.X, boss.Position.Z);
        var fwd = new Vector2(MathF.Sin(boss.Rotation), MathF.Cos(boss.Rotation));
        const float margin = 3f;

        var s = margin - Vector2.Dot(bossPos, fwd);
        var target = s > 0f ? -fwd * s : Vector2.Zero;
        if (fullStage && target.Length() > ArenaRadius - 1.5f)
            target = Vector2.Normalize(target) * (ArenaRadius - 1.5f);
        AnoMech.Core.DiagnosticLog.Info(
            $"[UmadP3BlackHoleAi] DodgeEdict: boss at ({bossPos.X:F1},{bossPos.Y:F1}) rot={boss.Rotation:F3} -> target ({target.X:F1},{target.Y:F1}).");
        return AiMove.All(target);
    }

    // Damning Edict (rect 60x80 projected from the boss) and Look Upon Me and Despair
    // (rect 100x16 along the KefkaPosition[2] axis through center) snapshot only ~1.4s
    // apart — too tight to dodge in two hops. Hold one spot safe from both: behind the
    // edict boss and clear of the Look-Upon corridor.
    internal IAiMove DodgeEdictAndLookUpon()
    {
        var theta = state.KefkaPosition[2].RadiansFromNorth;
        var axis = new Vector2(-MathF.Sin(theta), MathF.Cos(theta));     // Look-Upon line direction
        var lookRight = new Vector2(MathF.Cos(theta), MathF.Sin(theta)); // perpendicular to it
        const float lookSafe = 11f;   // past the 8y half-width, with margin
        const float behind = 3f;      // distance to stand behind the boss

        var boss = state.ScenarioObjects.Chaos;
        if (boss is null) return AiMove.All(lookRight * lookSafe);

        var bossPos = new Vector2(boss.Position.X, boss.Position.Z);
        var fwd = new Vector2(MathF.Sin(boss.Rotation), MathF.Cos(boss.Rotation));
        var denom = Vector2.Dot(axis, fwd);

        float Fwd(Vector2 p) => Vector2.Dot(p - bossPos, fwd);   // < 0 = behind the boss

        // A corridor edge offset by sign*lookSafe (always clear of Look-Upon), slid along
        // the line only as far as needed to sit at least `behind` the boss. The slide is
        // capped at the arena wall: with the boss facing nearly across the line it would
        // otherwise run tens of yards out.
        Vector2 Seat(float sign)
        {
            var edge = lookRight * (sign * lookSafe);
            var f = Fwd(edge);
            if (f <= -behind || MathF.Abs(denom) < 0.1f) return edge;
            var maxSlide = MathF.Sqrt((ArenaRadius - 1f) * (ArenaRadius - 1f) - lookSafe * lookSafe);
            var t = Math.Clamp((-behind - f) / denom, -maxSlide, maxSlide);
            return edge + axis * t;
        }

        var a = Seat(1f);
        var b = Seat(-1f);
        bool aOk = Fwd(a) < -1f, bOk = Fwd(b) < -1f;
        if (aOk == bOk) return AiMove.All(a.LengthSquared() <= b.LengthSquared() ? a : b);
        return AiMove.All(aOk ? a : b);
    }

    internal IAiMove DodgeImplosion(int wave)
    {
        if (state.ScenarioObjects.Chaos is not { } boss) return StackCentre();
        if (wave == 0 || implosion is null)
        {
            var axis = boss.Rotation + (state.ImplosionAttack == ActionId.LongitudinalImplosion ? 0f : MathF.PI / 2f);
            implosion = ImplosionRoute.Find(new(boss.Position.X, boss.Position.Z), axis, SlapSpots(2, 3), SlapCentres(2, 3));
        }
        return implosion.ForWave(wave);
    }

    private Vector2[] SlapCentres(int slapIndex, int kefkaIndex)
    {
        var mul = state.SlapAttacks[slapIndex] == ActionId.SlapHappy_Left ? -1f : 1f;
        return Enumerable.Range(0, 3)
                         .Select(row => state.KefkaPosition[kefkaIndex].Apply(new Vector3(10f * mul, 0f, -10f + row * 10f)))
                         .Select(p => new Vector2(p.X, p.Z))
                         .ToArray();
    }

    internal IAiMove SplitHolder(bool leaveWithoutTether)
    {
        var coords = new Vector2?[8];
        var tether = state.ScenarioObjects.HeldBy(roles.Get(HolderIndex));
        if (leaveWithoutTether || tether is not null)
            coords[(int)roles[HolderIndex]] = HolderSpot(tether);
        return AiMove.Create(coords).NaturalOrder();
    }

    internal IAiMove SplitParty()
    {
        var spot = HolderSpot(state.ScenarioObjects.HeldBy(roles.Get(HolderIndex)));
        var coords = new Vector2?[8];
        Array.Fill(coords, -spot);
        coords[(int)roles[HolderIndex]] = null;
        return AiMove.Create(coords).NaturalOrder();
    }

    private Vector2 HolderSpot(SimTether? tether)
    {
        var theta = state.KefkaPosition[4].RadiansFromNorth;
        var blackHole = (tether ?? state.ScenarioObjects.Tethers.FirstOrDefault())?.A;
        var alpha = blackHole is { } bh
                        ? MathF.Atan2(bh.Position.X, -bh.Position.Z)
                        : theta + MathF.PI / 2f;

        // Of alpha±45°, at least one clears the 8y half-width corridor (edge perpendicular
        // = edge·|sin(β-θ)|, ≥ 12.7y even with the hole on the line). Take the side farther
        // from the line — the larger |sin(β-θ)| — which is always the safe one. A hole on the
        // line or square to it ties, and the tie goes to `plus` on every client: a peer's copy
        // of the hole stands a float rounding away from the host's.
        var plus = alpha + MathF.PI / 4f;
        var minus = alpha - MathF.PI / 4f;
        var beta = MathF.Abs(MathF.Sin(minus - theta)) > MathF.Abs(MathF.Sin(plus - theta)) + SideTieTolerance ? minus : plus;

        const float edge = 18f;   // ride out to the arena edge, past the hole's r=17 ring
        return new Vector2(edge * MathF.Sin(beta), -edge * MathF.Cos(beta));
    }

    internal IAiMove PrepositionForStomp() => fullStage ? StackCentre() :
        AiMove.Create(new(0, -5), new (0, -5), new (0, -5), new (0, -5),
                    new (0, 5), new(0, 5), new (0, 5), new (0, 5))
              .NaturalOrder()
              .ApplyPositions(state.KefkaPosition[4].Apply);

    internal IAiMove StompBlizzardCorners()
    {
        var corners = fullStage
            ? AiMove.Create(
                  new(-0.5f, -10f), new(0.5f, -10f), new(-0.5f, -10.5f), new(0.5f, -10.5f),
                  new(-0.5f, 10f), new(0.5f, 10f), new(-0.5f, 10.5f), new(0.5f, 10.5f))
            : AiMove.Create(
                  new(-8f, -10f), new(8f, -10f), new(-10f, -9f), new(10f, -9f),
                  new(-8f, 10f), new(8f, 10f), new(-10f, 9f), new(10f, 9f));
        return corners.NaturalOrder().ApplyPositions(state.KefkaPosition[4].Apply);
    }

    internal IAiMove StompStackAndTowers() => Stomp(0, 1, swapping: false);
    internal IAiMove StompSwapWest() => Stomp(0, 0, swapping: true);
    internal IAiMove StompSwapEast() => Stomp(1, 1, swapping: true);

    private IAiMove Stomp(int fromSide, int toSide, bool swapping)
    {
        var supportsStack = !state.StackTargets[0].IsDps() ^ swapping;
        var stack = supportsStack ? 0 : 4;
        var tower = supportsStack ? 4 : 0;
        var coords = new Vector2?[8];
        for (var side = fromSide; side <= toSide; side++)
        {
            var x = side == 0 ? -TowerX : TowerX;
            coords[stack + side] = Vector2.Zero;
            coords[stack + side + 2] = Vector2.Zero;
            coords[tower + side] = new Vector2(x, -TowerGap);
            coords[tower + side + 2] = new Vector2(x, TowerGap);
        }
        return AiMove.Create(coords).NaturalOrder().ApplyPositions(state.KefkaPosition[4].Apply);
    }
}
