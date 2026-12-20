using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

// First cycle: spots up (the tanks' tower at 8y south), Ice at the exaflares and the towers.
public class DragonsongP7ScenarioTests
{
    [TestCase("ARCANE_CIRCLE", false, true)]
    [TestCase("EMBOLDEN", false, true)]
    [TestCase("BATTLE_VOICE", true, true)]
    [TestCase("CHAIN_STRATAGEM", true, true)]
    [TestCase("MANAFICATION", false, false)]
    public void FinalBuffSelectionKeepsUnmanagedPolicy(string key, bool original, bool managed)
    {
        Assert.That(DragonsongFight.FinalRaidBuff(key, false), Is.EqualTo(original));
        Assert.That(DragonsongFight.FinalRaidBuff(key, true), Is.EqualTo(managed));
    }

    [TestCase(false, true, PartyRole.MainTank)]
    [TestCase(true, false, PartyRole.OffTank)]
    [TestCase(false, false, PartyRole.OffTank)]
    [TestCase(true, true, PartyRole.OffTank)]
    public void FinalTowerSupportFollowsAvailableInvulnerability(bool main, bool off, PartyRole expected) =>
        Assert.That(DragonsongP7Scenario.FinalTowerSupportTarget(main, off), Is.EqualTo(expected));

    private static void Fixed(DragonsongP7StateOverrides o)
    {
        o.FirstUp = true;
        o.FirstIce = [true, true, false];
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SwordColourPrecedesEachReleaseAndTheGroundEffectSurvivesACompleteDodge(bool ice)
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            Overrides = o => ((DragonsongP7StateOverrides)o).FirstIce = [ice, !ice, ice],
            StopAt = 67,
            Probe = p =>
            {
                foreach (var (at, inward) in new[] { (10.95f, ice), (31.79f, !ice), (58.64f, ice) })
                {
                    if (!p.Crossed(at - 5.9f) && !p.Crossed(at + .3f)) continue;
                    var king = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.DragonKingThordan);
                    var status = king.FindStatus(StatusId.GenericMechanic);
                    if (p.Time < at)
                    {
                        Assert.That(status?.Stacks, Is.EqualTo(inward ? 0x12B : 0x12A));
                        Assert.That(status!.RemainingTime, Is.InRange(5.8f, 6.1f));
                    }
                    else Assert.That(status, Is.Null);
                    checks++;
                }
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(6));
        var packets = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects
            .Where(p => p.Effect.ActionId is ActionId.IceOfAscalon or ActionId.FlamesOfAscalon).ToArray();
        var expected = ice ? ActionId.IceOfAscalon : ActionId.FlamesOfAscalon;
        Assert.That(packets.Select(p => p.Effect.ActionId), Is.EqualTo(new[]
            { expected, ice ? ActionId.FlamesOfAscalon : ActionId.IceOfAscalon, expected }));
        foreach (var packet in packets)
        {
            Assert.That(packet.Effect.Targets!.Single().Id.ObjectId, Is.EqualTo(packet.Source));
            Assert.That(packet.Effect.Targets!.Single().Effects!.Any(e => e.Type == 3), Is.False);
        }
    }

    [Test]
    public void GigaflareShowsSuccessiveOmensWithoutDelayingTheThreeNativeBarsOrHits()
    {
        var checkedCast = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            StopAt = 68,
            Probe = p =>
            {
                if (!p.Crossed(49.8f)) return;
                var casters = p.World.Children.OfType<SimEnemy>().Where(e => e.IsCasting &&
                    ActionId.GigaflaresEdgeAoe.Contains(e.Casting.ActionId)).OrderBy(e => e.Casting.Total).ToArray();
                Assert.That(casters.Select(c => c.Casting.ActionId), Is.EqualTo(ActionId.GigaflaresEdgeAoe));
                Assert.That(casters.Select(c => c.Position).Distinct().Count(), Is.EqualTo(3));
                for (var i = 0; i < 3; i++)
                {
                    Assert.That(casters[i].Casting.Total, Is.EqualTo(8.7f + i * 4f).Within(.01f));
                    Assert.That(casters[i].Casting.OmenDelay, Is.EqualTo(2f + i * 2f));
                }
                checkedCast = true;
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedCast, Is.True);
        var releases = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows
            .Where(r => r["kind"] == "ability" && ActionId.GigaflaresEdgeAoe.Any(a => r["id"] == a.ToString()))
            .Select(r => float.Parse(r["t"], System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.That(releases, Has.Length.EqualTo(3));
        for (var i = 0; i < 3; i++) Assert.That(releases[i], Is.EqualTo(58.47f + 4f * i).Within(.1f));
    }

    [Test]
    public void RolledExaflaresHaveOneSafeCentreAndAtLeastOneDiagonal()
    {
        var seen = new HashSet<string>();
        var safeCentres = new HashSet<int>();
        for (var seed = 0; seed < 2048; seed++)
        foreach (var cycle in new DragonsongP7State(new Rng(seed)).Cycles)
        {
            cycle.SnapshotExaflares(seed % 2 == 0 ? -1.07f : 0f);
            var waves = Enumerable.Range(1, 5).SelectMany(cycle.Explosions).ToArray();
            var clear = cycle.Spots.Select((p, i) => (p, i)).Where(s => waves.All(b => Vector3.Distance(s.p, b) > 6)).ToArray();
            Assert.That(clear, Has.Length.EqualTo(1), $"seed={seed}");
            Assert.That(cycle.ExaflareBearings.Any(b => b % 90f == 45f), Is.True, $"seed={seed}");
            safeCentres.Add(clear[0].i);
            seen.Add(string.Concat(cycle.ExaflareBearings.Select(b => (int)(b / 45f))));
        }
        // Left-front, right-front, rear. Each digit is one clockwise 45 degree step.
        Assert.That(seen, Is.SupersetOf(new[] { "344", "627", "065", "555", "711", "106", "364", "515", "560", "070", "476", "573" }));
        Assert.That(safeCentres, Is.EquivalentTo(new[] { 0, 1, 2 }));
        Assert.That(seen, Has.Count.EqualTo(212));
    }

    [TestCase("703", 4, 2)]
    [TestCase("070", 6, 3)]
    [TestCase("360", 8, 4)]
    [TestCase("641", 5, 5)]
    [TestCase("241", 6, 6)]
    public void MovingExaflaresStopAtTheRecordedWaveCountsEvenOnAnAngledPull(string bearings, int fourth, int fifth)
    {
        foreach (var facing in new[] { MathF.PI, 0f, -1.07f })
        {
            var cycle = new DragonsongP7Cycle(0, true, bearings.Select(c => (c - '0') * 45f).ToArray(), [true, true, true], [], 5);
            cycle.SnapshotExaflares(facing);
            Assert.That(cycle.MatchesExaflarePattern(), Is.True);
            Assert.That(Enumerable.Range(0, 6).Select(k => cycle.Explosions(k).Count()),
                Is.EqualTo(new[] { 3, 9, 9, 9, fourth, fifth }));
        }
    }

    [Test]
    public void MovingExaflarePacketsFollowTheFirstNativeRelease()
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new() { StopAt = 21 });
        Assert.That(run.Passed, Is.True, run.ToString);
        var timeline = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
        float[] Releases(uint action) => timeline.Where(r => r["kind"] == "ability" && r["id"] == action.ToString())
            .Select(r => float.Parse(r["t"], System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var first = Releases(ActionId.ExaflaresEdgeFirst);
        Assert.That(first, Has.Length.EqualTo(3));
        Assert.That(first, Is.All.EqualTo(10.7f).Within(.08f));
        var waves = Releases(ActionId.ExaflaresEdgeRest).GroupBy(t => MathF.Round((t - first[0]) / 1.9f))
            .OrderBy(g => g.Key).ToArray();
        Assert.That(waves, Has.Length.EqualTo(5));
        var offsets = new[] { 1.958f, 3.828f, 5.697f, 7.567f, 9.438f };
        for (var i = 0; i < offsets.Length; i++)
        {
            Assert.That(waves[i], Is.All.EqualTo(first[0] + offsets[i]).Within(.05f));
            if (i < 3) Assert.That(waves[i].Count(), Is.EqualTo(9));
            else Assert.That(waves[i].Count(), Is.InRange(i == 3 ? 3 : 2, i == 3 ? 8 : 6));
        }
    }

    // Isolate the actual bars, targets, release events and HP receipts from
    // the healing plan. Only the two mechanics under test deal numerical HP.
    private sealed class TimingNumbers : IDutyNumbers
    {
        public IncomingHit? Hit(EnemyAction action, SimCharacter caster) =>
            action.ActionId is ActionId.AkhMornsEdgeTower or ActionId.AkhMornsEdgeSecondTower or
                ActionId.AkhMornsEdgeTankTower or ActionId.AkhMornsEdgeTowerRest or ActionId.AkhMornsEdgeTankTowerRest ||
            ActionId.GigaflaresEdgeAoe.Contains(action.ActionId) ? new IncomingHit(100, 100, 100, 100) : null;
    }

    [Test]
    public void AllTowerAndMeteorHpChangesFollowTheirOwnReleases()
    {
        var receipts = new List<EnemyDamageConfirmation>();
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            BeforeScenario = world =>
            {
                world.Numbers = new TimingNumbers();
                world.EnemyDamageConfirmed += hits => receipts.AddRange(hits);
            },
            StopAt = 68,
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var timeline = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
        void Check(uint action, int releases, int victims, float delay)
        {
            var times = timeline.Where(r => r["kind"] == "ability" && r["id"] == action.ToString())
                .Select(r => float.Parse(r["t"], System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var groups = receipts.Where(h => h.ActionId == action).GroupBy(h => h.ExecutionId)
                .OrderBy(g => g.First().WorldTime).ToArray();
            Assert.That(times, Has.Length.EqualTo(releases), $"releases of {action}");
            Assert.That(groups, Has.Length.EqualTo(releases), $"impacts of {action}");
            for (var i = 0; i < releases; i++)
            {
                Assert.That(groups[i].Count(), Is.EqualTo(victims));
                foreach (var hp in groups[i])
                {
                    Assert.That(hp.HealthAfter, Is.LessThan(hp.HealthBefore));
                    Assert.That(hp.WorldTime - times[i], Is.EqualTo(delay).Within(.025), $"{action} #{i}");
                }
            }
        }
        Check(ActionId.AkhMornsEdgeTower, 1, 3, .224f);
        Check(ActionId.AkhMornsEdgeSecondTower, 1, 3, .224f);
        Check(ActionId.AkhMornsEdgeTankTower, 1, 2, .179f);
        Check(ActionId.AkhMornsEdgeTowerRest, 8, 3, .224f);
        Check(ActionId.AkhMornsEdgeTankTowerRest, 4, 2, .179f);
        foreach (var id in ActionId.GigaflaresEdgeAoe) Check(id, 1, 8, .557f);
    }

    [Test]
    public void TrinityUsesActualRanksAndHandsOffTheNearHitBetweenEachPair()
    {
        var snapshots = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.CasterDps,
            Overrides = o => Fixed((DragonsongP7StateOverrides)o),
            StopAt = 48,
            Probe = p =>
            {
                void Check(PartyRole role, ushort status, int stacks)
                {
                    var applied = p.Member(role)!.FindStatus(status);
                    Assert.That(applied?.Stacks ?? 0, Is.EqualTo(stacks), $"{p.Time:F2} {role} status {status}");
                    if (stacks == 0) return;
                    var duration = status == StatusId.PhysicalVulnerabilityUp ? 60f : 37f;
                    Assert.That(applied!.RemainingTime, Is.InRange(duration - .8f, duration + .1f));
                }
                if (p.Crossed(19.35f))
                {
                    Check(PartyRole.MainTank, StatusId.DarkResistanceDown, 1);
                    Check(PartyRole.OffTank, StatusId.LightResistanceDown, 1);
                    Check(PartyRole.MeleeDpsA, StatusId.DarkResistanceDown, 1);
                    Check(PartyRole.MeleeDpsA, StatusId.LightResistanceDown, 1);
                    Check(PartyRole.MeleeDpsA, StatusId.PhysicalVulnerabilityUp, 1);
                    Check(PartyRole.MeleeDpsB, StatusId.PhysicalVulnerabilityUp, 0);
                    snapshots++;
                }
                if (p.Crossed(23.35f))
                {
                    Check(PartyRole.MainTank, StatusId.DarkResistanceDown, 2);
                    Check(PartyRole.OffTank, StatusId.LightResistanceDown, 2);
                    Check(PartyRole.MeleeDpsB, StatusId.PhysicalVulnerabilityUp, 1);
                    snapshots++;
                }
                if (p.Crossed(43.85f))
                {
                    Check(PartyRole.OffTank, StatusId.DarkResistanceDown, 1);
                    Check(PartyRole.MainTank, StatusId.LightResistanceDown, 1);
                    Check(PartyRole.PhysRangedDps, StatusId.PhysicalVulnerabilityUp, 1);
                    snapshots++;
                }
                if (p.Crossed(47.85f))
                {
                    Check(PartyRole.CasterDps, StatusId.PhysicalVulnerabilityUp, 1);
                    snapshots++;
                }
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(snapshots, Is.EqualTo(4));
    }

    [Test]
    public void AFrontTankCanAlsoBeTheActualClosestTrinityTarget()
    {
        var checkedHit = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.MainTank,
            Overrides = o => Fixed((DragonsongP7StateOverrides)o),
            StopAt = 20,
            Takeovers = [new(18.9f, Vector2.Zero), new(18.95f, new(0, 8), Bot: PartyRole.MeleeDpsA)],
            Probe = p =>
            {
                if (!p.Crossed(19.45f)) return;
                var tank = p.Member(PartyRole.MainTank)!;
                Assert.That(tank.HasStatus(StatusId.PhysicalVulnerabilityUp), Is.True);
                Assert.That(tank.FindStatus(StatusId.DarkResistanceDown)?.Stacks, Is.EqualTo(2));
                Assert.That(tank.HasStatus(StatusId.LightResistanceDown), Is.True);
                Assert.That(p.Member(PartyRole.MeleeDpsA)!.HasStatus(StatusId.PhysicalVulnerabilityUp), Is.False);
                checkedHit = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedHit, Is.True);
    }

    [TestCase(0f, 7f)]
    [TestCase(-4f, 6f)]
    [TestCase(7f, 0f)]
    public void OpeningFollowsTheTankThenLocksAllThreeOriginsAndTheBotRoute(float x, float z)
    {
        var checkedOrigins = false;
        var facing = MathF.Atan2(x, z);
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.MainTank,
            Overrides = o => Fixed((DragonsongP7StateOverrides)o),
            Takeovers = [new(2.5f, new(x, z)), new(4.25f, new(-x, -z))],
            StopAt = 10.3f,
            Probe = p =>
            {
                if (!p.Crossed(10f)) return;
                var starts = p.World.Children.OfType<SimEnemy>().Where(e => e.Casting.ActionId == ActionId.ExaflaresEdgeFirst)
                    .Select(e => DragonsongHelpers.Flat(e.Position)).ToArray();
                Assert.That(starts, Has.Length.EqualTo(3));
                foreach (var spot in DragonsongP7Cycle.Triangle(facing))
                    Assert.That(starts.Min(s => Vector3.Distance(s, spot)), Is.LessThan(.1f));
                var bot = p.Member(PartyRole.MeleeDpsA)!;
                Assert.That(Vector3.Distance(DragonsongHelpers.Flat(bot.Position), DragonsongP7Cycle.Relative(facing, 0, -1)), Is.LessThan(.25f));
                checkedOrigins = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedOrigins, Is.True);
    }

    [TestCase(-4f, -6f)]
    [TestCase(4f, 6f)]
    public void AnAngledPullStaysLockedUntilTheBotsRealignTheNextTwoCasts(float x, float z)
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.CasterDps,
            Overrides = o => Fixed((DragonsongP7StateOverrides)o),
            Takeovers = [new(3.55f, new(x, z), Bot: PartyRole.MainTank)],
            StopAt = 51,
            Probe = p =>
            {
                if (!p.Crossed(6f) && !p.Crossed(28f) && !p.Crossed(42f) && !p.Crossed(50f)) return;
                var king = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.DragonKingThordan);
                var direction = p.Time < 10f ? Vector3.Normalize(new Vector3(x, 0, z)) :
                    Vector3.UnitZ * MathF.Sign(z) * (p.Time < 40f ? 1 : -1);
                Assert.That(king.Position, Is.EqualTo(Vector3.Zero));
                Assert.That(Vector3.Distance(king.Placement().MoveForward(1).Position, direction), Is.LessThan(.04f), $"t={p.Time}");
                var target = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows.Last(row =>
                    row["kind"] == "ac_target" && row["id"] == "0x32" && row["actor"] == king.EntityId.ToString("X8"));
                var holder = p.Time is > 25f and < 49f ? PartyRole.OffTank : PartyRole.MainTank;
                Assert.That(target["target"], Is.EqualTo(p.Member(holder)!.EntityId.ToString("X8")), $"t={p.Time}");
                if (p.Time is > 40 and < 45)
                    Assert.That(Vector3.Dot(p.Member(PartyRole.OffTank)!.Position, direction), Is.GreaterThan(6));
                checks++;
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(4));
    }

    [TestCase(14.00f, PartyRole.MainTank)]
    [TestCase(38.51f, PartyRole.OffTank)]
    [TestCase(61.77f, PartyRole.MainTank)]
    public void EachEdgeTurnsBackToTheCurrentEnmityHolderAtTheRecordedWindow(float turn, PartyRole holder)
    {
        var samples = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            PlayerRole = holder,
            Overrides = o => Fixed((DragonsongP7StateOverrides)o),
            Takeovers = [new(turn - .40f, new(6, 2)), new(turn + .13f, new(6, -2))],
            StopAt = turn + .33f,
            Probe = p =>
            {
                if (!p.Crossed(turn - .16f) && !p.Crossed(turn + .10f) && !p.Crossed(turn + .30f)) return;
                var king = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.DragonKingThordan);
                var direction = Vector3.Normalize(DragonsongHelpers.Flat(p.Member(holder)!.Position) - king.Position);
                var dot = Vector3.Dot(king.Placement().MoveForward(1).Position - king.Position, direction);
                if (p.Time < turn) Assert.That(dot, Is.LessThan(.8f), $"lock at {p.Time}");
                else Assert.That(dot, Is.GreaterThan(.99f), $"facing {holder} at {p.Time}");
                samples++;
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(samples, Is.EqualTo(3));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FirstTowerUsesActualOccupantsIncludingASoloTankOrAnEmptyTower(bool empty)
    {
        // Move a full group across to the other normal tower. Only the tank
        // entering the vacated tower distinguishes these two snapshots.
        var moves = new List<Takeover>();
        foreach (var role in new[] { PartyRole.RegenHealer, PartyRole.MeleeDpsA, PartyRole.PhysRangedDps })
            moves.Add(new(31.25f, new(5.2f, -3f), Bot: role));
        if (!empty) moves.Add(new(31.25f, new(-5.2f, -3f), Bot: PartyRole.MainTank));
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.CasterDps,
            Overrides = o => Fixed((DragonsongP7StateOverrides)o),
            Takeovers = moves,
            StopAt = 33,
            WriteArtifactsOnFailure = !empty,
        });
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        Assert.That(effects.Count(e => e.Effect.ActionId == ActionId.AkhMornsEdgeFail), Is.EqualTo(empty ? 1 : 0));
        if (empty)
            Assert.That(run.Deaths.Any(d => d.ActionId == ActionId.AkhMornsEdgeFail), Is.True);
        else
        {
            Assert.That(run.Passed, Is.True, run.ToString);
            var sizes = effects.Where(e => e.Effect.ActionId is ActionId.AkhMornsEdgeTower or ActionId.AkhMornsEdgeSecondTower or ActionId.AkhMornsEdgeTankTower)
                .Select(e => e.Effect.Targets!.Count());
            Assert.That(sizes, Is.EquivalentTo(new[] { 1, 1, 6 }));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Selected90GigaflareReturnsToMeleeWithoutCrossingTheProximityOrInOutBoundary(bool ice)
    {
        // Exercise every triangle orientation and ordering, every seat and the full jitter radius.
        foreach (var facing in new[] { 0f, MathF.PI, MathF.PI / 2, -1.07f })
        foreach (var order in new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 },
            new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } })
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            Vector3[] triangle = [new(0, 0, 14), new(12.12f, 0, -7), new(-12.12f, 0, -7)];
            var cycle = new DragonsongP7Cycle(0, true, [0, 0, 0], [true, true, ice], order.Select(i => triangle[i]).ToArray(), 5);
            cycle.SnapshotGigaflares(facing);
            Vector3? previous = null;
            for (var index = 0; index < 3; index++)
            {
                var point = DragonsongP7MoguAi.GigaflareSpot(cycle, index, role, true);
                Assert.That(Vector3.Distance(point, cycle.Gigaflare(index)) - .3f, Is.GreaterThanOrEqualTo(20),
                    "Every seat clears the 20y reference distance, including the full movement jitter.");
                var legacy = -Vector3.Normalize(cycle.Gigaflare(index)) * (index == 0 && ice ? 6f : 12f)
                    + DragonsongConstants.Bearing((int)role * 45f, 1f);
                Assert.That(DragonsongP7MoguAi.GigaflareSpot(cycle, index, role, false), Is.EqualTo(legacy));
                if (index == 0)
                {
                    if (ice) Assert.That(point.Length() + .3f, Is.LessThan(8));
                    else
                    {
                        Assert.That(point, Is.EqualTo(legacy));
                        Assert.That(point.Length() - .3f, Is.GreaterThan(8));
                    }
                }
                else
                {
                    Assert.That(point.Length() + .3f, Is.LessThan(7.5), "Later explosions restore near-boss output.");
                    Assert.That(Vector3.Distance(previous!.Value, point) + .6f, Is.LessThan(3.5f * 8.3f), "Sprint reaches each stop before the next blast.");
                    Assert.That(DragonsongP7MoguAi.GigaflareSpot(cycle, index, role, false).Length(), Is.GreaterThan(10), "Unowned path retains its original radius.");
                }
                previous = point;
            }
        }
    }

    [TestCase(false)] [TestCase(true)]
    public void RearExaflareRouteClearsEveryArrowAndKeepsBothOpeningsInMelee(bool ice)
    {
        var clearance = float.MaxValue;
        foreach (var facing in new[] { 0f, MathF.PI, MathF.PI / 2, -1.07f })
        for (var arrows = 0; arrows < 512; arrows++)
        {
            var cycle = new DragonsongP7Cycle(0, true,
                [arrows % 8 * 45, arrows / 8 % 8 * 45, arrows / 64 * 45], [ice, false, true], [], 5);
            cycle.SnapshotExaflares(facing);
            cycle.SnapshotExaflares(facing + 1);
            var stops = Enumerable.Range(0, 5).Select(i => DragonsongP7MoguAi.ExaflareStop(cycle, i)).ToArray();
            Assert.That(cycle.ExaflareFacing, Is.EqualTo(facing));
            Assert.That(stops[1], Is.EqualTo(cycle.Spots[2]));
            Assert.That(stops[0].Length(), ice ? Is.LessThan(7f) : Is.InRange(9.5f, 10.8f));
            for (var k = 0; k < 5; k++)
            {
                if (k > 0) Assert.That(Vector3.Distance(stops[k], stops[k - 1]), Is.LessThan(10f));
                foreach (var blast in cycle.Explosions(k))
                    clearance = MathF.Min(clearance, Vector3.Distance(stops[k], blast));
            }
        }
        Assert.That(clearance, Is.GreaterThan(6.7f));
    }

    [Test]
    public void SecondExaflareHoldsTheStardiverLandingFromTheNativePull()
    {
        var cycle = new DragonsongP7Cycle(78.88f, true, [0f, 0f, 0f], [false, false, false], [], 6);
        var safeStop = new Vector3(-7.1f, 0, -11.2f);
        Assert.That(Vector3.Distance(safeStop, cycle.Spots[0]), Is.GreaterThan(7f));
        Assert.That(DragonsongP7MoguAi.UnsafeExaflareJump(cycle, 86.9f, safeStop, 8.5f), Is.True);
        Assert.That(DragonsongP7MoguAi.UnsafeExaflareJump(cycle, 86.9f, new Vector3(0, 0, -12), 10f), Is.False);
        Assert.That(DragonsongP7MoguAi.UnsafeExaflareJump(cycle, cycle.Step(5) + 1f, safeStop, 8.5f), Is.False);
    }

    // 15y south as Ice of Ascalon goes off: out of its 8y.
    [Test]
    public void OutsideForIceDies()
        => Negative<DragonsongP7Scenario>(PartyRole.MainTank)
            .Overrides<DragonsongP7StateOverrides>(Fixed)
            .TeleportAt(10.5f, to: new Vector2(0, 15))
            .ShouldKill(ActionId.IceOfAscalon, PartyRole.MainTank);

    // D1 catches the first Trinity and stays put: the second finds it again.
    [Test]
    public void CatchingTrinityTwiceDies()
        => Negative<DragonsongP7Scenario>(PartyRole.MeleeDpsA)
            .Overrides<DragonsongP7StateOverrides>(Fixed)
            .FreezeAt(19.2f)
            .ShouldKill(ActionId.TrinityBoth, PartyRole.MeleeDpsA);

    [Test]
    public void NonTankInTheTanksTowerDies()
        => Negative<DragonsongP7Scenario>(PartyRole.CasterDps)
            .Overrides<DragonsongP7StateOverrides>(Fixed)
            .TeleportAt(30.5f, to: new Vector2(0, 7.5f))
            .ShouldKill(ActionId.AkhMornsEdgeTankTower, PartyRole.CasterDps);
}
