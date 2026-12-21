using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P2LightRampant;
using AnoMech.Scenarios.Fru.P3Apocalypse;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Tests;

public sealed class FruPartyFinderRouteTests
{
    private static readonly PartyRole[] Seats = Enum.GetValues<PartyRole>();

    [Test]
    public void RampantUsesTheTwoRowsForEveryPairOfHammers()
    {
        var pairs = new HashSet<(PartyRole, PartyRole)>();
        for (int seed = 0; seed < 1000 && pairs.Count < 28; seed++)
        {
            var state = new FruP2LightRampantState(new Rng(seed), MainTank, new());
            var hammers = state.HammerBaiters.Order().ToArray();
            if (!pairs.Add((hammers[0], hammers[1]))) continue;
            Assert.That(state.Slot(6), Is.EqualTo(hammers[0]));
            Assert.That(state.NorthGroup(hammers[0]), Is.False);
            Assert.That(state.NorthGroup(hammers[1]), Is.True);
            foreach (var seat in Seats.Except(hammers))
            {
                int skipped = hammers.Count(h => h.IsDps() == seat.IsDps() && h < seat);
                int[] north = [0, 1, 2, 3];
                int[] south = [5, 4, 3, 2];
                Assert.That(state.Index(seat), Is.EqualTo((seat.IsDps() ? south : north)[(int)seat % 4 - skipped]),
                    $"{seat} with {hammers[0]} and {hammers[1]}");
            }
            Assert.That(state.Weights.Count(state.NorthGroup), Is.EqualTo(1));
        }
        Assert.That(pairs, Has.Count.EqualTo(28));
    }

    private static IEnumerable<TestCaseData> HammerPairs()
    {
        foreach (var north in Seats)
        foreach (var south in Seats.Where(r => r > north))
            yield return new(north, south);
    }

    [TestCaseSource(nameof(HammerPairs))]
    public void RampantActuallyDropsFourInsideAndOneOutsideBeforeCrossing(PartyRole north, PartyRole south)
    {
        int drops = 0, hits = 0;
        var run = ScenarioRun.Execute(typeof(FruP2LightRampantScenario), 0, 1079, new()
        {
            // Rotate control through the hammer runners and the two long tower exits.
            PlayerRole = (((int)north + (int)south) % 4) switch
            {
                0 => north,
                1 => south,
                2 => Seats.First(r => r != north && r != south),
                _ => Seats.Skip(4).First(r => r != north && r != south)
            },
            BeforeScenario = world => world.Party.Player!.PlanSteeredArrival = true,
            Overrides = o =>
            {
                var opt = (FruP2LightRampantStateOverrides)o;
                opt.Duty[north] = opt.Duty[south] = LightRampantDuty.Bait;
                opt.NorthOrbsFirst = (int)north % 2 == 0;
                opt.Pairs = (int)south % 2 == 0;
            },
            Probe = p =>
            {
                Vector3 At(PartyRole r) => p.Member(r)!.Position;
                if (p.Crossed(8.7f))
                    foreach (var role in Seats)
                    {
                        Assert.That(At(role).Z * (role.IsDps() ? 1 : -1), Is.Positive);
                        if ((int)role % 4 != 0) Assert.That(At(role).X, Is.GreaterThan(At(role - 1).X));
                    }
                if (p.Crossed(14.02f))
                {
                    Assert.That(FruPartyCombat.HammerPatient(p.World.Party, 137, 134536), Is.SameAs(p.Member(south)));
                    Assert.That(FruPartyCombat.HammerPatient(p.World.Party, 137, 134537), Is.Null);
                }
                if (p.Crossed(17.9f))
                    Assert.That(FruPartyCombat.HammerPatient(p.World.Party, 37015, 138419), Is.SameAs(p.Member(north)));
                if (hits < 5 && p.Crossed(FruP2LightRampantState.HammerAt(hits) + .2f))
                {
                    Assert.That(Seats.Where(role => p.Member(role)!.HasStatus(FruConstants.StatusId.MagicVulnerabilityUp)),
                        Is.EquivalentTo(new[] { north, south }), $"hammer {hits + 1}");
                    hits++;
                }
                if (drops < 5 && p.Crossed(FruP2LightRampantState.HammerAt(drops) - .35f))
                {
                    var pos = At(north);
                    float angle = MathF.Atan2(pos.X, -pos.Z) * 180 / MathF.PI;
                    Assert.That(angle, Is.EqualTo(drops == 4 ? 160 : 30 + 40 * drops).Within(2));
                    Assert.That(pos.Length(), Is.EqualTo(drops == 4 ? 14.5f : 6.8f).Within(.25f));
                    Assert.That(Vector3.Distance(pos, -At(south)), Is.LessThan(.3f));
                    drops++;
                }
                if (p.Crossed(18.95f))
                    for (int i = 0; i < 6; i++)
                        Assert.That(Seats.Count(r => Vector3.Distance(At(r), FruP2LightRampantState.Tower(i)) < 4), Is.EqualTo(1));
                if (p.Crossed(24.9f))
                {
                    Assert.That(At(north).Z, Is.GreaterThan(13));
                    Assert.That(At(south).Z, Is.LessThan(-13));
                    foreach (var hammer in new[] { north, south })
                        Assert.That(Seats.Count(r => Vector3.Distance(At(hammer), At(r)) < 6), Is.EqualTo(4));
                }
            }
        });
        Assert.That(run.Passed, run.ToString);
        Assert.That((drops, hits), Is.EqualTo((5, 5)));
    }

    [Test]
    public void ApocalypseKeepsSwappedSeatsThroughAllEightLightPatterns([Range(0, 3)] int rotation, [Values] bool clockwise)
    {
        var options = new FruP3ApocalypseStateOverrides { Rotation = rotation, Clockwise = clockwise };
        // Both rows have two duplicated durations in opposite order. Sorting by duration
        // would put ST in a ranged spot and D2 in a healer spot.
        var seed = Enumerable.Range(0, 5000).First(s =>
        {
            var w = new FruP3ApocalypseState(new Rng(s), options).WaterDurations;
            return w[0] == w[1] && w[2] == w[3] && w[4] == w[5] && w[6] == w[7] && w[0] > w[2] && w[4] < w[6];
        });
        PartyRole[] west = [MainTank, MeleeDpsB, RegenHealer, CasterDps];
        PartyRole[] east = [MeleeDpsA, OffTank, PhysRangedDps, ShieldHealer];
        int crowd = (rotation + (clockwise ? 7 : 1)) % 8;
        if (crowd is >= 1 and <= 4) crowd = (crowd + 4) % 8;
        var axis = Vector3.Normalize(FruP3ApocalypseState.SpokePosition(crowd));
        var solo = Vector3.Normalize(FruP3ApocalypseState.SpokePosition(crowd + (clockwise ? -1 : 1)));
        var run = ScenarioRun.Execute(typeof(FruP3ApocalypseScenario), 0, seed, new()
        {
            PlayerRole = Seats[rotation + (clockwise ? 4 : 0)],
            BeforeScenario = world => world.Party.Player!.PlanSteeredArrival = true,
            Overrides = o =>
            {
                var opt = (FruP3ApocalypseStateOverrides)o;
                opt.Rotation = rotation;
                opt.Clockwise = clockwise;
                opt.SpiritTakerTarget = Seats[rotation + (clockwise ? 4 : 0)];
            },
            Probe = p =>
            {
                Vector3 At(PartyRole role) => p.Member(role)!.Position;
                if (p.Crossed(22.75f) || p.Crossed(24.75f))
                    foreach (var role in Seats)
                        Assert.That(At(role).X * (west.Contains(role) ? -1 : 1), Is.Positive, role.ToString());
                if (p.Crossed(35.95f))
                    foreach (var (group, sign) in new[] { (west, 1), (east, -1) })
                    {
                        Assert.That(Vector3.Dot(At(group[0]), solo) * sign, Is.EqualTo(9.7f).Within(.2f));
                        Assert.That(Vector3.Dot(At(group[1]), axis) * sign, Is.EqualTo(9.7f).Within(.2f));
                        Assert.That(Vector3.Dot(At(group[2]), axis) * sign, Is.GreaterThan(18));
                        Assert.That(Vector3.Dot(At(group[3]), axis) * sign, Is.GreaterThan(18));
                    }
                if (p.Crossed(41.75f) || p.Crossed(50.75f))
                    foreach (var group in new[] { west, east })
                        Assert.That(Seats.Where(r => Vector3.Distance(At(r), At(group[0])) < 5), Is.EquivalentTo(group));
                if (p.Crossed(43.95f))
                {
                    Assert.That(Vector3.Dot(At(MainTank), solo), Is.GreaterThan(16f));
                    Assert.That(Seats.Skip(1).All(r => At(r).Length() < 1), Is.True);
                }
            }
        });
        Assert.That(run.Passed, run.ToString);
    }

    private static IEnumerable<TestCaseData> DarklitRolls()
    {
        var covered = new HashSet<(int, bool, bool)>();
        for (int seed = 0; seed < 1000 && covered.Count < 12; seed++)
        {
            var state = new FruP4DarklitDragonsongState(new Rng(seed), new());
            var chain = Enumerable.Range(0, 4).Select(i => state.ChainLink(i).Item1).Order().ToArray();
            var edges = Enumerable.Range(0, 4).Select(state.ChainLink).ToArray();
            bool Linked(int i, int j) => edges.Contains((chain[i], chain[j])) || edges.Contains((chain[j], chain[i]));
            int shape = !Linked(0, 1) ? 0 : Linked(0, 2) ? 1 : 2;
            var north = new[] { chain[shape == 1 ? 2 : 0], chain[shape == 2 ? 2 : 1] };
            bool moveWater = north.Contains(state.TetherWater) != state.FreeWater.IsDps();
            if (covered.Add((shape, moveWater, state.EastWing))) yield return new(seed, shape, moveWater, state.EastWing);
        }
        if (covered.Count != 12) throw new InvalidOperationException("Missing Darklit rotation.");
    }

    [TestCaseSource(nameof(DarklitRolls))]
    public void DarklitFlipsTheChainBeforeBalancingWater(int seed, int shape, bool moveWater, bool eastWing)
    {
        var state = new FruP4DarklitDragonsongState(new Rng(seed), new());
        var chained = Enumerable.Range(0, 4).Select(i => state.ChainLink(i).Item1).Order().ToArray();
        var free = Seats.Except(chained).ToArray();
        PartyRole[] initial = [..chained, ..free];
        if (shape == 1) (chained[0], chained[2]) = (chained[2], chained[0]);
        if (shape == 2) (chained[1], chained[2]) = (chained[2], chained[1]);
        if (moveWater)
        {
            var side = Array.IndexOf(free, state.FreeWater) % 2;
            (free[side], free[side + 2]) = (free[side + 2], free[side]);
        }
        var run = ScenarioRun.Execute(typeof(FruP4DarklitDragonsongScenario), 0, seed, new()
        {
            PlayerRole = moveWater ? state.FreeWater : state.TetherWater,
            BeforeScenario = world => world.Party.Player!.PlanSteeredArrival = true,
            Probe = p =>
            {
                Vector3 At(PartyRole role) => p.Member(role)!.Position;
                if (p.Crossed(21.8f))
                    foreach (var role in Seats)
                    {
                        Assert.That(At(role).Z * (role.IsDps() ? 1 : -1), Is.Positive);
                        if ((int)role % 4 > 0) Assert.That(At(role).X, Is.GreaterThan(At(role - 1).X));
                    }
                if (p.Crossed(24.15f))
                    for (int i = 0; i < initial.Length; i++)
                    {
                        Assert.That(At(initial[i]).X * (i % 2 == 0 ? -1 : 1), Is.Positive);
                        Assert.That(At(initial[i]).Z * (i % 4 < 2 ? -1 : 1), Is.Positive);
                    }
                if (p.Crossed(32.15f))
                    for (int i = 0; i < 2; i++)
                    {
                        var tower = new Vector3(0, 0, i == 0 ? -8 : 8);
                        Assert.That(Seats.Where(r => Vector3.Distance(At(r), tower) < 4), Is.EquivalentTo(chained.Skip(i * 2).Take(2)));
                    }
                if (p.Crossed(32.95f))
                    Assert.That(Seats.OrderBy(r => At(r).Length()).Take(4), Is.EquivalentTo(free));
                if (p.Crossed(40.1f))
                    for (int i = 0; i < 2; i++)
                    {
                        var group = Seats.Where(r => At(r).Z * (i == 0 ? -1 : 1) > 0).ToArray();
                        Assert.That(group, Is.EquivalentTo(chained.Skip(2 * i).Take(2).Concat(free.Skip(2 * i).Take(2))));
                        Assert.That(group.Count(state.Waters.Contains), Is.EqualTo(1));
                        Assert.That(group.All(r => At(r).X * (eastWing ? -1 : 1) > 0), Is.True);
                    }
                if (p.Crossed(57.7f))
                    Assert.That(Seats.Where(r => At(r).X < 0), Is.EquivalentTo(new[] { MainTank, RegenHealer, MeleeDpsA, PhysRangedDps }));
            }
        });
        Assert.That(run.Passed, run.ToString);
    }

    [Test]
    public void CrystallizeReturnsInAYAndKeepsBothUnresistedPushesOnStage([Values] CrystallizeCorner corner, [Values] bool slowNorthwest)
    {
        var saved = new Vector3[8];
        var afterFirst = new Vector3[8];
        var run = ScenarioRun.Execute(typeof(FruP4CrystallizeTimeScenario), 0, 1079, new()
        {
            Overrides = o =>
            {
                var opt = (FruP4CrystallizeTimeStateOverrides)o;
                opt.Corner = corner;
                opt.SlowNorthwest = slowNorthwest;
            },
            Probe = p =>
            {
                Vector3 At(PartyRole role) => p.Member(role)!.Position;
                if (p.Crossed(44.8f))
                {
                    foreach (var role in Seats) saved[(int)role] = At(role);
                    Assert.That(Vector3.Distance(At(MainTank), At(OffTank)), Is.GreaterThan(7.5f));
                    var east = corner is CrystallizeCorner.NE or CrystallizeCorner.SE;
                    var north = corner is CrystallizeCorner.NW or CrystallizeCorner.NE;
                    Assert.That(Seats.All(role => At(role).X * (east ? 1 : -1) > 0 && At(role).Z * (north ? -1 : 1) > 0), Is.True);
                    Assert.That(Seats.Skip(2).All(role => Vector3.Distance(At(role), At(RegenHealer)) < 1.6f), Is.True);
                }
                if (p.Crossed(48.45f))
                    foreach (var role in Seats)
                        Assert.That(Seats.Where(r => r != role).Min(r => Vector3.Distance(At(role), At(r))), Is.GreaterThan(6));
                if (p.Crossed(53.8f))
                    foreach (var role in Seats) Assert.That(Vector3.Distance(At(role), saved[(int)role]), Is.LessThan(.15f));
                if (p.Crossed(57.8f))
                    foreach (var role in Seats)
                    {
                        afterFirst[(int)role] = At(role);
                        Assert.That(Vector3.Distance(At(role), saved[(int)role]), Is.EqualTo(20).Within(.15f));
                    }
                if (p.Crossed(60.7f))
                    foreach (var role in Seats)
                    {
                        Assert.That(At(role).Length(), Is.LessThan(20));
                        Assert.That(Vector3.Distance(At(role), afterFirst[(int)role]), Is.EqualTo(20).Within(.15f));
                    }
                if (p.Crossed(68.95f))
                    Assert.That(Seats.Where(r => At(r).X < 0), Is.EqualTo(new[] { MainTank }));
            }
        });
        Assert.That(run.Passed, run.ToString);
    }

    [Test]
    public void ParadiseAlwaysAssignsFirstMeleeLeftHealersRightRanged([Range(0, 2)] int rotation, [Values] bool darkFirst, [Values] bool eastSecond)
    {
        var state = new FruP5ParadiseRegainedState(new Rng(1079), new() { Rotation = rotation, DarkFirst = darkFirst, EastSecond = eastSecond });
        PartyRole[] melee = [MeleeDpsA, MeleeDpsB], healers = [RegenHealer, ShieldHealer], ranged = [PhysRangedDps, CasterDps];
        PartyRole[][] towers = [melee, eastSecond ? ranged : healers, eastSecond ? healers : ranged];
        PartyRole[][] lines = [[MainTank, OffTank], melee, ranged, [MainTank, OffTank]];
        int soaks = 0, waves = 0;
        var run = ScenarioRun.Execute(typeof(FruP5ParadiseRegainedScenario), 0, 1079, new()
        {
            PlayerRole = Seats[(rotation * 4 + (darkFirst ? 2 : 0) + (eastSecond ? 1 : 0)) % Seats.Length],
            BeforeScenario = world => world.Party.Player!.PlanSteeredArrival = true,
            Overrides = o =>
            {
                var opt = (FruP5ParadiseRegainedStateOverrides)o;
                opt.Rotation = rotation;
                opt.DarkFirst = darkFirst;
                opt.EastSecond = eastSecond;
            },
            Probe = p =>
            {
                Vector3 At(PartyRole role) => p.Member(role)!.Position;
                if (soaks < 3 && p.Crossed(FruP5ParadiseRegainedState.TowerHitAt(soaks) - .05f))
                {
                    var center = state.TowerPosition(soaks);
                    Assert.That(Seats.Where(r => Vector3.Distance(At(r), center) <= 3), Is.EquivalentTo(towers[soaks]));
                    if (soaks < 2)
                    {
                        var byDistance = Seats.OrderBy(r => At(r).Length()).ToArray();
                        var bait = state.IsDark(soaks) ? byDistance[0] : byDistance[^1];
                        Assert.That(bait, Is.EqualTo(soaks == 0 ? OffTank : MainTank));
                        // 39879 and 39880 hit a 4y circle. Stay within 3y of Pandora's 7y hitbox.
                        Assert.That(Seats.Where(r => r != bait).Min(r => Vector3.Distance(At(r), At(bait))), Is.GreaterThan(4f));
                        Assert.That(At(bait).Length(), Is.LessThanOrEqualTo(10.01f));
                        if (!state.IsDark(soaks))
                            Assert.That(At(bait).Length() - At(byDistance[^2]).Length(), Is.GreaterThan(1.5f));
                    }
                    soaks++;
                }
                if (waves < 4 && p.Crossed(FruP5ParadiseRegainedState.LinesAt(waves) - .1f))
                    Assert.That(Seats.OrderBy(r => At(r).Length()).Take(2), Is.EquivalentTo(lines[waves++]));
            }
        });
        Assert.That(run.Passed, run.ToString);
        Assert.That((soaks, waves), Is.EqualTo((3, 4)));
    }
}
