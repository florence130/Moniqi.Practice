using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Top.P5;

namespace AnoMech.Scenarios.Top.P5Sigma;

public sealed class TopP5SigmaAi : IScenarioAi<TopP5SigmaState>
{
    internal const float LaserLaneAt = 48.2f;
    public string Name => "Standard";

    private TopP5SigmaState state = null!;
    private RoleList markingsOrder = null!;
    private bool mlm;

    public void Run(TopP5SigmaState s, SimWorld world) => Schedule(s, world, false);

    internal AiManager Schedule(TopP5SigmaState s, SimWorld world, bool continuous,
        TopP5Strategy strategy = TopP5Strategy.Standard, bool moveParty = true)
    {
        state = s;
        mlm = continuous && strategy == TopP5Strategy.Mlm;
        var ai = new AiManager(world);

        var handBait = state.HandBait;
        var hWJumpsOrder = state.HelloWorldJumpOrder;
        markingsOrder = new(world.Party, [handBait[0], hWJumpsOrder[0], handBait[1], hWJumpsOrder[1],
                        hWJumpsOrder[2], hWJumpsOrder[3], state.HelloWorldTargets[0], state.HelloWorldTargets[1]]);

        ai.Automarker(mlm ? 43.9f : 43.5f, MarkerMapping, owner: continuous ? state : null);
        if (mlm) new TopP5SigmaMlmAi(state).Schedule(ai, moveParty);
        if (!moveParty) return ai;
        ai.Move(0.5f, InitialPositions);
        if (!mlm)
        {
            ai.Move(14.1f, LineupNextToOmegaM);
            ai.Move(continuous ? 22.05f : 20f, WaveCannonSpread, _ => continuous ? 29f : null, arrivalTime: 29f);
            ai.Move(32f, KnockbackPrePosition);
            ai.Move(36f, KnockbackPosition, _ => continuous ? 39.5f : null, jitter: 0.1f, arrivalTime: 39.5f);
            ai.Move(41.5f, TowerPositions, jitter: 0.1f);
        }
        ai.Move(44f, InitialPositions, jitter: 3f);
        // The rotation cue appears at 47.88. Take the lane as soon as it is known.
        ai.Move(continuous ? LaserLaneAt : 50f, RearLasersPrePosition, _ => continuous ? 56.5f : null, arrivalTime: 56.5f);
        ai.Move(continuous ? 58.8f : 58f, AdjustForLegs, _ => continuous ? 60.5f : null, arrivalTime: 60.5f);
        ai.Move(62f, HelloWorldPositions, jitter: mlm ? .1f : .3f, arrivalTime: 67f, precise: mlm);
        // The final pair snapshots at 69.8. Regroup for the 72.46 return
        // after that hit, keeping the standalone exercise's original ending.
        ai.Move(continuous ? 70.05f : 73f, InitialPositions, _ => TopP5SigmaScenario.TargetableAgainAt,
            arrivalTime: continuous && world.Numbers is TopEncounterNumbers ? TopP5SigmaScenario.TargetableAgainAt : null);
        return ai;
    }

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

    private IAiMove LineupNextToOmegaM()
    {
        return AiMove.Create(
            new(-2, -18), new(2, -18),
            new(-2, -15), new(2, -15),
            new(-2, -13), new(2, -13),
            new(-2, -11), new(2, -11)
        )
        .Assignments(state.Order.List)
        .ApplyPositions(state.NewNorthA.Apply);
    }

    private IAiMove WaveCannonSpread()
    {
        return AiMove.Create(
            new(0f, -12.5f),  // N
            new(8.8f, -8.8f), // NE
            new(12.5f, 0f),   // E
            new(8.8f, 8.8f),  // SE
            new(0f, 12.5f),   // S
            new(-8.8f, 8.8f), // SW
            new(-12.5f, 0f),  // W
            new(-8.8f, -8.8f) // NW
        )
        .Assignments(WaveCannonAssignments())
        .ApplyPositions(FarGlitchWaveCannonAdjustment, state.NewNorthA.Apply);
    }
    
    private IReadOnlyList<PartyRole> WaveCannonAssignments()
    {
        return [
            state.FullPair(0).left,
            state.HalfPair(1).baiting,
            state.FullPair(1).right,
            state.HalfPair(0).marked,
            state.FullPair(0).right,
            state.HalfPair(1).marked,
            state.FullPair(1).left,
            state.HalfPair(0).baiting,
        ];
    }

    private IAiMove KnockbackPrePosition()
    {
        return AiMove.Create(
            new(0f, -4f),     // N (absolute)
            new(2.8f, -2.8f), // NE
            new(4f, 0f),      // E
            new(2.8f, 2.8f),  // SE
            new(0f, 4f),      // S
            new(-2.8f, 2.8f), // SW
            new(-4f, 0f),     // W
            new(-2.8f, -2.8f) // NW
        )
        .Assignments(WaveCannonAssignments())
        .ApplySwaps(AbsoluteToRelativeClockSpot);
    }
    

    private IAiMove KnockbackPosition()
    {
        return (state.GlitchType == GlitchType.Mid
                    ? AiMove.Create(
                        new(-1.5f, 0.7f),  // A
                        new(-0.7f, -1.5f), // 1
                        new(-0.7f, 1.5f),  // B
                        new(0.7f, -1.5f),  // 2
                        new(0.7f, 1.5f),   // C
                        new(-1.5f, 0.7f),  //  3
                        new(1.5f, 0.7f),  //D
                        new(1.5f, 0.7f)   //4
                    )
                    : AiMove.Create(
                        new (-1.8f, 0),    // A
                        new (0, -1.8f),    // 1
                        new (-1.2f, 1.2f), // B
                        new (0, -1.8f),    // 2
                        new (1.2f, 1.2f),  // C
                        new (-1.2f, 1.2f), // 3
                        new(1.8f, 0),      // D
                        new (1.2f, 1.2f)   // 4
                    )
               )
               .Assignments(WaveCannonAssignments())
               .ApplySwaps(AbsoluteToRelativeClockSpot)
               .ApplyPositions(state.AdjustedNorthA.Apply);
    }

    private IAiMove TowerPositions()
    {
        return (state.GlitchType == GlitchType.Mid
                    ? AiMove.Create(
                        new(-15.7f, 6.5f),  // A
                        new(-6.5f, -15.7f), // 1
                        new(-6.5f, 15.7f),  // B
                        new(6.5f, -15.7f),  // 2
                        new(6.5f, 15.7f),   // C
                        new(-15.7f, 6.5f),  //  3
                        new(15.7f, 6.5f),   //D
                        new(15.7f, 6.5f)    //4
                    )
                    : AiMove.Create(
                        new (-19f, -1),    // A
                        new (1, -19f),    // 1
                        new (-13.7f, 13.1f), // B
                        new (-1, -19f),    // 2
                        new (13.1f, 13.7f),  // C
                        new (-13.1f, 13.7f), // 3
                        new(19f, -1),      // D
                        new (13.7f, 13.1f)   // 4
                    )
               )
               .Assignments(WaveCannonAssignments())
               .ApplySwaps(AbsoluteToRelativeClockSpot)
               .ApplyPositions(state.AdjustedNorthA.Apply);
    }

    private Dictionary<PartyRole, Sign> MarkerMapping()
    {
        return new Dictionary<PartyRole, Sign>()
        {
            [markingsOrder[0]] = mlm ? Sign.Ignore1 : Sign.Bind1,
            [markingsOrder[1]] = Sign.Attack1,
            [markingsOrder[2]] = mlm ? Sign.Ignore2 : Sign.Bind2,
            [markingsOrder[3]] = Sign.Attack2,
            [markingsOrder[4]] = Sign.Attack3,
            [markingsOrder[5]] = Sign.Attack4,
            [markingsOrder[6]] = mlm ? Sign.Bind2 : Sign.Triangle,
            [markingsOrder[7]] = mlm ? Sign.Bind1 : Sign.Cross,
        };
    }

    private IAiMove RearLasersPrePosition()
    {
        return AiMove.Create(
            new(6.5f, -17),
            new(6.5f, -17),
            new(6.5f, -17),
            new(-6.5f, 17),
            new(-6.5f, 17),
            new(-6.5f, 17),
            new(-6.5f, 17),
            new(-6.5f, 17)
        )
        .Assignments(markingsOrder.List)
        .ApplyPositions(SpinnerRotation, state.NewNorthB.Apply);
    }

    private IAiMove AdjustForLegs()
    {
        return state.OmegaFAttack == OmegaAttack.Staff
            ? AiMove.Create().NaturalOrder()
            : AiMove.Create(
                new(2f, -18f),
                new(2f, -18f),
                new(2f, -18f),
                new (-2f, 18f),
                new (-2f, 18f),
                new (-2f, 18f),
                new (-2f, 18f),
                new (-2f, 18f)
            )
            .Assignments(markingsOrder.List)
            .ApplyPositions(SpinnerRotation, state.NewNorthB.Apply);
    }


    private IAiMove HelloWorldPositions()
    {
        if (mlm)
        {
            var clockwise = -state.SpinnerRotation.Mul;
            return AiMove.Create(
                new(-11, -15.5f), new(18.6f * clockwise, 0), new(11, -15.5f), new(-18.6f * clockwise, 0),
                new(3.8f, 10.3f), new(5.4f, 17.3f), new(-5, 15.2f), new(-9.8f * clockwise, 0)
            ).Assignments(markingsOrder.List).ApplyPositions(state.NewNorthB.Apply);
        }
        return AiMove.Create(
            new(-13.5f, -14.2f),
            new(0, -19.5f),
            new(13.5f, -14.2f),
            new(19.5f, 0),
            new(18.9f, 5),
            new(0, 19.5f),
            new(10f, 0),
            new(0f, 10f)
        )
        .Assignments(markingsOrder.List)
        .ApplyPositions(SpinnerRotation, state.NewNorthB.Apply);
    }

    private void AbsoluteToRelativeClockSpot(IAiRoles s)
    {
        s.Offset(-state.NewNorthA.Index());
    }

    private void FarGlitchWaveCannonAdjustment(IAiPositions move)
    {
        if (state.GlitchType == GlitchType.Far)
        {
            move.Multiply(1.5f); // goes to wall
        }
    }

    private void SpinnerRotation(IAiPositions move)
    {
        move.MultiplyX(state.SpinnerRotation.Mul);
    }
}
