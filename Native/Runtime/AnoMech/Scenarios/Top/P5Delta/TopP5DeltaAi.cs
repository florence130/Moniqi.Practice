using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P5;
using static AnoMech.Scenarios.Top.TopConstants.Geometry;

namespace AnoMech.Scenarios.Top.P5Delta;

// First AI strategy for TOP P5 Delta. Reads the shared TopP5DeltaState so its
// movement decisions stay in sync with the scenario's randomized layout, and
// schedules movement through World.Events so it can react to fight timestamps.
public sealed class TopP5DeltaAi : IScenarioAi<TopP5DeltaState>
{
    // Tether-resolve positions in scenario-local coords (origin (0,0) = world (100,100)).
    // Even slots are caller-specified, odd slots are mirrored across the east-west axis
    // (same X, negated Z) so each pair lands on opposite sides. EyeSpawn==South flips
    // the entire layout 180° (negate both X and Z).

    public string Name => "Standard";

    private TopP5DeltaState state = null!;
    private bool mlm;
    private int FirstNear => state.SwivelCannonSide.Mul * state.EyeSpawn.Mul > 0 ? 4 : 5;

    internal const float ClearWorldsAt = 56.9f;
    internal const float FaceAt = 40;

    private void MarkWorlds(SimWorld world)
    {
        void Assign(bool jumps)
        {
            var party = world.Party.FilledSlots().Where(slot => slot.member.IsAlive()).ToArray();
            var near = party.Where(slot => slot.member.HasStatus(TopConstants.StatusId.HelloNearWorld)).ToArray();
            var far = party.Where(slot => slot.member.HasStatus(TopConstants.StatusId.HelloDistantWorld)).ToArray();
            if (near.Length != 1 || far.Length != 1 || near[0].role == far[0].role ||
                near[0].role != state.NearWorldRole || far[0].role != state.FarWorldRole) return;
            SwivelRoles(AiMove.Create()).ApplySwaps(roles =>
            {
                void Mark(int slot, Sign sign)
                {
                    if (world.Party.Get(roles.RoleAt(slot)) is { } member)
                        world.Party.TryMarkUnassigned(sign, member, state);
                }
                if (mlm)
                {
                    if (!jumps)
                    {
                        Mark(0, Sign.Bind1);
                        Mark(1, Sign.Bind2);
                        return;
                    }
                    Mark(7, Sign.Attack1);
                    Mark(6, Sign.Attack2);
                    Mark(FirstNear, Sign.Attack3);
                    Mark(FirstNear ^ 1, Sign.Attack4);
                    return;
                }
                Mark(0, Sign.Ignore2);
                Mark(1, Sign.Ignore1);
                Mark(2, Sign.Bind1);
                Mark(3, Sign.Bind2);
                Mark(FirstNear, Sign.Attack1);
                Mark(FirstNear ^ 1, Sign.Attack2);
                Mark(7, Sign.Attack3);
                Mark(6, Sign.Attack4);
            });
        }
        world.Events.Add(10.2f, () => Assign(false));
        if (mlm)
        {
            var lineMarks = new object();
            world.Events.Add(10.2f, () =>
            {
                Sign[] signs = [Sign.Attack1, Sign.Attack2, Sign.Attack3, Sign.Attack4];
                for (var i = 0; i < signs.Length; i++)
                    if (world.Party.Get(state.TetherOrder[4 + i]) is { } member)
                        world.Party.TryMarkUnassigned(signs[i], member, lineMarks);
            });
            world.Events.Add(30.1f, () => world.Party.ClearOwnedMarks(lineMarks));
            world.Events.Add(43.6f, () => Assign(true));
        }
        world.Events.Add(ClearWorldsAt, () => world.Party.ClearOwnedMarks(state));
    }

    public void Run(TopP5DeltaState s, SimWorld world) => Schedule(s, world, false);

    private bool continuous;
    internal AiManager Schedule(TopP5DeltaState s, SimWorld world, bool continuous,
        TopP5Strategy strategy = TopP5Strategy.Standard, bool moveParty = true)
    {
        this.continuous = continuous;
        mlm = continuous && strategy == TopP5Strategy.Mlm;
        state = s;
        var ai = new AiManager(world);
        if (continuous) MarkWorlds(world);
        if (!moveParty) return ai;
        ai.Move(0.5f, InitialPositions);
        ai.Move(continuous ? 10.55f : 13f, TetherPrePosition);
        ai.Move(continuous ? 19.35f : 21f, FistResolveSlots, precise: true);
        ai.Move(28.8f, TetherResolveStep);
        ai.Move(31.2f, HyperPulseBaitArms);
        // The monitor faces along its next 1.2y step. Stopping 0.4y short here
        // can tilt that step enough to clip the distant Beyond Defense target.
        ai.Move(36.2f, HyperPulseDodge, 0, precise: true);
        if (!continuous) ai.Move(38.4f, MonitorPositions);
        ai.Move(FaceAt, MonitorAdjustment, 0);
        if (continuous)
        {
            world.Events.Add(FaceAt + .3f, () =>
            {
                if (world.Party.Get(state.PlayerMonitorRole)?.HasStatus(state.PlayerMonitorSide.MonitorDebuffId) == true)
                    TopMoogleAi.FaceMonitor(world, state.PlayerMonitorRole,
                        MonitorStepDirection * state.EyeSpawn.Mul * MathF.PI / 2, .25f);
            });
            ai.Move(43.85f, SwivelDodge, jitter: 0, precise: true);
            // Stage outside the 10y break radius while the monitor and Pile
            // Pitch ruin stacks expire. Only the short closing step waits.
            ai.Move(48.35f, RescueUnsafe, jitter: 0, precise: true);
        }
        else
        {
            ai.Move(46f, SwivelDodge);
            ai.Move(50f, RescueUnsafe);
        }
        ai.Move(continuous ? 56.2f : 56f, ReturnToMiddle, _ => TopP5DeltaScenario.TargetableAgainAt,
            arrivalTime: continuous && world.Numbers is TopEncounterNumbers ? TopP5DeltaScenario.TargetableAgainAt : null);
        ai.Move(56.5f, TankForward);
        ai.Move(61.0f, BreakLastTether);
        return ai;
    }

    private void Swap01(IAiRoles s)
    {
        if (state.FistColors[0] == state.FistColors[2])
            s.ByPosition(0, 1);
    }

    private void Swap45(IAiRoles s)
    {
        if (state.FistColors[4] == state.FistColors[6])
            s.ByPosition(4, 5);
    }

    private void BeyondDefence(IAiPositions move)
    {
        if (state.BeyondDefenseTarget is { } beyondDefenseTarget) move.AddX(beyondDefenseTarget, 13f);
    }

    private void PlayerMonitorOffset(IAiPositions move)
    {
        move.AddY(state.PlayerMonitorRole, 2);
    }

    private int MonitorStepDirection => state.PlayerMonitorSide.Mul * state.OmegaMonitorSide.Mul;

    private void PlayerMonitorFacing(IAiPositions move) =>
        move.AddX(state.PlayerMonitorRole, 1.2f * MonitorStepDirection);

    private void OmegaMonitorSafeSide(IAiPositions move)
    {
        var mul = -state.OmegaMonitorSide.Mul * state.EyeSpawn.Mul;
        move.MultiplyY(0, mul);
        move.MultiplyY(1, mul);
        move.MultiplyY(2, mul);
        move.MultiplyY(3, mul);
    }

    private void SwivelSafeSide(IAiPositions move)
    {
        move.MultiplyY(state.SwivelCannonSide.Mul * state.EyeSpawn.Mul);
    }

    private void SwivelSwaps(IAiRoles s)
    {
        s.ByRole(state.TetherOrder[0], state.FarWorldRole);
        s.ByRole(state.FarWorldTetherIndex == 1 ? state.TetherOrder[0] : state.TetherOrder[1] , state.NearWorldRole);
        // make safe side plant consistent for Swivel Cannon
        if (state.SwivelCannonSide.Mul * state.EyeSpawn.Mul > 0)
            s.ByPosition(6, 7);
    }

    private void AdjustEyePosition(IAiPositions move)
    {
        move.MultiplyX(state.EyeSpawn.Mul);
    }

    private void AdjustStandardTethers(IAiPositions move) =>
        move.MultiplyX((continuous ? -1 : 1) * state.EyeSpawn.Mul);

    private IAiMove InitialPositions()
    {
        return AiMove.Create(
            new(-2.10f, -5.08f),
            new(2.10f, -5.08f),
            new(-0.7f, 5.7f),
            new(-0.7f, 6.5f),
            new(-0.7f, 7.3f),
            new(0.7f, 5.7f),
            new(0.7f, 6.5f),
            new(0.7f, 7.3f)
        ).NaturalOrder();
    }

    private IAiMove TetherPrePosition()
    {
        if (mlm)
            return AiMove.Create(
                new(13.63f, -3), new(13.63f, 3), new(9.63f, -7), new(9.63f, 7),
                new(-7.63f, -9.63f), new(-7.63f, 9.63f), new(-11.63f, -9.63f), new(-11.63f, 9.63f)
            ).Assignments(state.TetherOrder).ApplyPositions(AdjustEyePosition);
        return AiMove.Create(
            new(-6f, -3f),
            new(-6f, 3f),
            new(-10f, -7f),
            new(-10f, 7f),
            new(4f, -6f),
            new(4f, 6f),
            new(9.5f, -10f),
            new(9.5f, 10f)
        )
        .Assignments(state.TetherOrder)
        .ApplyPositions(AdjustStandardTethers);
    }

    private IAiMove FistResolveSlots()
    {
        if (mlm)
            return AiMove.Create(
                new(10, -3), new(10, 3), null, null,
                new(-9, -10), new(-9, 10), new(-10, -10), new(-10, 10)
            ).Assignments(state.TetherOrder).ApplySwaps(Swap01, Swap45).ApplyPositions(AdjustEyePosition);
        return AiMove.Create(
            new Vector2(-10f, -3f),
            new Vector2(-10f, 3f),
            null,
            null,
            new Vector2(8.5f, -10f),
            new Vector2(8.5f, 10f),
            null,
            null
        )
        .Assignments(state.TetherOrder)
        .ApplySwaps(Swap01, Swap45)
        .ApplyPositions(AdjustStandardTethers);
    }

    private IAiMove TetherResolveStep()
    {
        return AiMove.Create(
            null, null,
            new(continuous ? 10f : -10f, -3f),
            new(continuous ? 10f : -10f, 3f),
            null, null, null, null
        )
        .Assignments(state.TetherOrder)
        .ApplyPositions(AdjustEyePosition);
    }

    private IAiMove HyperPulseBaitArms()
    {
        return AiMove.Create(
            (continuous ? new[] { 4, 5, 2, 3, 0, 1 } : new[] { 0, 1, 2, 3, 4, 5 }).Select(i =>
                                         ArmUnitPlacements[i].MoveForward(0.5f)
                                                  .RotateAroundOrigin(
                                                      0.15f * state.ArmRotations[i].Mul * state.EyeSpawn.Mul)
                                                  .Position2)
                             .Prepend(new Vector2(0f, 6f))
                             .Prepend(new Vector2(0f, -6f))
                             .Cast<Vector2?>()
                             .ToArray()
        )
        .Assignments(state.TetherOrder)
        .ApplySwaps(Swap01, Swap45)
        .ApplyPositions(AdjustEyePosition);
    }

    private IAiMove HyperPulseDodge()
    {
        return AiMove.Create(
            new(0, 1f), 
            new(0, 1f),
            new(0, 1f),
            new(0, 1f),
            new(0, -12),
            new(0, 12),
            new(continuous ? -9 : 9, -10),
            new(continuous ? -9 : 9, 10)
        )
        .Assignments(state.TetherOrder)
        .ApplySwaps(Swap45)
        .ApplyPositions(BeyondDefence, PlayerMonitorOffset, OmegaMonitorSafeSide, AdjustEyePosition);
    }

    private IAiMove MonitorPositions()
    {
        return AiMove.Create(
            null, null, null, null,
            new(-10, -12),
            new(-10, 12),
            new(10, -12),
            new(10, 12)
        )
        .Assignments(state.TetherOrder)
        .ApplySwaps(Swap45)
        .ApplyPositions(AdjustEyePosition);
    }

    private IAiMove MonitorAdjustment()
    {
        return AiMove.Single(state.PlayerMonitorRole, new(0f, 1f))
        .ApplyPositions(
            BeyondDefence,
            PlayerMonitorOffset,
            PlayerMonitorFacing, // move monitor player a little so they face their monitor properly
            OmegaMonitorSafeSide,
            AdjustEyePosition
        );
    }

    private ISwapStep SwivelRoles(IAssignStep positions) =>
        positions.Assignments(state.TetherOrder).ApplySwaps(SwivelSwaps, Swap45);

    private IAiMove SwivelDodge()
    {
        // Mirror the crossing member and partner together. Leave 12–13y
        // between them, even when the first pair swapped fists.
        var crossing = mlm ? new Vector2(-10, 2) : new Vector2(-9.5f, continuous ? -2.5f : -9.5f);
        var waiting = mlm ? new Vector2(-12.6f, 14.4f) : new Vector2(-9.5f, 9.5f);
        if (mlm)
        {
            return SwivelRoles(AiMove.Create(
                new(0, 18.4f), new(0, 6.6f), new(10.5f, 15.4f), new(10.5f, 15.4f),
                FirstNear == 4 ? crossing : waiting, FirstNear == 5 ? crossing : waiting,
                new(15.4f, 10.4f), new(-18.4f, 2.4f)
            )).ApplyPositions(SwivelSafeSide, AdjustEyePosition);
        }
        return SwivelRoles(AiMove.Create(
            new(0f, 19f), // far
            new(0f, 6f),  // near
            new(9.5f, 17f),
            new(9.5f, 17f),
            FirstNear == 4 ? crossing : waiting,
            FirstNear == 5 ? crossing : waiting,
            new(16f, 10f),
            new(-19f, 1f)
        ))
        .ApplyPositions(SwivelSafeSide, AdjustEyePosition);
    }

    private IAiMove RescueUnsafe()
    {
        return AiMove.Single(
            FirstNear,
            mlm ? new(-10f, 8.6f) : new(-9.5f, 3.5f)
        )
        .Assignments(state.TetherOrder)
        .ApplySwaps(Swap45)
        .ApplyPositions(SwivelSafeSide, AdjustEyePosition);
    }

    private IAiMove ReturnToMiddle()
    {
        return AiMove.Create(
            new(-0.7f, 5.7f),
            new(-0.7f, 6.5f),
            new(-0.7f, 7.3f),
            new(0.7f, 5.7f),
            new(0.7f, 6.5f),
            new(0.7f, 7.3f),
            // Stay more than ten yalms apart until the final tether break.
            // The returning five-yalm boss is reachable from both sides.
            continuous ? new(6.6f, 3f) : new(8f, 4f),
            continuous ? new(-7f, 1f) : new(-9f, 1f)
        )
        .Assignments(state.TetherOrder)
        .ApplySwaps(SwivelSwaps)
        .ApplyPositions(SwivelSafeSide, AdjustEyePosition);
    }

    private IAiMove TankForward()
    {
        return AiMove.Single(PartyRole.OffTank, new(0, continuous ? -7f : -8f))
            .ApplyPositions(SwivelSafeSide, AdjustEyePosition);
    }

    private IAiMove BreakLastTether()
    {
        return AiMove.Create(
            null, null, null, null, null, null,
            new(4f, 2.7f),
            new(-4f, 2.5f)
        )
        .Assignments(state.TetherOrder)
        .ApplySwaps(SwivelSwaps)
        .ApplyPositions(SwivelSafeSide, AdjustEyePosition);
    }
}
