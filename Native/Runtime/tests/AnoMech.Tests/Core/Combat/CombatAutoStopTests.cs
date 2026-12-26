using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P1;

namespace AnoMech.Tests;

public sealed class CombatAutoStopTests
{
    [TestCase("resume")]
    [TestCase("disable")]
    [TestCase("phase")]
    [TestCase("death")]
    [TestCase("unknown")]
    public void OnlySurplusOutputCanBeHeldAndAChangedSituationReleasesIt(string mode)
    {
        var run = new TopRun(TopRun.BeetleHealth, TopRoute.StackChasesFire, startAtPantokrator: true);
        var stop = new CombatAutoStop();
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            // Stop after the release check and before the eight-target mechanic at 52.83s.
            CreateScenario = () => run, StopAt = 52.4f, WriteArtifactsOnFailure = false,
            Configure = settings => settings.AiAutoStop = true,
            Probe = p =>
            {
                if (p.Time < 42 || run.Boss is not { } boss) return;
                var world = p.World;
                var bot = p.Member(PartyRole.MeleeDpsB)!;
                stop.Update(world, boss, 30);
                if (p.Crossed(42)) boss.ApplyDamage(boss.Health - 1_200_000, 75, source: bot);
                for (int i = 1; i <= 10; ++i)
                    if (p.Crossed(42 + i)) boss.ApplyDamage(100_000, 75, source: bot);
                if (!p.Crossed(52.1f)) return;
                Assert.That(stop.HeldBoss(world), Is.SameAs(boss));
                switch (mode)
                {
                    case "resume": stop.Update(world, boss, 5); break;
                    case "disable": Plugin.Config.AiAutoStop = false; break;
                    case "phase": world.SetDamageContext("changed", "test"); break;
                    case "death": ((SimPartyNpc)bot).OnKilled(false); stop.Update(world, boss, 30); break;
                    case "unknown": stop.Update(world, boss, null); break;
                }
                Assert.That(stop.Holding(world), Is.False);
                if (mode == "resume")
                {
                    stop.Update(world, boss, 30);
                    Assert.That(stop.Holding(world), Is.False, "One pause per burn.");
                }
                checks++;
            }
        });
        Assert.That(result.Passed && checks == 1, Is.True, result.ToString());
    }
}
