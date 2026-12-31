using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopDeltaTimingTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void GreenPairsBaitTheirNearestArmsThenHoldLanesThroughMonitors(bool mlm)
    {
        const int reported = 1550622285;
        var layouts = new HashSet<(float Eye, bool Swap, int SafeSide)>();
        foreach (var seed in Enumerable.Range(0, 48).Prepend(reported))
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Delta);
            run.PrepareP5Strategy(mlm ? TopP5Strategy.Mlm : TopP5Strategy.Standard);
            int holds = 0;
            bool baited = false, split = false;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = PartyRole.MeleeDpsB,
                StopAt = 48, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (run.P5?.Active is not TopP5DeltaScenario { LastState: { } state }) return;
                    var eye = state.EyeSpawn.Mul;
                    var swapped = state.FistColors[4] == state.FistColors[6];
                    var safe = state.SwivelCannonSide.Mul;
                    void Check(int slot, float x, float z)
                    {
                        var member = probe.Member(state.TetherOrder[slot])!;
                        var actual = new Vector2(member.Position.X * eye, member.Position.Z);
                        Assert.That(Vector2.Distance(actual, new(x, z)), Is.LessThan(.5f),
                            $"seed {seed}, slot {slot}, t={run.P5.SegmentElapsed:F2}, actual {actual}");
                    }
                    if (probe.Crossed(35.6f))
                    {
                        int[] slots = [6, 7, swapped ? 5 : 4, swapped ? 4 : 5, 2, 3];
                        for (var i = 0; i < slots.Length; ++i)
                        {
                            var arm = Geometry.ArmUnitPlacements[i].Position * new Vector3(eye, 1, 1);
                            Assert.That(probe.World.Party.Find.Closest(arm), Is.SameAs(probe.Member(state.TetherOrder[slots[i]])),
                                $"seed {seed}, arm {i}");
                        }
                        baited = true;
                    }
                    if (run.P5.SegmentElapsed is >= 38.55f and <= 41.1f)
                    {
                        if (holds++ == 0)
                        {
                            layouts.Add((eye, swapped, safe));
                            if (seed == reported)
                                Assert.That(state.TetherOrder, Is.EqualTo(new[]
                                {
                                    PartyRole.ShieldHealer, PartyRole.PhysRangedDps, PartyRole.MeleeDpsB,
                                    PartyRole.RegenHealer, PartyRole.CasterDps, PartyRole.MeleeDpsA,
                                    PartyRole.MainTank, PartyRole.OffTank
                                }));
                        }
                        Check(swapped ? 5 : 4, 0, -12);
                        Check(swapped ? 4 : 5, 0, 12);
                        Check(6, -9, -10);
                        Check(7, -9, 10);
                    }
                    if (probe.Crossed(47.85f))
                    {
                        var side = safe * eye;
                        var crosses = (side > 0 ? 4 : 5) ^ (swapped ? 1 : 0);
                        Check(crosses, mlm ? -10 : -9.5f, (mlm ? 2 : -2.5f) * side);
                        Check(crosses ^ 1, mlm ? -12.6f : -9.5f, (mlm ? 14.4f : 9.5f) * side);
                        Check(side > 0 ? 7 : 6, mlm ? 15.4f : 16, (mlm ? 10.4f : 10) * side);
                        Check(side > 0 ? 6 : 7, mlm ? -18.4f : -19, (mlm ? 2.4f : 1) * side);
                        split = true;
                    }
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed}: {result}");
            Assert.That(holds, Is.Positive);
            Assert.That(baited, Is.True);
            Assert.That(split, Is.True);
            if (layouts.Count == 8) break;
        }
        Assert.That(layouts, Has.Count.EqualTo(8));
    }

    [TestCase(false, 15)]
    [TestCase(false, 60)]
    [TestCase(true, 15)]
    [TestCase(true, 60)]
    public void FirstLocalPairStagesOutsideBreakRangeThenClosesBeforeSwivel(bool mlm, int fps)
    {
        var layouts = new HashSet<(float, float)>();
        for (var seed = 0; seed < 48 && layouts.Count < 4; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Delta);
            run.PrepareP5Strategy(mlm ? TopP5Strategy.Mlm : TopP5Strategy.Standard);
            float? first = null, second = null;
            var staged = 0f;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                StopAt = 63, FrameSeconds = 1f / fps, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (run.P5?.Active is not TopP5DeltaScenario { LastState: { } state } ||
                        run.P5.SegmentElapsed < 44) return;
                    var a = probe.Member(state.TetherOrder[4])!;
                    var b = probe.Member(state.TetherOrder[5])!;
                    if (probe.Crossed(46.9f))
                    {
                        layouts.Add((state.EyeSpawn.Mul, state.SwivelCannonSide.Mul));
                        staged = Vector3.Distance(a.Position, b.Position);
                    }
                    if (!a.HasStatus(StatusId.HWLocalTether)) first ??= run.P5.SegmentElapsed;
                    if (!probe.Member(state.TetherOrder[6])!.HasStatus(StatusId.HWLocalTether))
                        second ??= run.P5.SegmentElapsed;
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed} {result}");
            var timing = $"seed {seed}, staged {staged:F2}, first {first:F2}, second {second:F2}";
            Assert.That(staged, Is.InRange(11.5f, 14f), timing);
            Assert.That(first, Is.InRange(48.4f, 49.2f), timing);
            Assert.That(second, Is.InRange(61f, 62f), timing);
        }
        Assert.That(layouts, Has.Count.EqualTo(4));
    }
}

public sealed partial class TopPlayerCombatTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void DeltaSurvivesBothLocalBreaksWithPartyCombat(bool mlm)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopP5Practice.Delta.Id, seed: 0,
            countdown: true, configureParty: _ => Plugin.Config.TopP5Mlm = mlm);
        var run = session.Run;
        var issues = new List<string>();
        session.Game.PartyMemberKilled += (role, cause, action, _) => issues.Add($"{run.P5?.SegmentElapsed:F2} {role} {action} {cause}");
        session.Game.MechanicFailed += reason => issues.Add(reason);
        for (var i = 0; i < 1550 && run.P5?.PracticeComplete != true && !session.Game.Paused && issues.Count == 0; ++i)
            session.Frames(1);
        Assert.That(issues, Is.Empty);
        Assert.That(run.P5?.PracticeComplete, Is.True);
    }
}
