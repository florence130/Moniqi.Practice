using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DragonsongP6HealingCueTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private SimEnemy dragon = null!;
    private DragonsongFight fight = null!;
    private readonly List<DragonsongFight.Move> pressed = [];

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var probe = new DragonsongPlannedActionsTests.Probe(DragonsongZone.Thordan);
        game.ZoneIn(probe.Phase.Zone, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        game.StartScenario(new(probe, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, null, 0, 7));
        fake.Frame(.05f, game.Tick);
        foreach (var member in game.World.Party.AllMembers()) member.SetPosition(Vector3.Zero);
        game.World.Numbers = DragonsongNumbers.For("P6");
        fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = true;
        fight.SourceOwnsP6Healing = true;
        dragon = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.NidhoggP6, Level: 90, Targetable: true))!;
        fake.Frame(.05f, game.Tick);
        Clock(62);
        pressed.Clear();
    }
    [TearDown] public void Stop() => game?.Dispose();
    private void Clock(float time) { DragonsongFight.Clock(game.World, time); game.Events.Tick(0); }
    private SimPartyNpc Healer => game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(e => e.ClassJob == 24);
    private void Open(uint action = 27974, float remaining = 3)
    {
        dragon.Casting.NativeCast(action, ActionType.Action, 0, remaining, false);
        dragon.Casting.BeginActionExecution(Guid.NewGuid());
        ((IDutyNumbers)fight).ActionStarted(new EnemyAction(action), dragon, remaining, game.World);
    }
    private void Press(bool free = true)
        => fight.PressDue(game.World, _ => free, (_, move, _, _) => { pressed.Add(move); return true; });
    private void Frames(float seconds)
    {
        while (seconds > .00001f)
        {
            var step = MathF.Min(seconds, .05f);
            fake.Frame(step, game.Tick);
            seconds -= step;
        }
    }

    [TestCase(29751u, false)] [TestCase(26409u, false)]
    [TestCase(29751u, true)] [TestCase(26409u, true)]
    public void SelectedP6RejectsUnrelatedCuesIncludingAStartupLegacyEntry(uint action, bool startup)
    {
        if (startup) fight.SourceOwnsP6Healing = false;
        ((IDutyNumbers)fight).ActionStarted(new EnemyAction(action), dragon, 5, game.World);
        game.Events.Tick(0);
        fight.SourceOwnsP6Healing = true;
        for (var i = 0; i < 60; i++)
        {
            Frames(.05f);
            Press();
        }
        Assert.That(pressed, Is.Empty);
        Open();
        for (var i = 0; i < 10; i++) Press();
        Assert.That(pressed, Is.Empty, "Native cast validation does not spend every role cooldown through the old queue");
    }

    [TestCase(29751u)] [TestCase(26409u)]
    public void UnselectedP6RetainsItsOriginalLegacyCue(uint action)
    {
        fight.SourceOwnsP6Healing = false;
        ((IDutyNumbers)fight).ActionStarted(new EnemyAction(action), dragon, 5, game.World);
        for (var i = 0; i < 38; i++)
        {
            Frames(.05f);
            Press();
        }
        Assert.That(pressed, Is.Not.Empty);
    }

    [Test]
    public void P6PlanAssignsBeforeAnyNativeCastAndNeedsAnActualConfirmation()
    {
        Clock(72.3f);
        var bell = fight.PlannedP6Support(game.World, Healer, out var now).Single(e => e.Action == 25862);
        Assert.That(now, Is.EqualTo(72.3f).Within(.01));
        var ticket = fight.ReserveP6Support(game.World, bell, 0)!;
        Assert.That(bell.State, Is.EqualTo(DragonsongFight.P6SupportState.Pending));
        var native = false;
        fight.ResolveP6Support(game.World, ticket, true, () => native, () => false);
        Assert.That(bell.State, Is.EqualTo(DragonsongFight.P6SupportState.Pending));
        Assert.That(fight.PlannedP6Support(game.World, Healer, out _).Any(e => e.Action == 25862), Is.False);
        native = true;
        fight.PlannedP6Support(game.World, Healer, out _);
        Assert.That(bell.State, Is.EqualTo(DragonsongFight.P6SupportState.CommandConfirmed));
        Assert.That(fight.PlannedP6Support(game.World, Healer, out _).Any(e => e.Action == 25862), Is.False);
        Press();
        Assert.That(pressed, Is.Empty);
    }

    [TestCase("cancel")] [TestCase("replacement")] [TestCase("phase")]
    [TestCase("context")] [TestCase("unselected")] [TestCase("death")]
    [TestCase("owner-death")] [TestCase("duplicate")]
    public void APreparedP6PlanCannotOutliveItsOriginalPhaseOrActorLife(string failure)
    {
        Clock(72.3f);
        Open(27974, 3.51f);
        var bell = fight.PlannedP6Support(game.World, Healer, out _).Single(e => e.Action == 25862);
        var ticket = fight.ReserveP6Support(game.World, bell, 0)!;
        if (failure == "cancel") dragon.Casting.Cancel(CastCancelReason.Interrupted);
        if (failure == "replacement") Open(27975);
        if (failure == "phase") game.World.Numbers = DragonsongNumbers.For("P6", fight);
        if (failure == "context") game.World.SetDamageContext("new-p6-run");
        if (failure == "unselected") fight.SourceOwnsP6Healing = false;
        if (failure == "death")
        {
            var life = dragon.LifeRevision;
            dragon.Defeat();
            Assert.That(dragon.Dead, Is.True);
            Assert.That(dragon.LifeRevision, Is.GreaterThan(life));
        }
        if (failure == "owner-death")
        {
            game.GodMode = false;
            var life = Healer.LifeRevision;
            Assert.That(Healer.Die(27974, "P6 support source life"), Is.True);
            Assert.That(Healer.Dead, Is.True);
            Assert.That(Healer.LifeRevision, Is.GreaterThan(life));
        }
        if (failure == "duplicate")
        {
            game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.NidhoggP6, Level: 90, Targetable: true));
            Frames(.05f);
        }
        Assert.That(ticket.Current(), Is.False);
        fight.ResolveP6Support(game.World, ticket, false, () => false, () => false);
        Assert.That(bell.State, Is.EqualTo(DragonsongFight.P6SupportState.Missed));
    }

    [TestCase(false)] [TestCase(true)]
    public void P6InputCanRetryOnlyBeforeItsDeadlineAndWithoutSourceFailure(bool faulted)
    {
        Clock(72.3f);
        var bell = fight.PlannedP6Support(game.World, Healer, out _).Single(e => e.Action == 25862);
        var ticket = fight.ReserveP6Support(game.World, bell, .2)!;
        fight.ResolveP6Support(game.World, ticket, false, () => false, () => faulted);
        Assert.That(bell.State, Is.EqualTo(faulted ? DragonsongFight.P6SupportState.Missed : DragonsongFight.P6SupportState.Planned));
        Clock(73.1f);
        fight.PlannedP6Support(game.World, Healer, out _);
        Assert.That(bell.State, Is.EqualTo(DragonsongFight.P6SupportState.Missed));
    }

    [Test]
    public void P6MissingConfirmationCannotBecomeSuccessfulOnTimerExpiry()
    {
        Clock(72.3f);
        var bell = fight.PlannedP6Support(game.World, Healer, out _).Single(e => e.Action == 25862);
        var ticket = fight.ReserveP6Support(game.World, bell, 0)!;
        fight.ResolveP6Support(game.World, ticket, true, () => false, () => false);
        Clock(75.1f);
        fight.PlannedP6Support(game.World, Healer, out _);
        Assert.That(bell.State, Is.EqualTo(DragonsongFight.P6SupportState.Missed));
        Assert.That(bell.ConfirmedAt, Is.Null);
    }

    [TestCase(29751u)] [TestCase(26409u)]
    public void P6FalseCuesDoNotPretendToBeObservedRaidwides(uint action)
    {
        Open(action, 6);
        Assert.That(fight.ObservesRaidwide(game.World, 8, DragonsongFight.Move.HealerField), Is.False);
        Open(27974, 6);
        Assert.That(fight.ObservesRaidwide(game.World, 8, DragonsongFight.Move.HealerField), Is.True);
        dragon.Casting.Cancel(CastCancelReason.Interrupted);
        Assert.That(fight.ObservesRaidwide(game.World, 8, DragonsongFight.Move.HealerField), Is.False);
    }


    [Test]
    public void SelectedP6KeepsTheActualAlternativeEndRaidwide()
    {
        Open(29752, .4f);
        Assert.That(fight.ObservesRaidwide(game.World, 8, DragonsongFight.Move.HealerField), Is.True);
        game.Events.Tick(0);
        for (var i = 0; i < 10; i++) Press();
        Assert.That(pressed, Is.EquivalentTo(new[] { DragonsongFight.Move.HealerField, DragonsongFight.Move.TankParty }));
    }

    [Test]
    public void NewP6PhaseRetiresOldEntriesAndAssignsNewOwnedEntries()
    {
        Clock(72.3f);
        var old = fight.PlannedP6Support(game.World, Healer, out _).Single(e => e.Action == 25862);
        var ticket = fight.ReserveP6Support(game.World, old, 0)!;
        game.World.Numbers = DragonsongNumbers.For("P6", fight);
        Clock(72.3f);
        var next = fight.PlannedP6Support(game.World, Healer, out _).Single(e => e.Action == 25862);
        Assert.That(old.State, Is.EqualTo(DragonsongFight.P6SupportState.Missed));
        Assert.That(ticket.Current(), Is.False);
        Assert.That(next, Is.Not.SameAs(old));
        Assert.That(next.State, Is.EqualTo(DragonsongFight.P6SupportState.Planned));
    }
    [TestCase(188u, "SCH")] [TestCase(25862u, "WHM")]
    public void P6GroundPlanCoversAllFourStopsAndConvertsToNativeCoordinates(uint action, string job)
    {
        Vector3[] path = [new(-20, 0, -15), new(-12.5f, 0, -15), new(-5, 0, -15), new(2.5f, 0, -15)];
        fight.BindP6SupportPath(game.World, path);
        Healer.SetPosition(new Vector3(-12, 0, 0));
        var rule = CombatGroundEffectRules.Embedded.Placement(job, action, 90)!;
        Assert.That(fight.TryP6GroundPosition(game.World, Healer, rule, out var global), Is.True);
        Assert.That(global, Is.EqualTo(game.World.Coordinates.ToGlobal(new Vector3(-8.75f, 0, -15))));
        Assert.That(path.All(p => Vector3.Distance(game.World.Coordinates.ToGlobal(p), global) + 2 <= rule.HealingRadius), Is.True);
        Healer.SetPosition(new Vector3(50, 0, 50));
        Assert.That(fight.TryP6GroundPosition(game.World, Healer, rule, out _), Is.False);
    }

    [TestCase("phase")] [TestCase("context")] [TestCase("coverage")]
    public void P6GroundPlanRejectsRetiredOrUncoverablePaths(string failure)
    {
        fight.BindP6SupportPath(game.World, [Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero]);
        if (failure == "phase") game.World.Numbers = DragonsongNumbers.For("P6", fight);
        if (failure == "context") game.World.SetDamageContext("new-block");
        if (failure == "coverage") fight.BindP6SupportPath(game.World,
            [new(-30, 0, 0), new(-10, 0, 0), new(10, 0, 0), new(30, 0, 0)]);
        var rule = CombatGroundEffectRules.Embedded.Placement("SCH", 188, 90)!;
        Assert.That(fight.TryP6GroundPosition(game.World, Healer, rule, out _), Is.False);
    }

}
