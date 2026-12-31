using System;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P2Forsaken.Ai;

internal sealed class ForsakenMovement(UmadP2ForsakenState state, ForsakenFormation formation)
{
    private const float PastMeleeFromCenter = 9.7f;
    private const float FutureMeleeFromCenter = 11f;
    private readonly ForsakenAssignments assignments = new(state, formation);

    public void Run(SimWorld world)
    {
        var ai = new AiManager(world);
        ai.Move(1f, formation.Lineup);
        Tower(0, 10.16f, 22.16f);
        Tower(1, 25.17f, 32.16f);
        ai.Move(33.3f, EndBait(0, 2), arrivalTime: 37f);
        Tower(2, 39.21f, 43.21f);
        Tower(3, 47.22f, 53.22f);
        ai.Move(54.35f, EndBait(1, 4), arrivalTime: 57f);
        Tower(4, 59.26f, 63.86f);
        Tower(5, formation.SixthTowerStart, 73.27f);
        ai.Move(75.4f, EndBait(2, 6), arrivalTime: 78f);
        Tower(6, 81.31f, 85.8f);
        Tower(7, 90.32f, 94.32f);
        ai.Move(96.45f, () => Gather(-PastMeleeFromCenter, 7), arrivalTime: 98f);
        ai.Move(101.16f, EndBait(3, 7), arrivalTime: 105f);

        void Tower(int index, float start, float arrival)
        {
            var even = index % 2 == 1;
            ai.Move(start, () => assignments.TowerPositions(index), jitter: 0f, arrivalTime: arrival,
                precise: even && formation.PreciseEvenTowers);
        }
    }

    private Func<IAiMove> EndBait(int attack, int northIndex)
    {
        var distance = state.EndAttacks[attack] == EndAttack.PastsEnd ? -PastMeleeFromCenter : FutureMeleeFromCenter;
        return () => Gather(distance, northIndex);
    }

    private IAiMove Gather(float distance, int northIndex)
    {
        var north = northIndex == 7 && formation.FinishAtA ? Direction.N : state.NewNorthAt(northIndex);
        return AiMove.All(new(0, distance)).ApplyPositions(north.Apply);
    }
}
