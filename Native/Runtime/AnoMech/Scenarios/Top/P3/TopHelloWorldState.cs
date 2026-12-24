using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P3;

internal enum BugAssignment { Overflow, Remote, Synchronization, Local }

internal readonly record struct BugTower(Vector2 Position, bool Underflow);

// These are the rolled opening debuffs, line timers and tower arrangements.
// Only a resolved hit can put a subsequent critical bug on another seat.
internal sealed class TopHelloWorldState
{
    internal const float FirstCast = 3.59f;
    internal const float Application = FirstCast + 5;
    internal const float FirstTowers = 14.2f;
    internal const float Interval = 21.05f;
    internal const float FirstBlast = 24.1f;
    internal const float SecondBlastFromPull = Application + FirstBlast + Interval;
    internal static float LinesAt(int round) => 23 + 21 * round;
    internal const float CriticalErrorAt = 100.5f;
    private readonly BugAssignment[] assignments = new BugAssignment[8];
    internal bool OverflowUnderflow { get; }
    internal IReadOnlyList<int> Axes { get; }

    internal TopHelloWorldState(Rng rng)
    {
        var order = rng.Shuffle(Enum.GetValues<PartyRole>());
        for (var i = 0; i < 8; ++i) assignments[(int)order[i]] = (BugAssignment)(i / 2);
        OverflowUnderflow = rng.NextSign() > 0;
        // The resolved origins have radius 14. Both cardinal and intercardinal
        // quartets occur. The axis points between the two large-circle towers.
        Axes = Array.AsReadOnly(Enumerable.Range(0, 4).Select(_ => rng.Next(8)).ToArray());
    }

    internal BugAssignment Opening(PartyRole role) => assignments[(int)role];
    internal int LineRound(PartyRole role, bool local) =>
        ((int)(local ? BugAssignment.Local : BugAssignment.Remote) - (int)Opening(role) + 4) % 4;
    internal bool Underflow(BugAssignment kind) => (kind == BugAssignment.Overflow) == OverflowUnderflow;

    internal IEnumerable<BugTower> Towers(int round)
    {
        for (var i = 0; i < 4; ++i)
        {
            var angle = (Axes[round] + 2 * i - 1) * MathF.PI / 4;
            yield return new(new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * 14, (i < 2) == OverflowUnderflow);
        }
    }

    internal static readonly ushort[] Statuses =
    [
        StatusId.CriticalPerformance, StatusId.CriticalUnderflow, StatusId.CriticalSynchronization, StatusId.CriticalOverflow,
        StatusId.DebugSynchronization, StatusId.DebugOverflow, StatusId.DebugUnderflow, StatusId.DebugPerformance,
        StatusId.LatentSynchronization, StatusId.LatentBug, StatusId.LatentUnderflow, StatusId.LatentPerformance,
        StatusId.SmellSynchronization, StatusId.SmellOverflow, StatusId.SmellUnderflow, StatusId.SmellPerformance,
        StatusId.HWPrepLocalTether, StatusId.HWPrepRemoteTether, StatusId.HWLocalTether, StatusId.HWRemoteTether
    ];
}
