using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P3;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopIntermissionTests
{
    [TestCase("HelloWorld", "176")]
    [TestCase("Monitors", "176")]
    [TestCase("P4", "89")]
    public void DirectStartKeepsItsCombatWeatherWhenRestoringTheFloor(string opening, string weather)
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: Enum.Parse<TopCheckpoint>(opening));
        var checkedWeather = false;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = 1, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(.5f)) return;
                var timeline = ((FakeBattleCharas)Natives.BattleCharas).Timeline;
                Assert.That(timeline.Rows.Last(r => r["kind"] == "weather")["id"], Is.EqualTo(weather));
                checkedWeather = true;
            }
        });
        Assert.That(result.Passed && checkedWeather, Is.True, result.ToString());
    }

    [Test]
    public void IntermissionRevealsFinalOnceAndKeepsTheSameTrackIntoHelloWorld()
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.Intermission);
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, Configure = config => config.SuppressBgm = false,
            StopAt = 34, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(11))
                {
                    Assert.That(run.Boss!.SpawnConfig.Visibility, Is.EqualTo(SpawnVisibility.HiddenUntilShown));
                    Assert.That(run.Boss.Targetable, Is.False);
                    Assert.That(((FakeBgm)Natives.Bgm).PhaseTracks, Is.Empty);
                    ++checks;
                }
                if (probe.Crossed(14))
                {
                    Assert.That(((FakeBgm)Natives.Bgm).PhaseTracks, Is.EqualTo(new[] { BgmId.TopP3 }));
                    var releases = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
                    var move = releases.Single(r => r.Effect.ActionId == ActionId.SuperfluidReturn);
                    Assert.That(move.Effect.Targets!.Single().Id.ObjectId, Is.EqualTo(move.Source));
                    Assert.That(releases.Any(r => r.Effect.ActionId == ActionId.FinalAppearance), Is.False);
                    ++checks;
                }
                if (probe.Crossed(33.7f))
                {
                    var fake = (FakeBattleCharas)Natives.BattleCharas;
                    var releases = fake.ActionEffects;
                    Assert.That(fake.Timeline.Rows.Where(r => r["kind"] == "weather").Select(r => r["id"]).TakeLast(2),
                        Is.EqualTo(new[] { "79", "176" }));
                    var show = releases.Single(r => r.Effect.ActionId == ActionId.FinalAppearance);
                    Assert.That(show.Effect.Targets!.Single().Id.ObjectId, Is.EqualTo(run.Boss!.EntityId));
                    Assert.That(run.Boss.Targetable, Is.True);
                    Assert.That(run.HelloWorld, Is.Not.Null);
                    Assert.That(((FakeBgm)Natives.Bgm).PhaseTracks, Is.EqualTo(new[] { BgmId.TopP3 }));
                    ++checks;
                }
            }
        });
        Assert.That(result.Passed && checks == 3, Is.True, result.ToString());
    }

    [Test]
    public void PairsAndSpreadsClearTwoRingSequencesAndBothTriples()
    {
        var errors = new List<string>();
        var assigned = new HashSet<(PartyRole, SniperTarget)>();
        for (var seed = 0; seed < 32; seed++)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.Intermission);
            var encounter = (ICombatEncounter90)run;
            var checks = 0;
            var queries = new List<AoeQuery>();
            AoeQuery.Evaluated += queries.Add;
            ScenarioRun result;
            try
            {
                result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
                {
                    CreateScenario = () => run, StopAt = 34, PlayerRole = (PartyRole)(seed % 8),
                    WriteArtifactsOnFailure = false,
                    Probe = probe =>
                    {
                        var player = probe.Game.Player!;
                        if (probe.Crossed(10))
                        {
                            var state = run.Intermission!.State;
                            var signs = TopIntermissionAi.Signs(state);
                            Assert.That(signs.Values, Is.EquivalentTo(new[] { Sign.Attack1, Sign.Attack2, Sign.Attack3,
                                Sign.Attack4, Sign.Bind1, Sign.Bind2, Sign.Ignore1, Sign.Ignore2 }));
                            foreach (var (seat, member) in probe.World.Party.FilledSlots())
                            {
                                assigned.Add((seat, state.Assignment(seat)));
                                Assert.That(member.HasStatus(StatusId.SniperCannon), Is.EqualTo(state.Assignment(seat) == SniperTarget.Spread));
                                Assert.That(member.HasStatus(StatusId.HighPoweredSniperCannon), Is.EqualTo(state.Assignment(seat) == SniperTarget.Stack));
                            }
                            Assert.That(encounter.TargetsFor(player), Is.Empty);
                            Assert.That(encounter.TargetReturnsIn, Is.EqualTo(TopIntermission.ReturnAt - 10).Within(.1));
                            Assert.That(run.Boss!.MaxHealth, Is.EqualTo(TopRun.FinalHealth));
                            ++checks;
                        }
                        if (probe.Crossed(23))
                        {
                            Assert.That(probe.World.Children.OfType<SimEventObject>().Count(o =>
                                o.IsAlive && o.EObjRowId == EObjId.IntermissionPool), Is.EqualTo(1));
                            Assert.That(probe.World.Children.OfType<SimEnemy>().Where(e => e.IsActive &&
                                e.BNpcBaseId is BNpcBaseId.LeftArmUnit or BNpcBaseId.RightArmUnit)
                                .Select(e => e.Position).Distinct().Count(), Is.EqualTo(6));
                            ++checks;
                        }
                        if (probe.Crossed(29.7f))
                        {
                            Assert.That(probe.World.Party.ActiveMembers().Count(m => m.HasStatus(StatusId.MagicVulnerabilityUp)), Is.EqualTo(8));
                            ++checks;
                        }
                        if (probe.Crossed(TopIntermission.PoolEndsAt - .05f))
                        {
                            Assert.That(probe.World.Party.ActiveMembers().Select(m => m.Placement().Position2.Length()),
                                Is.All.GreaterThan(6f));
                            ++checks;
                        }
                        if (probe.Crossed(TopIntermission.ReturnAt))
                        {
                            Assert.That(probe.World.Party.ActiveMembers().Select(m => m.Placement().Position2.Length()),
                                Is.All.LessThan(.3f));
                            ++checks;
                        }
                        if (probe.Crossed(33.5f))
                        {
                            Assert.That(run.Intermission, Is.Null);
                            Assert.That(encounter.TargetReturnsIn, Is.Null);
                            Assert.That(run.Phase, Is.SameAs(TopZone.P3));
                            Assert.That(encounter.TargetsFor(player), Is.EqualTo(new[] { run.Boss }));
                            Assert.That(probe.World.Children.Any(c => c.IsActive && (c is SimEventObject ||
                                c is SimEnemy { BNpcBaseId: BNpcBaseId.LeftArmUnit or BNpcBaseId.RightArmUnit or BNpcBaseId.OmegaHelper })), Is.False);
                            ++checks;
                        }
                    }
                });
            }
            finally { AoeQuery.Evaluated -= queries.Add; }
            if (!result.Passed || checks != 6 || result.Warnings.Any(w => w.Contains("threw")))
                errors.Add(result.ToString());
            else
            {
                foreach (var action in TopActions.WaveRepeater)
                    Assert.That(queries.Count(q => q.ActionId == action.ActionId), Is.EqualTo(2));
                Assert.That(queries.Count(q => q.ActionId == ActionId.ColossalBlow), Is.EqualTo(6));
                Assert.That(queries.Count(q => q.ActionId == ActionId.SniperCannon), Is.EqualTo(4));
                Assert.That(queries.Count(q => q.ActionId == ActionId.HighPoweredSniperCannon), Is.EqualTo(2));
            }
        }
        Assert.That(errors, Is.Empty, () => string.Join("\n", errors.Take(2)));
        Assert.That(assigned, Has.Count.EqualTo(24));
    }

    [TestCase(14, 0, 0, ActionId.WaveRepeaterFirst)]
    [TestCase(16, 0, 0, 0u)]
    [TestCase(16, 0, 9, ActionId.WaveRepeaterSecond)]
    [TestCase(26, 0, 14, ActionId.ColossalBlow)]
    public void APlayerCanMissTheSafeBand(float at, float x, float z, uint action)
    {
        var result = ScenarioRun.Execute(typeof(TopIntermissionOpening), 0, 635, new()
        {
            Takeovers = [new(at, new(x, z))], WriteArtifactsOnFailure = false, StopAt = at + 2
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(result.Deaths.Any(d => d.ActionId == action), Is.True, result.ToString());
    }

    [Test]
    public void ASignDoesNotSupplyAMissingStackPartner()
    {
        var signs = TopIntermissionAi.Signs(new(new Rng(71)));
        var partner = signs.Single(p => p.Value == Sign.Ignore1).Key;
        var holder = signs.Single(p => p.Value == Sign.Bind1).Key;
        var result = ScenarioRun.Execute(typeof(TopIntermissionOpening), 0, 71, new()
        {
            PlayerRole = partner, Takeovers = [new(28.3f, new Vector2(0, -15))],
            StopAt = 30, WriteArtifactsOnFailure = false
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(result.Deaths.Any(d => d.Role == holder && d.ActionId == ActionId.HighPoweredSniperCannon), Is.True, result.ToString());
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EarlyTwinFloorsHandOffExactlyOnceAndCancelOldCallbacks(bool simultaneous)
    {
        var run = new TopRun(TopRun.BeetleHealth, startAtTwins: true);
        var steps = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 91, new()
        {
            CreateScenario = () => run, StopAt = 124, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(4))
                {
                    var twins = run.Twins!;
                    twins.FirstF!.ApplyDamage(uint.MaxValue, 75, source: probe.Game.Player);
                    if (simultaneous) twins.FirstM!.ApplyDamage(uint.MaxValue, 75, source: probe.Game.Player);
                    ++steps;
                }
                if (!simultaneous && probe.Crossed(89.5f))
                {
                    var female = run.Twins!.FirstM!;
                    Assert.That(female.HasStatus(StatusId.Invincibility), Is.False);
                    female.ApplyDamage(uint.MaxValue, 75, source: probe.Game.Player);
                }
                if (probe.Crossed(91))
                {
                    Assert.That(run.Twins, Is.Null);
                    Assert.That(run.Intermission, Is.Not.Null);
                    Assert.That(run.Phase, Is.SameAs(TopZone.P3));
                    Assert.That(probe.World.Children.OfType<SimTether>().Any(t => t.IsActive), Is.False);
                    ++steps;
                }
                if (probe.Crossed(123.5f))
                {
                    Assert.That(run.Boss!.Targetable, Is.True);
                    Assert.That(probe.World.Children.OfType<SimEnemy>().Count(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.OmegaFinal), Is.EqualTo(1));
                    Assert.That(probe.World.Children.OfType<SimEnemy>().Any(e => e.IsActive &&
                        e.BNpcBaseId is BNpcBaseId.OmegaM or BNpcBaseId.OmegaF or BNpcBaseId.OpticalUnit), Is.False);
                    ++steps;
                }
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(steps, Is.EqualTo(3), result.ToString());
    }
}
