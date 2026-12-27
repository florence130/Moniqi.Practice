using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Top.P5;

namespace AnoMech.Scenarios.Top.P5Omega;

public class TopP5OmegaAi : IScenarioAi<TopP5OmegaState>
{
    public string Name => "Standard";

    private TopP5OmegaState state = null!;
    private SimWorld simWorld = null!;

    private RoleList? helloWorld1;
    private bool mlm;

    public void Run(TopP5OmegaState s, SimWorld world) => Schedule(s, world, false);

    internal AiManager Schedule(TopP5OmegaState s, SimWorld world, bool continuous,
        TopP5Strategy strategy = TopP5Strategy.Standard, bool moveParty = true)
    {
        state = s;
        simWorld = world;
        mlm = continuous && strategy == TopP5Strategy.Mlm;
        helloWorld1 = solveHelloWorld1(world.Party);
        var ai = new AiManager(world);
        ai.Automarker(28f, () => HelloWorldMarkers(helloWorld1?.List), owner: continuous ? state : null);
        ai.Automarker(47f, () => HelloWorldMarkers(state.HelloWorld2), owner: continuous ? state : null);
        if (!moveParty) return ai;
        ai.Move(0f, InitialPositions);
        // Weapons and cannon direction are visible by 15.48. Allow an
        // ongoing cast to finish but take the first safe spot before 23.01.
        ai.Move(continuous ? 18.5f : 20f, Dodge(0), _ => continuous ? 22.8f : null,
            arrivalTime: continuous ? 22.8f : 24f);
        if (continuous && world.Numbers is TopEncounterNumbers)
            ai.Move(24.7f, Dodge(1), _ => 28f, arrivalTime: 28f, sprint: true,
                useArrivalTime: member => member is not SimPlayer || !world.Party.IsBotDriven(member));
        else
            ai.Move(24f, Dodge(1), _ => continuous ? 28f : null, arrivalTime: 28f);
        ai.Move(32f, HelloWorld1Pos, _ => continuous ? 41f : null, jitter: mlm ? .02f : .1f, arrivalTime: 41f, precise: mlm);
        // state.HelloWorld2 is resolved host-only by TopP5OmegaScenario (see its own doc
        // comment) and broadcast, not rolled here -- this Ai runs identically for the host's
        // bots and a peer's own replay, and a live status read + shuffle would let the two
        // diverge on who stands where.
        ai.Move(48f, GatherMiddle, jitter: 0f);
        if (mlm)
            ai.Move(51.5f, HelloWorld2Pos, _ => 57f, jitter: .1f, arrivalTime: 57f, precise: true);
        else
            ai.Move(continuous ? 51.5f : 53f, HelloWorld2Pos, _ => continuous ? 57f : null, arrivalTime: 57f);
        ai.Move(62f, InitialPositions, _ => TopP5OmegaScenario.TargetableAgainAt,
            arrivalTime: continuous && world.Numbers is TopEncounterNumbers ? TopP5OmegaScenario.TargetableAgainAt : null);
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

    private Func<IAiMove> Dodge(int attack)
    {
        return () => AiMove.All(new(0, -1f))
                           .ApplyPositions(
                               AdjustSafeCardinal(attack),
                               AdjustSafeSpot(attack)
                           );
    }

    private Dictionary<PartyRole, Sign> HelloWorldMarkers(IReadOnlyList<PartyRole>? list)
    {
        if (list == null) return [];
        return new Dictionary<PartyRole, Sign>() {
            [list[0]] = mlm ? Sign.Bind2 : Sign.Triangle,
            [list[1]] = mlm ? Sign.Bind1 : Sign.Cross,
            [list[2]] = mlm ? Sign.Ignore1 : Sign.Bind1,
            [list[3]] = mlm ? Sign.Ignore2 : Sign.Bind2,
            [list[4]] = Sign.Attack1,
            [list[5]] = Sign.Attack2,
            [list[6]] = Sign.Attack3,
            [list[7]] = Sign.Attack4,
        };
    }

    private IAiMove HelloWorld1Pos()
    {
        if (mlm)
        {
            return AiMove.Create(
                new(-5.8f, -17), new(-8.8f, 2.6f), new(12, -4), new(12, -12),
                new(-19, 0), new(19, 0), new(2.7f, -11.6f), new(4.6f, -17.6f)
            ).Assignments(helloWorld1?.List).ApplyPositions(state.BettleSpawnDirection.Apply);
        }
        return AiMove.Create(
            new(10f, 0),
            new(.2f,-10),
            new(-10, -10),
            new(-10, 10),
            new(0.2f, -19),
            new(19, -4),
            new(19, 4),
            new (0.2f, 19)
        )
        .Assignments(helloWorld1?.List)
        .ApplyPositions(AdjustForSafeMonitorSide);
    }

    private IAiMove GatherMiddle()
    {
        if (mlm && state.HelloWorld2 == null) return AiMove.Create().NaturalOrder();
        return AiMove.Create(
            new (0, 0),
            new (0, 0),
            new(0, -3f),
            new(0, -3f),
            new (0, 0),
            new (0, 0),
            new (0, 0),
            new (0, 0)
        )
        .Assignments(state.HelloWorld2)
        .ApplyPositions(state.BettleSpawnDirection.Apply);
    }

    private IAiMove HelloWorld2Pos()
    {
        if (mlm)
        {
            if (state.HelloWorld2 == null) return AiMove.Create().NaturalOrder();
            return AiMove.Create(
                new(-6, 17.2f), new(-9.9f, 1.5f), new(-10.4f, -15.8f), new(10.7f, -15.6f),
                new(-18.9f, 1.5f), new(19, .6f), new(2.7f, 11.5f), new(5.2f, 17.6f)
            ).Assignments(state.HelloWorld2).ApplyPositions(OmegaMNorth().Apply);
        }
        return AiMove.Create(
            new (0, 10),
            new (10, 0),
            new (-9.5f, -16.5f),
            new (9.5f, -16.5f),
            new (-19f, 0),
            new (-4, 19f),
            new (4, 19f),
            new (19f, 0)
        )
        .Assignments(state.HelloWorld2)
        .ApplyPositions(state.BettleSpawnDirection.Apply);
    }

    private Direction OmegaMNorth()
    {
        var omegaM = simWorld.Children.OfType<SimEnemy>().Single(enemy => enemy.BNpcBaseId == TopConstants.BNpcBaseId.OmegaMDynamis);
        return new(MathF.Atan2(omegaM.Position.X, -omegaM.Position.Z));
    }

    Action<IAiPositions> AdjustSafeCardinal(int attack)
    {
        var startDirection = state.AttackDirections[attack * 2];
        var adjustmentToSafeVertical = startDirection.Index() % 4 == 1 ? -1 : +1;
        var safeAdjustment = state.FirstWaveCannonFront ? -1 : +1;
        var doubleAdjustment = attack == 0 ? 1 : -1;
        var safe = startDirection.Rotate(adjustmentToSafeVertical * safeAdjustment * doubleAdjustment);
        return safe.Apply;
    }

    Action<IAiPositions> AdjustSafeSpot(int attack)
    {
        var attackf = state.OmegaAttacks[attack * 2];
        var attackm = state.OmegaAttacks[attack * 2 + 1];
        float mul;
        if (attackf == OmegaAttack.Legs)
            mul = attackm == OmegaAttack.Sword ? 2.5f : -2.5f;
        else
            mul = attackm == OmegaAttack.Sword ? -17f : -10f;
        return move => move.Multiply(mul);
    }

    private void AdjustForSafeMonitorSide(IAiPositions move)
    {
        move.MultiplyX(state.MonitorSide.Mul);
    }

    private RoleList solveHelloWorld1(SimParty party)
    {
        var jumpTargets = state.HelloWorld1JumpOrder;
        return new RoleList(party,
            [
                state.HelloWorldTargets[0], state.HelloWorldTargets[1], state.MonitorTargets[0], state.MonitorTargets[1],
                jumpTargets[0], jumpTargets[1], jumpTargets[2], jumpTargets[3]
            ]
        );
    }
}
