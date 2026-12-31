using System.Numerics;
using AnoMech.Core.Game.Ai;

namespace AnoMech.Scenarios.Umad.P2Forsaken.Ai;

internal enum FirstStackSide { InOrder, SupportRight, ConeGroupRight }
internal enum TowerReorder { None, SouthFlex, SouthAdjust }

internal sealed class ForsakenFormation
{
    private static readonly Vector2?[] BuddyLineup =
    [
        new(-6.2f, -1.7f), new(-5.4f, 3.3f), new(-5.4f, -3.6f), new(-3.1f, 5.3f),
        new(6.2f, -1.7f), new(5.4f, 3.3f), new(5.4f, -3.6f), new(3.1f, 5.3f)
    ];

    private static readonly Vector2?[] RinonLineup =
    [
        new(-2.5f, -2.5f), new(-2.5f, 2.5f), new(-7.5f, -2.5f), new(-7.5f, 2.5f),
        new(2.5f, -2.5f), new(2.5f, 2.5f), new(7.5f, -2.5f), new(7.5f, 2.5f)
    ];

    private static readonly Vector2?[] BuddyOdd =
    [
        new(4.8f, -4.4f), new(3.3f, -8.4f), new(-2.9f, -7.3f), new(-7.7f, -2.6f),
        new(4.1f, -10.2f), new(1.5f, -2.7f), new(-1.6f, -8.3f), new(-1.6f, -8.3f)
    ];

    private static readonly Vector2?[] RinonOdd =
    [
        new(4.8f, -4.8f), new(8f, -8f), new(-5.4f, -2.4f), new(-5.4f, -8.5f),
        new(9.6f, -9.6f), new(2.5f, -2.5f), new(-3.5f, -1.9f), new(-3.5f, -1.9f)
    ];

    private static readonly Vector2?[] DiamondEven =
    [
        new(4.8f, -2.2f), new(6.3f, -9.2f), new(-4.8f, -2.2f), new(-6.3f, -9.2f),
        new(10.5f, 0f), new(3.5f, 4.9f), new(-3.5f, 4.9f), new(-10.5f, 0f)
    ];

    private static readonly Vector2?[] YanOdd =
    [
        new(5.66f, -4.66f), new(5.66f, -8.66f), new(-5.4f, -2.4f), new(-5.66f, -9.16f),
        new(5.66f, -10.66f), new(2.5f, -2.5f), new(-3.5f, -1.9f), new(-3.5f, -1.9f)
    ];

    private static readonly Vector2?[] YanEven =
    [
        new(5.66f, -2.16f), new(5.05f, -9.11f), new(-5.66f, -2.16f), new(-5.05f, -9.11f),
        new(10.66f, -5.66f), new(3.5f, 4.9f), new(-3.5f, 4.9f), new(-10.66f, -5.66f)
    ];

    public static ForsakenFormation LpduBuddies { get; } = new(BuddyLineup, BuddyOdd, DiamondEven,
        firstStack: FirstStackSide.SupportRight);

    public static ForsakenFormation P3ZBuddyMeow { get; } = new(BuddyLineup, BuddyOdd, DiamondEven,
        firstStack: FirstStackSide.ConeGroupRight);

    public static ForsakenFormation ZP6SouthAdjust { get; } = new(BuddyLineup, BuddyOdd, DiamondEven,
        reorder: TowerReorder.SouthAdjust);

    public static ForsakenFormation KroxyRinon { get; } = new(RinonLineup, RinonOdd, DiamondEven,
        preciseEvenTowers: true);

    public static ForsakenFormation SouthFlex { get; } = new(RinonLineup, RinonOdd, DiamondEven,
        reorder: TowerReorder.SouthFlex, preciseEvenTowers: true);

    public static ForsakenFormation Yan { get; } = new(RinonLineup, YanOdd, YanEven,
        sixthTowerStart: 65.4f, finishAtA: true);

    private readonly Vector2?[] lineup;
    private readonly Vector2?[] odd;
    private readonly Vector2?[] even;

    public FirstStackSide FirstStack { get; }
    public TowerReorder Reorder { get; }
    public bool PreciseEvenTowers { get; }
    public float SixthTowerStart { get; }
    public bool FinishAtA { get; }

    private ForsakenFormation(Vector2?[] lineup, Vector2?[] odd, Vector2?[] even,
        FirstStackSide firstStack = FirstStackSide.InOrder, TowerReorder reorder = TowerReorder.None,
        bool preciseEvenTowers = false, float sixthTowerStart = 66.4f, bool finishAtA = false)
    {
        this.lineup = lineup;
        this.odd = odd;
        this.even = even;
        FirstStack = firstStack;
        Reorder = reorder;
        PreciseEvenTowers = preciseEvenTowers;
        SixthTowerStart = sixthTowerStart;
        FinishAtA = finishAtA;
    }

    public IAiMove Lineup() => AiMove.Create(lineup);
    public IAssignStep Tower(bool isEven) => AiMove.Create(isEven ? even : odd);
}
