using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Uwu;

namespace AnoMech.Tests;

public class UwuPracticeTests
{
    [TestCase(35u, PartyRole.CasterDps)]
    [TestCase(35u, PartyRole.MeleeDpsA)]
    [TestCase(34u, PartyRole.MeleeDpsB)]
    [TestCase(38u, PartyRole.PhysRangedDps)]
    public void SinglePlayerRetainsEightUniqueJobsAndSevenSyncedBots(uint job, PartyRole requested)
    {
        var roster = new UwuPracticeParty(requested).Roster(job);
        Assert.That(roster[(int)requested], Is.TypeOf<PlayerSlot>());
        var bots = roster.OfType<BotSlot>().Select(b => b.Preset).ToArray();
        Assert.That(bots.Length, Is.EqualTo(7));
        Assert.That(bots.Select(b => (uint)b.ClassJob).Append(job).Distinct().Count(), Is.EqualTo(8));
        Assert.That(bots.Select(b => b.EncounterMaximumHealth), Is.All.InRange(16000u, 27000u));
    }

    [TestCase(70)]
    [TestCase(777)]
    [TestCase(1074)]
    public void OpeningAiSurvivesTheWhirlwinds(int seed)
    {
        var result = ScenarioRun.Execute(typeof(UwuGarudaOpening), 0, seed);
        Assert.That(result.Passed, Is.True, result.ToString());
    }

    [Test]
    public void LeavingTheMarkedHealerInFrontFailsTheSong()
    {
        var run = ScenarioRun.Execute(typeof(UwuGarudaOpening), 0, 777, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.OffTank,
            Takeovers = [new Takeover(9f, new(-7, 0))],
            WriteArtifactsOnFailure = false
        });
        Assert.That(run.Deaths.Any(d => d.ActionId == 11074 && d.Role is PartyRole.RegenHealer or PartyRole.ShieldHealer), Is.True, run.ToString());
    }

    [Test]
    public void WhirlwindRemainsAtTheFirstPlayersSnapshot()
    {
        var run = ScenarioRun.Execute(typeof(UwuGarudaOpening), 0, 777, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.OffTank,
            Takeovers = [new Takeover(11.45f, new(9, 0))],
            WriteArtifactsOnFailure = false
        });
        Assert.That(run.Deaths.Any(d => d.ActionId == 11073 && d.Role == PartyRole.OffTank), Is.True, run.ToString());
    }

    [TestCase(70)]
    [TestCase(777)]
    [TestCase(1074)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public void ThermalLowCleansesEarnFourCharges(int seed)
    {
        var observed = new List<ushort>();
        bool woken = false;
        var run = ScenarioRun.Execute(typeof(UwuGarudaThermal), 0, seed, new ScenarioRunOptions
        {
            Probe = p =>
            {
                var boss = p.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.SpawnConfig.BNpcBaseId == 8722);
                if (boss?.FindStatus(1528)?.Stacks is { } count && !observed.Contains(count)) observed.Add(count);
                if (p.Crossed(30f))
                {
                    Assert.That(boss?.FindStatus(1528)?.Stacks, Is.EqualTo(3));
                    Assert.That(boss?.HasStatus(1529), Is.False);
                }
                if (boss?.HasStatus(1529) == true)
                {
                    Assert.That(p.Time, Is.GreaterThan(38f));
                    woken = true;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(observed, Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(woken, Is.True);
    }

    [Test]
    public void MissingSecondMeleeCleanseLeavesGarudaAsleep()
    {
        var run = ScenarioRun.Execute(typeof(UwuGarudaThermal), 0, 777, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.MeleeDpsB, Takeovers = [new Takeover(25f, new(7.5f, 1)), new Takeover(30f, new(0, 3))],
            WriteArtifactsOnFailure = false
        });
        Assert.That(run.MechanicFailures.Any(f => f.Reason.Contains("未觉醒")), Is.True, run.ToString());
    }

    [Test]
    public void TwoSimultaneousDoubleCleansesHitTheSameParty()
    {
        var run = ScenarioRun.Execute(typeof(UwuGarudaThermal), 0, 777, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.MeleeDpsB, Takeovers = [new Takeover(22.2f, new(4.5f, 0))],
            WriteArtifactsOnFailure = false
        });
        Assert.That(run.Deaths.Any(d => d.ActionId == 11189), Is.True, run.ToString());
    }

    [Test]
    public void StayingInThePartyBaitTakesFeatherRain()
    {
        var run = ScenarioRun.Execute(typeof(UwuGarudaOpening), 0, 777, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.RegenHealer, Takeovers = [new Takeover(35f, new(-4, 5))],
            WriteArtifactsOnFailure = false
        });
        Assert.That(run.Deaths.Any(d => d.ActionId == 11085 && d.Role == PartyRole.RegenHealer), Is.True, run.ToString());
    }

    [TestCase(40f, 7245, 8010)]
    [TestCase(42.6f, 9057, 10011)]
    public void ShriekUsesTankMitigationAtCastEnd(float rampartAt, int minimum, int maximum)
    {
        uint before = 0, after = 0;
        var run = ScenarioRun.Execute(typeof(UwuGarudaOpening), 0, 777, new ScenarioRunOptions
        {
            Probe = p =>
            {
                var tank = p.Member(PartyRole.MainTank)!;
                if (p.Crossed(39.5f)) before = tank.Health;
                if (p.Crossed(rampartAt)) tank.AddStatus(1191, 10);
                if (p.Time >= 43.3f) after = tank.Health;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(after, Is.Positive);
        Assert.That(before - after, Is.InRange((uint)minimum, (uint)maximum));
    }

    [Test]
    public void ControlOpensAllPracticesAndRestartsLastSelection()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        var duty = new UwuControlDuty(game);
        var phases = duty.Describe().phases;
        Assert.That(phases, Has.Length.EqualTo(4));
        Assert.That(Natives.Data.DutyLevel(UwuZone.Instance.TerritoryId), Is.EqualTo(70));
        AnoMech.Control.ControlOutcome? result = null;
        duty.Enter(r => result = r); fake.Frame(.04f, game.Tick);
        Assert.That(result?.Succeeded, Is.True);
        foreach (var phase in phases)
        {
            duty.Start(phase.id, 777, r => result = r); fake.Frame(.04f, game.Tick);
            Assert.That(result?.Succeeded, Is.True, result?.Message);
            Assert.That(duty.CurrentPhaseId, Is.EqualTo(phase.id));
            var bots = game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
            Assert.That(bots, Has.Length.EqualTo(7));
            Assert.That(bots.Select(b => fake.BattleCharas.ActorAt(b.Proxy!.Slot)!.Level), Is.All.EqualTo(70));
            Assert.That(bots.Select(b => b.Proxy!.MaxHealth), Is.All.InRange(16000u, 27000u));
            foreach (uint allowed in new uint[] { 7431, 7435, 7524, 7862 })
                Assert.That(game.World.Party.AllowsActionLevel(allowed), Is.True, $"level 70 action {allowed}");
            foreach (uint blocked in new uint[] { 16533, 25856, 25859, 25865, 37036, uint.MaxValue })
                Assert.That(game.World.Party.AllowsActionLevel(blocked), Is.False, $"unavailable action {blocked}");
        }
        duty.Jump("invalid", 12, r => result = r);
        Assert.That(result?.Succeeded, Is.False);
        var previous = game.ActiveScenario;
        duty.Restart(8, r => result = r); fake.Frame(.04f, game.Tick);
        Assert.That(result?.Succeeded, Is.True);
        Assert.That(game.ActiveScenario, Is.Not.SameAs(previous));
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(phases[^1].id));
        game.Leave(); fake.Frame(.04f, game.Tick);
        Assert.That(duty.OwnsCurrentSession, Is.False);
        Assert.That(game.World.Party.ActionLevelCap, Is.Null);
    }
}
