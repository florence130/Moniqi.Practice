using System.Numerics;
using System.Reflection;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP1TearNavigationTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run = new();
        private readonly bool previousBotControl = DebugBotControl.Enabled;
        private readonly int seed;
        private readonly bool actions, support;
        internal DragonsongP1KnightsScenario Scenario => (DragonsongP1KnightsScenario)Run.Current;
        internal DragonsongFight? Fight => DragonsongFight.Of(Game.World);
        internal DragonsongP1KnightsState MechanicState => (DragonsongP1KnightsState)typeof(DragonsongP1KnightsScenario)
            .GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Scenario)!;
        internal SimEnemy[] Tears => Game.World.Children.OfType<SimEnemy>()
            .Where(tear => tear.IsActive && tear.BNpcBaseId == BNpcBaseId.AetherialTear).ToArray();
        internal Fixture(int seed = 2026, bool numerical = true, bool actions = true, bool support = true)
        {
            this.seed = seed; this.actions = actions; this.support = support;
            Fake.BattleCharas.Player.ClassJob = 25;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numerical });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            DebugBotControl.Enabled = true;
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Start();
        }
        internal void Start()
        {
            Game.StartScenario(new(Run, new LocalPartyProvider { RoleOverride = PartyRole.CasterDps }, 0, 0, seed));
            Fake.Frame(1f / 60, Game.Tick);
            if (Fight is { } fight) { fight.SourceOwnsActions = actions; fight.SourceOwnsP1Support = support; }
        }
        internal void AdvanceTo(float at)
        {
            var budget = 40000;
            while (Game.World.Events.Elapsed < at && budget-- > 0) Fake.Frame(1f / 60, Game.Tick);
            Assert.That(Game.World.Events.Elapsed, Is.GreaterThanOrEqualTo(at), "The fixture must reach the requested world time.");
        }
        internal CircleObstacle IsolateFirstWaveTear()
        {
            AdvanceTo(46.1f);
            var keep = Tears.OrderBy(tear => MathF.Abs(tear.Position.X * tear.Position.Z)).First();
            foreach (var tear in Tears.Where(tear => tear != keep)) tear.Despawn();
            Scenario.Tick(0, Game.World.Events.Elapsed);
            var shape = Game.World.Obstacles.All.OfType<CircleObstacle>().Single();
            Assert.That(shape.Center, Is.EqualTo(Xz(keep.Position)));
            return shape;
        }
        public void Dispose()
        {
            Game.Dispose();
            DebugBotControl.Enabled = previousBotControl;
        }
    }

    private static Vector2 Xz(Vector3 position) => new(position.X, position.Z);
    private static Vector3 Xyz(Vector2 position) => new(position.X, 0, position.Y);
    private static float SegmentDistance(Vector2 center, Vector2 from, Vector2 to)
    {
        var delta = to - from;
        var t = delta.LengthSquared() == 0 ? 0 : Math.Clamp(Vector2.Dot(center - from, delta) / delta.LengthSquared(), 0, 1);
        return Vector2.Distance(center, from + t * delta);
    }

    [TestCase(false, true, true, 0)]
    [TestCase(true, false, true, 0)]
    [TestCase(true, true, false, 0)]
    [TestCase(true, true, true, 4)]
    public void TearNavigationRequiresSelectedNumericalP1Ownership(bool numerical, bool actions, bool support, int expected)
    {
        using var f = new Fixture(numerical: numerical, actions: actions, support: support);
        f.AdvanceTo(46.1f);
        Assert.That(f.Tears, Has.Length.EqualTo(4), "The selection must not change the mechanic's original spawn.");
        Assert.That(f.Game.World.Obstacles.All, Has.Count.EqualTo(expected));
    }

    [Test]
    public void EverySpawnedTearOwnsExactlyItsCurrentNineYalmCenterGeometry()
    {
        using var f = new Fixture();
        f.AdvanceTo(44.7f);
        Assert.That(f.Game.World.Obstacles.All, Is.Empty);
        f.AdvanceTo(45.2f);
        Assert.That(f.Game.World.Obstacles.All, Has.Count.EqualTo(4));
        f.AdvanceTo(52.2f);
        Assert.That(f.Tears, Has.Length.EqualTo(8));
        Assert.That(f.Game.World.Obstacles.All, Has.Count.EqualTo(8));
        foreach (var tear in f.Tears)
        {
            var center = Xz(tear.Position);
            var shape = f.Game.World.Obstacles.All.OfType<CircleObstacle>().Single(shape => shape.Center == center);
            Assert.That(shape.Radius, Is.EqualTo(9f), "The existing lethal test measures center distance, without either actor's hitbox.");
            Assert.That(shape.SignedDistance(center + new Vector2(8.99f, 0)), Is.LessThan(0));
            Assert.That(shape.SignedDistance(center + new Vector2(9f, 0)), Is.EqualTo(0).Within(.00001f));
            Assert.That(shape.SignedDistance(center + new Vector2(9.01f, 0)), Is.GreaterThan(0));
        }
        var moved = f.Tears[0];
        var owned = f.Game.World.Obstacles.All.OfType<CircleObstacle>().Single(shape => shape.Center == Xz(moved.Position));
        moved.SetPosition(moved.Position + new Vector3(.25f, 0, .25f));
        f.Scenario.Tick(0, f.Game.World.Events.Elapsed);
        Assert.That(owned.Center, Is.EqualTo(Xz(moved.Position)), "Do not retain a stale copied spawn point.");
        Assert.That(f.Game.World.Obstacles.All, Has.Count.EqualTo(8));
    }

    [TestCase("close")]
    [TestCase("run-end")]
    [TestCase("selection-off")]
    [TestCase("phase-change")]
    public void TearCleanupRemovesOnlyItsOwnedShapesAcrossEveryRetirement(string reason)
    {
        using var f = new Fixture();
        f.AdvanceTo(46.1f);
        var foreign = f.Game.World.Obstacles.Add(new CircleObstacle(new(100, 100), 2));
        var owned = f.Game.World.Obstacles.All.Where(shape => shape != foreign).ToArray();
        Assert.That(owned, Has.Length.EqualTo(4));
        if (reason == "close") f.AdvanceTo(71f);
        else if (reason == "run-end") f.Scenario.OnRunEnd(f.Game.World);
        else
        {
            if (reason == "selection-off") f.Fight!.SourceOwnsP1Support = false;
            else f.Fight!.EnterPhase("P2", [], []);
            f.Scenario.Tick(0, f.Game.World.Events.Elapsed);
        }
        Assert.That(f.Game.World.Obstacles.All, Is.EqualTo(new[] { foreign }));
        Assert.That(owned.Any(shape => f.Game.World.Obstacles.All.Contains(shape)), Is.False);
        if (reason == "selection-off")
        {
            f.Fight!.SourceOwnsP1Support = true;
            f.Scenario.Tick(0, f.Game.World.Events.Elapsed);
            Assert.That(f.Game.World.Obstacles.All, Has.Count.EqualTo(5));
            Assert.That(owned.Any(shape => f.Game.World.Obstacles.All.Contains(shape)), Is.False, "Re-selection gets new shapes for current actors.");
        }
        f.Scenario.OnRunEnd(f.Game.World);
        f.Scenario.OnRunEnd(f.Game.World);
        Assert.That(f.Game.World.Obstacles.All, Is.EqualTo(new[] { foreign }), "Idempotent retirement must not clear another owner's obstacle.");
    }

    [Test]
    public void AnIndependentlyDespawnedTearRetiresItsOwnObstacleOnTheNextScenarioTick()
    {
        using var f = new Fixture();
        f.AdvanceTo(46.1f);
        var tear = f.Tears[0];
        var owned = f.Game.World.Obstacles.All.OfType<CircleObstacle>().Single(shape => shape.Center == Xz(tear.Position));
        var others = f.Game.World.Obstacles.All.Where(shape => shape != owned).ToArray();
        tear.Despawn();
        f.Scenario.Tick(0, f.Game.World.Events.Elapsed);
        Assert.That(f.Game.World.Obstacles.All, Is.EquivalentTo(others));
        Assert.That(f.Game.World.Obstacles.All, Does.Not.Contain(owned));
    }

    [Test]
    public void ResetAndSameSeedRestartCannotRetainOldActorShapes()
    {
        using var f = new Fixture();
        f.AdvanceTo(46.1f);
        var shapes = f.Game.World.Obstacles.All.ToArray();
        var oldTears = f.Tears;
        var rolls = f.MechanicState;
        f.Game.Reset();
        f.Fake.Frame(1f / 60, f.Game.Tick);
        Assert.That(f.Game.World.Obstacles.All, Is.Empty);
        Assert.That(f.Tears, Is.Empty);
        Assert.That(oldTears.All(tear => !tear.IsActive), Is.True);
        f.Start();
        Assert.That(f.Game.World.Obstacles.All, Is.Empty);
        var rerolled = f.MechanicState;
        Assert.Multiple(() =>
        {
            Assert.That(rerolled.ShieldBashFirstHolder, Is.EqualTo(rolls.ShieldBashFirstHolder));
            Assert.That(rerolled.HeavensblazeTarget, Is.EqualTo(rolls.HeavensblazeTarget));
            Assert.That(rerolled.FirstSlashMarked, Is.EqualTo(rolls.FirstSlashMarked));
            Assert.That(rerolled.SecondSlashMarked, Is.EqualTo(rolls.SecondSlashMarked));
            Assert.That(rerolled.FirstConeTarget, Is.EqualTo(rolls.FirstConeTarget));
            Assert.That(rerolled.SecondConeTarget, Is.EqualTo(rolls.SecondConeTarget));
            Assert.That(rerolled.AdelphelBearing, Is.EqualTo(rolls.AdelphelBearing));
            Assert.That(rerolled.FirstChargeClockwise, Is.EqualTo(rolls.FirstChargeClockwise));
            Assert.That(rerolled.Playstation, Is.EquivalentTo(rolls.Playstation));
            Assert.That(rerolled.FullDimension, Is.EqualTo(rolls.FullDimension));
        });
        f.AdvanceTo(46.1f);
        var currentTears = f.Tears;
        Assert.That(currentTears, Has.Length.EqualTo(4));
        Assert.That(f.Game.World.Obstacles.All, Has.Count.EqualTo(4));
        Assert.That(currentTears.Any(tear => oldTears.Contains(tear)), Is.False);
        // Reset retains an in-arena local player's actual position; non-precise slash arrival
        // therefore need not replay identical floats. Each NEW tear must own its exact live center.
        foreach (var tear in currentTears)
        {
            var shape = f.Game.World.Obstacles.All.OfType<CircleObstacle>().Single(shape => shape.Center == Xz(tear.Position));
            Assert.That(shape.Radius, Is.EqualTo(9f));
        }
        Assert.That(f.Game.World.Obstacles.All.Any(shape => shapes.Contains(shape)), Is.False);
    }

    [TestCase(false, 1f / 60f)]
    [TestCase(false, .1f)]
    [TestCase(true, 1f / 60f)]
    [TestCase(true, .1f)]
    public void ActualBotAndNativeFakePlayerWalkAroundRegisteredTearAndCompletePreciseArrival(bool player, float frame)
    {
        using var f = new Fixture();
        var shape = f.IsolateFirstWaveTear();
        var inward = Vector2.Normalize(-shape.Center);
        var side = new Vector2(-inward.Y, inward.X);
        var from = shape.Center + inward * 6 + side * 12;
        var to = shape.Center + inward * 6 - side * 12;
        Assert.That(SegmentDistance(shape.Center, from, to), Is.LessThan(9), "The straight route must actually cross the lethal area.");
        var actor = player ? (SimCharacter)f.Game.Player! : f.Game.World.Party.Get(PartyRole.MeleeDpsA)!;
        actor.StopMoving();
        actor.SetPosition(Xyz(from));
        actor.MovePreciselyTo(Xyz(to), 6.5f);
        var prior = Xz(actor.Position);
        var minimum = float.MaxValue;
        for (var i = 0; i < 12 / frame && actor.MoveDestination != null; i++)
        {
            f.Fake.Frame(frame, actor.Tick);
            var next = Xz(actor.Position);
            minimum = Math.Min(minimum, SegmentDistance(shape.Center, prior, next));
            prior = next;
        }
        Assert.That(minimum, Is.GreaterThanOrEqualTo(9f), "Check every travelled segment, not just the final position.");
        Assert.That(Vector2.Distance(Xz(actor.Position), to), Is.LessThanOrEqualTo(.051f));
        Assert.That(actor.MoveDestination, Is.Null);
        if (player) Assert.That(f.Fake.PlayerInput.SteerDirection, Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RegisteredTearCannotDeflectOriginalBotAttractionOrPush(bool attraction)
    {
        using var f = new Fixture();
        var shape = f.IsolateFirstWaveTear();
        var inward = Vector2.Normalize(-shape.Center);
        var from = shape.Center + inward * 10;
        var to = from - inward * 16;
        var actor = f.Game.World.Party.Get(PartyRole.MeleeDpsA)!;
        f.Game.GodMode = false;
        Vector3[] Trace()
        {
            actor.StopMoving(); actor.SetPosition(Xyz(from));
            if (attraction) actor.ApplyAttract(Xyz(to), 20f);
            else actor.Push(Xyz(from + inward), 16f, .8f);
            var positions = new List<Vector3>();
            for (var i = 0; i < 24; i++) { f.Fake.Frame(.05f, actor.Tick); positions.Add(actor.Position); }
            return positions.ToArray();
        }
        var withObstacle = Trace();
        f.Game.World.Obstacles.Remove(shape);
        var withoutObstacle = Trace();
        Assert.That(withObstacle, Is.EqualTo(withoutObstacle), "Only normal navigation may be deflected by the obstacle.");
        Assert.That(Vector2.Distance(Xz(withObstacle[^1]), to), Is.LessThan(.001f));
        Assert.That(withObstacle.Any(position => shape.SignedDistance(Xz(position)) < 0), Is.True, "Forced movement still enters danger when its original trajectory does.");
    }

    [TestCase(8.99f, true)]
    [TestCase(9.01f, false)]
    public void NavigationRegistrationDoesNotChangeTheOriginalLethalCenterDistance(float distance, bool dies)
    {
        using var f = new Fixture();
        var shape = f.IsolateFirstWaveTear();
        var inward = MathF.Abs(shape.Center.X) > MathF.Abs(shape.Center.Y)
            ? new Vector2(-MathF.Sign(shape.Center.X), 0) : new Vector2(0, -MathF.Sign(shape.Center.Y));
        var actor = f.Game.World.Party.Get(PartyRole.MeleeDpsA)!;
        actor.StopMoving(); actor.SetPosition(Xyz(shape.Center + inward * distance));
        var deaths = new List<uint?>();
        f.Game.PartyMemberKilled += (role, _, action, _) => { if (role == PartyRole.MeleeDpsA) deaths.Add(action); };
        f.Game.GodMode = false;
        f.AdvanceTo(f.Game.World.Events.Elapsed + .5f);
        Assert.That(deaths.Contains(ActionId.DimensionalTorsion), Is.EqualTo(dies));
        Assert.That(actor.Dead, Is.EqualTo(dies));
    }

    [TestCase(1)]
    [TestCase(7)]
    [TestCase(2026)]
    [TestCase(1574720419)]
    public void SelectedTearGeometryPreservesFixedSeedPreciseKnockbackPreparation(int seed)
    {
        using var f = new Fixture(seed);
        // The selected plan finishes the melee approach by 57.8, before any confirmed-immunity route.
        f.AdvanceTo(57.8f);
        var grinnaux = f.Game.World.Children.OfType<SimEnemy>().Single(enemy => enemy.BNpcBaseId == BNpcBaseId.SerGrinnaux);
        Assert.That(grinnaux.IsCasting, Is.True, "Preparation must finish while Faith Unmoving is still casting, before its forced push.");
        Assert.That(grinnaux.Casting.ActionId, Is.EqualTo(ActionId.FaithUnmoving));
        Assert.That(f.Game.World.Obstacles.All, Has.Count.EqualTo(8));
        foreach (var (role, actor) in f.Game.World.Party.FilledSlots())
        {
            // This fixture uses WAR MT for Execution and PLD OT for Shield Bash.
            var bearing = f.MechanicState.SafeDiagonal + (role == PartyRole.MainTank ? 180f : 0f);
            var radius = role == PartyRole.CasterDps ? 2f : 1f;
            var expected = Xz(Bearing(bearing, radius));
            Assert.That(Xz(actor.Position).Length(), Is.EqualTo(radius).Within(.15f), $"{role}: reach the assigned lean before Faith Unmoving.");
            Assert.That(Vector2.Distance(Xz(actor.Position), expected), Is.LessThanOrEqualTo(.051f), $"{role}: preserve the precise authored direction, not only the radius.");
            Assert.That(actor.MoveDestination, Is.Null, $"{role}: the precise move must have completed by its original deadline.");
            Assert.That(f.Game.World.Obstacles.All.All(shape => shape.SignedDistance(Xz(actor.Position)) >= 0), Is.True);
        }
    }
}
