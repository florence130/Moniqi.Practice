using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Ucob.P5Exaflares;

namespace AnoMech.Tests;

public sealed class PracticeProtectionTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private SimPlayer Player => game.World.Party.Player!;

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = game.Catalog.Scenarios.Single(s => s is UcobP5ExaflaresScenario);
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        Frame();
        game.StartScenario(new RunScenarioParams(scenario, new LocalPartyProvider(), 0, 0, 1));
        Frame();
    }

    [TearDown] public void Stop() => game.Dispose();
    private void Frame() => fake.Frame(1f / 60f, game.Tick);
    private void RunSeconds(float seconds)
    {
        for (var i = 0; i < seconds * 60; i++) Frame();
    }

    [Test]
    public void MechanicFailureIsRecordedWithoutFreezingProtectedPractice()
    {
        game.GodMode = true;
        game.World.Fail("missed mechanic", freeze: true);
        RunSeconds(6);
        Assert.Multiple(() =>
        {
            Assert.That(game.Paused, Is.False);
            Assert.That(game.LastRun!.Issues.Any(i => i.Description == "missed mechanic"), Is.True);
            Assert.That(game.LastRun!.ElapsedSeconds, Is.GreaterThan(5));
        });
    }

    [Test]
    public void EnablingProtectionCancelsAnAlreadyScheduledFreeze()
    {
        game.World.Fail("missed mechanic", freeze: true);
        game.GodMode = true;
        game.GodMode = false;
        RunSeconds(5.5f);
        Assert.That(game.Paused, Is.False);
    }

    [Test]
    public void EnablingProtectionResumesAnAlreadyFrozenPractice()
    {
        game.World.Fail("missed mechanic", freeze: true);
        RunSeconds(5.5f);
        Assert.That(game.Paused, Is.True);
        var elapsed = game.LastRun!.ElapsedSeconds;
        game.GodMode = true;
        Frame();
        Assert.That(game.Paused, Is.False);
        Assert.That(game.LastRun!.ElapsedSeconds, Is.GreaterThan(elapsed));
    }

    [Test]
    public void ProtectionBlocksControlStatusesButAllowsMechanicMovementAndStatuses()
    {
        Assert.That(Natives.Data.Status(2), Is.Not.Null);
        Assert.That(Natives.Data.Status(2)!.LockMovement, Is.True);
        game.GodMode = true;
        var start = Player.Position;
        Assert.That(Player.AddStatus(2, 10), Is.Null);
        Assert.That(Player.AddStatusParam(2, 0, 10), Is.Null);
        Player.Push(0, 10, .01f);
        Frame();
        Assert.That(Player.Position, Is.Not.EqualTo(start), "Practice protection allows a normal forced push.");
        Player.TeleportTo(new Placement(new Vector3(10, 0, 10), 0));
        Player.ActorControl.SetConfused(true);
        Frame();
        Assert.Multiple(() =>
        {
            Assert.That(Player.Position, Is.EqualTo(new Vector3(10, 0, 10)),
                "Mechanic teleports are allowed to place a protected player into the required formation.");
            Assert.That(Player.MovementLocked, Is.False);
            Assert.That(Player.ActionsLocked, Is.False);
            Assert.That(Player.ActorControl.Confused, Is.False);
        });
        Assert.That(Player.AddStatus(1209, 10), Is.Not.Null);
    }

    [Test]
    public void EnablingProtectionReleasesExistingControls()
    {
        Player.AddStatus(2, 20);
        Player.ActorControl.SetConfused(true);
        Frame();
        Assert.That(Player.MovementLocked, Is.True);
        game.GodMode = true;
        Frame();
        Assert.Multiple(() =>
        {
            Assert.That(Player.HasStatus(2), Is.False);
            Assert.That(Player.ActorControl.Confused, Is.False);
            Assert.That(fake.PlayerConditions.StatusAffliction, Is.False);
            Assert.That(fake.PlayerConditions.ControlAffliction, Is.False);
        });
    }

    [Test]
    public void JobProtectionCoversBoundaryButNotEnrage()
    {
        Player.AddStatus(82, 10, sourceObject: Player.GameObjectId);
        Player.Die(SimCharacterDeathExtensions.Environment, "boundary");
        Assert.That(Player.Dead, Is.False);
        Player.Die(9951, "enrage", piercesTankProtection: true);
        Assert.That(Player.Dead, Is.True);
    }

    [TestCase(true, false, true)]
    [TestCase(false, true, false)]
    [TestCase(true, true, false)]
    public void OnlyJobProtectionCoversPlatformFall(bool practice, bool job, bool dead)
    {
        game.GodMode = practice;
        if (job) Player.AddStatus(82, 10, sourceObject: Player.GameObjectId);
        Player.SetPosition(new Vector3(0, -10, 0));
        Frame();
        Assert.That(Player.Dead, Is.EqualTo(dead));
    }

    [Test]
    public void ProtectedDeathsAreReportedWithoutKillingThePlayer()
    {
        game.GodMode = true;
        game.Kill(Player, "fatal hit", 9951);
        Assert.That(Player.Dead, Is.False);
        Assert.That(game.LastRun!.Issues.Any(i => i.Description.Contains("fatal hit")), Is.True);
    }

    [Test]
    public void DamageAndHealingUpdateNativeHpWithoutDroppingStatuses()
    {
        Player.AddStatus(1209, 10);
        var maximum = Player.MaxHealth;
        Assert.That(Player.ApplyDamage(1234, 9951), Is.EqualTo(1234));
        Assert.That(Player.Health, Is.EqualTo(maximum - 1234));
        Assert.That(Player.ApplyHealing(500), Is.EqualTo(500));
        Assert.That(Player.Health, Is.EqualTo(maximum - 734));
        Assert.That(Player.ApplyHealing(uint.MaxValue), Is.EqualTo(734));
        Assert.That(Player.Health, Is.EqualTo(maximum));
        Assert.That(Player.HasStatus(1209), Is.True);
    }

    [Test]
    public void ProtectedDamageDoesNotChangeNativeHp()
    {
        game.GodMode = true;
        var before = Player.Health;
        Assert.That(Player.ApplyDamage(uint.MaxValue, 9951), Is.Zero);
        Assert.That(Player.Health, Is.EqualTo(before));
        Assert.That(Player.Dead, Is.False);
    }

    [Test]
    public void AStalePlayerCannotChangeHpAfterLeavingTheLocalWorld()
    {
        var player = Player;
        game.Leave();
        Frame();
        var before = fake.BattleCharas.Player.Health;
        Assert.That(player.ApplyDamage(1234, 9951), Is.Zero);
        Assert.That(player.ApplyHealing(1234), Is.Zero);
        Assert.That(fake.BattleCharas.Player.Health, Is.EqualTo(before));
    }

    [Test]
    public void ManuallyControlledBotIgnoresAiOrdersButStillAcceptsMechanicMovement()
    {
        var bot = game.World.Party.AllMembers().OfType<SimPartyNpc>().First();
        bot.StopMoving();
        var before = bot.Position;
        bot.AiEnabled = false;
        bot.MoveTo(new Vector3(15, 0, 15));
        Frame();
        Assert.That(bot.Position, Is.EqualTo(before));
        bot.Push(0, 6, 1);
        RunSeconds(0.5f);
        Assert.That(bot.Position, Is.Not.EqualTo(before));
    }
}
