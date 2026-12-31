using System.Numerics;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Tea;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Tests;

public sealed class TeaLiquidGuideTests
{
    [TestCase(178)]
    [TestCase(23)]
    [TestCase(5)]
    [TestCase(3)]
    public void TwoSetsOfTornadoesAndProteans(int seed)
    {
        float[] times = [28, 33.5f, 36.5f, 38.5f, 50, 66.5f, 71.5f, 74.5f, 84, 96.5f, 102.5f, 103.5f,
            108.5f, 109.75f, 112, 115, 119, 124];
        SimEnemy[] dolls = [];
        var fed = 0;
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TeaP1OpeningScenario), 0, seed, new()
        {
            FrameSeconds = .05f, StopAt = 136.7f, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (fed < dolls.Length)
                {
                    var gone = dolls.Count(d => !d.IsActive);
                    Assert.That(gone, Is.InRange(fed, fed + 1));
                    if (gone != fed) Assert.That(dolls[fed++].IsActive, Is.False, $"{probe.Time:F2}s feed order");
                }
                if (checks == times.Length || !probe.Crossed(times[checks])) return;
                var time = times[checks++];
                var world = probe.World;
                SimEnemy[] Active(uint id) => world.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.BNpcBaseId == id).ToArray();
                var rages = Active(BNpcBaseId.LiquidRage);
                Assert.That(rages, Has.Length.EqualTo(3));
                var gap = -rages.Aggregate(Vector2.Zero, (sum, r) => sum + Flat(r));
                var heading = MathF.Atan2(gap.X, -gap.Y) * 180 / MathF.PI;
                Vector2 Relative(SimCharacter m) => Rotate(Flat(m), -heading);
                var members = Enumerable.Range(0, 8).Select(i => world.Party.Get(i)!).ToArray();
                var p = members.Select(Relative).ToArray();
                var body = Relative(Active(BNpcBaseId.LivingLiquid).Single());
                var arm = Relative(Active(BNpcBaseId.LiquidHand).Single());
                void Check(bool pass, string reason) => Assert.That(pass, Is.True, $"Seed {seed} at {time:F2}s {reason} {string.Join(' ', p)}");
                void At(int seat, float x, float y) => Check(Within(p[seat], new(x, y), .8f), $"seat {seat}");
                Check(MathF.Abs(gap.Length() - 15.5f) < .1f && rages.All(r => MathF.Abs(Flat(r).Length() - 15.5f) < .1f), "tornado axis");
                switch (time)
                {
                    case 28 or 119:
                        Check(Vector2.Distance(body, arm) > 8 && p[0].Y < -13 && p[1] is { X: < -6, Y: > 6 }, "separate for tell");
                        break;
                    case 33.5f or 38.5f:
                        At(2, -5.5f, -12); At(3, -14, -8.8f); At(6, 14, -8.8f); At(7, -8.8f, 14);
                        break;
                    case 36.5f:
                        Check(Vector2.Distance(body, arm) < 5 && p[1].Y < -15, "bring both north");
                        Check(new[] { 3, 6, 7 }.All(i => p[i].Length() < 13), "step in between baited cones");
                        break;
                    case 50:
                        var adds = Active(BNpcBaseId.JagdDoll);
                        Check(adds.Length == 4 && Active(BNpcBaseId.Embolus).Length == 2, "four dolls and two orbs");
                        At(4, -6.2f, -3.1f); At(5, 6.2f, -3.1f); At(6, 7.2f, 7.2f); At(7, -7.2f, 7.2f);
                        dolls = p.Skip(4).Select(dps => adds.Single(d => Within(Relative(d), dps, 1))).ToArray();
                        Check(body.X < -6 && arm.X < -6 && body.Y < -8 && arm.Y < -8, "northwest boss bait");
                        break;
                    case 66.5f or 103.5f:
                        Check(fed == 4 && p[0].Y < -3 && p.Skip(1).All(v => Within(v, new(0, 4), 1)), "regroup after feeding");
                        break;
                    case 71.5f or 108.5f or 109.75f or 74.5f or 112:
                        var swapped = time is 74.5f or 112;
                        Check(new[] { 0, 1, 4, 5 }.All(i => swapped ? p[i].Length() > 6 : p[i].Length() < 7.5f), "tanks and melee");
                        Check(new[] { 2, 3, 6, 7 }.All(i => swapped ? p[i].Length() < 4 : p[i].Length() > 10), "healers and ranged");
                        Check(p[2].X < 0 && p[3].X < 0 && p[6].X > 0 && p[7].X > 0 && p[7].Y > 0 &&
                            (time < 90 ? p[2].Y > 0 : p[2].Y < 0), "healers change quadrant on second set");
                        break;
                    case 84:
                        var lines = world.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId == TetherId.Drainage).ToArray();
                        Check(lines.Length == 2 && lines.Select(t => t.A).Distinct().Count() == 2 &&
                            lines.All(t => rages.Contains(t.A)) && lines.Select(t => t.B).ToHashSet().SetEquals(members.Take(2)), "both tanks intercept");
                        At(0, 4.3f, 4.3f); At(1, -4.3f, 4.3f);
                        Check(p.Skip(2).All(v => Within(v, new(0, -5), 1)), "six stack north");
                        break;
                    case 96.5f or 102.5f:
                        Check(members.Count(m => m.HasStatus(700)) == (time < 100 ? 6 : 0), "six Throttles and three dispel pairs");
                        break;
                    case 115:
                        At(1, -8.8f, 14); At(4, -14, 8.8f); At(5, 14, -8.8f);
                        break;
                    case 124:
                        Check(Vector2.Distance(body, arm) < 5 && body.X < -8 && body.Y < -8, "join northwest");
                        Check(p.Skip(2).All(v => Within(v, new(-5.5f, -3.5f), 1)), "six wait inside the bosses");
                        break;
                }
            }
        });
        Assert.That(result.Passed && result.Elapsed >= 136.6f, Is.True, $"{result.Elapsed} {result.Failure} " +
            string.Join(", ", result.Deaths.Select(d => $"{d.Time} {d.Role} {d.ActionId} {d.Cause}")));
        Assert.That(checks, Is.EqualTo(times.Length));
    }
}
