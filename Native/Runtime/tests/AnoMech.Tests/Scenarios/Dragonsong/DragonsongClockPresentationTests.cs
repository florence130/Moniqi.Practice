using System.Globalization;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using AnoMech.Scenarios.Dragonsong.P45Rescue;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongClockPresentationTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };

        internal Fixture(IScenario scenario, bool numbers = true)
        {
            Fake.BattleCharas.Player.Mana = Fake.BattleCharas.Player.MaxMana = 10000;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numbers });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
            Step(.05f);
        }

        internal void Step(float seconds)
        {
            for (var left = seconds; left > .0001f; left -= .025f)
                Fake.Frame(MathF.Min(.025f, left), Game.Tick);
        }

        internal void Until(float time) => Step(MathF.Max(0, time - Game.Events.Elapsed));
        internal SimEnemy Actor(uint id) => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == id);
        internal void Kill(uint id)
        {
            var actor = Actor(id);
            Assert.That(actor.ApplyDamage(actor.Health, 7, source: Game.Player), Is.GreaterThan(0));
        }

        internal Dictionary<string, string>[] Clocks(uint id) => Fake.Timeline.Rows
            .Where(row => row["kind"] == "ac_self" && row["id"] == "0xB7" && row["p"].StartsWith($"0x{id:X},", StringComparison.Ordinal))
            .ToArray();

        public void Dispose() => Game.Dispose();
    }

    [Test]
    public void RewindStartsOnceAfterBothOriginalEyesDieAndKeepsTheExistingRescueBoundary()
    {
        var run = new DragonsongRun([new DragonsongP4EyesScenario(), new DragonsongP45RescueScenario()]);
        using var f = new Fixture(run);
        f.Until(5);
        f.Kill(BNpcBaseId.LeftEye);
        f.Until(20);
        Assert.That(f.Clocks(1285), Is.Empty);
        f.Kill(BNpcBaseId.RightEye);
        f.Step(.05f);
        var deathAt = DragonsongFight.Of(f.Game.World)!.Progression!.DefeatedAt + DragonsongRun.PhaseFourDeathDelay;
        f.Until(deathAt + 6);
        Assert.That(f.Clocks(1285), Is.Empty);
        f.Until(deathAt + 6.1f);
        var cue = f.Clocks(1285).Single();
        Assert.That(float.Parse(cue["t"], CultureInfo.InvariantCulture), Is.EqualTo(deathAt + 6.03f).Within(.05f));
        Assert.That(cue["actor"], Is.EqualTo(f.Fake.BattleCharas.Player.EntityId.ToString("X8")));
        f.Until(deathAt + 13.95f);
        Assert.That(run.Phase, Is.SameAs(DragonsongZone.Eyes));
        f.Until(deathAt + 14.1f);
        Assert.That(run.Phase, Is.SameAs(DragonsongZone.Rescue));
        Assert.That(f.Clocks(1285), Has.Length.EqualTo(1));
    }

    [TestCase(42f)]
    [TestCase(49f)]
    public void WorldDivisionStartsOnceFromTheAcceptedSpearKillAndDoesNotMoveCompletion(float killAt)
    {
        var scenario = new DragonsongP45RescueScenario();
        using var f = new Fixture(scenario);
        f.Until(killAt);
        f.Kill(BNpcBaseId.SpearOfTheFury);
        var killedAt = f.Game.Events.Elapsed;
        f.Until(killedAt + 6);
        Assert.That(f.Clocks(1286), Is.Empty);
        f.Until(killedAt + 6.1f);
        var cue = f.Clocks(1286).Single();
        Assert.That(float.Parse(cue["t"], CultureInfo.InvariantCulture), Is.EqualTo(killedAt + 6.05f).Within(.05f));
        f.Until(killedAt + 13);
        Assert.That(scenario.CanComplete, Is.False);
        f.Until(killedAt + 13.15f);
        Assert.That(scenario.CanComplete, Is.True);
        Assert.That(f.Clocks(1286), Has.Length.EqualTo(1));
    }

    [Test]
    public void NonNumericalPracticeUsesTheExistingWorldDivisionWindow()
    {
        using var f = new Fixture(new DragonsongP45RescueScenario(), numbers: false);
        f.Until(57.7f);
        Assert.That(f.Clocks(1286), Is.Empty);
        f.Until(57.8f);
        Assert.That(float.Parse(f.Clocks(1286).Single()["t"], CultureInfo.InvariantCulture), Is.EqualTo(57.74f).Within(.05f));
        f.Until(65);
        Assert.That(f.Clocks(1286), Has.Length.EqualTo(1));
        Assert.That(f.Clocks(1318), Is.Empty);
    }

    [Test]
    public void FailedRescueCannotPlayTheSuccessClock()
    {
        var scenario = new DragonsongP45RescueScenario();
        using var f = new Fixture(scenario);
        f.Until(70);
        Assert.That(scenario.CanComplete, Is.False);
        Assert.That(f.Clocks(1286), Is.Empty);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void ResetOrLeaveBeforeTheCueCancelsFutureClockCreation(bool rescue, bool leave)
    {
        IScenario scenario = rescue ? new DragonsongP45RescueScenario()
            : new DragonsongRun([new DragonsongP4EyesScenario(), new DragonsongP45RescueScenario()]);
        using var f = new Fixture(scenario);
        f.Until(rescue ? 42 : 5);
        if (rescue) f.Kill(BNpcBaseId.SpearOfTheFury);
        else
        {
            f.Kill(BNpcBaseId.LeftEye);
            f.Kill(BNpcBaseId.RightEye);
        }
        f.Step(1);
        if (leave) f.Game.Leave(); else f.Game.Reset();
        f.Step(20);
        Assert.That(f.Clocks(1285), Is.Empty);
        Assert.That(f.Clocks(1286), Is.Empty);
    }
}
