using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;

namespace AnoMech.Tests;

public sealed class CombatNavigationActionTests
{
    [Test]
    public void ReturnUsesTheOwnedCenterWithinJobRangeAndRejectsInvalidPaths()
    {
        bool Clear(float distance, float range, System.Func<Vector3, bool>? outside = null) =>
            OwnedWorldCombatTransport.ClearReturnPath(Vector3.Zero, new(distance, 0, 0), range, ObstacleField.Empty, outside ?? (_ => false));
        Assert.That(Clear(25, 25), Is.True);
        Assert.That(Clear(25.1f, 25), Is.False);
        Assert.That(Clear(30, 30), Is.True);
        Assert.That(Clear(30.1f, 30), Is.False);
        Assert.That(Clear(15, 30, p => p.X is > 6 and < 8), Is.False);
        Assert.That(Clear(float.NaN, 30), Is.False);
    }

    [Test]
    public void DragoonReservesOnlyTheJumpLockThatWouldOverlapDeparture()
    {
        // The manual DRG had a .97s scheduled wait at 45.299s and pressed Stardiver at 45.544s.
        Assert.That(CombatNavigationActions.DragoonJumpCrossesDeparture("STARDIVER", 46.269f, 45.544f), Is.True);
        Assert.That(CombatNavigationActions.DragoonJumpCrossesDeparture("STARDIVER", 47f, 45.544f), Is.True);
        Assert.That(CombatNavigationActions.DragoonJumpCrossesDeparture("HIGH_JUMP", 47f, 45.544f), Is.False);
        Assert.That(CombatNavigationActions.DragoonJumpCrossesDeparture("STARDIVER", 48f, 45.544f), Is.False);
        Assert.That(CombatNavigationActions.DragoonJumpCrossesDeparture("STARDIVER", null, 45.544f), Is.False);
        Assert.That(CombatNavigationActions.DragoonJumpCrossesDeparture("HEAVENS_THRUST", 46.269f, 45.544f), Is.False);
    }

    [Test]
    public void EnAvantChecksBothLandingsAtTheArenaRim()
    {
        var start = new Vector3(9, 0, 0);
        var goal = new Vector3(19, 0, 0);
        bool Outside(Vector3 p) => p.X * p.X + p.Z * p.Z >= 400;
        Assert.That(CombatNavigationActions.DashFacing(16010, start, goal, ObstacleField.Empty, Outside, start), Is.EqualTo(System.MathF.PI / 2));
        Assert.That(CombatNavigationActions.DashFacing(16010, start, goal, ObstacleField.Empty, Outside, new Vector3(10, 0, 0)), Is.Null);
        Assert.That(CombatNavigationActions.DashFacing(16010, new Vector3(15.8f, 0, -3.7f), new Vector3(28, 0, -3.7f), ObstacleField.Empty, Outside), Is.Null);
    }

    [TestCase(24401u, 0f, 3.141593f)]
    [TestCase(24402u, 3.141593f, 0f)]
    public void ReaperAtSouthSpawnWaitsForTheVisibleTurn(uint action, float outward, float inward)
    {
        var start = new Vector3(.1f, 0, 11.2f);
        var goal = start - new Vector3(0, 0, 15);
        bool Outside(Vector3 p) => p.LengthSquared() >= 400;
        Assert.That(CombatNavigationActions.DashFacing(action, start, goal, ObstacleField.Empty, Outside, start, outward), Is.Null);
        Assert.That(CombatNavigationActions.DashFacing(action, start, goal, ObstacleField.Empty, Outside, start, inward), Is.Not.Null);
    }

    [TestCase(24401u, 15f)]
    [TestCase(24402u, -15f)]
    public void DirectionalDashUsesItsCurrentRoute(uint action, float signedDistance)
    {
        var start = new Vector3(.05f, 0, 11.23f);
        var goal = new Vector3(.24f, 0, -3.79f);
        var obstacles = new ObstacleField();
        float? facing = CombatNavigationActions.DashFacing(action, start, goal, obstacles);
        Assert.That(facing, Is.Not.Null);
        var landing = new Placement(start, facing!.Value).MoveForward(signedDistance);
        Assert.That(Vector3.Distance(landing.Position, goal), Is.LessThan(.05f));
        Assert.That(CombatNavigationActions.DashFacing(action, landing.Position, goal, obstacles), Is.Null);
        Assert.That(CombatNavigationActions.DashFacing(action, start, null, obstacles), Is.Null);
        obstacles.Add(new CircleObstacle(new Vector2(.15f, 2), 1));
        Assert.That(CombatNavigationActions.DashFacing(action, start, goal, obstacles), Is.Null);
    }

    [TestCase(25753u, true)]
    [TestCase(25754u, true)]
    [TestCase(16461u, true)]
    [TestCase(25777u, true)]
    [TestCase(7506u, false)]
    [TestCase(25835u, false)]
    public void TargetedGapClosersBlockOutboundMechanicRoutesAndStationedMeleeHolds(uint action, bool meleeOrTank)
    {
        var boss = Vector3.Zero;
        const float actorRadius = .5f, bossRadius = 2.5f;
        Assert.That(CombatNavigationActions.BlocksTargetedGapCloser(action, meleeOrTank,
            new(0, 0, 5.5f), actorRadius, boss, bossRadius, null, false, null, 10f), Is.False);
        Assert.That(CombatNavigationActions.BlocksTargetedGapCloser(action, meleeOrTank,
            new(0, 0, 12f), actorRadius, boss, bossRadius, new(0, 0, 5.2f), false, null, 10f), Is.False);
        Assert.That(CombatNavigationActions.BlocksTargetedGapCloser(action, meleeOrTank,
            new(0, 0, 5.2f), actorRadius, boss, bossRadius, new(0, 0, 10f), false, null, 10f), Is.True);
        Assert.That(CombatNavigationActions.BlocksTargetedGapCloser(action, meleeOrTank,
            new(0, 0, 5.2f), actorRadius, boss, bossRadius, null, true, null, 10f), Is.True);
        Assert.That(CombatNavigationActions.BlocksTargetedGapCloser(action, meleeOrTank,
            new(0, 0, 5.2f), actorRadius, boss, bossRadius, null, false, 11.8f, 10f), Is.True);
        Assert.That(CombatNavigationActions.BlocksTargetedGapCloser(action, meleeOrTank,
            new(0, 0, 11f), actorRadius, boss, bossRadius, null, false, null, 10f), Is.EqualTo(meleeOrTank));
    }
}
