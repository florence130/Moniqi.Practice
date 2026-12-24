using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P1;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopProgramLoopTests
{
    private static ScenarioRun Execute(int seed, ScenarioRunOptions? options = null) =>
        ScenarioRun.Execute(typeof(TopRun), 0, seed,
            (options ?? new()) with { CreateScenario = () => new TopRun() });

    [Test]
    public void EverySeatCanTakeBothRolesAtFullSpeed()
    {
        var attempts = int.TryParse(Environment.GetEnvironmentVariable("MONIQI_TOP_LOOP_SEEDS"), out var stress)
            ? Math.Clamp(stress, 8, 1024) : 16;
        var failures = new List<string>();
        for (var seed = 0; seed < attempts; seed++)
        {
            var seat = (PartyRole)(seed % 8);
            var snapshots = new List<string>();
            var result = Execute(seed, new()
            {
                PlayerRole = seat, StopAt = 58.5f, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    var state = ((TopRun)probe.Game.ActiveScenario!).State!;
                    foreach (var wave in state.Waves)
                    {
                        if (!probe.Crossed(wave.BlasterAt - .1f)) continue;
                        var expected = state.Loop.Pair(wave.TetherNumber);
                        var lines = probe.World.Children.OfType<SimTether>().Where(t => t.IsActive)
                            .Select(t => ((ISimPartyMember)t.A!).Role).ToArray();
                        if (lines.Length == 2 && lines[0] != lines[1] && lines.All(expected.Contains)) continue;
                        snapshots.Add($"wave {wave.Index + 1} expected {expected.First}/{expected.Second}, got " +
                            string.Join("/", lines) + " " + string.Join(" ", probe.World.Party.FilledSlots().Select(s =>
                                $"{s.role}@{s.member.Position.X:F1},{s.member.Position.Z:F1}")));
                    }
                }
            });
            if (!result.Passed || snapshots.Count > 0)
                failures.Add($"{seed}/{seat}: {result.Failure ?? result.Deaths.FirstOrDefault()?.Cause ?? result.MechanicFailures.FirstOrDefault()?.Reason} {string.Join("; ", snapshots)}");
        }
        Assert.That(failures, Is.Empty);
    }

    [Test]
    public void FourWaitingPlayersShareBothSidesWithoutDoublingUpOrCrossing()
    {
        Vector2[] from = [new(-1, 12), new(1, 12), new(-10, 8), new(10, 8)];
        Vector2[] spots = [new(-12, 1), new(12, 1), new(-12, 2), new(12, 2)];
        var assigned = TopP1Ai.WaitingSpots(from, spots);
        Assert.That(assigned, Is.EquivalentTo(spots));
        for (var i = 0; i < from.Length; i++)
            Assert.That(MathF.Sign(assigned[i].X), Is.EqualTo(MathF.Sign(from[i].X)));
    }

    [Test]
    public void WaitingSeatsStayOutsideTheBossAndClearBothTowersAndBlastCircles()
    {
        for (var seed = 0; seed < 128; ++seed)
        {
            var state = new TopP1State(new Rng(seed));
            foreach (var wave in state.Waves)
            {
                var move = TopP1Ai.Resolve(state.Loop, wave, false);
                var towers = state.Loop.Pair(wave.TowerNumber);
                var lines = state.Loop.Pair(wave.TetherNumber);
                foreach (var role in Enum.GetValues<PartyRole>())
                {
                    if (towers.Contains(role) || lines.Contains(role)) continue;
                    var pos = move[(int)role]!.Value;
                    Assert.That(pos.Length(), Is.InRange(12.01f, 15f));
                    Assert.That(Vector2.Distance(pos, wave.First.Position), Is.GreaterThan(3.5f));
                    Assert.That(Vector2.Distance(pos, wave.Second.Position), Is.GreaterThan(3.5f));
                    Assert.That(Vector2.Distance(pos, move[(int)lines.First]!.Value), Is.GreaterThan(16f));
                    Assert.That(Vector2.Distance(pos, move[(int)lines.Second]!.Value), Is.GreaterThan(16f));
                }
            }
        }
    }

    [Test]
    public void BothPairsSearchFromInclusiveCardinalBoundariesRegardlessOfSeatListOrder()
    {
        PartyRole[] order = [ShieldHealer, RegenHealer, MainTank, OffTank, CasterDps, MeleeDpsA, MeleeDpsB, PhysRangedDps];
        foreach (var reverse in new[] { true, false })
        {
            var numbers = new TopOrdinals(reverse ? order.Chunk(2).SelectMany(pair => pair.Reverse()) : order);
            var move = TopP1Ai.Resolve(numbers, new(0, new(TopCardinal.West, true), new(TopCardinal.North, true)), false);
            Assert.That(move[(int)RegenHealer], Is.EqualTo(new Vector2(3, -12)));
            Assert.That(move[(int)ShieldHealer], Is.EqualTo(new Vector2(-12, -3)));
            Assert.That(move[(int)MeleeDpsA], Is.EqualTo(new Vector2(14.75f, 0)));
            Assert.That(move[(int)CasterDps], Is.EqualTo(new Vector2(0, 14.75f)));
            var other = TopP1Ai.Resolve(numbers, new(0, new(TopCardinal.South, false), new(TopCardinal.East, false)), false);
            Assert.That(other[(int)RegenHealer], Is.EqualTo(new Vector2(12, -3)));
            Assert.That(other[(int)ShieldHealer], Is.EqualTo(new Vector2(3, 12)));
            Assert.That(other[(int)MeleeDpsA], Is.EqualTo(new Vector2(0, -14.75f)));
            Assert.That(other[(int)CasterDps], Is.EqualTo(new Vector2(-14.75f, 0)));
        }
    }

    [Test]
    public void SameSeedPreservesIndependentRollsAndEachSeatHasOneTurnInEachDuty()
    {
        var roles = Enum.GetValues<PartyRole>();
        Assert.That(Enumerable.Range(1, 4).Select(TopOrdinals.Status), Is.EqualTo(new ushort[] { 3004, 3005, 3006, 3451 }));
        Assert.Throws<ArgumentException>(() => new TopOrdinals(Enumerable.Repeat(MainTank, 8)));
        for (var seed = 0; seed < 128; seed++)
        {
            var state = new TopP1State(new Rng(seed));
            var repeat = new TopP1State(new Rng(seed));
            Assert.That(state.Waves, Is.EqualTo(repeat.Waves));
            Assert.That(state.InitialTethers, Is.EqualTo(repeat.InitialTethers));
            Assert.That(state.InitialTethers.First, Is.Not.EqualTo(state.InitialTethers.Second));
            Assert.That(state.Waves.All(wave => wave.First.Side != wave.Second.Side &&
                wave.First.Clockwise == wave.Second.Clockwise), Is.True);
            Assert.That(state.Waves.SelectMany(w => new[] { w.First, w.Second }).Distinct().Count(), Is.EqualTo(8));
            Assert.That(state.Waves.Select(wave => wave.TowerNumber), Is.EqualTo(new[] { 1, 2, 3, 4 }));
            Assert.That(state.Waves.Select(wave => wave.TetherNumber), Is.EqualTo(new[] { 3, 4, 1, 2 }));
            Assert.That(roles.Select(state.Loop.Number), Is.EqualTo(roles.Select(repeat.Loop.Number)));
            Assert.That(roles.Select(state.Missiles.Number), Is.EqualTo(roles.Select(repeat.Missiles.Number)));
            foreach (var role in roles)
            {
                Assert.That(state.Waves.Count(w => state.Loop.Pair(w.TowerNumber).Contains(role)), Is.EqualTo(1));
                Assert.That(state.Waves.Count(w => state.Loop.Pair(w.TetherNumber).Contains(role)), Is.EqualTo(1));
            }
        }
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(14)]
    [TestCase(77)]
    [TestCase(39169)]
    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(635)]
    [TestCase(18902930)]
    public void AllFourWavesPlayUsingWorldOccupancyAndRealInterceptions(int seed)
    {
        var checks = 0;
        var retired = false;
        var reports = new List<string>();
        SimTether[]? originalLines = null;
        var result = Execute(seed, new()
        {
            Probe = probe =>
            {
                var state = ((TopRun)probe.Game.ActiveScenario!).State!;
                foreach (var wave in state.Waves)
                {
                    if (!probe.Crossed(wave.TowerAt - .15f)) continue;
                    ++checks;
                    var visible = probe.World.Children.OfType<SimTower>().Where(t => t.IsAlive).ToArray();
                    var towers = visible.Where(t =>
                        Vector2.Distance(new(t.Position.X, t.Position.Z), wave.First.Position) < .001f ||
                        Vector2.Distance(new(t.Position.X, t.Position.Z), wave.Second.Position) < .001f).ToArray();
                    var lines = probe.World.Children.OfType<SimTether>().Where(t => t.IsActive).ToArray();
                    originalLines ??= lines;
                    var expected = state.Loop.Pair(wave.TetherNumber);
                    var actual = lines.Select(t => ((ISimPartyMember)t.A!).Role).ToArray();
                    if (visible.Length != (wave.Index == 3 ? 2 : 4) || towers.Length != 2 ||
                        towers.Any(t => t.Occupants != 1) || actual.Length != 2 || !originalLines.SequenceEqual(lines) ||
                        !actual.Contains(expected.First) || !actual.Contains(expected.Second))
                        reports.Add($"Wave {wave.Index + 1} towers {string.Join(',', towers.Select(t => t.Occupants))}, " +
                            $"expected {expected}, actual {string.Join(',', actual)}");
                }
                if (probe.Crossed(58.5f))
                    retired = !probe.World.Children.Any(child => child is SimTether or SimEventObject or
                        SimEnemy { BNpcBaseId: BNpcBaseId.OmegaHelper }) &&
                        probe.World.Party.AllMembers().All(member => !member.HasStatus(StatusId.Looper) &&
                            !member.HasStatus(StatusId.FirstInLine) && !member.HasStatus(StatusId.SecondInLine) &&
                            !member.HasStatus(StatusId.ThirdInLine) && !member.HasStatus(StatusId.FourthInLine));
            }
        });
        Assert.That(reports, Is.Empty, result.ToString());
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checks, Is.EqualTo(4));
        Assert.That(retired, Is.True);
    }

    [Test]
    public void ThirdBlasterStaysWithTheInterceptorAfterLeavingTheBeam()
    {
        // A second-wave soaker crossed the north line, then moved away
        // before the next snapshot. The previous tower mark was still live.
        var holders = new List<PartyRole[]>();
        var result = Execute(18902930, new()
        {
            PlayerRole = MeleeDpsB,
            Takeovers = [new(46.7f, new(0, -11)), new(47.05f, new(.8f, -13.1f))],
            StopAt = 47.95f,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(46.6f) || probe.Crossed(47.15f))
                    holders.Add(probe.World.Children.OfType<SimTether>().Where(t => t.IsActive)
                        .Select(t => ((ISimPartyMember)t.A!).Role).ToArray());
            }
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(holders, Has.Count.EqualTo(2));
        Assert.That(holders[0], Is.EquivalentTo(new[] { MainTank, ShieldHealer }));
        Assert.That(holders[1], Is.EquivalentTo(new[] { MeleeDpsB, ShieldHealer }));
        Assert.That(result.Deaths.Where(d => d.ActionId == ActionId.Blaster_7B0A).Select(d => d.Role),
            Is.EquivalentTo(new[] { MeleeDpsB }), result.ToString());
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OneEligibleSoakerIsRequiredRegardlessOfOtherPeopleInside(bool retainsLooper)
    {
        var state = new TopP1State(new Rng(77));
        var guest = state.Loop.Pair(2).First;
        var site = state.Waves[0].First.Position;
        var occupants = -1;
        var result = Execute(77, new()
        {
            PlayerRole = guest,
            Takeovers = [new(28.6f, site)],
            StopAt = 30.4f,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(28.7f) && !retainsLooper)
                    probe.World.Party.Get(guest)!.RemoveStatus(StatusId.Looper);
                if (probe.Crossed(29f))
                    occupants = probe.World.Children.OfType<SimTower>().Single(t =>
                        Vector2.Distance(new(t.Position.X, t.Position.Z), site) < .001f).Occupants;
            }
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(occupants, Is.EqualTo(retainsLooper ? 2 : 1));
        Assert.That(result.Deaths.Any(d => d.ActionId == ActionId.StorageViolationObliteration), Is.EqualTo(retainsLooper));
    }

    [Test]
    public void AnUnmarkedPlayerAloneCannotClearATower()
    {
        var state = new TopP1State(new Rng(77));
        var soaker = state.Loop.Pair(1).First;
        var result = Execute(77, new()
        {
            PlayerRole = soaker, StopAt = 30.4f, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(28.7f)) probe.World.Party.Get(soaker)!.RemoveStatus(StatusId.Looper);
            }
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(result.Deaths.Any(d => d.ActionId == ActionId.StorageViolationObliteration), Is.True);
    }

    [Test]
    public void ManualSoakerCanMissWithoutSubstitution()
    {
        var state = new TopP1State(new Rng(77));
        var result = Execute(77, new()
        {
            PlayerRole = state.Loop.Pair(1).First,
            Takeovers = [new(28.6f, new Vector2(1.5f, -1.5f))],
            StopAt = 32f,
            WriteArtifactsOnFailure = false
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(result.Deaths.Any(d => d.ActionId == ActionId.StorageViolationObliteration), Is.True, result.ToString());
    }

    [Test]
    public void ManualInterceptIsKeptAtTheHitEvenWhenTheStrategyDisagrees()
    {
        var state = new TopP1State(new Rng(14));
        var thief = state.Loop.Pair(2).First;
        var intended = state.Loop.Pair(3).First;
        var destination = TopP1Ai.Resolve(state.Loop, state.Waves[0], false)[(int)intended]!.Value;
        var nextTower = TopP1Ai.Resolve(state.Loop, state.Waves[1], false)[(int)thief]!.Value;
        var actual = false;
        var marked = false;
        var result = Execute(14, new()
        {
            PlayerRole = thief,
            Takeovers = [new(28.5f, destination / 2), new(37.5f, nextTower)],
            StopAt = 39.5f,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(29f)) actual = probe.World.Children.OfType<SimTether>().Any(t => t.A == probe.Game.Player);
                if (probe.Crossed(30.5f)) marked = probe.Game.Player!.HasStatus(StatusId.TwiceComeRuin);
            }
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(actual, Is.True, result.ToString());
        Assert.That(marked, Is.True, result.ToString());
        Assert.That(result.Deaths.Any(d => d.Role == thief && d.ActionId == ActionId.StorageViolationSolo), Is.True, result.ToString());
    }
}
