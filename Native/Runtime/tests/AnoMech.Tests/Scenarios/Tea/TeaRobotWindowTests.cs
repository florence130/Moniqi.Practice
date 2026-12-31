using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Tea.P2BruteJustice;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Tests;

public sealed class TeaRobotWindowTests
{
    private sealed class Fragment(Action<BruteJustice, SimWorld> schedule) : IScenario
    {
        public string Name => "TEA robots";
        public IPhase Phase => TeaZone.P2;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => new TeaP2OpeningScenario().AiStrats;
        internal readonly List<ActionResolved> Resolved = [];
        internal BruteJustice Stage { get; private set; } = null!;
        internal int Count(TeaSkill skill) => Resolved.Count(hit => hit.Action.ActionId == (uint)skill);
        public void Run(SimWorld world, int? ai)
        {
            Stage = new BruteJustice(world, numerical: true, route: false);
            Assert.That(Stage.PlaceRobots(), Is.True);
            schedule(Stage, world);
        }
        public void Tick(float delta, float elapsed) => Stage.Tick(delta);
        public void OnActionResolved(ActionResolved action) => Resolved.Add(action);
        public void OnRunEnd(SimWorld world) => Stage.End();
        internal ScenarioRun Execute(float stop, Action<ScenarioProbe>? probe = null) =>
            ScenarioRun.Execute(typeof(Fragment), 0, 178, new()
            {
                CreateScenario = () => this, FrameSeconds = .05f, StopAt = stop,
                WriteArtifactsOnFailure = false, Probe = probe
            });
    }

    private static SimEnemy? Active(SimWorld world, uint id) => world.Children.OfType<SimEnemy>()
        .SingleOrDefault(actor => actor.IsActive && actor.BNpcBaseId == id);

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public void FirstRobotDownLeavesOneUninterruptedEnrage(bool justiceFirst, bool finishInTime)
    {
        var at = justiceFirst ? 136.5f : 143f;
        var enrage = justiceFirst ? TeaSkill.Darkness : TeaSkill.Sentence;
        var first = justiceFirst ? BNpcBaseId.BruteJustice : BNpcBaseId.CruiseChaser;
        var survivor = justiceFirst ? BNpcBaseId.CruiseChaser : BNpcBaseId.BruteJustice;
        var fragment = new Fragment((stage, world) =>
        {
            stage.ScheduleFinale();
            world.Events.Add(at, () => stage.Defeated(Active(world, first)!));
            if (finishInTime) world.Events.Add(at + 6, () => stage.Defeated(Active(world, survivor)!));
        });
        var checkedBar = false;
        var result = fragment.Execute(at + 10, probe =>
        {
            if (!probe.Crossed(at + 5)) return;
            Assert.That(Active(probe.World, survivor)!.CastActionId, Is.EqualTo((uint)enrage));
            Assert.That(Active(probe.World, first)!.Targetable, Is.False);
            checkedBar = true;
        });
        Assert.That(checkedBar, Is.True, result.ToString());
        Assert.That(fragment.Stage.Complete, Is.EqualTo(finishInTime));
        Assert.That(fragment.Count(enrage), Is.EqualTo(finishInTime ? 0 : 1));
        Assert.That(result.Deaths.Count(d => d.ActionId == (uint)enrage), Is.EqualTo(finishInTime ? 0 : 8));
    }

    [Test]
    public void FinalPullUsesBothActualTankPositions()
    {
        var fragment = new Fragment((stage, world) =>
        {
            stage.ScheduleFinale();
            world.Events.Add(131, () =>
            {
                world.Party.Get(0)!.SetPosition(new Vector3(15, 0, -4));
                world.Party.Get(1)!.SetPosition(new Vector3(-15, 0, 4));
            });
        });
        var checkedTanks = false;
        var result = fragment.Execute(137, probe =>
        {
            if (!probe.Crossed(136)) return;
            Assert.That(Active(probe.World, BNpcBaseId.BruteJustice)!.Position.X, Is.GreaterThan(7));
            Assert.That(Active(probe.World, BNpcBaseId.CruiseChaser)!.Position.X, Is.LessThan(-7));
            checkedTanks = true;
        });
        Assert.That(checkedTanks && result.Passed, Is.True, result.ToString());
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ShieldOwnsExactlyOneFollowupCast(bool broken)
    {
        var fragment = new Fragment((stage, world) =>
        {
            foreach (var member in world.Party.AllMembers()) member.SetPosition(new Vector3(-11, 0, -10));
            world.Party.Get(0)!.SetPosition(new Vector3(9, 0, -4));
            stage.ScheduleShield();
        });
        var checkedBar = false;
        var result = fragment.Execute(104, probe =>
        {
            if (probe.Crossed(91))
            {
                var shield = Active(probe.World, BNpcBaseId.PlasmaShield)!;
                Assert.That(shield, Is.Not.Null);
                var plane = Active(probe.World, BNpcBaseId.CruiseChaser)!;
                var forward = Vector3.Normalize(shield.Position - plane.Position);
                var member = probe.World.Party.Get(7)!;
                var original = member.Position;
                foreach (var direction in new[] { forward, -forward, new Vector3(forward.Z, 0, -forward.X) })
                {
                    member.SetPosition(shield.Position + direction * 3);
                    var targets = fragment.Stage.AttackTargets(member, area: true);
                    Assert.That(targets.Contains(shield), Is.EqualTo(direction == forward));
                    Assert.That(targets.Contains(plane), Is.False);
                }
                member.SetPosition(original);
                if (broken) fragment.Stage.Defeated(shield);
            }
            if (!probe.Crossed(99)) return;
            var chaser = Active(probe.World, BNpcBaseId.CruiseChaser)!;
            Assert.That(chaser.CastActionId, Is.EqualTo((uint)TeaSkill.Whirlwind));
            Assert.That(chaser.HasStatus(290), Is.EqualTo(!broken));
            Assert.That(chaser.HasStatus(775), Is.False);
            checkedBar = true;
        });
        Assert.That(checkedBar, Is.True, result.ToString());
        Assert.That(fragment.Count(TeaSkill.Whirlwind), Is.EqualTo(1));
        Assert.That(fragment.Count(TeaSkill.Darkness), Is.Zero);
        Assert.That(result.Passed, Is.EqualTo(broken), result.ToString());
        if (!broken) Assert.That(result.Deaths.Count(d => d.ActionId == (uint)TeaSkill.Whirlwind), Is.EqualTo(8));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void WindChecksTheActualPositionOfChaserAfterThePull(bool pullSouth)
    {
        var fragment = new Fragment((stage, world) =>
        {
            foreach (var member in world.Party.AllMembers()) member.SetPosition(new Vector3(-10, 0, -7));
            var tank = world.Party.Get(1)!;
            world.Party.Get(0)!.SetPosition(new Vector3(9, 0, -4));
            stage.ScheduleShield();
            world.Events.Add(91, () =>
            {
                stage.Defeated(Active(world, BNpcBaseId.PlasmaShield)!);
                stage.PlaceTornado(new(-10, 0));
                stage.FreezeTornado(new(-10, 8));
                foreach (var member in world.Party.AllMembers()) member.SetPosition(new Vector3(-10, 0, -7));
                tank.SetPosition(new Vector3(pullSouth ? -10 : 9, 0, 9));
            });
            world.Events.Add(123, () => tank.SetPosition(new Vector3(-10, 0, -7)));
        });
        var result = fragment.Execute(130);
        Assert.That(fragment.Count(TeaSkill.Wind), Is.EqualTo(1), result.ToString());
        Assert.That(result.Passed, Is.EqualTo(pullSouth), result.ToString());
        Assert.That(result.Deaths.Count(d => d.ActionId == (uint)TeaSkill.Wind), Is.EqualTo(pullSouth ? 0 : 8));
    }

    [TestCase(EObjId.EarthMissileFire, 5)]
    [TestCase(EObjId.EarthMissileIceSmall, 6)]
    [TestCase(EObjId.EarthMissileIceLarge, 10)]
    public void AnExpiredMissileZoneCannotKillALateArrival(uint id, float radius)
    {
        var fragment = new Fragment((stage, world) =>
        {
            foreach (var member in world.Party.AllMembers()) member.SetPosition(new Vector3(13, 0, 1));
            stage.PlaceMissileZone(id, Vector2.Zero, radius, 1.5f);
            world.Events.Add(.5f, () => world.Party.Get(3)!.SetPosition(new Vector3(radius - .2f, 0, 0)));
            world.Events.Add(2, () => world.Party.Get(4)!.SetPosition(Vector3.Zero));
        });
        var result = fragment.Execute(3);
        Assert.That(result.Elapsed, Is.GreaterThanOrEqualTo(2.95f));
        Assert.That(result.Deaths, Has.Count.EqualTo(1));
        Assert.That((int)result.Deaths[0].Role, Is.EqualTo(3));
        Assert.That(result.Deaths[0].Cause, Does.Contain(id == EObjId.EarthMissileFire ? "火圈" : "冰圈"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MissingJudgmentOrWrongDecreeFailsGavel(bool loseJudgment)
    {
        var result = ScenarioRun.Execute(typeof(TeaP2OpeningScenario), 0, 178, new()
        {
            FrameSeconds = .05f, StopAt = 132, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(129.5f)) return;
                var member = probe.World.Party.Get(7)!;
                ushort[] colors = loseJudgment ? [2224, 2225, 2140, 2139] : [2222, 2223, 2138, 2137];
                var held = Array.FindIndex(colors, id => member.HasStatus(id));
                Assert.That(held, Is.GreaterThanOrEqualTo(0));
                member.RemoveStatus(colors[held]);
                if (!loseJudgment) member.AddStatus(colors[(held + 1) % 4], 36);
            }
        });
        Assert.That(result.Deaths.Count(d => d.ActionId == (uint)TeaSkill.Gavel), Is.EqualTo(8), result.ToString());
    }

    [Test]
    public void CrossingTwoDifferentDecreesKillsBothCarriers()
    {
        var result = ScenarioRun.Execute(typeof(TeaP2OpeningScenario), 0, 178, new()
        {
            FrameSeconds = .05f, StopAt = 18, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(16)) return;
                var carriers = probe.World.Party.AllMembers().Where(m =>
                    m.HasStatus(2222) || m.HasStatus(2223) || m.HasStatus(2137) || m.HasStatus(2138)).ToArray();
                Assert.That(carriers, Has.Length.EqualTo(4));
                carriers[0].SetPosition(carriers[1].Position);
            }
        });
        Assert.That(result.Deaths.Count(d => d.ActionId == (uint)TeaSkill.FinalSentence), Is.EqualTo(2), result.ToString());
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OnlyAFrozenColumnSurvivesUntilTheNextStack(bool freeze)
    {
        var fragment = new Fragment((stage, world) =>
        {
            stage.PlaceTornado(new(-13, 0));
            world.Events.Add(.4f, () => stage.FreezeTornado(freeze ? new(-11, 8) : new(10, 0)));
            world.Events.Add(.9f, () => stage.PlaceTornado(new(13, 0)));
        });
        var result = fragment.Execute(1.9f, probe =>
        {
            if (!probe.Crossed(1.1f)) return;
            Assert.That(Active(probe.World, BNpcBaseId.GelidGaol) != null, Is.EqualTo(freeze));
            Assert.That(Active(probe.World, BNpcBaseId.LiquidRage)!.Position.X, Is.EqualTo(13));
        });
        Assert.That(fragment.Count(TeaSkill.Contamination), Is.EqualTo(freeze ? 0 : 1));
        Assert.That(result.Passed, Is.EqualTo(freeze), result.ToString());
    }

    [Test]
    public void DrainagePushesOnlyThePlayerInsideOncePerContact()
    {
        var fragment = new Fragment((stage, world) =>
        {
            foreach (var member in world.Party.AllMembers()) member.SetPosition(new Vector3(-7, 0, 0));
            stage.PlaceTornado(Vector2.Zero);
            world.Events.Add(2.1f, () => world.Party.Get(0)!.SetPosition(new Vector3(5, 0, 0)));
        });
        var checkedPush = false;
        var result = fragment.Execute(4, probe =>
        {
            if (!probe.Crossed(3.6f)) return;
            Assert.That(probe.World.Party.Get(0)!.Position.X, Is.EqualTo(15).Within(.2f));
            Assert.That(probe.World.Party.Get(1)!.Position.X, Is.EqualTo(-7).Within(.2f));
            checkedPush = true;
        });
        Assert.That(result.Passed && checkedPush, Is.True, result.ToString());
        Assert.That(fragment.Count(TeaSkill.WaterDrain), Is.EqualTo(1));
        Assert.That(fragment.Resolved.Single(hit => hit.Action.ActionId == (uint)TeaSkill.WaterDrain).Hits, Has.Count.EqualTo(1));
    }

    [TestCase(1f / 60)]
    [TestCase(1f / 30)]
    [TestCase(.05f)]
    [TestCase(.1f)]
    public void LastCompressionLeavesAColumnUntilGavel(float frame)
    {
        for (var seed = 0; seed < 16; ++seed)
        {
            int samples = 0;
            var result = ScenarioRun.Execute(typeof(TeaP2OpeningScenario), 0, seed, new()
            {
                FrameSeconds = frame, StopAt = 132,
                Probe = probe =>
                {
                    if (probe.Time is >= 54.4f and < 80 or >= 83.8f and < 91 or >= 113.3f and < 131 &&
                        Active(probe.World, BNpcBaseId.LiquidRage) is { } column)
                    {
                        foreach (var member in probe.World.Party.AllMembers())
                            if (Vector3.DistanceSquared(column.Position, member.Position) <= 36)
                                Assert.Fail($"seed {seed} at {probe.Time:F2}, position {member.Position} entered drainage at {column.Position}");
                    }
                    if (probe.Crossed(92) || probe.Crossed(113) || probe.Crossed(131.6f))
                    {
                        Assert.That(Active(probe.World, BNpcBaseId.LiquidRage) != null, Is.EqualTo(samples == 1));
                        Assert.That(Active(probe.World, BNpcBaseId.GelidGaol) != null, Is.EqualTo(samples < 2));
                        ++samples;
                    }
                }
            });
            Assert.That(result.Passed && samples == 3, Is.True, $"seed {seed}, {result.Elapsed} {result.Failure} {result.ArtifactDirectory} " +
                string.Join(", ", result.Deaths.Select(d => $"{d.Time:F2} {d.Role} {d.ActionId} {d.Cause}")));
        }
    }
}
