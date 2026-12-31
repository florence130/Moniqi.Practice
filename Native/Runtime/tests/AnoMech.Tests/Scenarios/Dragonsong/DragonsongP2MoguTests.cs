using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using Moniqi.Control.Protocol;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP2MoguTests
{
    private static readonly PartyRole[] Roles = Enum.GetValues<PartyRole>();
    private static readonly PartyRole[] MainGroup = [MainTank, RegenHealer, MeleeDpsA, PhysRangedDps];
    private static readonly PartyRole[] SupportByPoint = [MainTank, ShieldHealer, OffTank, RegenHealer];
    private static readonly PartyRole[] DamageByPoint = [MeleeDpsA, CasterDps, MeleeDpsB, PhysRangedDps];

    [Test]
    public void SanctityGazesUseAllFiveNonAdjacentSpokesForEachEye()
    {
        var pairs = new HashSet<(float Eye, float King)>();
        for (var seed = 0; seed < 1024; ++seed)
        {
            var state = new DragonsongP2SanctityOfTheWardState(new Rng(seed));
            var eye = state.EyeBearing;
            var king = state.ThordanBearing;
            if (!pairs.Add((eye, king))) continue;
            Assert.That(eye, Is.InRange(0f, 315f));
            Assert.That(king, Is.InRange(0f, 315f));
            Assert.That(eye % 45, Is.Zero);
            Assert.That(king % 45, Is.Zero);
            Assert.That((king - eye + 360) % 360, Is.InRange(90f, 270f));
        }
        Assert.That(pairs, Has.Count.EqualTo(40));
    }

    [Test]
    public void OnlyThordansFirstArenaUsesTheThirteenPointTwoYalmRing()
    {
        var zone = DragonsongZone.Instance;
        var first = zone.WaymarkPresetsFor(DragonsongZone.Thordan).Single().Markers;
        Assert.That(first, Is.EqualTo(AnoMech.Core.Game.WaymarkPresets.Ring(13.2f)));
        Assert.That(zone.WaymarkPresetsFor(DragonsongZone.Knights), Is.SameAs(zone.WaymarkPresets));
        Assert.That(zone.WaymarkPresetsFor(DragonsongZone.ThordanReturns).Single().Markers,
            Is.EqualTo(AnoMech.Core.Game.WaymarkPresets.Ring(12f)));
    }

    [Test]
    public void LightningFlanksRotateWithTheFourGapsFacingInward()
    {
        var seen = new HashSet<int>();
        for (var seed = 0; seed < 100 && seen.Count < 4; seed++)
        {
            var gap = new DragonsongP2StrengthOfTheWardState(new Rng(seed)).SafeGap;
            if (!seen.Add(gap)) continue;
            var checkedSpread = false;
            var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, seed, new()
            {
                StopAt = 36.2f,
                Probe = p =>
                {
                    if (!p.Crossed(35.6f)) return;
                    foreach (var (tank, healer, melee, ranged, angle) in new[]
                    {
                        (OffTank, ShieldHealer, MeleeDpsB, CasterDps, gap * 45),
                        (MainTank, RegenHealer, MeleeDpsA, PhysRangedDps, gap * 45 + 180)
                    })
                    {
                        var inwardLeft = Bearing(angle + 90, 1);
                        Assert.That(Vector3.Distance(p.Member(tank)!.Position, Bearing(angle, 19.5f)), Is.LessThan(.2f));
                        Assert.That(Vector3.Distance(p.Member(healer)!.Position, Bearing(angle, 13.75f)), Is.LessThan(.2f));
                        Assert.That(Vector3.Dot(p.Member(melee)!.Position, inwardLeft), Is.GreaterThan(5), melee.ToString());
                        Assert.That(Vector3.Dot(p.Member(ranged)!.Position, inwardLeft), Is.LessThan(-5), ranged.ToString());
                    }
                    checkedSpread = true;
                }
            });
            Assert.That(run.Passed && checkedSpread, Is.True, run.ToString);
        }
        Assert.That(seen, Has.Count.EqualTo(4));
    }

    [Test]
    public void SeverUsesTheNearAndFarGroupsAndOnlyTheOppositeMeleeFills()
    {
        var seen = new HashSet<(float, PartyRole, PartyRole)>();
        for (var seed = 0; seed < 10000 && seen.Count < 224; seed++)
        {
            var state = new DragonsongP2SanctityOfTheWardState(new Rng(seed));
            var first = state.FirstSever;
            var second = state.SecondSever;
            if (!seen.Add((state.ZephirinBearing, first, second))) continue;
            var near = MainGroup.ToHashSet();
            near.Remove(first);
            near.Add(second);
            if (near.Count == 3) near.Add(MeleeDpsB);
            if (near.Count == 5) near.Remove(MeleeDpsA);
            var east = state.EastGroup();
            var withKnight = Roles.Where(r => east[r] == (state.ZephirinBearing < 180));
            Assert.That(withKnight, Is.EquivalentTo(near), $"Zephirin {state.ZephirinBearing}, marks {first}, {second}");
        }
        Assert.That(seen, Has.Count.EqualTo(224));
    }

    [TestCase(1, 0)] [TestCase(1, 1)] [TestCase(1, 2)]
    [TestCase(2026, 0)] [TestCase(2026, 1)] [TestCase(2026, 2)]
    public void BlueMarkerCanClaimAnyOpenLaneAndKeepItsTower(int seed, int lane)
    {
        const float lead = DragonsongP2StrengthOfTheWardScenario.IntroLead;
        var scenario = new DragonsongRun([new DragonsongP2StrengthOfTheWardScenario()]);
        PartyRole[] marked = [MeleeDpsB, PhysRangedDps, CasterDps];
        scenario.ConfigureTargets(marked.Select(r => new DragonsongTarget
            { mechanic = "p2.strength", seat = (int)r, choice = "leap" }).ToArray());
        var north = new DragonsongP2StrengthOfTheWardState(new Rng(seed)).ThordanBearing;
        Vector3 Jump(int i) => Bearing(north + new[] { -100, 180, 100 }[i], 19.5f);
        Vector3 Tower(int i) => Bearing(north + new[] { -90, 180, 90 }[i], 12);
        static Vector2 Xz(Vector3 v) => new(v.X, v.Z);
        var checks = 0;
        var owners = new PartyRole[3];
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, seed, new()
        {
            CreateScenario = () => scenario, PlayerRole = MeleeDpsB, StopAt = lead + 53.4f,
            Takeovers = [new(lead + 43.3f, Xz(Jump(lane))), new(lead + 50.7f, Xz(Tower(lane)))],
            Probe = p =>
            {
                p.World.Teaching.Enabled = true;
                if (p.Crossed(lead + 42.7f))
                {
                    foreach (var role in marked)
                        Assert.That(Vector3.Dot(Bearing(north, 1), p.Member(role)!.Position), Is.LessThan(0));
                    checks++;
                }
                if (p.Crossed(lead + 49.15f))
                {
                    for (var i = 0; i < owners.Length; i++)
                        owners[i] = marked.Single(r => Vector3.Distance(p.Member(r)!.Position, Jump(i)) < .2f);
                    Assert.That(owners[lane], Is.EqualTo(MeleeDpsB));
                    var point = p.World.Teaching.Read()!;
                    Assert.That(Vector3.Distance(new Vector3(point.x, 0, point.z), Jump(lane)), Is.LessThan(.2f));
                    checks++;
                }
                if (!p.Crossed(lead + 52.6f)) return;
                for (var i = 0; i < owners.Length; i++)
                    Assert.That(Vector3.Distance(p.Member(owners[i])!.Position, Tower(i)), Is.LessThan(.2f));
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }

    [TestCase(1, 0)] [TestCase(1, 1)] [TestCase(1, 2)]
    [TestCase(2026, 0)] [TestCase(2026, 1)] [TestCase(2026, 2)]
    public void UnmarkedPlayerKeepsTheTowerChosenInTheLineBeforeTheStack(int seed, int lane)
    {
        const float lead = DragonsongP2StrengthOfTheWardScenario.IntroLead;
        var duty = new DragonsongRun([new DragonsongP2StrengthOfTheWardScenario()]);
        duty.ConfigureTargets([
            new() { mechanic = "p2.bash", seat = (int)RegenHealer, choice = "left" },
            new() { mechanic = "p2.bash", seat = (int)MeleeDpsA, choice = "right" },
            new() { mechanic = "p2.strength", seat = (int)CasterDps, choice = "stack" },
        ]);
        var north = new DragonsongP2StrengthOfTheWardState(new Rng(seed)).ThordanBearing;
        var middle = Bearing(north, 19.25f);
        var right = Bearing(north + 90, 1);
        var line = new List<PartyRole> { RegenHealer, MeleeDpsA };
        line.Insert(lane, CasterDps);
        Vector3 Tower(int i) => Bearing(north + (i - 1) * 45, DragonsongP2StrengthOfTheWardScenario.TowerRadius);
        static Vector2 Xz(Vector3 v) => new(v.X, v.Z);
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, seed, new()
        {
            CreateScenario = () => duty, PlayerRole = CasterDps, StopAt = lead + 53.4f,
            Takeovers = [new(lead + 45.8f, Xz(middle + right * ((lane - 1) * 1.1f))),
                new(lead + 48.4f, Xz(middle)), new(lead + 50.7f, Xz(Tower(lane)))],
            Probe = p =>
            {
                p.World.Teaching.Enabled = true;
                if (p.Crossed(lead + 48.2f))
                {
                    for (var i = 0; i < 3; i++)
                        Assert.That(Vector3.Dot(p.Member(line[i])!.Position, right), Is.EqualTo((i - 1) * 1.1f).Within(.1f), line[i].ToString());
                    checks++;
                }
                if (p.Crossed(lead + 50f))
                {
                    var hint = p.World.Teaching.Read()!;
                    Assert.That(Vector3.Distance(new(hint.x, 0, hint.z), Tower(lane)), Is.LessThan(.1f));
                    checks++;
                }
                if (!p.Crossed(lead + 52.6f)) return;
                for (var i = 0; i < 3; i++)
                    Assert.That(Vector3.Distance(p.Member(line[i])!.Position, Tower(i)), Is.LessThan(.3f), line[i].ToString());
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }

    private static readonly (int A, int B, int[] Points)[] MeteorPairs =
    [
        (0, 1, [0, 2, 1, 3]), (0, 2, [0, 1, 2, 3]), (0, 3, [0, 1, 3, 2]),
        (1, 2, [1, 0, 2, 3]), (1, 3, [0, 1, 2, 3]), (2, 3, [3, 1, 2, 0])
    ];

    [Test]
    public void AllMeteorPairsPreserveOppositesAndOnlyTradeTheTwoRequiredGroups()
    {
        foreach (var (a, b, points) in MeteorPairs)
        foreach (var side in new[] { SupportByPoint, DamageByPoint })
        foreach (var marks in new[] { new[] { side[a], side[b] }, new[] { side[b], side[a] } })
        {
            var pins = marks.Select(r => new DragonsongTarget { mechanic = "p2.meteor", seat = (int)r, choice = "yes" }).ToArray();
            Assert.That(DragonsongTargeting.TryCreate(pins, out var plan, out var error), Is.True, error);
            var quadrants = new DragonsongP2SanctityMeteorsState(new Rng(17), plan).Quadrants();
            foreach (var seats in new[] { SupportByPoint, DamageByPoint })
                Assert.That(seats.Select(r => quadrants[r]), Is.EqualTo(points), string.Join(",", marks));
        }
    }

    [Test]
    public void EveryLegalTowerLayoutReservesTheLeftInnerTowersAndKeepsOneSoakerPerTower()
    {
        int[][] singles = [[-30], [0], [30]];
        int[][] doubles = [[0, -30], [0, 30], [-30, 30]];
        var cases = 0;
        foreach (var (a, b, points) in MeteorPairs)
        foreach (var side in new[] { SupportByPoint, DamageByPoint })
        {
            var marks = new HashSet<PartyRole> { side[a], side[b] };
            var groups = DragonsongP2SanctityMeteorsMoguAi.MeteorGroups(marks);
            for (var doubleMask = 1; doubleMask < 16; doubleMask++)
            for (var innerMask = 1; innerMask < 16; innerMask++)
            {
                var doubled = BitOperations.PopCount((uint)doubleMask);
                if (doubled is not (1 or 2) || BitOperations.PopCount((uint)innerMask) != 4 - doubled) continue;
                for (var pattern = 0; pattern < 81; pattern++)
                {
                    var towers = new List<Vector3>(8);
                    var expected = new Dictionary<PartyRole, Vector3>();
                    var choice = pattern;
                    for (var q = 0; q < 4; q++, choice /= 3)
                    {
                        var group = Array.IndexOf(points, q);
                        var tankOrHealer = SupportByPoint[group];
                        var dps = DamageByPoint[group];
                        var (first, second) = marks.Contains(tankOrHealer) ? (tankOrHealer, dps) : (dps, tankOrHealer);
                        var offsets = ((doubleMask & (1 << q)) == 0 ? singles : doubles)[choice % 3];
                        expected[first] = Bearing(q * 90 + offsets[0], 18);
                        if (offsets.Length == 2) expected[second] = Bearing(q * 90 + offsets[1], 18);
                        foreach (var offset in offsets.Reverse()) towers.Add(Bearing(q * 90 + offset, 18));
                        if ((innerMask & (1 << q)) == 0) continue;
                        var left = Bearing(q * 90 + 45, 6);
                        towers.Add(left);
                        if (offsets.Length == 1) expected[second] = left;
                    }
                    var assigned = DragonsongP2SanctityMeteorsMoguAi.AssignFirstTowers(groups, marks, towers);
                    if (assigned.Count != 8 || expected.Any(p => Vector3.Distance(p.Value, assigned[p.Key]) > 3) ||
                        towers.Any(t => assigned.Values.Count(at => Vector3.Distance(at, t) <= 3) != 1))
                        Assert.Fail($"Marks {side[a]}/{side[b]}, doubled {doubleMask}, inner {innerMask}, pattern {pattern}");
                    cases++;
                }
            }
        }
        Assert.That(cases, Is.EqualTo(50544));
    }

    [TestCase(150, 5)] [TestCase(180, 5)] [TestCase(210, 5)]
    [TestCase(150, 6)] [TestCase(180, 6)] [TestCase(210, 6)]
    public void ManualD2AtCLeavesStInsideForTheEntireFirstTowerWindow(int south, int outerCount)
    {
        var seed = SingleSouthTowerSeed(south, outerCount);
        var scenario = MarkBothMelee();
        var checks = 0;
        var start = Vector3.Zero;
        var destination = Bearing(south, 20);
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, seed, new()
        {
            CreateScenario = () => scenario, PlayerRole = MeleeDpsB, StopAt = 13.8f,
            Configure = config => config.DragonsongRealDamage = true,
            Takeovers = [new(8.8f, null)],
            Probe = p =>
            {
                p.World.PrepareEnemyDamageAbsorption = (_, _) => new(0, () => true, _ => true, _ => { }, _ => { });
                var fight = DragonsongFight.Of(p.World)!;
                fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
                var st = p.Member(OffTank)!;
                var d2 = p.Member(MeleeDpsB)!;
                if (p.Crossed(9f))
                {
                    Assert.That(p.World.Party.IsBotDriven(d2), Is.False);
                    Assert.That(d2.HasStatus(StatusId.Prey), Is.True);
                    Assert.That(st.HasStatus(StatusId.Prey), Is.False);
                    Assert.That(st.Position.Z, Is.EqualTo(11.5f).Within(.2f));
                    start = d2.Position;
                    checks++;
                }
                if (p.Time is > 9.15f and < 13.4f)
                    d2.SetPosition(Vector3.Lerp(start, destination, Math.Clamp((p.Time - 9.15f) * 6.5f / Vector3.Distance(start, destination), 0, 1)));
                if (p.Time is > 9.3f and < 13.3f)
                {
                    Assert.That(st.Position.Length(), Is.LessThan(12), $"ST moved outward at {p.Time}");
                    Assert.That((st.MoveDestination ?? st.Position).Length(), Is.LessThan(7), $"ST aimed outward at {p.Time}");
                }
                if (!p.Crossed(13.3f)) return;
                Assert.That(Vector3.Distance(d2.Position, Bearing(south, 18)), Is.LessThan(3));
                Assert.That(st.Position.Length(), Is.LessThan(7));
                var state = new DragonsongP2SanctityMeteorsState(new Rng(seed));
                foreach (var tower in DragonsongP2SanctityMeteorsScenario.FirstTowerSpots(state))
                    Assert.That(Roles.Count(r => Vector3.Distance(p.Member(r)!.Position, tower) <= 3), Is.EqualTo(1), tower.ToString());
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    [Test]
    public void MarkedRegenHealerCanRequestSurecastDuringTheFirstHalfOfFaith()
    {
        var scenario = new DragonsongRun([new DragonsongP2SanctityMeteorsScenario()]);
        scenario.ConfigureTargets([
            new() { mechanic = "p2.meteor", seat = (int)RegenHealer, choice = "yes" },
            new() { mechanic = "p2.meteor", seat = (int)ShieldHealer, choice = "yes" }
        ]);
        var checkedBar = false;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, 2026, new()
        {
            CreateScenario = () => scenario, PlayerRole = RegenHealer, StopAt = 20.8f,
            Configure = config => config.DragonsongRealDamage = true,
            Probe = p =>
            {
                p.World.PrepareEnemyDamageAbsorption = (_, _) => new(0, () => true, _ => true, _ => { }, _ => { });
                var fight = DragonsongFight.Of(p.World)!;
                fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
                if (!p.Crossed(20.5f)) return;
                var job = p.Member(RegenHealer)!.Proxy!.ClassJob;
                Assert.That(fight.PlayerResistanceDue(p.World, job, out _), Is.EqualTo(7559));
                var plan = fight.RoomPlan(p.World);
                Assert.That(plan.ShouldResist(RegenHealer), Is.True);
                p.World.Numbers = null;
                DragonsongFight.FollowRoomPlan(p.World, plan, _ => null);
                Assert.That(DragonsongFight.Of(p.World)!.PlayerResistanceDue(p.World, job, out _), Is.EqualTo(7559));
                checkedBar = true;
            }
        });
        Assert.That(run.Passed && checkedBar, Is.True, run.ToString);
    }

    [TestCase(MeleeDpsB, true)] [TestCase(OffTank, false)]
    public void OnlyTheOuterSeatRequestsResistanceForTheObservedPush(PartyRole seat, bool shouldResist)
    {
        var scenario = MarkBothMelee();
        var checkedBar = false;
        var instructions = new List<string>();
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, SingleSouthTowerSeed(180, 5), new()
        {
            CreateScenario = () => scenario, PlayerRole = seat, StopAt = 22.6f,
            Configure = config => config.DragonsongRealDamage = true,
            Probe = p =>
            {
                p.World.PrepareEnemyDamageAbsorption = (_, _) => new(0, () => true, _ => true, _ => { }, _ => { });
                var fight = DragonsongFight.Of(p.World)!;
                fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
                p.World.Teaching.DrainBriefings((_, _, _, instruction) => instructions.Add(instruction(seat)));
                if (!p.Crossed(22.2f)) return;
                var action = fight.PlayerResistanceDue(p.World, p.Member(seat)!.Proxy!.ClassJob, out _);
                Assert.That(action.HasValue, Is.EqualTo(shouldResist));
                var plan = fight.RoomPlan(p.World);
                Assert.That(plan.ShouldResist(OffTank), Is.False);
                Assert.That(plan.ShouldResist(MeleeDpsB), Is.True);
                Assert.That(Roles.Count(plan.ShouldResist), Is.EqualTo(5));
                Assert.That(plan.SameAs(plan with { ResistSeats = 0 }), Is.False);
                if (shouldResist) Assert.That(action, Is.EqualTo(7548));
                else Assert.That(Vector3.Distance(p.Member(seat)!.Position, Bearing(225, 2)), Is.LessThan(.2));
                p.World.Numbers = null;
                DragonsongFight.FollowRoomPlan(p.World, plan, _ => null);
                var peer = DragonsongFight.Of(p.World)!;
                Assert.That(peer.RoomProjection, Is.True);
                Assert.That(peer.PlayerResistanceDue(p.World, p.Member(seat)!.Proxy!.ClassJob, out _), Is.EqualTo(action));
                DragonsongFight.FollowRoomPlan(p.World, plan with { ResistSeats = 0 }, _ => null);
                Assert.That(peer.PlayerResistanceDue(p.World, p.Member(seat)!.Proxy!.ClassJob, out _), Is.Null);
                checkedBar = true;
            }
        });
        Assert.That(run.Passed && checkedBar, Is.True, run.ToString);
        Assert.That(instructions, Has.Count.EqualTo(4));
        Assert.That(instructions[0], Does.Contain("去 C 点，与搭档并排"));
        Assert.That(instructions[1], Does.Contain("留在 C 点"));
        Assert.That(instructions[2], Does.Contain(shouldResist ? "踩中塔" : "左内塔"));
        Assert.That(instructions[3], Does.Contain(shouldResist ? "开防击退" : "让击退送你进塔"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InnerSeatHoldsItsTwoYalmAimUntilFaithActuallyMovesIt(bool local)
    {
        var duty = MarkBothMelee();
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, SingleSouthTowerSeed(180, 5), new()
        {
            CreateScenario = () => duty, PlayerRole = local ? OffTank : MeleeDpsA, StopAt = 26.8f,
            Probe = p =>
            {
                var inner = p.Member(OffTank)!;
                if (p.Crossed(24.35f))
                {
                    Assert.That(inner.HasConfirmedKnockbackImmunity, Is.False);
                    Assert.That(Vector3.Distance(inner.Position, Bearing(225, 2)), Is.LessThan(.2f));
                    Assert.That((inner.MoveDestination ?? inner.Position).Length(), Is.LessThan(2.2f));
                    checks++;
                }
                if (p.Time is >= 23.7f and <= 26.69f)
                    Assert.That(inner.Position.Length(), Is.LessThan(19f), $"Outward drift at {p.Time}");
                if (p.Crossed(25.5f))
                {
                    Assert.That(Vector3.Distance(inner.Position, Bearing(225, 18)), Is.LessThan(.4f));
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    private static int SingleSouthTowerSeed(int south, int outerCount) => Enumerable.Range(0, 1000).First(seed =>
    {
        var towers = new DragonsongP2SanctityMeteorsState(new Rng(seed)).OuterTowers;
        return towers.Count == outerCount && towers.Where(b => b is >= 150 and <= 210).SequenceEqual([(float)south]);
    });

    [TestCase(ShieldHealer, 5)] [TestCase(CasterDps, 6)]
    public void FinalTowerSnapshotPrecedesTheWholePartyRegroupAtA(PartyRole player, int outerCount)
    {
        var duty = new DragonsongRun([new DragonsongP2SanctityMeteorsScenario(), new DragonsongP2UltimateEndScenario(),
            new DragonsongP3DiveFromGraceScenario()]);
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, SingleSouthTowerSeed(180, outerCount), new()
        {
            CreateScenario = () => duty, PlayerRole = player, StopAt = 46f,
            Configure = config => config.DragonsongRealDamage = true,
            Probe = p =>
            {
                p.World.PrepareEnemyDamageAbsorption = (_, _) => new(0, () => true, _ => true, _ => { }, _ => { });
                var fight = DragonsongFight.Of(p.World)!;
                fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
                if (p.Crossed(22.25f))
                {
                    var plan = fight.RoomPlan(p.World);
                    foreach (var (role, member) in p.World.Party.FilledSlots())
                        if (plan.ShouldResist(role)) member.RegisterKnockbackImmunity(plan, () => p.Time < 25);
                }
                if (p.Crossed(26.63f))
                {
                    foreach (var tower in DragonsongP2SanctityMeteorsScenario.LastTowerSpots())
                        Assert.That(Roles.Count(r => Vector3.Distance(p.Member(r)!.Position, tower) < 3), Is.EqualTo(1));
                    checks++;
                }
                if (p.Crossed(27.3f))
                {
                    Assert.That(duty.Current, Is.TypeOf<DragonsongP2SanctityMeteorsScenario>());
                    foreach (var member in p.World.Party.AllMembers())
                        Assert.That(Vector3.Distance(member.MoveDestination ?? member.Position, Bearing(0, 14)), Is.LessThan(.3f));
                    checks++;
                }
                if (!p.Crossed(36f) && !p.Crossed(44.6f)) return;
                Assert.That(duty.Current, Is.TypeOf<DragonsongP2UltimateEndScenario>());
                foreach (var role in Roles)
                {
                    Assert.That(Vector3.Distance(p.Member(role)!.Position, Bearing(0, 14)), Is.LessThan(.3f), role.ToString());
                    Assert.That(p.Member(role)!.MoveDestination, Is.Null, $"Still steering {role} at the stack");
                }
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(4));
    }

    private static DragonsongRun MarkBothMelee()
    {
        var scenario = new DragonsongRun([new DragonsongP2SanctityMeteorsScenario()]);
        scenario.ConfigureTargets([
            new() { mechanic = "p2.meteor", seat = (int)MeleeDpsA, choice = "yes" },
            new() { mechanic = "p2.meteor", seat = (int)MeleeDpsB, choice = "yes" }
        ]);
        return scenario;
    }

    [TestCase(MeleeDpsA, MeleeDpsB)]
    [TestCase(MeleeDpsB, PhysRangedDps)]
    [TestCase(PhysRangedDps, CasterDps)]
    [TestCase(MainTank, ShieldHealer)]
    [TestCase(RegenHealer, ShieldHealer)]
    public void MeteorRunKeepsPostSwapGroupsForBothSetsOfTowers(PartyRole first, PartyRole second)
    {
        var side = first < MeleeDpsA ? SupportByPoint : DamageByPoint;
        var points = MeteorPairs.Single(x => new[] { side[x.A], side[x.B] }.ToHashSet().SetEquals([first, second])).Points;
        var scenario = new DragonsongRun([new DragonsongP2SanctityMeteorsScenario()]);
        scenario.ConfigureTargets([
            new() { mechanic = "p2.meteor", seat = (int)first, choice = "yes" },
            new() { mechanic = "p2.meteor", seat = (int)second, choice = "yes" }
        ]);
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, 2026, new()
        {
            CreateScenario = () => scenario, PlayerRole = first, StopAt = 26.8f,
            Probe = p =>
            {
                if (p.Crossed(9))
                {
                    for (var i = 0; i < 4; i++)
                    foreach (var role in new[] { SupportByPoint[i], DamageByPoint[i] })
                        Assert.That(Vector3.Dot(Vector3.Normalize(p.Member(role)!.Position), Bearing(points[i] * 90, 1)),
                            Is.GreaterThan(.999f), $"Storm {role}");
                    checks++;
                }
                if (!p.Crossed(26.63f)) return;
                for (var i = 0; i < 4; i++)
                {
                    var angle = points[i] * 90;
                    var meteor = side[i] == first || side[i] == second;
                    var cardinal = meteor ? side[i] : DamageByPoint[i];
                    var diagonal = cardinal == DamageByPoint[i] ? SupportByPoint[i] : DamageByPoint[i];
                    Assert.That(Vector3.Distance(p.Member(cardinal)!.Position, Bearing(angle + (meteor ? 180 : 0), 18)),
                        Is.LessThan(3), $"Final cardinal {cardinal}");
                    Assert.That(Vector3.Distance(p.Member(diagonal)!.Position, Bearing(angle + 45, 18)),
                        Is.LessThan(3), $"Final diagonal {diagonal}");
                }
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }
}
