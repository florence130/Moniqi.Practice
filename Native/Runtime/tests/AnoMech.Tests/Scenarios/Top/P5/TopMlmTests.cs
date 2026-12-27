using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P5Sigma;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopMlmTests
{
    private static readonly Sign[] Clockwise =
    [
        Sign.Bind1, Sign.Bind2, Sign.Bind3, Sign.Circle,
        Sign.Attack4, Sign.Attack3, Sign.Attack2, Sign.Attack1
    ];

    private static SimCharacter Marked(SimParty party, Sign sign) =>
        party.AllMembers().Single(member => party.HasMark(sign, member));

    private static void CheckBaits(SimWorld world, Sign first, Sign second, int seed)
    {
        var arms = world.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId == TetherId.AutoTarget);
        Assert.That(arms.Select(t => t.B), Is.EquivalentTo(new[] { Marked(world.Party, first), Marked(world.Party, second) }),
            $"arm targets, seed {seed}");
    }

    private static void CheckTransfers(SimParty party, Sign firstDistant, int seed)
    {
        var near = Marked(party, Sign.Bind2);
        var far = Marked(party, Sign.Bind1);
        var nearJump = Marked(party, Sign.Attack3);
        var farJump = Marked(party, firstDistant);
        var secondDistant = firstDistant == Sign.Attack1 ? Sign.Attack2 : Sign.Attack1;
        Assert.That(party.Find.Closest(near.Position, near), Is.SameAs(nearJump), $"first near, seed {seed}");
        Assert.That(party.Find.Closest(nearJump.Position, nearJump), Is.SameAs(Marked(party, Sign.Attack4)),
            $"second near, seed {seed}");
        Assert.That(party.Find.Farest(far.Position, far), Is.SameAs(farJump), $"first far, seed {seed}");
        Assert.That(party.Find.Farest(farJump.Position, farJump), Is.SameAs(Marked(party, secondDistant)),
            $"second far, seed {seed}");
    }

    [Test]
    public void DeltaProtectsOnlyTheDelegatedMonitorFacingThroughItsSnapshot()
    {
        var layouts = new HashSet<(float, int, int)>();
        for (var seed = 0; seed < 48; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Delta);
            run.PrepareP5Strategy(TopP5Strategy.Mlm);
            var checks = 0;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                StopAt = 41.2f, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (run.P5?.Active is not TopP5DeltaScenario { LastState: { } state }) return;
                    var party = probe.World.Party;
                    var monitor = party.Get(state.PlayerMonitorRole)!;
                    var encounter = (ICombatEncounter90)run;
                    if (probe.Crossed(18.8f))
                    {
                        var mul = state.EyeSpawn.Mul;
                        var far = party.Get(state.FarWorldRole)!;
                        var near = party.Get(state.NearWorldRole)!;
                        Assert.That(far.Position.X * mul, Is.EqualTo(-9.5f).Within(.7f), $"far line, seed {seed}");
                        Assert.That(near.Position.X * mul, Is.EqualTo(-11.5f).Within(.7f), $"near line, seed {seed}");
                        Assert.That(MathF.Abs(far.Position.Z), Is.EqualTo(10f).Within(.7f), $"far span, seed {seed}");
                        Assert.That(MathF.Abs(near.Position.Z), Is.EqualTo(3.5f).Within(.7f), $"near span, seed {seed}");
                        Assert.That(far.Position.Z * mul, Is.GreaterThan(0), $"far away from eye, seed {seed}");
                        Assert.That(near.Position.Z * mul, Is.GreaterThan(0), $"near away from eye, seed {seed}");
                        Assert.That(party.Get(state.TetherOrder[state.FarWorldTetherIndex ^ 1])!.Position.Z * mul,
                            Is.LessThan(0), $"far partner eye side, seed {seed}");
                        foreach (var (slot, x) in new[] { (4, 12f), (5, 12f), (6, 9f), (7, 9f) })
                        {
                            var member = party.Get(state.TetherOrder[slot])!;
                            Assert.That(member.Position.X * mul, Is.EqualTo(x).Within(.7f), $"slot{slot} line, seed {seed}");
                            Assert.That(MathF.Abs(member.Position.Z), Is.EqualTo(10f).Within(.7f), $"slot{slot} span, seed {seed}");
                        }
                        Assert.That(party.Get(state.TetherOrder[6])!.Position.Z * mul, Is.GreaterThan(0), $"slot6 away, seed {seed}");
                        Assert.That(party.Get(state.TetherOrder[7])!.Position.Z * mul, Is.LessThan(0), $"slot7 eye, seed {seed}");
                        ++checks;
                    }
                    if (probe.Crossed(39.0f))
                    {
                        var mul = state.EyeSpawn.Mul;
                        var four = party.Get(state.TetherOrder[4])!;
                        var five = party.Get(state.TetherOrder[5])!;
                        var six = party.Get(state.TetherOrder[6])!;
                        var seven = party.Get(state.TetherOrder[7])!;
                        Assert.That(four.Position.X * mul, Is.EqualTo(10f).Within(.6f), $"slot4 x, seed {seed}");
                        Assert.That(five.Position.X * mul, Is.EqualTo(10f).Within(.6f), $"slot5 x, seed {seed}");
                        Assert.That(MathF.Abs(six.Position.X), Is.LessThan(.6f), $"slot6 x, seed {seed}");
                        Assert.That(MathF.Abs(seven.Position.X), Is.LessThan(.6f), $"slot7 x, seed {seed}");
                        Assert.That(MathF.Abs(MathF.Abs(four.Position.Z) - 12f), Is.LessThan(.6f), $"slot4 z, seed {seed}");
                        Assert.That(MathF.Abs(MathF.Abs(five.Position.Z) - 12f), Is.LessThan(.6f), $"slot5 z, seed {seed}");
                        Assert.That(MathF.Abs(MathF.Abs(six.Position.Z) - 12f), Is.LessThan(.6f), $"slot6 z, seed {seed}");
                        Assert.That(MathF.Abs(MathF.Abs(seven.Position.Z) - 12f), Is.LessThan(.6f), $"slot7 z, seed {seed}");
                        Assert.That(six.Position.Z * mul, Is.GreaterThan(0), $"slot6 away, seed {seed}");
                        Assert.That(seven.Position.Z * mul, Is.LessThan(0), $"slot7 eye, seed {seed}");
                        ++checks;
                    }
                    if (probe.Crossed(39.75f))
                    {
                        Assert.That(monitor.HasStatus(state.PlayerMonitorSide.MonitorDebuffId), Is.True);
                        Assert.That(encounter.HoldsFacing(monitor, 0), Is.False);
                        Assert.That(encounter.HoldsFacing(monitor, .4f), Is.EqualTo(party.IsBotDriven(monitor)));
                        ++checks;
                    }
                    if (probe.Crossed(40.33f))
                    {
                        layouts.Add((state.EyeSpawn.Mul, state.OmegaMonitorSide.Mul, state.PlayerMonitorSide.Mul));
                        Assert.That(party.AllMembers().Where(m => encounter.HoldsFacing(m, 0)),
                            Is.EquivalentTo(party.IsBotDriven(monitor) ? new[] { monitor } : Array.Empty<SimCharacter>()));
                        var dx = -state.EyeSpawn.Mul * state.OmegaMonitorSide.Mul * state.PlayerMonitorSide.Mul;
                        Assert.That(MathF.Sin(monitor.Rotation) * dx, Is.GreaterThan(.99f), $"seed {seed}");
                        ++checks;
                    }
                    if (probe.Crossed(40.62f))
                    {
                        Assert.That(monitor.HasStatus(state.PlayerMonitorSide.MonitorDebuffId), Is.False);
                        Assert.That(encounter.HoldsFacing(monitor, 0), Is.False);
                        ++checks;
                    }
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed}: {result}");
            Assert.That(checks, Is.EqualTo(5));
        }
        Assert.That(layouts, Has.Count.EqualTo(8));
    }

    [Test]
    public void DeltaLeavesTheManualMonitorFacingAlone()
    {
        var checkedHolder = false;
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Delta);
            run.PrepareP5Strategy(TopP5Strategy.Mlm);
            var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
            {
                CreateScenario = () => run, PlayerRole = role, StopAt = 40.43f,
                Takeovers = [new(39.8f, null, Facing: .7f)], WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (!probe.Crossed(40.38f) || run.P5?.Active is not TopP5DeltaScenario { LastState: { } state } ||
                        state.PlayerMonitorRole != role) return;
                    var player = probe.Member(role)!;
                    Assert.That(probe.World.Party.IsBotDriven(player), Is.False);
                    Assert.That(player.HasStatus(state.PlayerMonitorSide.MonitorDebuffId), Is.True);
                    Assert.That(((ICombatEncounter90)run).HoldsFacing(player, 0), Is.False);
                    Assert.That(player.Rotation, Is.EqualTo(.7f).Within(.01f));
                    checkedHolder = true;
                }
            });
            Assert.That(result.Passed, Is.True, () => result.ToString());
            if (checkedHolder) break;
        }
        Assert.That(checkedHolder, Is.True);
    }

    [Test]
    public void SigmaUsesTheSameEightSignsForTheBeamsTheKnockbackAndTheTowers()
    {
        var layouts = new HashSet<(int, int, bool, bool)>();
        var spinners = new HashSet<(bool, bool)>();
        var norths = new HashSet<int>();
        for (var seed = 0; seed < 192; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Sigma);
            run.PrepareP5Strategy(TopP5Strategy.Mlm);
            SimCharacter[] spread = [];
            var checks = 0;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                StopAt = 73.7f, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (probe.Crossed(73.55f))
                    {
                        Assert.That(run.P5?.PracticeComplete, Is.True);
                        ++checks;
                    }
                    if (run.P5?.Active is not TopP5SigmaScenario { LastState: { } state }) return;
                    var party = probe.World.Party;
                    var far = state.GlitchType == GlitchType.Far;
                    if (probe.Crossed(21.7f))
                    {
                        var columns = new[] { LockonId.PlaystationO, LockonId.PlaystationX,
                            LockonId.PlaystationTr, LockonId.PlaystationSq };
                        for (var col = 0; col < columns.Length; col++)
                        {
                            var index = LockonId.Playstation.ToList().IndexOf(columns[col]);
                            var seats = state.Order.List.Skip(index * 2).Take(2).OrderBy(TopMoogleAi.Rank).ToArray();
                            for (var row = 0; row < 2; row++)
                            {
                                var expected = state.NewNorthA.Apply(new Vector3(-4.5f + 3 * col, 0, -17 + 3 * row));
                                Assert.That(Vector3.Distance(expected, party.Get(seats[row])!.Position), Is.LessThan(.6f),
                                    $"column {col}, row {row}, seed {seed}");
                            }
                        }
                        ++checks;
                    }
                    if (probe.Crossed(30.75f))
                    {
                        spread = Clockwise.Select(sign => Marked(party, sign)).ToArray();
                        Assert.That(spread.Distinct().Count(), Is.EqualTo(8));
                        var a = state.FirstMissing / 2;
                        var b = state.SecondMissing / 2;
                        layouts.Add((Math.Min(a, b), Math.Max(a, b), far, state.TowerNorthFlipped));
                        norths.Add(state.NewNorthA.Index());
                        CheckBaits(probe.World, Sign.Attack1, Sign.Bind1, seed);
                        for (var slot = 0; slot < 8; ++slot)
                        {
                            var role = ((ISimPartyMember)spread[slot]).Role;
                            var expected = state.NewNorthA.RotateRad((slot * 2 + 1) * MathF.PI / 8).Apply(-Vector3.UnitZ);
                            Assert.That(Vector3.Distance(Vector3.Normalize(spread[slot].Position), expected), Is.LessThan(.02f));
                            var partner = state.Order.List.ToList().IndexOf(role) ^ 1;
                            Assert.That(spread[(slot + 4) % 8], Is.SameAs(state.Order.Get(partner)));
                        }
                        ++checks;
                    }
                    if (probe.Crossed(39.6f) || probe.Crossed(43.55f))
                    {
                        int[] expected = far ? [0, 3, 1, 1, 2, 2, 4, 0] : [3, 0, 4, 0, 1, 5, 1, 2];
                        for (var slot = 0; slot < 8; ++slot)
                        {
                            var member = spread[slot];
                            Assert.That(party.HasMark(Clockwise[slot], member), Is.True);
                            var tower = state.Towers[expected[(slot + (state.TowerNorthFlipped ? 4 : 0)) % 8]]!;
                            if (probe.Time < 40)
                                Assert.That(Vector3.Dot(Vector3.Normalize(member.Position), Vector3.Normalize(tower.Position)),
                                    Is.GreaterThan(.995f), $"knockback {Clockwise[slot]}, seed {seed}");
                            else
                                Assert.That(Vector3.Distance(member.Position, tower.Position), Is.LessThan(Geometry.TowerRadius),
                                    $"tower {Clockwise[slot]}, seed {seed}");
                        }
                        ++checks;
                    }
                    if (probe.Crossed(57.4f))
                    {
                        var north = state.NewNorthB.Apply(-Vector3.UnitZ);
                        var east = state.NewNorthB.Apply(Vector3.UnitX);
                        var clockwise = state.SpinnerRotation == Rotation.Clockwise;
                        foreach (var sign in new[] { Sign.Ignore1, Sign.Ignore2, Sign.Attack1, Sign.Attack2,
                                     Sign.Attack3, Sign.Attack4, Sign.Bind1, Sign.Bind2 })
                        {
                            var upper = sign is Sign.Ignore1 or Sign.Ignore2 or Sign.Attack1;
                            var position = Marked(party, sign).Position;
                            Assert.That(Vector3.Dot(position, north) * (upper ? 1 : -1), Is.GreaterThan(14),
                                $"rear laser group {sign}, seed {seed}");
                            Assert.That(Vector3.Dot(position, east) * (upper == clockwise ? -1 : 1), Is.GreaterThan(4),
                                $"rear laser direction {sign}, seed {seed}");
                        }
                        ++checks;
                    }
                    if (probe.Crossed(67.6f))
                    {
                        spinners.Add((state.SpinnerRotation == Rotation.Clockwise, state.OmegaFAttack == OmegaAttack.Legs));
                        CheckBaits(probe.World, Sign.Ignore1, Sign.Ignore2, seed);
                        CheckTransfers(party, Sign.Attack1, seed);
                        Assert.That(spread.Any(m => party.HasMark(Sign.Circle, m) || party.HasMark(Sign.Bind3, m)), Is.False);
                        ++checks;
                    }
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed}: {result}");
            Assert.That(checks, Is.EqualTo(7));
        }
        Assert.That(layouts, Has.Count.EqualTo(6 * 2 * 2));
        Assert.That(norths, Has.Count.EqualTo(8));
        Assert.That(spinners, Has.Count.EqualTo(4));
    }

    [Test]
    public void OmegaHandsBothBlastersToTheMarkedTriplesAfterTheMonitorPair()
    {
        var layouts = new HashSet<(int, int)>();
        for (var seed = 0; seed < 48; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Omega);
            run.PrepareP5Strategy(TopP5Strategy.Mlm);
            var checks = 0;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                StopAt = 64.3f, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (probe.Crossed(64.15f))
                    {
                        Assert.That(run.P5?.PracticeComplete, Is.True);
                        ++checks;
                    }
                    if (run.P5?.Active is not TopP5OmegaScenario { LastState: { } state }) return;
                    var party = probe.World.Party;
                    SimCharacter[] Baits() => [Marked(party, Sign.Ignore1), Marked(party, Sign.Ignore2)];
                    if (probe.Crossed(41.05f) || probe.Crossed(59.05f))
                    {
                        CheckTransfers(party, Sign.Attack2, seed);
                        ++checks;
                    }
                    if (probe.Crossed(42.6f))
                    {
                        layouts.Add((state.MonitorSide.Mul, state.BettleSpawnDirection.Index()));
                        Assert.That(Baits(), Is.EquivalentTo(state.MonitorTargets.List.Select(role => party.Get(role))));
                        Assert.That(Baits().All(m => m.HasStatus(StatusId.MagicVulnerabilityUp)), Is.True);
                        var beetle = state.BettleSpawnDirection.Apply(new Vector3(0, 0, -1));
                        float Along(SimCharacter member) => member.Position.X * beetle.X + member.Position.Z * beetle.Z;
                        var near = party.Get(state.HelloWorldTargets[0])!;
                        var far = party.Get(state.HelloWorldTargets[1])!;
                        Assert.That(Along(near), Is.GreaterThan(0), $"near side, seed {seed}");
                        Assert.That(Along(far), Is.LessThan(0), $"far side, seed {seed}");
                        Assert.That(Baits().Select(Along), Is.All.GreaterThan(0), $"monitor side, seed {seed}");
                        Assert.That(near.Position.Length(), Is.GreaterThan(13.63f), $"near outside, seed {seed}");
                        Assert.That(far.Position.Length(), Is.LessThan(13.63f), $"far inside, seed {seed}");
                        Assert.That(Baits().Count(m => m.Position.Length() < 13.63f), Is.EqualTo(1), $"monitor spacing, seed {seed}");
                        ++checks;
                    }
                    if (probe.Crossed(57.45f))
                    {
                        var triples = party.AllMembers().Where(m => m.FindStatus(StatusId.QuickeningDynamis)?.Stacks == 3);
                        var tethers = probe.World.Children.OfType<SimTether>()
                            .Where(t => t.IsActive && t.TetherId == TetherId.PassableTether);
                        Assert.That(Baits(), Is.EquivalentTo(triples));
                        Assert.That(tethers.Select(t => t.A), Is.EquivalentTo(Baits()), $"Blaster, seed {seed}");
                        var omegaM = probe.World.Children.OfType<SimEnemy>().Single(enemy => enemy.BNpcBaseId == BNpcBaseId.OmegaMDynamis);
                        var north = new Direction(MathF.Atan2(omegaM.Position.X, -omegaM.Position.Z));
                        var expected = north.Apply(new Vector3(-10.4f, 0, -15.8f));
                        var actual = party.Get(state.HelloWorld2![2])!.Position;
                        Assert.That(Vector3.Distance(actual, expected), Is.LessThan(.25f), $"M north, seed {seed}");
                        ++checks;
                    }
                    if (probe.Crossed(58.45f))
                    {
                        Assert.That(party.AllMembers().Where(m => m.HasStatus(StatusId.HPPenalty)), Is.EquivalentTo(Baits()));
                        ++checks;
                    }
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed}: {result}");
            Assert.That(checks, Is.EqualTo(6));
        }
        Assert.That(layouts, Has.Count.EqualTo(8));
    }
}
