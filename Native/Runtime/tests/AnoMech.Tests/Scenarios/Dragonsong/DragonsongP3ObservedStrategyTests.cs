using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP3ObservedStrategyTests
{
    private sealed class EmptyP3(DragonsongP3DiveFromGraceMoguAi strategy) : IScenario
    {
        public string Name => "Observed P3 strategy fixture";
        public IPhase Phase => DragonsongZone.Nidhogg;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? selectedAi) { }
        public void OnActionResolved(ActionResolved resolved) => strategy.Observe(resolved);
        public void OnActionReleased(ActionReleased released) => strategy.ObserveCombo(released);
    }

    private FakeGame fake = null!;
    private Game game = null!;
    private DragonsongP3DiveFromGraceMoguAi ai = null!;
    private DragonsongP3DiveFromGraceState hidden = null!;
    private SimCharacter Bot => game.World.Party.Get(PartyRole.OffTank)!;

    [SetUp]
    public void SetUp()
    {
        fake = FakeGame.Install();
        game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = true;
        ai = new();
        var scenario = new EmptyP3(ai);
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = PartyRole.MainTank }, null, 0, 2026));
        fake.Frame(.01f, game.Tick);
        game.Events.Clear();
        game.Events.Add(200, () => { });
        foreach (var role in Enum.GetValues<PartyRole>()) game.World.Party.Get(role)!.SetPosition(Bearing(0, 6.5f));
        hidden = new(new Rng(17));
        ai.Run(hidden, game.World);
    }

    [TearDown]
    public void TearDown()
    {
        ai.End();
        DebugBotControl.Enabled = false;
        game.Dispose();
    }

    private void Step(float seconds)
    {
        for (var remaining = seconds; remaining > .0001f;)
        {
            var delta = MathF.Min(remaining, 1f / 60);
            fake.Frame(delta, game.Tick);
            ai.Tick(hidden, game.World, delta);
            remaining -= delta;
        }
    }

    [Test]
    public void UnshownAssignmentsNeverMoveAtHistoricalJumpTimes()
    {
        Step(31);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(0, 6.5f)), Is.LessThan(.01f));
        hidden = new(new Rng(9001));
        ai.Run(hidden, game.World);
        Step(10);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(0, 6.5f)), Is.LessThan(.01f));
    }

    [TestCase(0f)][TestCase(50f)]
    public void VisibleArrowsAndTheirCountdownDriveTheJumpPosition(float startAt)
    {
        Step(startAt);
        Bot.AddStatus(StatusId.FirstInLine, 9999);
        Step(.2f);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(0, 6.5f)), Is.LessThan(.01f));
        Bot.AddStatus(StatusId.SpineshatterDiveTarget, 4.8f);
        Step(3);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(90, 7.5f)), Is.LessThan(.1f));
        Assert.That(Bot.Rotation, Is.EqualTo(-MathF.PI / 2).Within(.02f));
    }

    [TestCase(0f)][TestCase(50f)]
    public void OnlyVisibleDirectionsSplitTheNorthGroupBeforeTheFirstShare(float startAt)
    {
        Step(startAt);
        var party = Enum.GetValues<PartyRole>().Select(role => game.World.Party.Get(role)!).ToArray();
        for (var i = 0; i < party.Length; i++)
            party[i].AddStatus((ushort)(StatusId.FirstInLine + (i < 3 ? 0 : i < 5 ? 1 : 2)), 60);
        Step(2);
        var north = Bearing(0, 6.5f);
        Assert.That(party.Skip(3).All(m => Vector3.Distance(m.Position, north) < .1f), Is.True);
        party[1].AddStatus(StatusId.HighJumpTarget, 9);
        party[3].AddStatus(StatusId.SpineshatterDiveTarget, 19);
        party[4].AddStatus(StatusId.ElusiveJumpTarget, 19);
        foreach (var member in party.Skip(5)) member.AddStatus(StatusId.HighJumpTarget, 30);
        Step(2);
        Assert.That(party[4].Position.X, Is.LessThan(-5));
        Assert.That(party[3].Position.X, Is.GreaterThan(5));
        Assert.That(party[7].Position.X, Is.LessThan(-1));
        Assert.That(party[6].Position.X, Is.EqualTo(0).Within(.1f));
        Assert.That(party[5].Position.X, Is.GreaterThan(1));
        Step(6);
        Assert.That(party.Skip(3).All(m => Vector3.Distance(m.Position, north) < .15f), Is.True);
    }

    [TestCase(false, false, false)]
    [TestCase(true, true, false)]
    [TestCase(true, false, true)]
    public void ThirdRayCastingWindowRequiresAVisibleRayAndSafeStationaryRegroup(bool visible, bool intersects, bool holds)
    {
        var caster = game.World.Party.Get(PartyRole.CasterDps)!;
        if (visible)
        {
            var ray = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, Level: 90))!;
            fake.Frame(0, game.World.Tick);
            ray.SetPosition(new Placement(Bearing(0, 6.5f) + new Vector3(intersects ? 0 : 10, 0, -3), 0));
            ray.Cast(DragonsongActions.Geirskogul);
        }
        Assert.That(ai.HoldingThroughThirdRay(caster), Is.EqualTo(holds));
        Assert.That(DragonsongFight.NidhoggCasterMovementIn(64f, holds), Is.EqualTo(holds ? 3.07f : 1.01f).Within(.002f));
        caster.MovePreciselyTo(Bearing(90, 9));
        Assert.That(ai.HoldingThroughThirdRay(caster), Is.False);
    }

    [Test]
    public void ACountedTowerAllowsSlidecastingUntilAnObservedRayStarts()
    {
        var world = game.World;
        world.Numbers = new DragonsongFight("P3", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true };
        var caster = world.Party.Get(PartyRole.CasterDps)!;
        var drake = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, Level: 90))!;
        var ray = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, Level: 90))!;
        fake.Frame(0, world.Tick);
        drake.SetPosition(new Placement(Bearing(45, 11.31f), 0));
        caster.SetPosition(Bearing(45, 5));
        drake.Cast(DragonsongActions.DarkdragonDiveFor[1]);
        ai.Tick(hidden, world, 0);
        Assert.That(caster.TryPauseNavigationForCast(world.Events.Elapsed, 1.5f), Is.True);
        ray.SetPosition(new Placement(Vector3.Zero, 0));
        ray.Cast(DragonsongActions.Geirskogul);
        ai.Tick(hidden, world, 0);
        Assert.That(caster.CastMoveBudget(world.Events.Elapsed), Is.Zero);
        Assert.That(caster.CastMovePauseRemaining, Is.Zero);
    }

    [TestCase(PartyRole.CasterDps)]
    [TestCase(PartyRole.ShieldHealer)]
    public void VisibleDirectionalJumpReservesTravelAndTheFacingLock(PartyRole role)
    {
        var world = game.World;
        world.Numbers = new DragonsongFight("P3", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true };
        var caster = world.Party.Get(role)!;
        caster.AddStatus(StatusId.FirstInLine, 20);
        caster.AddStatus(StatusId.SpineshatterDiveTarget, 6);
        ai.Tick(hidden, world, 0);
        Assert.That(caster.TryPauseNavigationForCast(world.Events.Elapsed, 1.5f), Is.True);
        Step(3.2f);
        Assert.That(ai.HoldingJumpFacing(caster), Is.False);
        Assert.That(ai.HoldingJumpFacing(caster, 2.8f), Is.True);
        Step(2f);
        Assert.That(Vector3.Distance(caster.Position, Bearing(90, 7.5f)), Is.LessThan(.15f));
        Assert.That(ai.HoldingJumpFacing(caster), Is.True);
        Assert.That(caster.Rotation, Is.EqualTo(-MathF.PI / 2).Within(.02f));
    }

    [TestCase(true, "slide")]
    [TestCase(false, "slide")]
    [TestCase(true, "ray")]
    [TestCase(true, "tower")]
    [TestCase(true, "replacement")]
    [TestCase(true, "unowned")]
    public void WheelRegroupPreservesOnlyTheCurrentCastWhileTheMechanicAllows(bool lashFirst, string next)
    {
        var world = game.World;
        world.Numbers = new DragonsongFight("P3", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = next != "unowned" };
        var mage = (SimPartyNpc)world.Party.Get(PartyRole.CasterDps)!;
        var boss = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Nidhogg, Level: 90))!;
        var helper = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, Level: 90))!;
        fake.Frame(0, world.Tick);
        boss.Cast(lashFirst ? DragonsongActions.LashAndGnash : DragonsongActions.GnashAndLash);
        ai.Tick(hidden, world, 0);
        Step(7.7f);
        ReleaseWheel(boss, lashFirst);
        Step(1.5f);
        mage.StopMoving();
        mage.SetPosition(Bearing(0, 9.6f));
        void CastDespair() => mage.Casting.NativeCast(16505, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 1.9f, false);
        CastDespair();
        ReleaseWheel(boss, !lashFirst);
        world.Events.Advance(.91f);
        ai.Tick(hidden, world, 0);
        if (next == "unowned")
        {
            Assert.That(mage.MoveDestination, Is.Not.Null);
            return;
        }
        Assert.That(mage.MoveDestination, Is.Null);
        if (next == "ray") helper.Cast(DragonsongActions.Geirskogul);
        else if (next == "tower") helper.Cast(DragonsongActions.DarkdragonDiveFor[1]);
        else if (next == "replacement") CastDespair();
        else
        {
            var bar = fake.BattleCharas.ActorAt(mage.Proxy!.Slot)!;
            bar.CurrentCastTime = 1.32f;
            ai.Tick(hidden, world, 0);
            Assert.That(mage.MoveDestination, Is.Null);
            bar.CurrentCastTime = 1.45f;
        }
        ai.Tick(hidden, world, 0);
        Assert.That(mage.MoveDestination, Is.Not.Null);
    }

    private void ReleaseWheel(SimEnemy actor, bool lash)
    {
        actor.Cast(lash ? DragonsongActions.LashingWheel : DragonsongActions.GnashingWheel, actor);
        fake.Frame(0, game.World.Tick);
    }

    [Test]
    public void WheelChangeWaitsForTheImpactAndTheNativeCue([Values] bool lashFirst, [Values(.5f, 1f, 3f)] float rate)
    {
        var world = game.World;
        var boss = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Nidhogg, Level: 90))!;
        fake.Frame(0, world.Tick);
        boss.Cast(lashFirst ? DragonsongActions.LashAndGnash : DragonsongActions.GnashAndLash);
        ai.Tick(hidden, world, 0);
        Step(8.5f);
        game.EventTimeScale = rate;
        var initial = lashFirst ? 6.5f : 9.6f;
        Assert.That(Bot.Position.Length(), Is.EqualTo(initial).Within(.15f));
        ReleaseWheel(boss, lashFirst);
        ai.Tick(hidden, world, 0);
        var pause = MathF.Max(.89f / rate, (lashFirst ? 21f : 19f) / 30f);
        Step(pause - .035f);
        Assert.That(Bot.Position.Length(), Is.EqualTo(initial).Within(.15f));
        Assert.That(Bot.MoveDestination, Is.Null);
        Step(.08f);
        Assert.That(Bot.MoveDestination?.Length(), Is.EqualTo(lashFirst ? 9.6f : 6.5f).Within(.15f));
        Step(.6f / rate);
        Assert.That(Bot.Position.Length(), Is.EqualTo(lashFirst ? 9.6f : 6.5f).Within(.15f));
    }

    [Test]
    public void MidWheelSpeedChangeKeepsElapsedNativeTime()
    {
        var world = game.World;
        var boss = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Nidhogg, Level: 90))!;
        fake.Frame(0, world.Tick);
        boss.Cast(DragonsongActions.LashAndGnash);
        Step(8.5f);
        ReleaseWheel(boss, true);
        Step(.3f);
        game.EventTimeScale = 3;
        Step(.35f);
        Assert.That(Bot.MoveDestination, Is.Null);
        Assert.That(Bot.Position.Length(), Is.EqualTo(6.5f).Within(.15f));
        Step(.09f);
        Assert.That(Bot.MoveDestination?.Length(), Is.EqualTo(9.6f).Within(.15f));
    }

    [TestCase("cancel")]
    [TestCase("no receipt")]
    [TestCase("complete")]
    public void WheelDodgeWaitsForTheMatchingBarRelease(string outcome)
    {
        var world = game.World;
        var boss = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Nidhogg, Level: 90))!;
        fake.Frame(0, world.Tick);
        if (outcome == "no receipt") ((FakeBattleChara)boss.Proxy!).ActionEffectReceiptOverride = _ => 0;
        boss.Cast(DragonsongActions.GnashAndLash);
        Step(7.4f);
        Assert.That(Bot.Position.Length(), Is.EqualTo(6.5f).Within(.1f));
        if (outcome == "cancel") boss.CancelCast(CastCancelReason.Interrupted);
        Step(1f);
        Assert.That(Bot.Position.Length(), Is.EqualTo(outcome == "complete" ? 9.6f : 6.5f).Within(.15f));
    }

    [Test]
    public void WheelDodgeIgnoresEarlyOutOfOrderDuplicateAndOtherActorsActions()
    {
        var world = game.World;
        var boss = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Nidhogg, Level: 90))!;
        var other = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Nidhogg, Level: 90))!;
        var helper = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Helper, Level: 90))!;
        fake.Frame(0, world.Tick);
        boss.Cast(DragonsongActions.LashAndGnash);
        ai.Tick(hidden, world, 0);
        ai.ObserveCombo(new(DragonsongActions.LashingWheel, boss, boss.Casting.ActionExecutionId!.Value, 1, world.Events.Elapsed));
        Step(8.5f);
        ReleaseWheel(helper, true);
        ReleaseWheel(other, true);
        ReleaseWheel(boss, false);
        Step(1f);
        Assert.That(Bot.Position.Length(), Is.EqualTo(6.5f).Within(.15f));
        ReleaseWheel(boss, true);
        ReleaseWheel(boss, true);
        Step(.85f);
        Assert.That(Bot.Position.Length(), Is.EqualTo(6.5f).Within(.15f));
        Step(.7f);
        Assert.That(Bot.Position.Length(), Is.EqualTo(9.6f).Within(.15f));
        ReleaseWheel(boss, false);
        Step(.85f);
        Assert.That(Bot.Position.Length(), Is.EqualTo(9.6f).Within(.15f));
        Step(.7f);
        Assert.That(Bot.Position.Length(), Is.EqualTo(6.5f).Within(.15f));
    }

    [Test]
    public void HiddenStatusIsNotAnObservableAssignment()
    {
        Bot.AddStatus(StatusId.FirstInLine, 5, hidden: true);
        Bot.AddStatus(StatusId.SpineshatterDiveTarget, 5, hidden: true);
        Step(3);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(0, 6.5f)), Is.LessThan(.01f));
    }

    [TestCase(0f, 0f)][TestCase(60f, 0f)][TestCase(60f, .6f)]
    public void GeirskogulDodgeUsesTheActualCasterAndDirection(float startAt, float rotationOffset)
    {
        Step(startAt);
        var drake = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        drake.SetPosition(new Placement(Vector3.Zero, MathF.PI + rotationOffset));
        Bot.SetPosition(Bearing(0, 6.5f));
        drake.Cast(DragonsongActions.Geirskogul);
        Step(3);
        var ray = new Vector3(MathF.Sin(drake.Casting.Rotation), 0, MathF.Cos(drake.Casting.Rotation));
        var relative = Bot.Position - drake.Position;
        var across = MathF.Abs(relative.X * ray.Z - relative.Z * ray.X);
        Assert.That(across > 4.5f || Vector3.Dot(relative, ray) < -.4f, Is.True);
    }

    [Test]
    public void SlowClockKeepsAnObservedRayUntilItsSnapshotEvenAfterTheDisplayedBarEnds()
    {
        game.EventTimeScale = .5f;
        var drake = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        drake.SetPosition(new Placement(Vector3.Zero, MathF.PI));
        drake.Cast(DragonsongActions.Geirskogul);
        Step(6);
        Assert.That(drake.IsCasting, Is.False);
        Assert.That(MathF.Abs(Bot.Position.X), Is.GreaterThan(4f));
        Step(6);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(0, 6.5f)), Is.LessThan(.1f));
    }

    [Test]
    public void AcceleratedRayStopsAtItsSnapshotAndTheLingeringBarCannotStartAnotherDodge()
    {
        game.EventTimeScale = 3f;
        var drake = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        drake.SetPosition(new Placement(Vector3.Zero, MathF.PI));
        drake.Cast(DragonsongActions.Geirskogul);
        Step(1);
        Assert.That(MathF.Abs(Bot.Position.X), Is.GreaterThan(4f));
        Step(1.2f);
        Assert.That(drake.IsCasting, Is.True);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(0, 6.5f)), Is.LessThan(.1f));
        drake.Cast(DragonsongActions.Geirskogul);
        Step(1);
        Assert.That(MathF.Abs(Bot.Position.X), Is.GreaterThan(4f));
    }

    [Test]
    public void CancelledOrWrongCasterBarsDoNotKeepTheOldRayDodge()
    {
        var drake = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        drake.SetPosition(new Placement(Vector3.Zero, MathF.PI));
        drake.Cast(DragonsongActions.Geirskogul);
        Step(1.5f);
        Assert.That(MathF.Abs(Bot.Position.X), Is.GreaterThan(4));
        drake.CancelCast(CastCancelReason.Interrupted);
        Step(2);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(0, 6.5f)), Is.LessThan(.1f));
        var other = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Nidhogg, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        other.SetPosition(new Placement(Vector3.Zero, MathF.PI));
        other.Cast(DragonsongActions.Geirskogul);
        Step(1);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(0, 6.5f)), Is.LessThan(.1f));
    }

    [Test]
    public void DrachenlanceDodgeUsesObservedFacingInsteadOfTheHiddenRoll()
    {
        var boss = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Nidhogg, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        boss.SetPosition(new Placement(Vector3.Zero, MathF.PI / 2));
        boss.Cast(DragonsongActions.Drachenlance);
        Step(2.5f);
        Assert.That(Vector3.Distance(Bot.Position, new Vector3(-4, 0, 0)), Is.LessThan(.1f));
    }

    [Test]
    public void DrachenlanceDodgeHoldsUntilTheLongerAoeBarSnapshots()
    {
        var boss = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Nidhogg, Level: 90))!;
        var helper = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Helper, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        boss.SetPosition(new Placement(Vector3.Zero, MathF.PI));
        helper.SetPosition(new Placement(Vector3.Zero, MathF.PI));
        boss.Cast(DragonsongActions.Drachenlance);
        helper.Cast(DragonsongActions.DrachenlanceAoe);
        Step(2.95f);
        Assert.That(boss.IsCasting, Is.False);
        Assert.That(helper.IsCasting, Is.True);
        Assert.That(Vector3.Distance(Bot.Position, new Vector3(0, 0, 4)), Is.LessThan(.1f));
    }

    [TestCase("end")][TestCase("context")][TestCase("disabled")][TestCase("human")]
    public void InvalidatedStrategiesAndManualSeatsReceiveNoMovement(string change)
    {
        var controlled = change == "human" ? game.World.Party.Player! : Bot;
        controlled.SetPosition(new Vector3(3, 0, 3));
        controlled.AddStatus(StatusId.FirstInLine, 5);
        controlled.AddStatus(StatusId.SpineshatterDiveTarget, 5);
        if (change == "end") ai.End();
        else if (change == "context") game.World.SetDamageContext("next phase");
        else if (change == "disabled") ((SimPartyNpc)controlled).AiEnabled = false;
        Step(3);
        Assert.That(Vector3.Distance(controlled.Position, new Vector3(3, 0, 3)), Is.LessThan(.01f));
    }

    [TestCase(false)][TestCase(true)]
    public void EndingOrChangingContextStopsOnlyThisStrategysOutstandingMove(bool changeContext)
    {
        Bot.AddStatus(StatusId.FirstInLine, 9999);
        Bot.AddStatus(StatusId.SpineshatterDiveTarget, 5);
        Step(.25f);
        Assert.That(Bot.MoveDestination, Is.Not.Null);
        if (changeContext) game.World.SetDamageContext("next block");
        else ai.End();
        Step(.02f);
        var stopped = Bot.Position;
        Step(2);
        Assert.That(Vector3.Distance(Bot.Position, stopped), Is.LessThan(.01f));
    }

    [Test]
    public void EndingDoesNotCancelAnotherControllersNewMovement()
    {
        Bot.AddStatus(StatusId.FirstInLine, 9999);
        Bot.AddStatus(StatusId.SpineshatterDiveTarget, 5);
        Step(.25f);
        Bot.MoveTo(new Vector3(0, 0, 10));
        ai.End();
        Step(3);
        Assert.That(Vector3.Distance(Bot.Position, new Vector3(0, 0, 10)), Is.LessThan(.1f));
    }

    [TestCase("disabled")][TestCase("human")]
    public void TakingControlStopsOnlyTheOutstandingStrategyMovement(string change)
    {
        DebugBotControl.Enabled = change == "human";
        var controlled = change == "human" ? game.World.Party.Player! : Bot;
        controlled.AddStatus(StatusId.FirstInLine, 9999);
        controlled.AddStatus(StatusId.SpineshatterDiveTarget, 5);
        Step(.25f);
        Assert.That(controlled.MoveDestination, Is.Not.Null);
        if (change == "human") DebugBotControl.Enabled = false;
        else ((SimPartyNpc)controlled).AiEnabled = false;
        Step(.02f);
        var stopped = controlled.Position;
        Step(2);
        Assert.That(Vector3.Distance(controlled.Position, stopped), Is.LessThan(.01f));
    }

}

public sealed class DragonsongP3ReactiveFlowTests
{
    [TestCase(0)][TestCase(1)][TestCase(2)][TestCase(3)]
    public void SoulTethersSeparateBothTankBustersFromThePartyForEveryCloneAnchor(int anchor)
    {
        var result = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new ScenarioRunOptions
        {
            Overrides = value => ((DragonsongP3DiveFromGraceStateOverrides)value).TetheringDrake = anchor,
        });
        Assert.That(result.Passed, result.ToString());
    }

    private static IEnumerable<TestCaseData> TowerPatterns()
    {
        for (var a = 1; a <= 4; a++)
            for (var b = 1; b <= 4; b++)
                for (var c = 1; c <= 4; c++)
                    for (var d = 1; d <= 4; d++)
                        if (a + b + c + d == 8) yield return new TestCaseData(new[] { a, b, c, d }).SetName($"P3 counted towers {a}{b}{c}{d}");
    }

    [TestCase(true, true, 11)][TestCase(true, false, 29)]
    [TestCase(false, true, 73)][TestCase(false, false, 101)]
    public void CompleteP3HandlesBothWheelOrdersAndArrowPatterns(bool lash, bool arrows, int seed)
    {
        var result = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, seed, new ScenarioRunOptions
        {
            Overrides = value =>
            {
                var settings = (DragonsongP3DiveFromGraceStateOverrides)value;
                settings.LashFirst = lash;
                settings.SecondArrows = arrows;
            },
        });
        Assert.That(result.Passed, result.ToString());
    }

    [TestCaseSource(nameof(TowerPatterns))]
    public void CompleteP3HandlesEachCountedTowerLayout(int[] counts)
    {
        var checkedPositions = false;
        var result = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 20261108, new ScenarioRunOptions
        {
            Overrides = value => ((DragonsongP3DiveFromGraceStateOverrides)value).FourTowerCounts = counts,
            Probe = p =>
            {
                if (!p.Crossed(DragonsongP3DiveFromGraceState.FourTowersAt - .15f)) return;
                PartyRole[] ranged = [PartyRole.CasterDps, PartyRole.ShieldHealer, PartyRole.RegenHealer, PartyRole.PhysRangedDps];
                PartyRole[] melee = [PartyRole.OffTank, PartyRole.MeleeDpsB, PartyRole.MeleeDpsA, PartyRole.MainTank];
                for (var i = 0; i < 4; i++)
                {
                    var center = Bearing(45 + 90 * i, 11.31f);
                    bool Inside(PartyRole role) => Vector3.Distance(p.Member(role)!.Position, center) < 4;
                    Assert.That(Inside(ranged[i]), Is.True, ranged[i].ToString());
                    Assert.That(Inside(melee[i]), Is.EqualTo(counts[i] > 1), melee[i].ToString());
                    Assert.That(melee.Count(Inside), Is.EqualTo(counts[i] - 1));
                }
                checkedPositions = true;
            },
        });
        Assert.That(result.Passed, result.ToString());
        Assert.That(checkedPositions, Is.True);
    }

    [Test]
    public void CompleteP3CanReverseTheSecondComboForEveryArrowGroup([Range(1, 6)] int mask, [Values] bool first)
    {
        var result = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            Overrides = value =>
            {
                var settings = (DragonsongP3DiveFromGraceStateOverrides)value;
                settings.ArrowGroups = mask;
                settings.LashFirst = first;
                settings.SecondLashFirst = !first;
            },
        });
        Assert.That(result.Passed, result.ToString());
    }

    [TestCase(1, 0)][TestCase(1, 1)][TestCase(1, 2)]
    [TestCase(2, 1)][TestCase(2, 2)][TestCase(2, 3)]
    [TestCase(3, 2)][TestCase(3, 3)][TestCase(3, 4)]
    [TestCase(4, 3)][TestCase(4, 4)][TestCase(4, 5)]
    public void CountedTowersRequireTheExactPopulationAtTheirActualSnapshot(int expected, int present)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = true;
        var scenario = new DragonsongP3DiveFromGraceScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
        fake.Frame(.1f, game.Tick);
        game.Events.Clear();
        game.Events.Add(100, () => { });
        var index = 0;
        foreach (var role in Enum.GetValues<PartyRole>())
            game.World.Party.Get(role)!.SetPosition(index++ < present ? Vector3.Zero : new Vector3(0, 0, -15));
        var drake = game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.NidhoggDrake);
        drake.SetPosition(Vector3.Zero);
        drake.Cast(DragonsongActions.DarkdragonDiveFor[expected - 1]);
        for (var frame = 0; frame < 6 * 60; frame++)
        {
            fake.Frame(1f / 60, game.Tick);
            if (frame == 4 * 60 + 45)
                foreach (var role in Enum.GetValues<PartyRole>()) game.World.Party.Get(role)!.SetPosition(new Vector3(0, 0, -15));
        }
        var failures = fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == ActionId.DarkdragonDiveFail);
        Assert.That(failures, Is.EqualTo(expected == present ? 0 : 1));
    }
}
