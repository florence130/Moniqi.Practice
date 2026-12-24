using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopDeltaTimingTests
{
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
