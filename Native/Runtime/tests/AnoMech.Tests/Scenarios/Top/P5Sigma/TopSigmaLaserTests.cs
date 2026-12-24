using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Sigma;

namespace AnoMech.Tests;

public sealed class TopSigmaLaserTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void StaffStagesEarlyButDistantWorldWaitsOutTheLastRotatingShots(bool mlm)
    {
        var directions = new HashSet<float>();
        for (var seed = 0; seed < 40 && directions.Count < 2; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Sigma);
            run.PrepareP5Strategy(mlm ? TopP5Strategy.Mlm : TopP5Strategy.Standard);
            var lane = Vector3.Zero;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = PartyRole.MainTank,
                StopAt = 70, FrameSeconds = 1f / 30, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (run.P5?.Active is not TopP5SigmaScenario { LastState: { } state } ||
                        state.OmegaFAttack != OmegaAttack.Staff) return;
                    var far = probe.Member(state.HelloWorldTargets[1])!;
                    if (probe.Crossed(53f))
                    {
                        var north = state.NewNorthB.Apply(-Vector3.UnitZ);
                        foreach (var member in probe.World.Party.ActiveMembers())
                            Assert.That(MathF.Abs(Vector3.Dot(member.Position, north)), Is.GreaterThan(15),
                                $"seed {seed}, {member.Position} late to the initial laser lane");
                        lane = far.Position;
                    }
                    if (probe.Crossed(62.6f))
                        Assert.That(Vector3.Distance(far.Position, lane), Is.LessThan(.5f),
                            $"seed {seed}, distant holder left the lane early");
                    if (probe.Crossed(67.3f))
                    {
                        directions.Add(state.SpinnerRotation.Mul);
                        Assert.That(far.Position.Length(), Is.InRange(9f, 11f));
                    }
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed} {result}");
        }
        Assert.That(directions, Has.Count.EqualTo(2));
    }

    [TestCase(false, 15)]
    [TestCase(true, 60)]
    public void LegsWaitForTheFirstRotatingShotBeforeClosingIn(bool mlm, int fps)
    {
        var directions = new HashSet<float>();
        for (var seed = 0; seed < 40 && directions.Count < 2; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Sigma);
            run.PrepareP5Strategy(mlm ? TopP5Strategy.Mlm : TopP5Strategy.Standard);
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = PartyRole.MeleeDpsA,
                StopAt = 66, FrameSeconds = 1f / fps, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (run.P5?.Active is not TopP5SigmaScenario { LastState: { } state } ||
                        state.OmegaFAttack != OmegaAttack.Legs) return;
                    var east = state.NewNorthB.Apply(Vector3.UnitX);
                    if (probe.Crossed(58.59f))
                    {
                        directions.Add(state.SpinnerRotation.Mul);
                        foreach (var member in probe.World.Party.ActiveMembers())
                            Assert.That(MathF.Abs(Vector3.Dot(member.Position, east)), Is.GreaterThan(6),
                                $"seed {seed}, {member.Position} left the initial lane before the first shot");
                    }
                    if (probe.Crossed(60.6f))
                        foreach (var member in probe.World.Party.ActiveMembers())
                            Assert.That(MathF.Abs(Vector3.Dot(member.Position, east)), Is.LessThan(3),
                                $"seed {seed}, {member.Position} missed the gap for Superliminal Steel");
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed} {result}");
        }
        Assert.That(directions, Has.Count.EqualTo(2));
    }
}

public sealed partial class TopPlayerCombatTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void SigmaKeepsThePartyAliveThroughTheRotatingShots(bool mlm)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopP5Practice.Sigma.Id, seed: 0,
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
