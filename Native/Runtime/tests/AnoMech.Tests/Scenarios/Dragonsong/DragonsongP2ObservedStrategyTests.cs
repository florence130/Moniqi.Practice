using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP2ObservedStrategyTests
{
    private sealed class EmptyP2 : IScenario
    {
        public string Name => "Observed P2 meteor strategy fixture";
        public IPhase Phase => DragonsongZone.Thordan;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? selectedAi) { }
    }

    private FakeGame fake = null!;
    private Game game = null!;
    private DragonsongP2SanctityMeteorsMoguAi ai = null!;
    private DragonsongP2SanctityMeteorsState hidden = null!;
    private SimCharacter Bot => game.World.Party.Get(PartyRole.OffTank)!;

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new EmptyP2();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = PartyRole.MainTank }, null, 0, 2026));
        fake.Frame(.01f, game.Tick);
        game.Events.Clear();
        game.Events.Add(200, () => { });
        foreach (var member in game.World.Party.AllMembers()) member.SetPosition(Vector3.Zero);
        hidden = new(new Rng(17));
        ai = new();
        ai.Run(hidden, game.World);
        DebugBotControl.Enabled = true;
    }

    [TearDown]
    public void Stop()
    {
        ai.End();
        DebugBotControl.Enabled = false;
        game.Dispose();
    }

    private void Step(float seconds)
    {
        for (var remaining = seconds; remaining > .0001f;)
        {
            var dt = MathF.Min(remaining, 1f / 60);
            fake.Frame(dt, game.Tick);
            ai.Tick(hidden, game.World, dt);
            remaining -= dt;
        }
    }

    private void Mark(bool hiddenStatus = false)
    {
        foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
            game.World.Party.Get(role)!.AddStatus(StatusId.Prey, 100, hidden: hiddenStatus);
    }

    private SimEnemy Helper(Vector3 at)
    {
        var actor = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Helper, Level: 90,
            Placement: new Placement(at, 0)))!;
        fake.Frame(0, game.World.Tick);
        return actor;
    }

    private SimEnemy[] Towers(float[] outer, float[] inner)
    {
        var towers = outer.Select(a => Bearing(a, 18)).Concat(inner.Select(a => Bearing(a, 6)))
            .Select(Helper).ToArray();
        foreach (var tower in towers)
            tower.Cast(new EnemyAction(ActionId.ConvictionMeteorAoe) { Cast = new() { CastSecondsOverride = 12 } });
        Step(.05f);
        return towers;
    }

    private void Resolved(EnemyAction action, SimEnemy source)
        => ai.Observe(new ActionResolved(action, source, new Placement(source.Position, source.Rotation), [], [], [], 0, Guid.NewGuid()));

    [TestCase(150f)][TestCase(180f)][TestCase(210f)]
    public void CWithOneOuterTowerBelongsToMarkedD2AndStFillsAfterAllInwardLefts(float south)
    {
        foreach (var role in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB })
            game.World.Party.Get(role)!.AddStatus(StatusId.Prey, 100);
        var towers = Towers([0, 90, south, 240, 270], [45, 135, 315]);
        Step(3);
        Resolved(DragonsongActions.HiemalStormAoe, towers[0]);
        Step(.05f);
        Assert.That(Bot.MoveDestination?.Length(), Is.LessThan(7), "ST must turn inward immediately");
        Step(4);
        var d2 = game.World.Party.Get(PartyRole.MeleeDpsB)!;
        Assert.That(Vector3.Distance(d2.Position, Bearing(south, 18)), Is.LessThan(3));
        Assert.That(Vector3.Distance(game.World.Party.Get(PartyRole.MainTank)!.Position, Bearing(45, 6)), Is.LessThan(3));
        Assert.That(Vector3.Distance(game.World.Party.Get(PartyRole.ShieldHealer)!.Position, Bearing(135, 6)), Is.LessThan(3));
        Assert.That(Vector3.Distance(Bot.Position, Bearing(315, 6)), Is.LessThan(3));
        foreach (var tower in towers)
            Assert.That(game.World.Party.AllMembers().Count(m => Vector3.Distance(m.Position, tower.Position) <= 3), Is.EqualTo(1));
    }

    [Test]
    public void ChangingVisiblePreyBeforeTheStormReleasesTheOldOuterTower()
    {
        Mark();
        var towers = Towers([0, 90, 180, 240, 270], [45, 135, 225]);
        Step(3);
        foreach (var r in new[] { PartyRole.MainTank, PartyRole.OffTank }) game.World.Party.Get(r)!.RemoveStatus(StatusId.Prey);
        foreach (var r in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB }) game.World.Party.Get(r)!.AddStatus(StatusId.Prey, 100);
        Step(1);
        Resolved(DragonsongActions.HiemalStormAoe, towers[0]);
        Step(4);
        Assert.That(Vector3.Distance(game.World.Party.Get(PartyRole.MeleeDpsB)!.Position, Bearing(180, 18)), Is.LessThan(3));
        Assert.That(Vector3.Distance(Bot.Position, Bearing(225, 6)), Is.LessThan(3));
    }

    [Test]
    public void HiddenRollsAndHistoricalTimestampsNeverMoveAnUnmarkedPartyPastLineup()
    {
        Step(30);
        var home = DragonsongP2SanctityMeteorsMoguAi.LineupSpot(PartyRole.OffTank);
        Assert.That(Vector3.Distance(Bot.Position, home), Is.LessThan(.1f));
        hidden = new(new Rng(9001));
        Step(3);
        Assert.That(Vector3.Distance(Bot.Position, home), Is.LessThan(.1f));
    }

    [Test]
    public void HiddenPreyStatusesCannotSelectThePartyAssignment()
    {
        Mark(true);
        Step(3);
        Assert.That(Vector3.Distance(Bot.Position, DragonsongP2SanctityMeteorsMoguAi.LineupSpot(PartyRole.OffTank)), Is.LessThan(.1f));
    }

    [Test]
    public void RemovingAnUnresolvedPreyAssignmentRetiresItsMovement()
    {
        Step(5.7f);
        Mark();
        Step(.1f);
        Assert.That(Bot.MoveDestination, Is.Not.Null);
        Bot.RemoveStatus(StatusId.Prey);
        Step(.05f);
        var stopped = Bot.Position;
        Step(2);
        Assert.That(Vector3.Distance(Bot.Position, stopped), Is.LessThan(.01f));
    }

    [Test]
    public void TheHistoricalKnockbackTimeCannotGrantUnobservedResistance()
    {
        Mark();
        Step(24);
        Assert.That(Bot.HasConfirmedKnockbackImmunity, Is.False);
    }

    [TestCase(0f)][TestCase(30f)]
    public void SimplifiedBotResistanceRequiresTheActualBarAndNeverGrantsAHumanImmunity(float delay)
    {
        DebugBotControl.Enabled = false;
        Mark();
        Step(delay);
        Towers([0, 90, 180, 240, 270], [45, 135, 315]);
        var knight = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerGrinnaux, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        knight.Cast(new EnemyAction(ActionId.FaithUnmoving) { Cast = new() { CastSecondsOverride = 4 } });
        Step(1);
        Assert.That(Bot.HasConfirmedKnockbackImmunity, Is.False);
        Step(1.2f);
        Assert.That(Bot.HasConfirmedKnockbackImmunity, Is.True);
        Assert.That(game.World.Party.Get(PartyRole.MeleeDpsB)!.HasConfirmedKnockbackImmunity, Is.False,
            "The inner south soaker needs the knockback to reach the outer tower.");
        Assert.That(game.World.Party.Player!.HasConfirmedKnockbackImmunity, Is.False);
        knight.CancelCast(CastCancelReason.Interrupted);
        Step(.05f);
        Assert.That(Bot.HasConfirmedKnockbackImmunity, Is.False);
    }

    [Test]
    public void MarkedRegenHealerCanResumeDuringTheSameObservedResistanceWindow()
    {
        DebugBotControl.Enabled = false;
        var healer = (SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;
        healer.AddStatus(StatusId.Prey, 100);
        game.World.Party.Get(PartyRole.ShieldHealer)!.AddStatus(StatusId.Prey, 100);
        Towers([0, 30, 90, 180, 270], [45, 135, 315]);
        Step(3);
        healer.AiEnabled = false;
        var knight = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerGrinnaux, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        knight.Cast(new EnemyAction(ActionId.FaithUnmoving) { Cast = new() { CastSecondsOverride = 4 } });
        Step(2.2f);
        Assert.That(healer.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(game.World.Party.Get(PartyRole.ShieldHealer)!.HasConfirmedKnockbackImmunity, Is.True);
        healer.AiEnabled = true;
        Step(.1f);
        Assert.That(healer.HasConfirmedKnockbackImmunity, Is.True);
        Assert.That(game.World.Party.Get(PartyRole.PhysRangedDps)!.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(game.World.Party.Player!.HasConfirmedKnockbackImmunity, Is.False);
        ai.End();
        Assert.That(healer.HasConfirmedKnockbackImmunity, Is.False);
    }

    [TestCase(0f)][TestCase(35f)]
    public void VisiblePreyAtAnyTimeDeterminesTheStormPairs(float delay)
    {
        Step(delay);
        Mark();
        Step(6.5f);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(180, 11.5f)), Is.LessThan(.1f));
        Assert.That(Vector3.Distance(game.World.Party.Get(PartyRole.MainTank)!.Position, Bearing(0, 11.5f)), Is.LessThan(.1f));
    }

    [TestCase(false)][TestCase(true)]
    public void BothObservedTowerPopulationsAreSoakedFromActualBarsAfterTheStorm(bool threeInner)
    {
        Mark();
        Step(6.5f);
        var towers = threeInner ? Towers([0, 90, 180, 240, 270], [45, 135, 315])
            : Towers([30, 90, 180, 270, 300, 330], [135, 315]);
        // Only after seeing the southern cardinal tower may ST take a lead.
        // D2 must still bait the ice at the original radius.
        Step(.6f);
        Assert.That(Vector3.Distance(Bot.Position, Bearing(180, 14.3f)), Is.LessThan(.1f));
        var bait = game.World.Party.Get(PartyRole.MeleeDpsB)!;
        Assert.That(Vector3.Distance(bait.Position, Bearing(180, 11.5f)), Is.LessThan(.1f));
        Assert.That(Vector3.Distance(Bot.Position, bait.Position), Is.LessThan(7f));
        Resolved(DragonsongActions.HiemalStormAoe, towers[0]);
        Step(4);
        foreach (var tower in towers)
            Assert.That(game.World.Party.AllMembers().Count(m => Vector3.Distance(m.Position, tower.Position) <= 3), Is.EqualTo(1));
    }

    [Test]
    public void LosingATowerBarRetiresThePendingTowerMovement()
    {
        Mark();
        Step(3);
        var towers = Towers([0, 90, 180, 240, 270], [45, 135, 315]);
        Resolved(DragonsongActions.HiemalStormAoe, towers[0]);
        Step(.1f);
        Assert.That(Bot.MoveDestination, Is.Not.Null);
        towers[0].CancelCast(CastCancelReason.Interrupted);
        Step(.05f);
        var stopped = Bot.Position;
        Step(1);
        Assert.That(Vector3.Distance(Bot.Position, stopped), Is.LessThan(.01f));
    }

    [TestCase(30f, 150f)][TestCase(0f, 150f)][TestCase(0f, 180f)]
    [TestCase(330f, 180f)][TestCase(330f, 210f)]
    public void EveryGuideRunwayDropsSevenSeparatedCometsUsingObservedRelease(float north, float south)
    {
        Mark();
        Step(3);
        var towers = Towers([north, south, 90, 270, 300], [45, 135, 225]);
        Resolved(DragonsongActions.HiemalStormAoe, towers[0]);
        Step(4);
        Resolved(DragonsongActions.ConvictionMeteorAoe, towers[0]);
        var landed = new List<Vector3>();
        for (var drop = 0; drop < 7; drop++)
        {
            Step(1.42f);
            foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
            {
                var at = game.World.Party.Get(role)!.Position;
                Assert.That(landed.All(p => Vector3.Distance(p, at) > 5), Is.True, $"Linked comet in drop {drop} at {at}");
                landed.Add(at);
                var comet = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.HolyComet, Level: 90, Placement: new Placement(at, 0)))!;
                fake.Frame(0, game.World.Tick);
                var released = new ActionReleased(DragonsongActions.HolyCometAoe, comet, Guid.NewGuid(), 1, game.Events.Elapsed);
                ai.Observe(released);
                ai.Observe(released);
            }
        }
        Assert.That(landed, Has.Count.EqualTo(14));
    }

    [TestCase("end")][TestCase("context")][TestCase("disabled")][TestCase("human")]
    public void RetiringControlStopsOnlyTheOutstandingStrategyMovement(string reason)
    {
        Mark();
        Step(.1f);
        var member = reason == "human" ? game.World.Party.Player! : Bot;
        Assert.That(member.MoveDestination, Is.Not.Null);
        if (reason == "end") ai.End();
        else if (reason == "context") game.World.SetDamageContext("next block");
        else if (reason == "disabled") ((SimPartyNpc)member).AiEnabled = false;
        else DebugBotControl.Enabled = false;
        Step(.05f);
        var stopped = member.Position;
        Step(2);
        Assert.That(Vector3.Distance(member.Position, stopped), Is.LessThan(.01f));
    }
}
