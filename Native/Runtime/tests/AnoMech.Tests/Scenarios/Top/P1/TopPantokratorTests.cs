using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P1;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopPantokratorTests
{
    private static Type Exercise(bool chase, bool full = false) => (chase, full) switch
    {
        (true, false) => typeof(TopPantokratorStackChasesFire),
        (false, false) => typeof(TopPantokratorFireChasesStack),
        (true, true) => typeof(TopP1StackChasesFire),
        (false, true) => typeof(TopP1FireChasesStack)
    };

    [TestCase(true)]
    [TestCase(false)]
    public void BothRotationsOfEveryInitialAxisRunWithAllEightSeats(bool chase)
    {
        var combinations = new HashSet<TopFlamePattern>();
        var errors = new List<string>();
        for (var seed = 0; seed < 256 && combinations.Count < 12; seed++)
        {
            var pattern = new TopP1State(new Rng(seed)).Flames;
            if (!combinations.Add(pattern)) continue;
            var result = ScenarioRun.Execute(Exercise(chase), 0, seed, new()
            {
                PlayerRole = (PartyRole)((combinations.Count - 1) % 8),
                WriteArtifactsOnFailure = false
            });
            if (!result.Passed || result.Elapsed < TopPantokrator.LastCannon || result.Warnings.Any(w => w.Contains("threw")))
                errors.Add($"{pattern}: {result}");
        }
        Assert.That(combinations, Has.Count.EqualTo(12));
        Assert.That(errors, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ContinuousEntryRetainsTheActorAndReassignsStatusesBeforeRealAreaChecks(bool chase)
    {
        var queries = new List<AoeQuery>();
        var errors = new List<string>();
        var assignments = 0;
        var reachedEnd = false;
        SimEnemy? original = null;
        const int seed = 635;
        var expected = new TopP1State(new Rng(seed));
        AoeQuery.Evaluated += queries.Add;
        ScenarioRun result;
        try
        {
            result = ScenarioRun.Execute(Exercise(chase, true), 0, seed, new()
            {
                Probe = probe =>
                {
                    var run = (TopRun)probe.Game.ActiveScenario!;
                    if (probe.Crossed(1)) original = run.Boss;
                    if (probe.Crossed(60) && (run.Boss != original || !original!.Targetable))
                        errors.Add("Actor lost at the old exercise boundary");
                    if (probe.Crossed(TopPantokrator.Start + 5.25f))
                    {
                        if (run.State!.Flames != expected.Flames) errors.Add("Pattern changed");
                        foreach (var role in Enum.GetValues<PartyRole>())
                        {
                            var member = probe.Member(role)!;
                            var ordinal = expected.Missiles.Number(role);
                            var missile = new ushort[] { 3424, 3495, 3496, 3497 }[ordinal - 1];
                            var cannon = new ushort[] { 3509, 3510, 3507, 3508 }[ordinal - 1];
                            if (member.HasStatus(TopOrdinals.Status(ordinal)) && member.HasStatus(missile) &&
                                member.HasStatus(cannon) && !member.HasStatus(StatusId.Looper)) assignments++;
                            else errors.Add($"Missing markers for {role}/{ordinal}");
                        }
                    }
                    if (probe.Crossed(TopPantokrator.Start + 37.25f))
                        foreach (var member in probe.World.Party.AllMembers())
                            if (Enumerable.Range(1, 4).Any(n => member.HasStatus(TopOrdinals.Status(n))))
                                errors.Add("Stale missile ordinal");
                    if (probe.Crossed(TopPantokrator.Start + 54.35f))
                    {
                        var baits = queries.Where(q => q.ActionId == ActionId.DiffuseWaveCannonKyrios)
                            .Select(q => probe.World.Party.FilledSlots().Where(slot => q.SignedDistance(slot.member.Position) <= 0)
                                .Select(slot => slot.role).ToArray()).ToArray();
                        if (baits.Length != 10 || baits.Any(b => b.Length != 1) ||
                            baits.Count(b => b[0] == PartyRole.MainTank) != 5 || baits.Count(b => b[0] == PartyRole.OffTank) != 5)
                            errors.Add("Each diffuse cannon must reach only its own tank");
                        reachedEnd = original == run.Boss && original is { Targetable: false } &&
                            !probe.World.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId == BNpcBaseId.OmegaHelper && e.IsActive);
                    }
                }
            });
        }
        finally { AoeQuery.Evaluated -= queries.Add; }
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(errors, Is.Empty);
        Assert.That(assignments, Is.EqualTo(8));
        Assert.That(reachedEnd, Is.True, result.ToString());
        Assert.That(queries.Count(q => q.ActionId == ActionId.FlameThrower_7B0D), Is.EqualTo(2));
        Assert.That(queries.Count(q => q.ActionId == ActionId.FlameThrower), Is.EqualTo(26));
        Assert.That(queries.Count(q => q.ActionId == ActionId.BallisticImpact), Is.EqualTo(80));
        Assert.That(queries.Count(q => q.ActionId == ActionId.GuidedMissileKyrios), Is.EqualTo(8));
        Assert.That(queries.Count(q => q.ActionId == ActionId.CondensedWaveCannonKyrios), Is.EqualTo(8));
        Assert.That(queries.Count(q => q.ActionId == ActionId.DiffuseWaveCannonKyrios), Is.EqualTo(10));
        Assert.That(queries.Count(q => q.ActionId == ActionId.WaveCannonKyrios), Is.EqualTo(6));
    }

    [Test]
    public void RouteSelectionDoesNotRerollNumbersOrChangePriority()
    {
        for (var seed = 0; seed < 64; ++seed)
        {
            var state = new TopP1State(new Rng(seed));
            var numbers = Enum.GetValues<PartyRole>().Select(state.Missiles.Number).ToArray();
            Assert.That(state.CannonTargets.Distinct(), Has.Exactly(6).Items);
            Assert.That(state.CannonTargets.Any(r => r.IsTank()), Is.False);
            var pair = TopP1Ai.Rank(state.Missiles.Pair(1));
            foreach (var route in Enum.GetValues<TopRoute>())
            {
                var initial = TopPantokratorAi.Positions(state, route, -3);
                var outer = TopPantokratorAi.Positions(state, route, 0)[(int)pair.First]!.Value.Length();
                var inner = TopPantokratorAi.Positions(state, route, 1)[(int)pair.First]!.Value.Length();
                Assert.That(outer > inner, Is.EqualTo(route == TopRoute.StackChasesFire));
                Assert.That(initial[(int)pair.First], Is.EqualTo(-initial[(int)pair.Second]!.Value));
                var high = initial[(int)pair.First]!.Value;
                Assert.That(state.Flames.Axis == 0 ? high.X : high.Y, Is.LessThan(0));
            }
            Assert.That(Enum.GetValues<PartyRole>().Select(state.Missiles.Number), Is.EqualTo(numbers));
        }
    }

    [Test]
    public void LeavingAStackDoesNotCreateAReplacement()
    {
        var state = new TopP1State(new Rng(77));
        var away = TopP1Ai.Rank(state.Missiles.Pair(2)).First;
        var targeted = TopP1Ai.Rank(state.Missiles.Pair(3)).First;
        var spot = TopPantokratorAi.Positions(state, TopRoute.StackChasesFire, 0)[(int)targeted]!.Value;
        var result = FailAt(away, 16.95f, Vector2.Transform(spot * .64f,
            Matrix3x2.CreateRotation(-state.Flames.Turn * MathF.PI / 3)));
        Assert.That(result.Deaths.Any(d => d.Role == targeted && d.ActionId == ActionId.CondensedWaveCannonKyrios),
            Is.True, result.ToString());
    }

    [Test]
    public void MissileClippingThePartyKillsBystanders()
    {
        var state = new TopP1State(new Rng(77));
        var marked = TopP1Ai.Rank(state.Missiles.Pair(1)).First;
        var stack = TopP1Ai.Rank(state.Missiles.Pair(3)).First;
        var point = TopPantokratorAi.Positions(state, TopRoute.StackChasesFire, 0)[(int)stack]!.Value;
        var result = FailAt(marked, 16.95f, point);
        Assert.That(result.Deaths.Any(d => d.Role != marked && d.ActionId == ActionId.GuidedMissileKyrios),
            Is.True, result.ToString());
    }

    [Test]
    public void GroundCastsStayWhereTheyWereBaited()
    {
        var state = new TopP1State(new Rng(77));
        var player = state.Missiles.Pair(2).First;
        var previous = TopPantokratorAi.Positions(state, TopRoute.StackChasesFire, -1)[(int)player]!.Value;
        var result = FailAt(player, 17.18f, previous);
        Assert.That(result.Deaths.Any(d => d.Role == player && d.ActionId == ActionId.BallisticImpact),
            Is.True, result.ToString());
    }

    [Test]
    public void EachTankBusterRechecksTheTwoFarthestMembers()
    {
        var result = FailAt(PartyRole.CasterDps, 47.6f, new(0, -18));
        Assert.That(result.Deaths.Any(d => d.Role == PartyRole.CasterDps && d.ActionId == ActionId.DiffuseWaveCannonKyrios),
            Is.True, result.ToString());
    }

    private static ScenarioRun FailAt(PartyRole role, float time, Vector2 destination)
    {
        var result = ScenarioRun.Execute(Exercise(true), 0, 77, new()
        {
            PlayerRole = role,
            Takeovers = [new(time, destination)],
            StopAt = time + 2,
            WriteArtifactsOnFailure = false
        });
        Assert.That(result.Failure, Is.Null);
        return result;
    }
}
